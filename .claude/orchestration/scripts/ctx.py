#!/usr/bin/env python3
"""Execution context tool for the governed multi-agent pipeline.

Implements `.claude/orchestration/contracts.md §10`. The orchestrator (the main
Claude session) calls this script instead of editing `context.json` by hand.
Agents under `.claude/agents/` never call it and never read `context.json`.

The autonomy policy lives in `.claude/orchestration/autonomy.json` (contracts §14).
With `mode = autonomous`, specialist review panels replace the user's approval at
Gate 1, steps run in parallel git worktrees, and the run ends with a pull request.
With `mode = manual` (or no policy file) the pipeline behaves as before.

Python 3.8+, standard library only. Git 2.31+ for worktree mode.

Usage (from the feature worktree, or the repository root in manual mode):
    ctx.py feature-start --spec spec.json            # new worktree + branch + init (autonomous)
    ctx.py status | validate
    ctx.py init --spec spec.json [--reset]
    ctx.py record-plan --kind macro|micro --file plan.md
    ctx.py panel-start  --phase macro|micro|code      # prints the reviewers for this round (JSON)
    ctx.py panel-record --phase P --report r1.md [--report r2.md ...]
    ctx.py panel-close  --phase P                     # PASS | REVISE | ESCALATE
    ctx.py panel-synthesis --phase P --file consolidated.md
    ctx.py panel-reset  --phase P --reason "user decision ..."
    ctx.py approve-macro                              # user wrote APPROVED MACRO PLAN
    ctx.py approve-macro --panel --report approver.md --spec spec.json   # autonomous Gate 1
    ctx.py gate --n 2|3 --result PASS|HALT --reason "..."
    ctx.py advance --to implementation
    ctx.py waves                                      # step dependency waves (JSON)
    ctx.py step-start --n X                           # worktree for step X (prints its path)
    ctx.py step --n X                                 # scope check, commit, merge, cleanup
    ctx.py verify-build [--project tests/X/X.csproj]
    ctx.py advance --to governance
    ctx.py gate --n 4 --result PASS --report audit.md
    ctx.py qgs-gate                                   # Gate 5
    ctx.py advance --to delivery
    ctx.py save-artifact --name implementer-step-1 --file summary.md
    ctx.py render-log
    ctx.py deliver --body pr.md                       # Gate 6: commit docs, push, open PR

Exit codes: 0 ok, 1 validation problems / gate halted, 2 contract/usage violation,
3 FeatureSpec drift (re-run init with --reset), 4 escalation to the user.
"""
import argparse
import datetime
import fnmatch
import hashlib
import json
import re
import os
import shutil
import signal
import subprocess
import sys
import tempfile
import unicodedata
import uuid
from pathlib import Path

SCHEMA = "execution-context/v5"
LEGACY_SCHEMAS = ("execution-context/v4",)
STAGES = ["macro", "macro_refinement", "micro", "implementation", "governance", "delivery", "done"]

# Legal stage transitions (contracts.md §10.4).
TRANSITIONS = {
    "macro": {"macro_refinement"},
    "macro_refinement": {"micro"},
    "micro": {"implementation", "macro_refinement"},
    "implementation": {"governance", "micro", "macro_refinement"},
    "governance": {"micro", "delivery", "done", "macro_refinement"},
    "delivery": {"done"},
    "done": {"micro", "governance"},   # only through `reopen`, while the run's PR is open
}

SCRIPT_DIR = Path(__file__).resolve().parent
DEFAULT_ORCH = SCRIPT_DIR.parent
DEFAULT_REPO = DEFAULT_ORCH.parent.parent
ORCH_REL = ".claude/orchestration"

PHASES = ("macro", "micro", "code")
SEVERITIES = ("BLOCKER", "MAJOR", "MINOR", "INFO")
BLOCKING = ("BLOCKER", "MAJOR")
FINDING_STATUS = ("OPEN", "RESOLVED", "WITHDRAWN")
LEVELS = ("L0", "L1", "L2", "L3", "L4")


class Fail(Exception):
    def __init__(self, message, code=2):
        super().__init__(message)
        self.code = code


class Escalate(Fail):
    """A decision that belongs to the user (exit 4)."""

    def __init__(self, message):
        super().__init__("ESCALATE: " + message, code=4)


# ---------------------------------------------------------------- canonical

def _nfc(value):
    if isinstance(value, str):
        return unicodedata.normalize("NFC", value)
    if isinstance(value, list):
        return [_nfc(v) for v in value]
    if isinstance(value, dict):
        return {_nfc(k): _nfc(v) for k, v in value.items()}
    return value


def canonical_json(obj):
    """Compact, sorted-key, NFC, UTF-8 JSON. Rejects NaN/Infinity."""
    return json.dumps(_nfc(obj), sort_keys=True, ensure_ascii=False,
                      separators=(",", ":"), allow_nan=False).encode("utf-8")


def canonical_text(text):
    """UTF-8, NFC, LF line endings, no trailing whitespace, one trailing LF."""
    text = text.lstrip("﻿").replace("\r\n", "\n").replace("\r", "\n")
    text = unicodedata.normalize("NFC", text)
    lines = [line.rstrip() for line in text.split("\n")]
    return ("\n".join(lines).rstrip("\n") + "\n").encode("utf-8")


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def _no_duplicate_keys(pairs):
    seen = {}
    for key, value in pairs:
        if key in seen:
            raise Fail("duplicate JSON key: %r" % key)
        seen[key] = value
    return seen


def load_json(path):
    with open(str(path), encoding="utf-8-sig") as fh:
        return json.load(fh, object_pairs_hook=_no_duplicate_keys)


def now():
    return datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="microseconds").replace("+00:00", "Z")


def read_text(path):
    return Path(path).read_text(encoding="utf-8-sig")


# ------------------------------------------------------------------ storage

def atomic_write(path, data):
    """tmp in same dir -> flush -> fsync -> replace -> fsync parent dir."""
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    fd, tmp = tempfile.mkstemp(prefix=path.name + ".", suffix=".tmp", dir=str(path.parent))
    try:
        with os.fdopen(fd, "wb") as fh:
            fh.write(data)
            fh.flush()
            os.fsync(fh.fileno())
        os.replace(tmp, str(path))
    except BaseException:
        try:
            os.unlink(tmp)
        except OSError:
            pass
        raise
    if os.name != "nt":  # directory fsync is not available on Windows
        dfd = os.open(str(path.parent), os.O_RDONLY)
        try:
            os.fsync(dfd)
        finally:
            os.close(dfd)


class Store:
    def __init__(self, orch_dir, repo_dir):
        self.orch = Path(orch_dir)
        self.repo = Path(repo_dir)
        self.ctx_path = self.orch / "context.json"

    def load(self, required=True):
        if not self.ctx_path.exists():
            if required:
                raise Fail("no context.json; run `init --spec <FeatureSpec.json>` first")
            return None
        ctx = load_json(self.ctx_path)
        if not isinstance(ctx, dict):
            raise Fail("context.json is not a JSON object; restore it or run `init --reset`")
        if ctx.get("schema") in LEGACY_SCHEMAS:
            migrate(ctx)
        if ctx.get("schema") != SCHEMA:
            raise Fail("context.json is not %s; restore it or run `init --reset`" % SCHEMA)
        return ctx

    def save(self, ctx):
        ctx["lastUpdated"] = now()
        text = json.dumps(ctx, indent=2, sort_keys=True, ensure_ascii=False) + "\n"
        atomic_write(self.ctx_path, text.encode("utf-8"))

    def run_dir(self, ctx):
        return self.orch / "runs" / ctx["feature"]["id"]

    def rel(self, path):
        return Path(path).resolve().relative_to(self.repo.resolve()).as_posix()


def migrate(ctx):
    """execution-context/v4 -> v5 (in memory; persisted on the next save)."""
    old = ctx["schema"]
    last = ctx.get("progress", {}).get("lastCompletedStep", 0)
    ctx["progress"] = {"lastCompletedStep": last, "completedSteps": list(range(1, last + 1)), "startedSteps": {}}
    ctx.setdefault("panels", {})
    ctx.setdefault("remediation", {"count": 0})
    ctx.setdefault("delivery", {"requiresAck": False, "ackReasons": []})
    ctx.setdefault("decisions", [])
    ctx["schema"] = SCHEMA
    append(ctx, "context_migrated", note="%s -> %s" % (old, SCHEMA))


# ------------------------------------------------------------------- policy

DEFAULT_POLICY = {
    "schema": "autonomy/v1",
    "mode": "manual",
    "levels": {"auto": ["L0", "L1"], "draftPr": [], "halt": ["L2", "L3", "L4"]},
    "publicSurfaceDelta": {"none": "auto", "additive": "halt", "breaking": "halt"},
    "rounds": {"macro": 3, "micro": 3, "code": 3},
    "remediationLoops": 3,
    "rejectPolicy": "halt",
    "parallel": {"worktrees": False, "maxConcurrentSteps": 1, "worktreeRoot": ".worktrees"},
    "delivery": {"baseBranch": "main", "remote": "origin", "branchPrefix": "pipeline/", "openPr": False,
                 "labels": [], "ackLabel": "maintainer-ack-required", "draftWhenAckRequired": True},
    "panel": {"rerunApproved": False, "reviewers": {}},
    "businessDecisions": "human",
    "technicalDeadlock": "escalate",
    "github": {"trustedAuthors": [], "commentProgress": False, "issueLabel": "pipeline"},
}


def _merge(base, over):
    out = dict(base)
    for k, v in (over or {}).items():
        out[k] = _merge(base[k], v) if isinstance(v, dict) and isinstance(base.get(k), dict) and k != "reviewers" else v
    return out


def load_policy(store):
    path = store.orch / "autonomy.json"
    if not path.exists():
        return dict(DEFAULT_POLICY)
    pol = _merge(DEFAULT_POLICY, load_json(path))
    if pol["mode"] not in ("manual", "autonomous"):
        raise Fail("autonomy.json: mode must be manual|autonomous")
    for name, cfg in pol["panel"]["reviewers"].items():
        if not re.match(r"^[A-Z]{2,4}$", cfg.get("prefix", "")):
            raise Fail("autonomy.json: reviewer %s needs a 2-4 letter upper-case `prefix`" % name)
        bad = set(cfg.get("phases", [])) - set(PHASES)
        if bad:
            raise Fail("autonomy.json: reviewer %s has unknown phases %s" % (name, sorted(bad)))
    prefixes = [c["prefix"] for c in pol["panel"]["reviewers"].values()]
    if len(prefixes) != len(set(prefixes)):
        raise Fail("autonomy.json: reviewer prefixes must be unique")
    for lv in LEVELS:
        if sum(lv in pol["levels"][k] for k in ("auto", "draftPr", "halt")) != 1:
            raise Fail("autonomy.json: level %s must appear in exactly one of levels.auto/draftPr/halt" % lv)
    if pol["businessDecisions"] != "human":
        raise Fail("autonomy.json: businessDecisions must be `human` (CLAUDE.md §B.1)")
    trusted = pol["github"].get("trustedAuthors")
    if not isinstance(trusted, list) or not all(isinstance(x, str) and x for x in trusted):
        raise Fail("autonomy.json: github.trustedAuthors must be a list of GitHub logins")
    if pol["technicalDeadlock"] not in ("arbiter", "escalate"):
        raise Fail("autonomy.json: technicalDeadlock must be arbiter|escalate")
    if "L4" not in pol["levels"]["halt"]:
        raise Fail("autonomy.json: L4 must stay in levels.halt (CLAUDE.md §B.1)")
    return pol


def autonomous(policy):
    return policy["mode"] == "autonomous"


def level_policy(policy, level):
    for k in ("auto", "draftPr", "halt"):
        if level in policy["levels"][k]:
            return k
    return "halt"


# --------------------------------------------------------------------- git

def git(repo, *args, check=True):
    try:
        proc = subprocess.run(["git"] + list(args), cwd=str(repo), stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE, timeout=600)
    except FileNotFoundError:
        raise Fail("git is not installed")
    out = proc.stdout.decode("utf-8", "replace")
    if check and proc.returncode != 0:
        raise Fail("git %s failed: %s" % (" ".join(args), (proc.stderr.decode("utf-8", "replace") or out).strip()))
    return out if check else (proc.returncode, out, proc.stderr.decode("utf-8", "replace"))


def is_git(repo):
    try:
        code, out, _ = git(repo, "rev-parse", "--is-inside-work-tree", check=False)
    except Fail:
        return False
    return code == 0 and out.strip() == "true"


def head(repo):
    return git(repo, "rev-parse", "HEAD").strip()


def changed_files(repo):
    """Paths changed in the working tree vs HEAD (staged, unstaged, untracked), orchestration dir excluded."""
    out = git(repo, "status", "--porcelain", "-uall", "-z")
    paths, entries, i = set(), out.split("\0"), 0
    while i < len(entries):
        e = entries[i]
        i += 1
        if len(e) < 4:
            continue
        status, path = e[:2], e[3:]
        paths.add(path)
        if "R" in status or "C" in status:  # rename/copy: next entry is the source path
            if i < len(entries) and entries[i]:
                paths.add(entries[i])
            i += 1
    return sorted(p for p in paths if not p.startswith(ORCH_REL + "/") and not p.startswith(".worktrees/"))


def common_root(repo):
    gdir = git(repo, "rev-parse", "--path-format=absolute", "--git-common-dir").strip()
    return Path(gdir).parent


def ensure_excluded(repo, pattern):
    gdir = Path(git(repo, "rev-parse", "--path-format=absolute", "--git-common-dir").strip())
    excl = gdir / "info" / "exclude"
    text = excl.read_text(encoding="utf-8") if excl.exists() else ""
    if pattern not in text.splitlines():
        excl.parent.mkdir(parents=True, exist_ok=True)
        excl.write_text(text.rstrip("\n") + ("\n" if text else "") + pattern + "\n", encoding="utf-8")


def require_clean(repo, what):
    dirty = changed_files(repo)
    if dirty:
        raise Fail("%s needs a clean working tree; uncommitted: %s" % (what, ", ".join(dirty[:10])))


# -------------------------------------------------------------- primitives

def append(ctx, event, **fields):
    history = ctx.setdefault("history", [])
    seq = history[-1]["sequence"] + 1 if history else 1
    entry = {"sequence": seq, "ts": now(), "stage": ctx["stage"], "event": event}
    entry.update({k: v for k, v in fields.items() if v is not None})
    history.append(entry)
    return seq


def set_stage(ctx, to, reason):
    cur = ctx["stage"]
    if to == cur:
        return
    if to not in TRANSITIONS[cur]:
        raise Fail("illegal stage transition %s -> %s" % (cur, to))
    ctx["stage"] = to
    append(ctx, "stage_changed", **{"from": cur, "to": to, "reason": reason})


def gate_ok(ctx, n, plan_hash):
    if not plan_hash:
        return False
    g = ctx.get("gates", {}).get(str(n))
    return bool(g) and g["result"] == "PASS" and g.get("planHash") == plan_hash


RESERVED_EVENTS = {"gate1_delegated", "gate1_delegation_revoked", "context_initialized", "feature_spec_adopted",
                   "stage_changed", "approval_revoked", "macro_plan_recorded", "micro_plan_recorded",
                   "step_started", "step_completed", "context_migrated", "panel_round_started", "panel_report",
                   "panel_closed", "panel_synthesis", "panel_reset", "build_verified", "artifact_saved",
                   "remediation_started", "pr_created", "branch_pushed", "feature_started",
                   "panel_arbitrated", "decision_requested", "decision_recorded", "step_abandoned",
                   "run_reopened", "pr_updated", "worktree_adopted"}
GATE_EVENT = re.compile(r"^gate_[1-6]$")


# ----------------------------------------------------------------- markdown

def _section(text, heading):
    """Body of the first `## heading` (any level 1-4), up to the next heading of level <= 4."""
    m = re.search(r"^#{1,4}\s*" + heading + r"[^\n]*\n(.*?)(?=^#{1,4} |\Z)", text, re.M | re.S)
    return m.group(1) if m else None


def _section_first_line(text, heading_regex):
    m = re.search(heading_regex + r"[^\n]*\n(.*?)(?=^#{1,6} |\Z)", text, re.M | re.S)
    if not m:
        return None, ""
    for line in m.group(1).splitlines():
        line = line.strip().lstrip("-* ").strip("`* ")
        if line:
            return line.split()[0], m.group(1)
    return None, m.group(1)


def _table(body):
    """Rows of the first markdown table in body, as lists of cells; header and separator dropped."""
    rows, header = [], None
    for line in (body or "").splitlines():
        line = line.strip()
        if not line.startswith("|"):
            if rows or header:
                break
            continue
        cells = [c.strip() for c in line.strip("|").split("|")]
        if header is None:
            header = [c.strip("` ").lower() for c in cells]
            continue
        if all(re.match(r"^:?-{2,}:?$", c) for c in cells if c):
            continue
        rows.append(cells)
    return header or [], rows


def _paths_in(cell):
    found = re.findall(r"`([^`]+)`", cell)
    if not found:
        found = [p.strip() for p in cell.replace("<br>", ",").split(",")]
    return [p.strip() for p in found if p.strip() and not p.strip().lower().startswith("none")]


# ------------------------------------------------------------------ github

def gh_json(repo, args, timeout=180):
    """Run `gh` and parse its stdout as JSON (stderr kept apart)."""
    try:
        proc = subprocess.run(["gh"] + args, cwd=str(repo), stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                              timeout=timeout)
    except FileNotFoundError:
        raise Fail("gh (GitHub CLI) is not installed or not on PATH")
    except subprocess.TimeoutExpired:
        raise Fail("gh %s timed out" % " ".join(args[:2]))
    if proc.returncode != 0:
        raise Fail("gh %s failed: %s" % (" ".join(args[:3]), proc.stderr.decode("utf-8", "replace").strip()[:500]))
    try:
        return json.loads(proc.stdout.decode("utf-8", "replace") or "null")
    except ValueError:
        raise Fail("gh %s did not return JSON" % " ".join(args[:3]))


def gh_try(repo, args, timeout=180):
    """Best-effort `gh` call: (ok, stdout+stderr). Never raises."""
    try:
        proc = subprocess.run(["gh"] + args, cwd=str(repo), stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                              timeout=timeout)
        return proc.returncode == 0, proc.stdout.decode("utf-8", "replace")
    except (FileNotFoundError, subprocess.TimeoutExpired) as exc:
        return False, str(exc)


def issue_comment(store, ctx, policy, text):
    """Progress note on the run's GitHub issue (best effort; never blocks the pipeline)."""
    gh = ctx.get("github") or {}
    if not gh.get("issue") or not policy["github"].get("commentProgress"):
        return
    body = "**Governed pipeline** — `%s`\n\n%s" % (ctx["feature"].get("specId"), text)
    ok, out = gh_try(store.repo, ["issue", "comment", str(gh["issue"]), "--body", body])
    if not ok:
        sys.stderr.write("warning: could not comment on issue #%s: %s\n" % (gh["issue"], out.strip()[:200]))


def notify_pending(store, ctx, policy):
    pend = pending_decisions(ctx)
    if pend:
        issue_comment(store, ctx, policy, "Waiting for business decisions:\n\n" + "\n".join(
            "- **%s** — %s" % (d["id"], d["question"]) for d in pend) +
            "\n\nAnswer in the pipeline session (Orca / Claude Code). Answers written in this issue are not read.")


FORM_FIELDS = {"featurespec id": "id", "summary": "summary", "acceptance criteria": "acceptance_criteria",
               "out of scope": "out_of_scope", "public surface delta": "public_surface_delta",
               "providers": "providers", "performance constraint": "performance", "references": "references"}


def _lines(value):
    out = []
    for line in (value or "").splitlines():
        line = re.sub(r"^\s*(?:[-*+]|\d+[.)])\s+", "", line).strip()
        if line and line != "_No response_":
            out.append(line)
    return out


def spec_from_issue_body(number, title, body, url):
    """FeatureSpec from the pipeline issue form (or a ```json block in a hand-written issue)."""
    m = re.search(r"```json\s*\n(.*?)\n```", body or "", re.S)
    if m and "acceptance_criteria" in m.group(1):
        spec = json.loads(m.group(1), object_pairs_hook=_no_duplicate_keys)
    else:
        fields = {}
        for sm in re.finditer(r"^###\s+(.+?)\s*\n(.*?)(?=^###\s|\Z)", body or "", re.M | re.S):
            key = FORM_FIELDS.get(sm.group(1).strip().lower())
            if key:
                val = sm.group(2).strip()
                fields[key] = "" if val == "_No response_" else val
        if not fields:
            raise Fail("issue #%d is not a pipeline FeatureSpec: use the `Pipeline feature` issue form "
                       "or put the FeatureSpec in a ```json block" % number)
        providers = [p.lower() for p in re.findall(r"^\s*-\s*\[[xX]\]\s*(\w+)", fields.get("providers", ""), re.M)]
        spec = {"id": (fields.get("id") or "").strip() or "GH-%d" % number,
                "title": re.sub(r"^\[[^\]]*\]\s*:?\s*", "", title).strip(),
                "summary": fields.get("summary", "").strip(),
                "acceptance_criteria": _lines(fields.get("acceptance_criteria")),
                "constraints": {"public_surface_delta": (fields.get("public_surface_delta") or "").strip().lower()}}
        if _lines(fields.get("out_of_scope")):
            spec["out_of_scope"] = _lines(fields.get("out_of_scope"))
        if providers:
            spec["constraints"]["providers"] = providers
        perf = (fields.get("performance") or "").strip()
        spec["constraints"]["performance"] = perf or None
        spec["references"] = _lines(fields.get("references"))
    spec.setdefault("references", [])
    if url and url not in spec["references"]:
        spec["references"].append(url)
    spec["issue"] = number
    validate_spec(spec)
    if not spec["acceptance_criteria"]:
        raise Fail("issue #%d has no acceptance criteria" % number)
    return spec


def load_issue_spec(store, policy, number):
    trusted = policy["github"]["trustedAuthors"]
    if not trusted:
        raise Fail("autonomy.json github.trustedAuthors is empty: list the GitHub logins whose issues may start a run")
    data = gh_json(store.repo, ["issue", "view", str(number), "--json", "number,title,body,url,state,author"])
    author = (data.get("author") or {}).get("login")
    if author not in trusted:
        raise Fail("issue #%d was opened by %r, who is not in github.trustedAuthors; an untrusted issue never "
                   "starts an autonomous run" % (number, author))
    if data.get("state") != "OPEN":
        raise Fail("issue #%d is %s" % (number, data.get("state")))
    spec = spec_from_issue_body(number, data.get("title", ""), data.get("body", ""), data.get("url"))
    fd, path = tempfile.mkstemp(prefix="featurespec-%d-" % number, suffix=".json")
    with os.fdopen(fd, "wb") as fh:
        fh.write(json.dumps(spec, indent=2, ensure_ascii=False).encode("utf-8"))
    return spec, path, {"issue": number, "url": data.get("url"), "author": author}


def adopt_git(store, policy):
    """Git facts of an existing feature worktree (e.g. one created by Orca)."""
    repo, d = store.repo, policy["delivery"]
    branch = git(repo, "rev-parse", "--abbrev-ref", "HEAD").strip()
    if branch in (d["baseBranch"], "HEAD"):
        sys.stderr.write("warning: on %r; autonomous runs need a feature branch (use feature-start, or create the "
                         "worktree in Orca first)\n" % branch)
        return None
    base_ref = d["baseBranch"]
    code, _, _ = git(repo, "rev-parse", "--verify", "--quiet", "%s/%s" % (d["remote"], d["baseBranch"]), check=False)
    if code == 0:
        base_ref = "%s/%s" % (d["remote"], d["baseBranch"])
    start = git(repo, "merge-base", "HEAD", base_ref).strip()
    ensure_excluded(repo, "/%s/" % policy["parallel"]["worktreeRoot"].strip("/"))
    return {"featureBranch": branch, "baseBranch": d["baseBranch"], "startPoint": base_ref,
            "startCommit": start, "worktree": str(repo), "adopted": True}


# ------------------------------------------------------------------- plans

def plan_text(store, ctx, kind="micro"):
    path = ctx["microPlan" if kind == "micro" else "macroPlan"].get("path")
    if not path or not (store.repo / path).exists():
        raise Fail("the recorded %s Plan file is missing; re-plan and `record-plan --kind %s`" % (kind, kind))
    return (store.repo / path).read_text(encoding="utf-8")


def plan_files(text):
    """All file_path and test_file values of the Micro Plan `## Files` table."""
    header, rows = _table(_section(text, r"Files\b"))
    if "file_path" not in header:
        raise Fail("Micro Plan has no `## Files` table with a file_path column")
    fi, ti = header.index("file_path"), header.index("test_file") if "test_file" in header else None
    files = set()
    for r in rows:
        files.update(_paths_in(r[fi]))
        if ti is not None and ti < len(r):
            files.update(_paths_in(r[ti]))
    return files


def plan_steps(store, ctx):
    """{step: {"files": set, "deps": [int]}} from the recorded Micro Plan (contracts §3).

    Without `## Execution Steps` the plan is one step holding every file. Without a
    `depends_on` column each step depends on the previous one (sequential, as in v4).
    """
    text = plan_text(store, ctx)
    body = _section(text, r"Execution Steps")
    if body is None:
        return {1: {"files": plan_files(text), "deps": []}}
    header, rows = _table(body)
    if "step" not in header or "file_paths" not in header:
        raise Fail("`## Execution Steps` needs the columns step | file_paths [| depends_on]")
    si, fi = header.index("step"), header.index("file_paths")
    di = header.index("depends_on") if "depends_on" in header else None
    steps = {}
    for r in rows:
        try:
            n = int(r[si])
        except (ValueError, IndexError):
            raise Fail("`## Execution Steps`: bad step number in row %r" % r)
        if n in steps:
            raise Fail("`## Execution Steps`: step %d appears twice" % n)
        if di is None:
            deps = [n - 1] if n > 1 else []
        else:
            cell = r[di] if di < len(r) else ""
            deps = sorted({int(x) for x in re.findall(r"\d+", cell)})
        steps[n] = {"files": set(_paths_in(r[fi])), "deps": deps}
    nums = sorted(steps)
    if nums != list(range(1, len(nums) + 1)):
        raise Fail("`## Execution Steps` must number steps 1..N without gaps (found %s)" % nums)
    for n, s in steps.items():
        bad = [d for d in s["deps"] if d >= n or d < 1]
        if bad:
            raise Fail("step %d: depends_on may only name earlier steps (found %s)" % (n, bad))
    seen = {}
    for n, s in steps.items():
        for f in s["files"]:
            if f in seen:
                raise Fail("file %s appears in steps %d and %d" % (f, seen[f], n))
            seen[f] = n
    return steps


def waves(steps):
    level = {}
    for n in sorted(steps):
        level[n] = 1 + max([level[d] for d in steps[n]["deps"]] or [0])
    out = {}
    for n, lv in level.items():
        out.setdefault(lv, []).append(n)
    return [sorted(out[k]) for k in sorted(out)]


def clear_gates(ctx, numbers):
    for n in numbers:
        ctx.setdefault("gates", {}).pop(str(n), None)


def new_context(spec, fid, spec_hash):
    ctx = {
        "schema": SCHEMA,
        "executionId": "exec-" + str(uuid.uuid4()),
        "feature": {"id": fid, "specId": spec["id"], "name": spec["title"], "specHash": spec_hash},
        "stage": "macro",
        "macroPlan": {"version": 0, "hash": None, "path": None,
                      "approved": False, "approvedHash": None, "approvedAt": None},
        "microPlan": {"version": 0, "hash": None, "path": None, "parentMacroHash": None, "lineage": []},
        "progress": {"lastCompletedStep": 0, "completedSteps": [], "startedSteps": {}},
        "panels": {},
        "remediation": {"count": 0},
        "delivery": {"requiresAck": False, "ackReasons": []},
        "decisions": [],
        "gates": {},
        "history": [],
    }
    append(ctx, "context_initialized", hash=spec_hash)
    return ctx


def validate_spec(spec):
    if not isinstance(spec, dict):
        raise Fail("ContractViolation: FeatureSpec must be a JSON object (contracts.md §1)")
    missing = [k for k in ("id", "title", "summary", "acceptance_criteria") if k not in spec]
    if "public_surface_delta" not in (spec.get("constraints") or {}):
        missing.append("constraints.public_surface_delta")
    if missing:
        raise Fail("ContractViolation: FeatureSpec missing %s (contracts.md §1)" % ", ".join(missing))
    if spec["constraints"]["public_surface_delta"] not in ("none", "additive", "breaking"):
        raise Fail("ContractViolation: constraints.public_surface_delta must be none|additive|breaking")


def spec_of(store, ctx):
    p = store.run_dir(ctx) / "feature-spec.json"
    return load_json(p) if p.exists() else None


# ---------------------------------------------------------------- commands

def cmd_init(store, args):
    policy = load_policy(store)
    gh_info = getattr(args, "gh_info", None)
    if getattr(args, "issue", None):
        if args.spec:
            raise Fail("use --spec or --issue, not both")
        _, args.spec, gh_info = load_issue_spec(store, policy, args.issue)
    if not args.spec:
        raise Fail("init needs --spec <FeatureSpec.json> or --issue <number>")
    spec = load_json(args.spec)
    validate_spec(spec)
    fid = "feat-" + sha256(spec["id"].encode("utf-8"))[:12]
    spec_hash = sha256(canonical_json(spec))
    ctx = store.load(required=False)

    if ctx is not None and ctx["feature"].get("specId") is None and args.adopt:
        ctx["feature"].update({"id": fid, "specId": spec["id"], "name": spec["title"], "specHash": spec_hash})
        append(ctx, "feature_spec_adopted", hash=spec_hash)
        atomic_write(store.run_dir(ctx) / "feature-spec.json", canonical_json(spec))
        store.save(ctx)
        print("adopted FeatureSpec %s into legacy context (stage=%s)" % (fid, ctx["stage"]))
        return 0

    if ctx is not None and ctx["feature"].get("specHash") == spec_hash and not args.reset:
        print("context already initialized for %s (stage=%s)" % (fid, ctx["stage"]))
        return 0

    if ctx is not None and not args.reset:
        raise Fail("FeatureSpecDrift: the FeatureSpec differs from the one in context.json "
                   "(stored %s, given %s). Re-run with --reset to archive the old context "
                   "and start Stage 1 again." % (ctx["feature"].get("specHash"), spec_hash), code=3)

    if ctx is not None or store.ctx_path.exists():
        stamp = datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%dT%H%M%SZ")
        old_id = ctx["feature"].get("id") if ctx else "unknown"
        archive = store.orch / "archive" / ("context-%s-%s.json" % (old_id, stamp))
        atomic_write(archive, store.ctx_path.read_bytes())
        print("archived previous context -> %s" % archive)

    ctx = new_context(spec, fid, spec_hash)
    atomic_write(store.run_dir(ctx) / "feature-spec.json", canonical_json(spec))
    if getattr(args, "git_info", None):
        ctx["git"] = args.git_info
    elif autonomous(policy) and is_git(store.repo):
        info = adopt_git(store, policy)
        if info:
            ctx["git"] = info
            append(ctx, "worktree_adopted", note="%s from %s" % (info["featureBranch"], info["startCommit"][:12]))
    if gh_info:
        ctx["github"] = gh_info
    store.save(ctx)
    print("initialized %s (stage=macro)%s" % (fid, " from issue #%d" % gh_info["issue"] if gh_info else ""))
    if gh_info and ctx.get("git"):
        issue_comment(store, ctx, policy, "Run started on branch `%s`." % ctx["git"]["featureBranch"])
    return 0


def cmd_feature_start(store, args):
    """Create a feature worktree + branch from the base branch and initialise its context there."""
    policy = load_policy(store)
    gh_info = None
    if args.issue:
        if args.spec:
            raise Fail("use --spec or --issue, not both")
        _, args.spec, gh_info = load_issue_spec(store, policy, args.issue)
    if not args.spec:
        raise Fail("feature-start needs --spec <FeatureSpec.json> or --issue <number>")
    spec = load_json(args.spec)
    validate_spec(spec)
    repo = store.repo
    if not is_git(repo):
        raise Fail("feature-start needs a git repository")
    d = policy["delivery"]
    base = args.base or d["baseBranch"]
    slug = re.sub(r"[^a-z0-9]+", "-", spec["id"].lower()).strip("-")
    branch = d["branchPrefix"] + slug
    root = common_root(repo)
    wt_root = root / policy["parallel"]["worktreeRoot"]
    path = wt_root / slug
    ensure_excluded(repo, "/%s/" % policy["parallel"]["worktreeRoot"].strip("/"))
    start = base
    code, _, _ = git(repo, "remote", "get-url", d["remote"], check=False)
    if code == 0 and not args.no_fetch:
        code, _, err = git(repo, "fetch", d["remote"], base, check=False)
        if code == 0:
            start = "%s/%s" % (d["remote"], base)
        else:
            sys.stderr.write("warning: fetch %s %s failed, using local %s: %s\n" % (d["remote"], base, base, err.strip()))
    if path.exists():
        raise Fail("worktree %s already exists; resume there (`cd %s`) or remove it with `git worktree remove`" % (path, path))
    code, _, _ = git(repo, "rev-parse", "--verify", "--quiet", "refs/heads/" + branch, check=False)
    if code == 0:
        raise Fail("branch %s already exists; delete it or resume its worktree" % branch)
    git(repo, "worktree", "add", "-b", branch, str(path), start)
    orch = path / ORCH_REL
    if not (orch / "scripts" / "ctx.py").exists():
        raise Fail("the new worktree has no %s/scripts/ctx.py: commit the pipeline files on %s first" % (ORCH_REL, base))
    if (orch / "scripts" / "ctx.py").read_bytes() != Path(__file__).read_bytes():
        sys.stderr.write("warning: ctx.py on %s differs from this one; the worktree uses its own copy\n" % start)
    wt_store = Store(orch, path)
    ns = argparse.Namespace(spec=args.spec, issue=None, reset=True, adopt=False, gh_info=gh_info,
                            git_info={"featureBranch": branch, "baseBranch": base, "startPoint": start,
                                      "startCommit": head(path), "worktree": str(path)})
    cmd_init(wt_store, ns)
    ctx = wt_store.load()
    append(ctx, "feature_started", note="%s at %s (%s)" % (branch, path, start))
    wt_store.save(ctx)
    print(json.dumps({"worktree": str(path), "branch": branch, "base": start,
                      "ctx": str(orch / "scripts" / "ctx.py")}, indent=2))
    print("next: run the pipeline from %s (e.g. `cd %s && claude`)" % (path, path))
    return 0


def cmd_hash(store, args):
    print(sha256(canonical_text(read_text(args.file))))
    return 0


def cmd_record_plan(store, args):
    ctx = store.load()
    body = canonical_text(read_text(args.file))
    h = sha256(body)
    macro, micro = ctx["macroPlan"], ctx["microPlan"]

    if args.kind == "macro":
        if ctx["stage"] in ("done", "delivery"):
            raise Fail("feature is in %s; new work needs a new FeatureSpec (init --reset)" % ctx["stage"])
        if h == macro["hash"]:
            print("macro plan unchanged (v%d)" % macro["version"])
            return 0
        macro["version"] += 1
        dest = store.run_dir(ctx) / ("macro-plan-v%d.md" % macro["version"])
        atomic_write(dest, body)
        macro["hash"], macro["path"] = h, store.rel(dest)
        if macro["approved"]:
            macro.update({"approved": False, "approvedHash": None, "approvedAt": None})
            append(ctx, "approval_revoked", reason="macro plan changed after approval")
        clear_gates(ctx, [1, 2, 3, 4, 5, 6])
        for ph in ("micro", "code"):
            ctx.get("panels", {}).pop(ph, None)
        micro["lineage"] = []
        set_stage(ctx, "macro_refinement", "macro plan v%d recorded" % macro["version"])
        append(ctx, "macro_plan_recorded", hash=h, version=macro["version"])
    else:
        if not (macro["approved"] and macro["approvedHash"] == macro["hash"]):
            raise Fail("Gate 1 not passed for the current macro plan; cannot record a micro plan")
        if ctx["stage"] == "governance":
            raise Fail("remediation: run `advance --to micro` first (it counts the remediation loop)")
        if ctx["stage"] != "micro":
            raise Fail("micro plans can only be recorded in stage micro (now %s)" % ctx["stage"])
        if h == micro["hash"] and micro["parentMacroHash"] == macro["hash"]:
            print("micro plan unchanged (v%d)" % micro["version"])
            return 0
        if ctx["progress"]["startedSteps"]:
            raise Fail("steps %s are still open in worktrees; finish or abandon them (`step-abandon`) first"
                       % sorted(ctx["progress"]["startedSteps"]))
        micro["version"] += 1
        dest = store.run_dir(ctx) / ("micro-plan-v%d.md" % micro["version"])
        atomic_write(dest, body)
        remediation = bool(_section(body.decode("utf-8"), r"Remediation Of"))
        micro.update({"hash": h, "path": store.rel(dest), "parentMacroHash": macro["hash"]})
        if not remediation:
            micro["lineage"] = []
        micro.setdefault("lineage", []).append({"version": micro["version"], "hash": h, "path": micro["path"],
                                                "remediation": remediation})
        ctx["progress"].update({"lastCompletedStep": 0, "completedSteps": [], "startedSteps": {}})
        clear_gates(ctx, [2, 3, 4, 5, 6])
        append(ctx, "micro_plan_recorded", hash=h, version=micro["version"],
               note="remediation delta" if remediation else None)

    store.save(ctx)
    print("%s plan v%d recorded: %s" % (args.kind, (macro if args.kind == "macro" else micro)["version"], h))
    return 0


# --------------------------------------------------------------- decisions

ESC_CATEGORIES = ("business", "constitutional")


def pending_decisions(ctx):
    return [d for d in ctx.get("decisions", []) if d["status"] == "PENDING"]


def require_no_pending(ctx, what):
    pend = pending_decisions(ctx)
    if pend:
        raise Escalate("%s waits for the user's business decisions: %s" % (
            what, "; ".join("%s %s" % (d["id"], d["question"][:80]) for d in pend)))


def write_ledger(store, ctx):
    lines = ["# Business Decisions (contracts §15)", "",
             "Binding for every agent of this run. Decided entries are the user's answers, verbatim;",
             "do not reopen them. Pending entries block the pipeline until the user answers.", ""]
    for d in ctx.get("decisions", []):
        lines += ["## %s — %s" % (d["id"], d["status"]), "", "- question: %s" % d["question"],
                  "- source: %s" % d["source"]]
        if d.get("options"):
            lines.append("- options: %s" % d["options"])
        if d.get("recommended"):
            lines.append("- recommended: %s" % d["recommended"])
        if d["status"] == "DECIDED":
            lines += ["- answer (user): %s" % d["answer"], "- decidedAt: %s" % d["decidedAt"]]
        lines.append("")
    if not ctx.get("decisions"):
        lines.append("None.")
    path = store.run_dir(ctx) / "decisions.md"
    atomic_write(path, canonical_text("\n".join(lines)))
    return store.rel(path)


def add_decision(ctx, question, source, options=None, recommended=None):
    question = " ".join(question.split())
    for d in ctx.setdefault("decisions", []):
        if d["question"] == question:
            return d["id"]
    did = "BD-%d" % (len(ctx["decisions"]) + 1)
    ctx["decisions"].append({"id": did, "status": "PENDING", "question": question, "source": source,
                             "options": options, "recommended": recommended, "requestedAt": now()})
    append(ctx, "decision_requested", note="%s: %s" % (did, question[:120]))
    return did


def parse_business_decisions(text):
    """`## Business Decisions` table (contracts §15): returns [(question, settled_by, options, recommended)]."""
    body = _section(text, r"Business Decisions")
    if body is None:
        return None
    header, rows = _table(body)
    if not rows:
        return []
    need = ["decision", "settled_by"]
    if any(c not in header for c in need):
        raise Fail("ContractViolation: `## Business Decisions` needs columns decision | settled_by | options | recommended")
    ix = {c: header.index(c) for c in header}
    out = []
    for r in rows:
        cell = lambda c: r[ix[c]].strip() if c in ix and ix[c] < len(r) else ""
        out.append((cell("decision"), cell("settled_by"), cell("options"), cell("recommended")))
    return out


def record_open_decisions(ctx, text, source):
    found = parse_business_decisions(text) or []
    ids = []
    for q, settled, opts, rec in found:
        if settled.strip("` ").upper().startswith("OPEN"):
            ids.append(add_decision(ctx, q, source, opts or None, rec or None))
    return ids


def cmd_decision_add(store, args):
    ctx = store.load()
    text = read_text(args.file)
    ids = record_open_decisions(ctx, text, args.source)
    if parse_business_decisions(text) is None:
        raise Fail("ContractViolation: the file has no `## Business Decisions` section (contracts §15)")
    path = write_ledger(store, ctx)
    store.save(ctx)
    if ids:
        notify_pending(store, ctx, load_policy(store))
    print(json.dumps({"added": ids, "pending": [d["id"] for d in pending_decisions(ctx)], "ledger": path}, indent=2))
    return 4 if pending_decisions(ctx) else 0


def cmd_decision_record(store, args):
    ctx = store.load()
    d = next((x for x in ctx.get("decisions", []) if x["id"] == args.id), None)
    if not d:
        raise Fail("no business decision %s" % args.id)
    if d["status"] == "DECIDED" and not args.amend:
        raise Fail("%s is already decided; pass --amend to replace the user's answer" % args.id)
    if not args.answer.strip():
        raise Fail("--answer must hold the user's answer, verbatim")
    d.update({"status": "DECIDED", "answer": args.answer.strip(), "decidedAt": now()})
    append(ctx, "decision_recorded", note="%s: %s" % (args.id, args.answer.strip()[:120]))
    resumed = []
    if not pending_decisions(ctx):
        for ph, p in sorted(ctx.get("panels", {}).items()):
            if p.get("outcome") == "ESCALATE" and p.get("escalation") == "business":
                p.update({"base": p["round"], "outcome": None, "subject": None, "synthesis": None,
                          "escalation": None, "arbitrated": False})
                append(ctx, "panel_reset", reason="business decisions answered")
                resumed.append(ph)
    path = write_ledger(store, ctx)
    store.save(ctx)
    print(json.dumps({"recorded": args.id, "pending": [x["id"] for x in pending_decisions(ctx)],
                      "panelsResumed": resumed, "ledger": path}, indent=2))
    return 0


def cmd_decisions(store, args):
    ctx = store.load()
    path = write_ledger(store, ctx)
    store.save(ctx)
    print(json.dumps({"ledger": path, "decisions": ctx.get("decisions", [])}, indent=2, ensure_ascii=False))
    return 0


# ------------------------------------------------------------------ panels

def _panel(ctx, phase):
    return ctx.setdefault("panels", {}).setdefault(phase, {
        "round": 0, "base": 0, "subject": None, "reviewers": [], "reports": {}, "latest": {},
        "outcome": None, "history": [], "synthesis": None})


def panel_subject(store, ctx, phase):
    if phase == "macro":
        if ctx["stage"] != "macro_refinement" or not ctx["macroPlan"]["hash"]:
            raise Fail("the macro panel reviews a recorded Macro Plan in stage macro_refinement (now %s)" % ctx["stage"])
        return ctx["macroPlan"]["hash"]
    if phase == "micro":
        u = ctx["microPlan"]["hash"]
        if ctx["stage"] != "micro" or not u:
            raise Fail("the micro panel reviews a recorded Micro Plan in stage micro (now %s)" % ctx["stage"])
        for n in (2, 3):
            if not gate_ok(ctx, n, u):
                raise Fail("run Gates 2 and 3 on the Micro Plan before its panel (Gate %d missing)" % n)
        return u
    if ctx["stage"] != "governance":
        raise Fail("the code panel runs in stage governance (now %s)" % ctx["stage"])
    if not is_git(store.repo):
        raise Fail("the code panel reviews a commit; this is not a git repository")
    require_clean(store.repo, "the code panel")
    return head(store.repo)


def _kw(keyword, hay):
    """Keyword match at a word start; keywords of 3 letters or fewer must match a whole word."""
    k = re.escape(keyword.lower())
    return re.search(r"\b%s\b" % k if len(keyword) <= 3 else r"\b%s" % k, hay) is not None


def select_reviewers(store, ctx, policy, phase):
    """Deterministic panel selection from autonomy.json triggers (contracts §14)."""
    spec = spec_of(store, ctx) or {}
    texts = [json.dumps(spec, ensure_ascii=False)]
    paths = []
    if ctx["macroPlan"].get("path"):
        texts.append(_section(plan_text(store, ctx, "macro"), r"2\. Modules Involved") or "")
    if phase in ("micro", "code") and ctx["microPlan"].get("path"):
        for item in ctx["microPlan"].get("lineage") or [{"path": ctx["microPlan"]["path"]}]:
            p = store.repo / item["path"]
            if p.exists():
                paths.extend(plan_files(p.read_text(encoding="utf-8")))
    if phase == "code" and ctx.get("git", {}).get("startCommit"):
        paths.extend(git(store.repo, "diff", "--name-only", ctx["git"]["startCommit"], "HEAD").split())
    hay = "\n".join(texts + paths).lower()
    wanted = spec.get("review_panel") or {}
    include, exclude = set(wanted.get("include", [])), set(wanted.get("exclude", []))
    out = []
    for name, cfg in sorted(policy["panel"]["reviewers"].items()):
        if phase not in cfg.get("phases", []):
            continue
        trig = cfg.get("triggers", {})
        hit = (cfg.get("always") or name in include
               or any(_kw(k, hay) for k in trig.get("keywords", []) + trig.get("modules", []))
               or any(fnmatch.fnmatch(p, g) or fnmatch.fnmatch(Path(p).name, g)
                      for p in paths for g in trig.get("paths", [])))
        if hit and (cfg.get("always") or name not in exclude):
            out.append(name)
    return out


def parse_review(text):
    """Review Report (contracts §11)."""
    get = lambda h: (_section_first_line(text, r"^## " + h)[0] or "")
    findings = {}
    header, rows = _table(_section(text, r"Findings") or "")
    if rows:
        need = ["id", "severity", "status"]
        if any(c not in header for c in need):
            raise Fail("ContractViolation: Findings table needs columns %s (contracts §11)" % need)
        ix = {c: header.index(c) for c in need}
        for r in rows:
            if len(r) < len(header):
                raise Fail("ContractViolation: Findings row has %d cells, the header has %d (a `|` inside a cell?): %r"
                           % (len(r), len(header), " | ".join(r)[:120]))
            fid = r[ix["id"]].strip("` ")
            sev, st = r[ix["severity"]].upper(), r[ix["status"]].upper()
            if sev not in SEVERITIES or st not in FINDING_STATUS:
                raise Fail("ContractViolation: finding %s has severity %r / status %r (contracts §11)" % (fid, sev, st))
            if fid in findings:
                raise Fail("ContractViolation: finding id %s appears twice" % fid)
            rule = r[header.index("rule")].strip() if "rule" in header and header.index("rule") < len(r) else ""
            findings[fid] = {"severity": sev, "status": st, "rule": rule}
    esc = (_section(text, r"Escalation") or "").strip().lstrip("- ").strip()
    esc = "" if esc.lower().startswith("none") else esc
    m = re.match(r"^(business|constitutional)\s*:\s*(.*)$", esc, re.I | re.S)
    return {"reviewer": get("Reviewer"), "phase": get("Phase"), "subject": get("Subject"),
            "verdict": get("Verdict"), "findings": findings, "escalation": esc,
            "escalationCategory": m.group(1).lower() if m else None,
            "escalationText": " ".join((m.group(2) if m else esc).split())}


def cmd_panel_start(store, args):
    ctx, policy = store.load(), load_policy(store)
    phase = args.phase
    if not policy["panel"]["reviewers"]:
        raise Fail("autonomy.json defines no reviewers")
    require_no_pending(ctx, "the %s panel" % phase)
    subject = panel_subject(store, ctx, phase)
    p = _panel(ctx, phase)
    if p["outcome"] == "ARBITRATE":
        raise Fail("the %s panel waits for arbitration: record it with `panel-arbitrate`" % phase)
    if p["outcome"] == "OPEN_ROUND":
        raise Fail("%s panel round %d is still open; record the reports and `panel-close`" % (phase, p["round"]))
    if p["outcome"] == "ESCALATE":
        raise Escalate("the %s panel escalated; record the user's decision with `panel-reset`" % phase)
    if p["subject"] == subject and p["outcome"] == "PASS":
        print(json.dumps({"phase": phase, "round": p["round"], "outcome": "PASS", "reviewers": []}))
        return 0
    if p["subject"] == subject and p["outcome"] == "REVISE":
        raise Fail("the %s panel asked for revisions and the subject has not changed; revise first" % phase)
    if p["outcome"] == "REVISE":
        revising = [n for n, r in p["latest"].items() if r["verdict"] == "REVISE"]
        if len(revising) >= 2 and not p.get("synthesis"):
            raise Fail("round %d had %d reviewers asking for revisions; record the review-synthesizer "
                       "output with `panel-synthesis` first" % (p["round"], len(revising)))
    used = p["round"] - p["base"]
    limit = policy["rounds"][phase] + (1 if p.get("arbitrated") else 0)
    if used >= limit:
        raise Escalate("%s panel used %d of %d rounds" % (phase, used, limit))
    selected = select_reviewers(store, ctx, policy, phase)
    if not selected:
        raise Fail("no reviewer matches phase %s; check autonomy.json" % phase)
    if p["round"] > p["base"] and not policy["panel"]["rerunApproved"]:
        always = {n for n in selected if policy["panel"]["reviewers"][n].get("always")}
        revise = {n for n, r in p["latest"].items() if r["verdict"] != "APPROVE"}
        new = {n for n in selected if n not in p["latest"]}
        reviewers = sorted((always | revise | new) & set(selected) | revise)
    else:
        reviewers = selected
    p.update({"round": p["round"] + 1, "subject": subject, "reviewers": reviewers, "reports": {},
              "outcome": "OPEN_ROUND", "synthesis": None})
    append(ctx, "panel_round_started", note="%s round %d: %s" % (phase, p["round"], ", ".join(reviewers)),
           hash=subject)
    store.save(ctx)
    prev = {n: p["latest"][n]["path"] for n in reviewers if n in p["latest"]}
    print(json.dumps({"phase": phase, "round": p["round"], "roundLimit": limit + p["base"],
                      "decisionsLedger": write_ledger(store, ctx),
                      "subject": subject, "reviewers": reviewers, "previousReports": prev}, indent=2))
    return 0


def cmd_panel_record(store, args):
    ctx, policy = store.load(), load_policy(store)
    phase = args.phase
    p = _panel(ctx, phase)
    if p["outcome"] != "OPEN_ROUND":
        raise Fail("no open %s panel round; run `panel-start --phase %s`" % (phase, phase))
    for report in args.report:
        body = canonical_text(read_text(report))
        r = parse_review(body.decode("utf-8"))
        who = r["reviewer"]
        if who not in p["reviewers"]:
            raise Fail("ContractViolation: reviewer %r is not on round %d (%s)" % (who, p["round"], p["reviewers"]))
        if who in p["reports"]:
            raise Fail("reviewer %s already reported in round %d" % (who, p["round"]))
        if r["phase"] != phase:
            raise Fail("ContractViolation: %s reported phase %r, expected %s" % (who, r["phase"], phase))
        if r["subject"] != p["subject"]:
            raise Fail("ContractViolation: %s reviewed subject %r, the round's subject is %s" % (who, r["subject"], p["subject"]))
        prefix = policy["panel"]["reviewers"][who]["prefix"] + "-"
        bad = [f for f in r["findings"] if not f.startswith(prefix)]
        if bad:
            raise Fail("ContractViolation: %s finding ids must start with %s (got %s)" % (who, prefix, bad))
        prev = p["latest"].get(who, {}).get("findings", {})
        missing = [f for f, v in prev.items() if v["status"] == "OPEN" and f not in r["findings"]]
        if missing:
            raise Fail("ContractViolation: %s must report the status of its earlier OPEN findings %s" % (who, missing))
        open_blocking = [f for f, v in r["findings"].items() if v["status"] == "OPEN" and v["severity"] in BLOCKING]
        v = r["verdict"]
        if v == "ESCALATE":
            if r["escalationCategory"] not in ESC_CATEGORIES:
                raise Fail("ContractViolation: %s returned ESCALATE without `## Escalation` "
                           "`business: …` or `constitutional: …` (contracts §11); technical disagreements are findings" % who)
        elif v == "REVISE" and not open_blocking:
            raise Fail("ContractViolation: %s returned REVISE without an OPEN BLOCKER/MAJOR finding" % who)
        elif v == "APPROVE" and open_blocking:
            raise Fail("ContractViolation: %s returned APPROVE with OPEN blocking findings %s" % (who, open_blocking))
        elif v not in ("APPROVE", "REVISE", "ESCALATE"):
            raise Fail("ContractViolation: %s verdict %r is not APPROVE|REVISE|ESCALATE" % (who, v))
        dest = store.run_dir(ctx) / ("panel-%s-r%d-%s.md" % (phase, p["round"], who))
        atomic_write(dest, body)
        rel = store.rel(dest)
        p["reports"][who] = {"verdict": v, "path": rel, "hash": sha256(body)}
        p["latest"][who] = {"verdict": v, "path": rel, "round": p["round"], "findings": r["findings"],
                            "escalation": r["escalationText"] or None, "escalationCategory": r["escalationCategory"]}
        append(ctx, "panel_report", note="%s r%d %s: %s (%d open blocking)" % (phase, p["round"], who, v, len(open_blocking)))
        print("%s: %s (%d open blocking)" % (who, v, len(open_blocking)))
    store.save(ctx)
    return 0


def cmd_panel_close(store, args):
    ctx, policy = store.load(), load_policy(store)
    phase = args.phase
    p = _panel(ctx, phase)
    if p["outcome"] != "OPEN_ROUND":
        raise Fail("no open %s panel round" % phase)
    missing = sorted(set(p["reviewers"]) - set(p["reports"]))
    if missing:
        raise Fail("round %d is missing reports from %s" % (p["round"], missing))
    blocking, advisory, escalations = [], [], []
    waived = set(p.get("waived", []))
    for who, r in sorted(p["latest"].items()):
        for fid, f in sorted(r["findings"].items()):
            if f["status"] == "OPEN":
                blk = f["severity"] in BLOCKING and fid not in waived
                (blocking if blk else advisory).append(
                    {"id": fid, "reviewer": who, "severity": f["severity"], "waived": fid in waived})
        if r["verdict"] == "ESCALATE" and who in p["reports"]:
            escalations.append({"reviewer": who, "category": r.get("escalationCategory"),
                                "reason": r.get("escalation")})
    open_ids = [b["id"] for b in blocking]
    p["history"].append({"round": p["round"], "subject": p["subject"], "open": open_ids})
    recent = [set(h["open"]) for h in p["history"] if h["round"] > p["base"]][-3:]
    stagnant = sorted(set.intersection(*recent)) if len(recent) == 3 else []
    used = p["round"] - p["base"]
    limit = policy["rounds"][phase] + (1 if p.get("arbitrated") else 0)
    deadlock = None
    if blocking and stagnant:
        deadlock = "findings still open after two revisions: %s" % ", ".join(stagnant)
    elif blocking and used >= limit:
        deadlock = "round limit %d reached with %d blocking findings" % (limit, len(blocking))
    p["escalation"] = None
    decisions = []
    if escalations:
        kinds = {e["category"] for e in escalations}
        outcome = "ESCALATE"
        p["escalation"] = "constitutional" if "constitutional" in kinds else "business"
        reason = "; ".join("%s (%s): %s" % (e["reviewer"], e["category"], e["reason"]) for e in escalations)
        for e in escalations:
            if e["category"] == "business":
                decisions.append(add_decision(ctx, e["reason"], "%s panel r%d %s" % (phase, p["round"], e["reviewer"])))
        write_ledger(store, ctx)
    elif deadlock and policy["technicalDeadlock"] == "arbiter" and not p.get("arbitrated"):
        outcome, reason = "ARBITRATE", deadlock
    elif deadlock:
        outcome, reason = "ESCALATE", deadlock + (" (after arbitration)" if p.get("arbitrated") else "")
        p["escalation"] = "deadlock"
    elif blocking:
        outcome, reason = "REVISE", "%d blocking findings" % len(blocking)
    else:
        outcome, reason = "PASS", "no open BLOCKER/MAJOR findings (%d advisory)" % len(advisory)
    p.update({"outcome": outcome, "advisory": advisory, "reason": reason})
    append(ctx, "panel_closed", note="%s round %d: %s — %s" % (phase, p["round"], outcome, reason), hash=p["subject"])
    store.save(ctx)
    if decisions:
        notify_pending(store, ctx, policy)
    revising = sorted({b["reviewer"] for b in blocking})
    print(json.dumps({"phase": phase, "round": p["round"], "outcome": outcome, "reason": reason,
                      "blocking": blocking, "advisory": advisory, "escalations": escalations,
                      "businessDecisions": decisions, "arbitrationRequired": outcome == "ARBITRATE",
                      "synthesisRequired": outcome == "REVISE" and len(revising) >= 2,
                      "reports": {n: r["path"] for n, r in sorted(p["reports"].items())}}, indent=2))
    return 4 if outcome == "ESCALATE" else 0


def cmd_panel_synthesis(store, args):
    ctx = store.load()
    p = _panel(ctx, args.phase)
    if p["outcome"] != "REVISE":
        raise Fail("synthesis is recorded only after a REVISE outcome (now %s)" % p["outcome"])
    body = canonical_text(read_text(args.file))
    text = body.decode("utf-8")
    for need in ("Required Revisions", "Conflicts"):
        if _section(text, need) is None:
            raise Fail("ContractViolation: synthesis lacks `## %s` (contracts §12)" % need)
    blocking = [fid for r in p["latest"].values() for fid, f in r["findings"].items()
                if f["status"] == "OPEN" and f["severity"] in BLOCKING]
    lost = [fid for fid in blocking if not re.search(r"\b%s\b" % re.escape(fid), text)]
    if lost:
        raise Fail("ContractViolation: synthesis silently drops blocking findings %s (contracts §12)" % lost)
    dest = store.run_dir(ctx) / ("panel-%s-r%d-synthesis.md" % (args.phase, p["round"]))
    atomic_write(dest, body)
    p["synthesis"] = store.rel(dest)
    append(ctx, "panel_synthesis", note="%s round %d" % (args.phase, p["round"]))
    store.save(ctx)
    print("synthesis recorded: %s" % p["synthesis"])
    return 0


RULINGS = ("ACCEPT", "WAIVE", "BUSINESS")
TIER0_RULE = re.compile(r"\bC\.[1-5]\b|Tier[ -]?0", re.I)


def cmd_panel_arbitrate(store, args):
    """Binding ruling on a technical deadlock (contracts §12, Arbitration)."""
    ctx = store.load()
    p = _panel(ctx, args.phase)
    if p["outcome"] != "ARBITRATE":
        raise Fail("arbitration is recorded only after an ARBITRATE outcome (now %s)" % p["outcome"])
    body = canonical_text(read_text(args.file))
    text = body.decode("utf-8")
    header, rows = _table(_section(text, r"Rulings") or "")
    if not rows or any(c not in header for c in ("finding_id", "ruling", "reason")):
        raise Fail("ContractViolation: arbitration needs `## Rulings` | finding_id | ruling | reason | (contracts §12)")
    ix = {c: header.index(c) for c in ("finding_id", "ruling", "reason")}
    rulings = {r[ix["finding_id"]].strip("` "): (r[ix["ruling"]].strip("` ").upper(), r[ix["reason"]].strip()) for r in rows}
    open_blk = {fid: (who, f) for who, rep_ in p["latest"].items() for fid, f in rep_["findings"].items()
                if f["status"] == "OPEN" and f["severity"] in BLOCKING and fid not in set(p.get("waived", []))}
    missing = sorted(set(open_blk) - set(rulings))
    if missing:
        raise Fail("ContractViolation: arbitration has no ruling for %s" % missing)
    accept, waive, business = [], [], []
    for fid, (who, f) in sorted(open_blk.items()):
        ruling, reason = rulings[fid]
        if ruling not in RULINGS:
            raise Fail("ContractViolation: ruling for %s must be ACCEPT|WAIVE|BUSINESS (got %r)" % (fid, ruling))
        if ruling == "WAIVE":
            if f["severity"] == "BLOCKER":
                raise Fail("%s is a BLOCKER; a BLOCKER cannot be waived (ACCEPT or BUSINESS)" % fid)
            if TIER0_RULE.search(f.get("rule", "")):
                raise Fail("%s cites a cardinal rule / Tier 0 invariant (%s); it cannot be waived" % (fid, f["rule"]))
            if not reason:
                raise Fail("WAIVE of %s needs a reason" % fid)
            waive.append(fid)
        elif ruling == "BUSINESS":
            business.append(add_decision(ctx, reason or "decision behind %s (%s)" % (fid, who),
                                         "%s panel arbitration (%s)" % (args.phase, fid)))
        else:
            accept.append(fid)
    dest = store.run_dir(ctx) / ("panel-%s-r%d-arbitration.md" % (args.phase, p["round"]))
    atomic_write(dest, body)
    p["waived"] = sorted(set(p.get("waived", [])) | set(waive))
    p["arbitrated"] = True
    p["arbitration"] = store.rel(dest)
    if business:
        p["outcome"], p["escalation"] = "ESCALATE", "business"
    elif accept:
        p["outcome"], p["synthesis"] = "REVISE", store.rel(dest)
    else:
        p["outcome"] = "PASS"
    append(ctx, "panel_arbitrated", note="%s r%d: accept %s, waive %s, business %s" % (
        args.phase, p["round"], accept, waive, business))
    write_ledger(store, ctx)
    store.save(ctx)
    if business:
        notify_pending(store, ctx, load_policy(store))
    print(json.dumps({"phase": args.phase, "outcome": p["outcome"], "accepted": accept, "waived": waive,
                      "businessDecisions": business, "arbitration": p["arbitration"]}, indent=2))
    return 4 if business else 0


def cmd_panel_reset(store, args):
    ctx = store.load()
    p = _panel(ctx, args.phase)
    if p["outcome"] != "ESCALATE" and not args.force:
        raise Fail("panel-reset is for an escalated panel (now %s)" % p["outcome"])
    p.update({"base": p["round"], "outcome": None, "subject": None, "synthesis": None,
              "escalation": None, "arbitrated": False})
    append(ctx, "panel_reset", reason=args.reason)
    store.save(ctx)
    print("%s panel reset after round %d: %s" % (args.phase, p["round"], args.reason))
    return 0


def panel_passed(ctx, phase, subject):
    p = ctx.get("panels", {}).get(phase)
    return bool(p) and p["outcome"] == "PASS" and p["subject"] == subject


# ---------------------------------------------------------------- Gate 1

APPROVER_LEVELS = ("L0", "L1")


def cmd_delegate_gate1(store, args):
    """Record the user's explicit delegation of Gate 1 (literal DELEGATE GATE 1) for this run."""
    ctx = store.load()
    if args.revoke:
        ctx.pop("delegation", None)
        append(ctx, "gate1_delegation_revoked")
        store.save(ctx)
        print("Gate 1 delegation revoked")
        return 0
    if ctx["stage"] not in ("macro", "macro_refinement"):
        raise Fail("Gate 1 can only be delegated before it passes (stage is %s)" % ctx["stage"])
    if not 1 <= args.max_iterations <= 5:
        raise Fail("--max-iterations must be between 1 and 5")
    seq = append(ctx, "gate1_delegated", note="max %d reviewer iterations" % args.max_iterations)
    ctx["delegation"] = {"gate1": {"maxIterations": args.max_iterations, "grantedAt": now(),
                                   "baseVersion": ctx["macroPlan"]["version"], "sequence": seq}}
    store.save(ctx)
    print("Gate 1 delegated to macro-approver: max %d reviewer iterations after macro plan v%d"
          % (args.max_iterations, ctx["macroPlan"]["version"]))
    return 0


def approver_verdict(text, plan_hash, allowed_levels):
    quoted, _ = _section_first_line(text, r"^## Plan Hash")
    if quoted != plan_hash:
        raise Escalate("approver report is for plan hash %r, the recorded Macro Plan is %s" % (quoted, plan_hash))
    verdict, _ = _section_first_line(text, r"^## Verdict")
    if verdict != "APPROVE":
        raise Escalate("macro-approver verdict is %r, not APPROVE" % verdict)
    level, _ = _section_first_line(text, r"^## Change Level")
    if level not in allowed_levels:
        raise Escalate("change level %r is not allowed without the user (allowed: %s)" % (level, ", ".join(allowed_levels)))
    _, rules = _section_first_line(text, r"^## Cardinal Rule Review")
    if not rules.strip():
        raise Escalate("approver report has no Cardinal Rule Review section")
    if re.search(r"\b(AT_RISK|VIOLATION)\b", rules):
        raise Escalate("a cardinal rule is AT_RISK or VIOLATION; Gate 1 needs the user")
    ack, ack_body = _section_first_line(text, r"^## Maintainer Ack")
    return level, (ack == "REQUIRED"), ack_body.strip()


def cmd_approve_macro(store, args):
    ctx = store.load()
    macro = ctx["macroPlan"]
    if ctx["stage"] != "macro_refinement" or not macro["hash"]:
        raise Fail("approve-macro needs a recorded macro plan in stage macro_refinement (now %s)" % ctx["stage"])
    entry_extra, reason, approved_by = {}, "literal APPROVED MACRO PLAN received", "user"
    if args.panel and args.report:
        rtext = read_text(args.report)
        if parse_business_decisions(rtext) is None:
            raise Fail("ContractViolation: macro-approver report lacks `## Business Decisions` (contracts §15)")
        if record_open_decisions(ctx, rtext, "macro-approver (macro plan v%d)" % macro["version"]):
            write_ledger(store, ctx)
            store.save(ctx)
            notify_pending(store, ctx, load_policy(store))
    require_no_pending(ctx, "Gate 1")
    if args.delegated or args.panel:
        if not args.report or not args.spec:
            raise Fail("--delegated/--panel need --report <macro-approver output> and --spec <FeatureSpec>")
        spec = load_json(args.spec)
        if sha256(canonical_json(spec)) != ctx["feature"].get("specHash"):
            raise Fail("the given FeatureSpec is not the one this run was initialised with")
        body = canonical_text(read_text(args.report))
        delta = (spec.get("constraints") or {}).get("public_surface_delta")
        if args.panel:
            policy = load_policy(store)
            if not autonomous(policy):
                raise Fail("--panel needs autonomy.json mode=autonomous; use the literal APPROVED MACRO PLAN")
            if not panel_passed(ctx, "macro", macro["hash"]):
                raise Fail("the macro review panel has not passed on this Macro Plan (panel-start/record/close)")
            allowed = tuple(policy["levels"]["auto"]) + tuple(policy["levels"]["draftPr"])
            level, ack, ack_reason = approver_verdict(body.decode("utf-8"), macro["hash"], allowed)
            ack_reasons = []
            if level_policy(policy, level) == "draftPr":
                ack_reasons.append("change level %s (CLAUDE.md §B.1)" % level)
            dpol = policy["publicSurfaceDelta"].get(delta, "halt")
            if dpol == "halt":
                raise Escalate("public_surface_delta %r halts under autonomy.json" % delta)
            if dpol == "draftPr":
                ack_reasons.append("public_surface_delta %s" % delta)
            if ack:
                ack_reasons.append("macro-approver: %s" % (ack_reason or "maintainer ack required"))
            if ack_reasons:
                ctx["delivery"]["requiresAck"] = True
                ctx["delivery"]["ackReasons"] = sorted(set(ctx["delivery"].get("ackReasons", []) + ack_reasons))
            approved_by = "agent:macro-approver+panel"
            reason = "autonomous: panel PASS (round %d) + macro-approver APPROVE (%s)%s" % (
                ctx["panels"]["macro"]["round"], level, ", maintainer ack required" if ack_reasons else "")
        else:
            grant = (ctx.get("delegation") or {}).get("gate1")
            if not grant:
                raise Fail("no Gate 1 delegation recorded; the user must write DELEGATE GATE 1 first")
            used = macro["version"] - grant["baseVersion"]
            if used > grant["maxIterations"]:
                raise Escalate("%d reviewer iterations used, limit is %d" % (used, grant["maxIterations"]))
            if delta != "none":
                raise Escalate("public_surface_delta is not 'none'; Gate 1 needs the user")
            level, _, _ = approver_verdict(body.decode("utf-8"), macro["hash"], APPROVER_LEVELS)
            approved_by = "agent:macro-approver"
            reason = "delegated: macro-approver APPROVE (%s, iteration %d of %d)" % (level, used, grant["maxIterations"])
        dest = store.run_dir(ctx) / ("gate-1-approval-%d.md" % (len(ctx.get("history", [])) + 1))
        atomic_write(dest, body)
        entry_extra = {"changeLevel": level, "reportPath": store.rel(dest), "reportHash": sha256(body)}
    elif args.report or args.spec:
        raise Fail("--report/--spec are only used with --delegated or --panel")
    macro.update({"approved": True, "approvedHash": macro["hash"], "approvedAt": now()})
    seq = append(ctx, "gate_1", result="PASS", reason=reason, hash=macro["hash"], report=entry_extra.get("reportPath"))
    ctx.setdefault("gates", {})["1"] = dict({"result": "PASS", "planHash": macro["hash"], "sequence": seq,
                                             "reason": reason, "approvedBy": approved_by}, **entry_extra)
    set_stage(ctx, "micro", "Gate 1 passed")
    store.save(ctx)
    print("Gate 1 PASS bound to macro plan v%d (%s) — %s" % (macro["version"], macro["hash"], reason))
    return 0


def report_verdict(n, text):
    """Verdict read from the auditor report itself (contracts §6)."""
    verdict, _ = _section_first_line(text, r"^## Final Decision")
    if verdict not in ("APPROVE", "CONDITIONAL_APPROVE"):
        raise Fail("Gate 4 cannot PASS: the report's Final Decision is %r" % verdict)
    if verdict == "CONDITIONAL_APPROVE":
        _, actions = _section_first_line(text, r"^## Required Actions")
        if not actions.strip() or re.search(r"status:\s*OPEN", actions):
            raise Fail("Gate 4 cannot PASS: CONDITIONAL_APPROVE with Required Actions not all DONE")
    return verdict


def cmd_gate(store, args):
    ctx = store.load()
    n = args.n
    if n == 1 and args.result == "PASS":
        raise Fail("use `approve-macro` to record a Gate 1 PASS")
    if n in (5, 6) and args.result == "PASS":
        raise Fail("Gate %d PASS can only be recorded by `%s`" % (n, "qgs-gate" if n == 5 else "deliver"))
    allowed = {1: "macro_refinement", 2: "micro", 3: "micro", 4: "governance", 5: "governance", 6: "delivery"}
    if ctx["stage"] != allowed[n]:
        raise Fail("Gate %d is evaluated in stage %s (now %s)" % (n, allowed[n], ctx["stage"]))
    plan_hash = ctx["macroPlan"]["hash"] if n == 1 else ctx["microPlan"]["hash"]
    if not plan_hash:
        raise Fail("Gate %d needs a recorded plan; none is recorded" % n)
    report_path = report_hash = commit = None
    if args.result == "PASS" and n == 4:
        require_no_pending(ctx, "Gate 4")
        if not args.report:
            raise Fail("Gate 4 PASS needs --report <file> with the auditor output")
        policy = load_policy(store)
        if is_git(store.repo):
            require_clean(store.repo, "Gate 4")
            commit = head(store.repo)
        if autonomous(policy) and not panel_passed(ctx, "code", commit):
            raise Fail("Gate 4 cannot PASS: the code review panel has not passed on HEAD %s" % commit)
        body = canonical_text(read_text(args.report))
        verdict = report_verdict(n, body.decode("utf-8"))
        args.reason = args.reason or verdict
        report_hash = sha256(body)
        dest = store.run_dir(ctx) / ("gate-%d-report-%d.md" % (n, len(ctx.get("history", [])) + 1))
        atomic_write(dest, body)
        report_path = store.rel(dest)
    verdict4 = None
    if args.result == "HALT" and n == 4 and args.report:
        verdict4, _ = _section_first_line(read_text(args.report), r"^## Final Decision")
        if verdict4 == "REJECT":
            rem = ctx.setdefault("remediation", {"count": 0})
            rem["rejects"] = rem.get("rejects", 0) + 1
        args.reason = args.reason or "auditor %s" % verdict4
    if not args.reason:
        raise Fail("--reason is required")
    seq = append(ctx, "gate_%d" % n, result=args.result, reason=args.reason, hash=plan_hash, report=report_path)
    entry = {"result": args.result, "planHash": plan_hash, "sequence": seq, "reason": args.reason}
    if report_path:
        entry.update({"reportPath": report_path, "reportHash": report_hash, "commit": commit})
    if verdict4:
        entry["verdict"] = verdict4
    ctx.setdefault("gates", {})[str(n)] = entry
    store.save(ctx)
    print("Gate %d: %s — %s" % (n, args.result, args.reason))
    return 0


# ------------------------------------------------------- Gate 5 and builds

SOLUTION = "src/Dsr.Architecture.sln"
GATE5_RESTORE = ["dotnet", "restore", SOLUTION]
GATE5_BUILD = ["dotnet", "build", SOLUTION, "-c", "Release", "--no-restore", "-p:TreatWarningsAsErrors=true"]
# CLAUDE.md §R.5: repro tests for defects not fixed yet carry [Trait("KnownDefect", "REL-NNN")]
# and never run in Gate 5. VSTest keeps tests that have no KnownDefect trait under `!~`.
GATE5_TEST_FILTER = "KnownDefect!~REL-"
# A test that hangs is killed by VSTest after GATE5_HANG and reported by name, instead of
# blocking Gate 5 forever (FS-REL-02a run, 2026-12-01: Gate 5 hung for over an hour).
GATE5_HANG = ["--blame-hang", "--blame-hang-timeout", "10m", "--blame-hang-dump-type", "none"]
GATE5_TEST = ["dotnet", "test", SOLUTION, "-c", "Release", "--no-build", "--filter", GATE5_TEST_FILTER] + GATE5_HANG
GATE5_EXTRA_TEST = ["dotnet", "test", "{project}", "-c", "Release", "--filter", GATE5_TEST_FILTER] + GATE5_HANG
GATE5_EXTRA_BUILD = ["dotnet", "build", "{project}", "-c", "Release", "-p:TreatWarningsAsErrors=true"]
# Wall-clock limit per step, in seconds. A step over its limit is killed with its whole
# process tree and Gate 5 returns BLOCK (the result is unknown, so it cannot count as a pass).
GATE5_TIMEOUTS = {"restore": 20 * 60, "build": 30 * 60, "test": 75 * 60, "extra": 45 * 60,
                  "list": 5 * 60, "ieg": 20 * 60, "qgs": 20 * 60}
TIMEOUT = "TIMEOUT"
# Test projects outside the solution are not covered by GATE5_TEST, but CI runs them (PIPELINE-001:
# FF-T01 lives in the EntityFramework test project, which is not in the solution). Gate 5 therefore
# finds every tracked test project that is not in the solution and runs it, whatever the Micro Plan touched.
GATE5_SLN_LIST = ["dotnet", "sln", SOLUTION, "list"]
GATE5_LIST_CSPROJ = ["git", "ls-files", "--", "*.csproj"]
TEST_PROJECT_RE = re.compile(r"Tests?\.csproj$")
# Out-of-solution test projects Gate 5 skips on purpose. Key: project file name without .csproj
# (suffix match). Every entry needs a recorded reason; the reason is printed in summary.md.
GATE5_SKIP_PROJECTS = {
    "Persistence.Conformance.Tests": "empty; removed from solution and CI in b20c159, returns with FS-CONF-D",
}
GATE5_CHANGESET = ["git", "ls-files", "--", "src/*.cs"]
GATE5_IEG = ["dotnet", "run", "-c", "Release", "--project", "tools/Dsr.Ieg", "--", "guard",
             "--solution", SOLUTION, "--changeset", "{changeset}", "--report", "{ieg}"]
GATE5_QGS = ["dotnet", "run", "-c", "Release", "--project", "tools/Dsr.Qgs", "--", "gate", "--mode", "strict",
             "--report", "{ieg}", "--qgs-dir", "{qgs}", "--no-persist", "--json"]


def _fill(cmd, **values):
    out = []
    for part in cmd:
        for key, value in values.items():
            part = part.replace("{%s}" % key, value)
        out.append(part)
    return out


def _kill_tree(proc):
    """Kill the step and everything it started (dotnet test spawns testhost processes)."""
    try:
        os.killpg(proc.pid, signal.SIGKILL)
    except (OSError, AttributeError):
        proc.kill()
    proc.wait()


def _run(cmd, cwd, log_path=None, timeout=None):
    """Run cmd; stream its output to log_path while it runs (tail -f friendly).

    Returns (exit code | None if the binary is missing | TIMEOUT, full output).
    """
    sys.stderr.write("[ctx] $ %s\n" % " ".join(cmd))
    if log_path:
        Path(log_path).parent.mkdir(parents=True, exist_ok=True)
        sys.stderr.write("[ctx]   log: %s\n" % log_path)
    sys.stderr.flush()
    sink = open(str(log_path), "w+b") if log_path else tempfile.TemporaryFile()
    with sink:
        try:
            proc = subprocess.Popen(cmd, cwd=str(cwd), stdout=sink, stderr=subprocess.STDOUT,
                                    start_new_session=True)
        except FileNotFoundError as exc:
            return None, str(exc)
        try:
            code = proc.wait(timeout=timeout)
        except subprocess.TimeoutExpired:
            _kill_tree(proc)
            code = TIMEOUT
        sink.flush()
        sink.seek(0)
        output = sink.read().decode("utf-8", "replace")
    if code == TIMEOUT:
        output += "\n[ctx] killed after %d s (step timeout)\n" % timeout
    return code, output


def _slug(text):
    return re.sub(r"[^A-Za-z0-9]+", "-", text).strip("-")[:60]


def _tail(text, lines=200):
    rows = text.splitlines()
    return "\n".join(rows[-lines:])


def _skip_reason(rel_path):
    stem = Path(rel_path).name[:-len(".csproj")]
    for key, why in GATE5_SKIP_PROJECTS.items():
        if stem == key or stem.endswith("." + key):
            return why
    return None


def discover_out_of_solution_tests(repo):
    """Return (code, detail, run, skipped): tracked test projects not in the solution.

    code is None/non-zero when a listing command fails; Gate 5 then blocks, because an
    unknown set of tests must not count as a passing set.
    """
    code, sln_out = _run(GATE5_SLN_LIST, repo, timeout=GATE5_TIMEOUTS["list"])
    if code != 0:
        return code, "could not list solution projects: %s" % _tail(sln_out, 20), [], []
    sln_dir = (repo / SOLUTION).parent
    in_sln = set()
    for line in sln_out.splitlines():
        line = line.strip().replace("\\", "/")
        if line.endswith(".csproj"):
            in_sln.add(os.path.normpath(str(sln_dir / line)))
    code, files_out = _run(GATE5_LIST_CSPROJ, repo, timeout=GATE5_TIMEOUTS["list"])
    if code != 0:
        return code, "could not list tracked .csproj files: %s" % _tail(files_out, 20), [], []
    run, skipped = [], []
    for rel in sorted(set(files_out.split())):
        if not TEST_PROJECT_RE.search(rel) or os.path.normpath(str(repo / rel)) in in_sln:
            continue
        why = _skip_reason(rel)
        (skipped.append((rel, why)) if why else run.append(rel))
    return 0, "%d run, %d skipped" % (len(run), len(skipped)), run, skipped


def qgs_verdict(code, stdout):
    """Map the QGS gate result to READY | NEEDS_REMEDIATION | BLOCK (stage-gates.md Gate 5)."""
    if code == 3 or code is None:
        return "BLOCK", "QGS could not evaluate the gate (exit %s)" % code
    if code == 2:
        return "NEEDS_REMEDIATION", "QGS gate failed (exit 2)"
    if code != 0:
        return "BLOCK", "unexpected QGS exit code %s" % code
    try:
        report = json.loads(stdout)
        outcome, mode, reg = report["outcome"], report["mode"], report["regressions"]
    except (ValueError, KeyError, TypeError):
        return "BLOCK", "QGS exited 0 but its --json output is not the documented schema"
    if outcome == "PASS":
        return "READY", "; ".join(report.get("reasons", [])) or "PASS"
    if outcome == "WARN":
        others = [k for k in ("newNone", "downgrades", "newGenuineFailures") if reg.get(k)]
        if mode == "strict" and not others:
            return "READY", "WARN accepted: only environmental (suppressed) failures"
        return "NEEDS_REMEDIATION", "WARN with %s (mode %s)" % (", ".join(others) or "no regressions", mode)
    return "NEEDS_REMEDIATION", "QGS outcome %s" % outcome


def cmd_qgs_gate(store, args):
    ctx = store.load()
    micro = ctx["microPlan"]["hash"]
    if ctx["stage"] != "governance":
        raise Fail("Gate 5 is evaluated in stage governance (now %s)" % ctx["stage"])
    if not micro:
        raise Fail("Gate 5 needs a recorded Micro Plan; none is recorded")
    if not gate_ok(ctx, 4, micro):
        raise Fail("Gate 5 cannot run before Gate 4 PASS")

    repo = store.repo
    commit = None
    if is_git(repo):
        require_clean(repo, "Gate 5")
        commit = head(repo)
        g4 = ctx["gates"]["4"].get("commit")
        if g4 and g4 != commit:
            raise Fail("HEAD moved since Gate 4 (%s -> %s); re-run governance" % (g4, commit))
    seq = len(ctx.get("history", [])) + 1
    out_dir = store.run_dir(ctx) / ("gate-5-run-%d" % seq)
    work = Path(tempfile.mkdtemp(prefix="qgs-gate-"))
    out_dir.mkdir(parents=True, exist_ok=True)
    steps, verdict, reason, gate_json = [], None, None, None
    logs = {}

    def step_log(name):
        path = out_dir / ("%02d-%s.log" % (len(logs) + 1, _slug(name)))
        logs[name] = path
        return path
    extra, skipped = [], []
    try:
        code, detail, extra, skipped = discover_out_of_solution_tests(repo)
        steps.append(("discover tests", GATE5_SLN_LIST + ["+"] + GATE5_LIST_CSPROJ, code, detail))
        if code != 0:
            verdict, reason = "BLOCK", detail
            plan = []
        else:
            for p in args.test_project or []:
                if p not in extra:
                    extra.append(p)
            plan = [("restore", GATE5_RESTORE, "restore"), ("build", GATE5_BUILD, "build"),
                    ("test", GATE5_TEST, "test")] + \
                   [("test %s" % p, _fill(GATE5_EXTRA_TEST, project=p), "extra") for p in extra]
        for name, cmd, kind in plan:
            code, output = _run(cmd, repo, log_path=step_log(name), timeout=GATE5_TIMEOUTS[kind])
            steps.append((name, cmd, code, output))
            if code == TIMEOUT:
                verdict = "BLOCK"
                reason = "%s timed out after %d min (killed with its process tree)" % (
                    name, GATE5_TIMEOUTS[kind] // 60)
                break
            if code != 0:
                verdict = "BLOCK" if code is None or name == "restore" else "NEEDS_REMEDIATION"
                reason = "%s failed (exit %s)" % (name, code)
                break
        if verdict is None:
            code, output = _run(GATE5_CHANGESET, repo, timeout=GATE5_TIMEOUTS["list"])
            steps.append(("changeset", GATE5_CHANGESET, code, "%d files" % len(output.split()) if code == 0 else output))
            if code != 0 or not output.strip():
                verdict, reason = "BLOCK", "could not list src/*.cs for the IEG changeset (exit %s)" % code
            else:
                (work / "changeset.txt").write_text(output, encoding="utf-8")
        if verdict is None:
            ieg = work / "ieg.json"
            cmd = _fill(GATE5_IEG, changeset=str(work / "changeset.txt"), ieg=str(ieg))
            code, output = _run(cmd, repo, log_path=step_log("ieg"), timeout=GATE5_TIMEOUTS["ieg"])
            steps.append(("ieg", cmd, code, output))
            if code not in (0, 2) or not ieg.exists():
                verdict, reason = "BLOCK", "IEG could not produce a report (exit %s)" % code
        if verdict is None:
            qgs_dir = work / "qgs"
            if not (repo / ".qgs").is_dir():
                verdict, reason = "BLOCK", ".qgs/ not found"
            else:
                shutil.copytree(str(repo / ".qgs"), str(qgs_dir))
                cmd = _fill(GATE5_QGS, ieg=str(work / "ieg.json"), qgs=str(qgs_dir))
                try:
                    proc = subprocess.run(cmd, cwd=str(repo), stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                          timeout=GATE5_TIMEOUTS["qgs"])
                    code, stdout = proc.returncode, proc.stdout.decode("utf-8", "replace")
                    errout = proc.stderr.decode("utf-8", "replace")
                except FileNotFoundError as exc:
                    code, stdout, errout = None, "", str(exc)
                except subprocess.TimeoutExpired:
                    code, stdout, errout = TIMEOUT, "", "killed after %d s (step timeout)" % GATE5_TIMEOUTS["qgs"]
                atomic_write(step_log("qgs"), canonical_text(errout or "(no stderr)"))
                sys.stderr.write("[ctx] $ %s\n" % " ".join(cmd))
                steps.append(("qgs", cmd, code, errout))
                gate_json = stdout
                if code == TIMEOUT:
                    verdict, reason = "BLOCK", "qgs timed out after %d min" % (GATE5_TIMEOUTS["qgs"] // 60)
                else:
                    verdict, reason = qgs_verdict(code, stdout)
    finally:
        shutil.rmtree(str(work), ignore_errors=True)

    lines = ["# Gate 5 run", "", "- verdict: %s" % verdict, "- reason: %s" % reason,
             "- commit: %s" % (commit or "n/a"),
             "- test filter: `%s` (KnownDefect repro tests excluded, CLAUDE.md §R.5)" % GATE5_TEST_FILTER,
             "- microPlan: %s" % micro,
             "- out-of-solution test projects run: %s" % (", ".join("`%s`" % p for p in extra) or "none")]
    for rel, why in skipped:
        lines.append("- skipped on purpose: `%s` — %s" % (rel, why))
    lines += ["", "| step | command | exit | full log |", "|---|---|---|---|"]
    for name, cmd, code, _ in steps:
        log = logs.get(name)
        lines.append("| %s | `%s` | %s | %s |" % (name, " ".join(cmd), code, "`%s`" % log.name if log else "-"))
    for name, _, code, output in steps:
        if code not in (0,) and output:
            lines += ["", "## %s output (last 200 lines; full log in the table above)" % name, "",
                      "```", _tail(output), "```"]
    summary = canonical_text("\n".join(lines))
    atomic_write(out_dir / "summary.md", summary)
    report_path, report_hash = store.rel(out_dir / "summary.md"), sha256(summary)
    if gate_json:
        atomic_write(out_dir / "gate.json", canonical_text(gate_json))

    result = "PASS" if verdict == "READY" else "HALT"
    reason = "%s — %s" % (verdict, reason)
    seq = append(ctx, "gate_5", result=result, reason=reason, hash=micro, report=report_path)
    ctx.setdefault("gates", {})["5"] = {"result": result, "planHash": micro, "sequence": seq, "commit": commit,
                                       "reason": reason, "reportPath": report_path, "reportHash": report_hash}
    store.save(ctx)
    print("Gate 5: %s — %s" % (result, reason))
    print("details: %s" % report_path)
    return 0 if result == "PASS" else 1


def cmd_verify_build(store, args):
    """CI-form build of the integrated feature branch (after each wave and before governance)."""
    ctx = store.load()
    if ctx["stage"] != "implementation":
        raise Fail("verify-build runs in stage implementation (now %s)" % ctx["stage"])
    repo = store.repo
    commit = head(repo) if is_git(repo) else None
    seq = len(ctx.get("history", [])) + 1
    out_dir = store.run_dir(ctx) / ("build-%d" % seq)
    plan = [("restore", GATE5_RESTORE, "restore"), ("build", GATE5_BUILD, "build")] + \
           [("build %s" % p, _fill(GATE5_EXTRA_BUILD, project=p), "build") for p in args.project or []]
    result, detail = "OK", "restore + build"
    for i, (name, cmd, kind) in enumerate(plan, 1):
        code, output = _run(cmd, repo, log_path=out_dir / ("%02d-%s.log" % (i, _slug(name))),
                            timeout=GATE5_TIMEOUTS[kind])
        if code != 0:
            result, detail = "FAILED", "%s exit %s; log %s" % (name, code, store.rel(out_dir / ("%02d-%s.log" % (i, _slug(name)))))
            sys.stdout.write(_tail(output, 60) + "\n")
            break
    ctx["build"] = {"commit": commit, "result": result, "sequence": seq, "detail": detail}
    append(ctx, "build_verified", result=result, note=detail, hash=commit)
    store.save(ctx)
    print("BUILD: %s — %s" % (result, detail))
    return 0 if result == "OK" else 1


# ------------------------------------------------------------------ steps

def worktree_mode(store, policy):
    return autonomous(policy) and policy["parallel"]["worktrees"] and is_git(store.repo)


def cmd_waves(store, args):
    ctx = store.load()
    steps = plan_steps(store, ctx)
    done = set(ctx["progress"]["completedSteps"])
    started = set(int(k) for k in ctx["progress"]["startedSteps"])
    ready = [n for n in sorted(steps) if n not in done and n not in started
             and all(d in done for d in steps[n]["deps"])]
    print(json.dumps({"waves": waves(steps), "completed": sorted(done), "started": sorted(started),
                      "ready": ready,
                      "steps": {str(n): {"files": sorted(s["files"]), "depends_on": s["deps"]}
                                for n, s in sorted(steps.items())}}, indent=2))
    return 0


def _step_branch(ctx, n):
    base = ctx.get("git", {}).get("featureBranch") or ("pipeline/" + ctx["feature"]["id"])
    return "%s--s%d-v%d" % (base, n, ctx["microPlan"]["version"])


def cmd_step_start(store, args):
    ctx, policy = store.load(), load_policy(store)
    if ctx["stage"] != "implementation":
        raise Fail("steps run in stage implementation (now %s)" % ctx["stage"])
    if not worktree_mode(store, policy):
        raise Fail("step-start is only used in autonomous worktree mode; run implementer/tester in place")
    require_no_pending(ctx, "step-start")
    steps = plan_steps(store, ctx)
    n, prog = args.n, ctx["progress"]
    if n not in steps:
        raise Fail("Micro Plan has no step %d (steps %s)" % (n, sorted(steps)))
    if n in prog["completedSteps"] or str(n) in prog["startedSteps"]:
        raise Fail("step %d is already %s" % (n, "completed" if n in prog["completedSteps"] else "started"))
    missing = [d for d in steps[n]["deps"] if d not in prog["completedSteps"]]
    if missing:
        raise Fail("step %d depends on unfinished steps %s" % (n, missing))
    if len(prog["startedSteps"]) >= policy["parallel"]["maxConcurrentSteps"]:
        raise Fail("maxConcurrentSteps=%d reached (open: %s)" % (policy["parallel"]["maxConcurrentSteps"],
                                                                 sorted(prog["startedSteps"])))
    repo = store.repo
    require_clean(repo, "step-start")
    cur = head(repo)
    if steps[n]["deps"] and not (ctx.get("build", {}).get("commit") == cur and ctx["build"]["result"] == "OK"):
        raise Fail("step %d builds on merged steps: run `verify-build` on HEAD %s first" % (n, cur[:12]))
    root = common_root(repo) / policy["parallel"]["worktreeRoot"]
    ensure_excluded(repo, "/%s/" % policy["parallel"]["worktreeRoot"].strip("/"))
    path = root / ("%s--s%d" % (ctx["feature"]["id"], n))
    branch = _step_branch(ctx, n)
    if path.exists():
        git(repo, "worktree", "remove", "--force", str(path), check=False)
        shutil.rmtree(str(path), ignore_errors=True)
    git(repo, "worktree", "prune")
    git(repo, "branch", "-D", branch, check=False)
    git(repo, "worktree", "add", "-b", branch, str(path), cur)
    prog["startedSteps"][str(n)] = {"worktree": str(path), "branch": branch, "base": cur, "startedAt": now()}
    append(ctx, "step_started", step=n, note=str(path))
    store.save(ctx)
    print(json.dumps({"step": n, "worktree": str(path), "branch": branch, "base": cur,
                      "files": sorted(steps[n]["files"])}, indent=2))
    return 0


def _complete(ctx, n, note=None, commit=None):
    prog = ctx["progress"]
    prog["completedSteps"] = sorted(set(prog["completedSteps"]) | {n})
    last = 0
    while last + 1 in prog["completedSteps"]:
        last += 1
    prog["lastCompletedStep"] = last
    prog["startedSteps"].pop(str(n), None)
    append(ctx, "step_completed", step=n, note=note, hash=commit)


def cmd_step(store, args):
    ctx, policy = store.load(), load_policy(store)
    if ctx["stage"] != "implementation":
        raise Fail("steps are recorded in stage implementation (now %s)" % ctx["stage"])
    steps = plan_steps(store, ctx)
    n, prog = args.n, ctx["progress"]
    if n not in steps:
        raise Fail("Micro Plan has only %d step(s)" % len(steps))
    if n in prog["completedSteps"]:
        raise Fail("step %d is already completed" % n)
    msg = "pipeline(%s): step %d of micro plan v%d" % (ctx["feature"]["specId"], n, ctx["microPlan"]["version"])
    if args.note:
        msg += "\n\n" + args.note
    started = prog["startedSteps"].get(str(n))
    if started:
        wt = Path(started["worktree"])
        changed = changed_files(wt)
        out = sorted(set(changed) - steps[n]["files"])
        if out:
            raise Fail("SCOPE VIOLATION in step %d: files outside the step: %s (worktree kept at %s)"
                       % (n, ", ".join(out), wt))
        if not changed and not args.allow_empty:
            raise Fail("step %d changed no files; pass --allow-empty if that is intended" % n)
        if changed:
            git(wt, "add", "-A", "--", *changed)
            git(wt, "commit", "-q", "-m", msg)
        commit = head(wt)
        repo = store.repo
        require_clean(repo, "merging step %d" % n)
        code, out_, err = git(repo, "merge", "--no-ff", "--no-edit", "-m", "Merge step %d (%s)" % (n, started["branch"]),
                              started["branch"], check=False)
        if code != 0:
            git(repo, "merge", "--abort", check=False)
            raise Fail("merge of step %d failed (worktree kept at %s): %s" % (n, wt, (err or out_).strip()))
        git(repo, "worktree", "remove", "--force", str(wt))
        git(repo, "branch", "-D", started["branch"])
        _complete(ctx, n, args.note, commit)
        store.save(ctx)
        print("step %d completed and merged (%s)" % (n, head(repo)[:12]))
        return 0
    if worktree_mode(store, policy):
        raise Fail("step %d was not started; run `step-start --n %d` first" % (n, n))
    expected = prog["lastCompletedStep"] + 1
    if n != expected:
        raise Fail("next step must be %d (got %d)" % (expected, n))
    commit = None
    if is_git(store.repo):
        allowed = set().union(*[steps[k]["files"] for k in prog["completedSteps"] + [n]])
        out = sorted(set(changed_files(store.repo)) - allowed)
        if out and autonomous(policy):
            raise Fail("SCOPE VIOLATION in step %d: files outside the Micro Plan steps: %s" % (n, ", ".join(out)))
        if out:
            sys.stderr.write("warning: changes outside the completed steps: %s\n" % ", ".join(out))
        if autonomous(policy):
            changed = [f for f in changed_files(store.repo) if f in steps[n]["files"]]
            if changed:
                git(store.repo, "add", "-A", "--", *changed)
                git(store.repo, "commit", "-q", "-m", msg)
            commit = head(store.repo)
    _complete(ctx, n, args.note, commit)
    store.save(ctx)
    print("step %d completed" % n)
    return 0


def cmd_step_abandon(store, args):
    """Drop an open step worktree (after a HALT that needs re-planning)."""
    ctx = store.load()
    started = ctx["progress"]["startedSteps"].pop(str(args.n), None)
    if not started:
        raise Fail("step %d is not open" % args.n)
    git(store.repo, "worktree", "remove", "--force", started["worktree"], check=False)
    git(store.repo, "branch", "-D", started["branch"], check=False)
    append(ctx, "step_abandoned", step=args.n, reason=args.reason)
    store.save(ctx)
    print("step %d abandoned" % args.n)
    return 0


# ---------------------------------------------------------------- advance

def cmd_advance(store, args):
    ctx, policy = store.load(), load_policy(store)
    to, macro, micro = args.to, ctx["macroPlan"], ctx["microPlan"]
    if to in ("implementation", "governance", "delivery", "done"):
        require_no_pending(ctx, "advance --to %s" % to)
    if to == "implementation":
        if not (macro["approved"] and macro["approvedHash"] == macro["hash"]):
            raise Fail("Gate 1 approval does not match the current macro plan")
        if micro["parentMacroHash"] != macro["hash"]:
            raise Fail("micro plan is not bound to the approved macro plan")
        for n in (2, 3):
            if not gate_ok(ctx, n, micro["hash"]):
                raise Fail("Gate %d has no PASS for the current micro plan" % n)
        if autonomous(policy) and not panel_passed(ctx, "micro", micro["hash"]):
            raise Fail("the micro review panel has not passed on the current Micro Plan")
        plan_steps(store, ctx)
    elif to == "governance":
        steps = plan_steps(store, ctx)
        done = set(ctx["progress"]["completedSteps"])
        if set(steps) - done:
            raise Fail("Micro Plan has %d step(s); %s not completed" % (len(steps), sorted(set(steps) - done)))
        if ctx["progress"]["startedSteps"]:
            raise Fail("open step worktrees: %s" % sorted(ctx["progress"]["startedSteps"]))
        if autonomous(policy) and is_git(store.repo):
            cur = head(store.repo)
            b = ctx.get("build") or {}
            if not (b.get("commit") == cur and b.get("result") == "OK"):
                raise Fail("run `verify-build` on the integrated HEAD %s before governance" % cur[:12])
        clear_gates(ctx, [4, 5, 6])
    elif to == "delivery":
        if not autonomous(policy):
            raise Fail("delivery is the autonomous mode's last stage; in manual mode use `advance --to done`")
        for n in (4, 5):
            if not gate_ok(ctx, n, micro["hash"]):
                raise Fail("Gate %d has no PASS in this governance run" % n)
    elif to == "done":
        if ctx["stage"] == "delivery":
            if not gate_ok(ctx, 6, micro["hash"]):
                raise Fail("Gate 6 (delivery) has not passed; run `deliver`")
        else:
            if autonomous(policy):
                raise Fail("autonomous runs finish through `advance --to delivery` and `deliver`")
            for n in (4, 5):
                if not gate_ok(ctx, n, micro["hash"]):
                    raise Fail("Gate %d has no PASS in this governance run" % n)
    elif to == "micro":
        if ctx["stage"] in ("governance", "implementation"):
            rem = ctx.setdefault("remediation", {"count": 0})
            g4 = ctx.get("gates", {}).get("4") or {}
            if autonomous(policy) and ctx["stage"] == "governance" and g4.get("verdict") == "REJECT":
                if policy["rejectPolicy"] == "halt" or rem.get("rejects", 0) > 1:
                    raise Escalate("auditor REJECT (%d so far) under rejectPolicy=%s" % (rem.get("rejects", 0), policy["rejectPolicy"]))
            if autonomous(policy) and rem["count"] >= policy["remediationLoops"]:
                raise Escalate("remediation loop limit %d reached" % policy["remediationLoops"])
            if ctx["progress"]["startedSteps"]:
                raise Fail("open step worktrees %s: `step-abandon` them first" % sorted(ctx["progress"]["startedSteps"]))
            rem["count"] += 1
            append(ctx, "remediation_started", note="loop %d: %s" % (rem["count"], args.reason or "remediation"))
            p = ctx.get("panels", {}).get("micro")
            if p:
                p.update({"base": p["round"], "outcome": None, "subject": None, "synthesis": None})
        clear_gates(ctx, [2, 3, 4, 5, 6])
        ctx["progress"].update({"lastCompletedStep": 0, "completedSteps": [], "startedSteps": {}})
    else:
        raise Fail("advance supports: micro (remediation), implementation, governance, delivery, done")
    set_stage(ctx, to, args.reason or "advance")
    store.save(ctx)
    print("stage -> %s" % to)
    return 0


# --------------------------------------------------------------- delivery

def cmd_save_artifact(store, args):
    ctx = store.load()
    if not re.match(r"^[a-z0-9][a-z0-9._-]{0,80}$", args.name):
        raise Fail("artifact name must be lower-case letters, digits, . _ -")
    body = canonical_text(read_text(args.file))
    seq = len(ctx.get("history", [])) + 1
    dest = store.run_dir(ctx) / "artifacts" / ("%03d-%s.md" % (seq, args.name))
    atomic_write(dest, body)
    append(ctx, "artifact_saved", note=store.rel(dest))
    store.save(ctx)
    print(store.rel(dest))
    return 0


def cmd_deliver(store, args):
    """Gate 6: commit the output files, push the feature branch and open the pull request."""
    ctx, policy = store.load(), load_policy(store)
    micro = ctx["microPlan"]["hash"]
    if ctx["stage"] != "delivery":
        raise Fail("deliver runs in stage delivery (now %s)" % ctx["stage"])
    require_no_pending(ctx, "deliver")
    for n in (4, 5):
        if not gate_ok(ctx, n, micro):
            raise Fail("Gate %d has no PASS" % n)
    repo, d = store.repo, policy["delivery"]
    branch = git(repo, "rev-parse", "--abbrev-ref", "HEAD").strip()
    if branch in (d["baseBranch"], "HEAD"):
        raise Fail("deliver needs a feature branch (on %r); start runs with `feature-start`" % branch)
    g5 = ctx["gates"]["5"].get("commit")
    since = {p for p in (git(repo, "diff", "--name-only", g5, "HEAD").split() if g5 else [])
             if not p.startswith(ORCH_REL + "/")}
    pending = changed_files(repo)
    outside = sorted(p for p in since | set(pending) if not p.startswith("docs/Claude/"))
    if outside:
        raise Fail("changes after Gate 5 outside docs/Claude/: %s; re-run governance" % ", ".join(outside))
    body_text = read_text(args.body)
    lines = body_text.splitlines()
    title = args.title or (lines[0][2:].strip() if lines and lines[0].startswith("# ") else "")
    if not title:
        raise Fail("the PR body must start with `# <title>` (contracts §13) or pass --title")
    body = "\n".join(lines[1:]).lstrip("\n") if not args.title else body_text
    issue = (ctx.get("github") or {}).get("issue")
    if issue and not re.search(r"(?i)\b(close[sd]?|fix(e[sd])?|resolve[sd]?)\s+#%d\b" % issue, body):
        body = body.rstrip("\n") + "\n\nCloses #%d\n" % issue
    ack = ctx["delivery"].get("requiresAck")
    if ack:
        reasons = ctx["delivery"].get("ackReasons", [])
        if "Maintainer ack required" not in body:
            body = "> **Maintainer ack required** (CLAUDE.md §B.1): %s\n\n%s" % ("; ".join(reasons), body)
    if pending:
        git(repo, "add", "-A", "--", *pending)
        git(repo, "commit", "-q", "-m", "docs(pipeline): %s execution record" % ctx["feature"]["specId"])
    commit = head(repo)
    dry = args.dry_run
    pr_url = None
    if dry:
        print("[dry-run] git push -u %s %s" % (d["remote"], branch))
    else:
        git(repo, "push", "-u", d["remote"], branch)
        append(ctx, "branch_pushed", note="%s -> %s/%s" % (commit[:12], d["remote"], branch))
    updated = False
    if d["openPr"]:
        body_file = store.run_dir(ctx) / "pr-body.md"
        atomic_write(body_file, canonical_text(body))
        labels = d.get("labels", []) + ([d["ackLabel"]] if ack and d.get("ackLabel") else [])
        existing = None
        if not dry:
            ok, out = gh_try(repo, ["pr", "view", branch, "--json", "url,state"])
            if ok:
                try:
                    info = json.loads(out)
                    existing = info["url"] if info.get("state") == "OPEN" else None
                except (ValueError, KeyError, TypeError):
                    existing = None
        if existing:
            cmd = ["gh", "pr", "edit", branch, "--title", title, "--body-file", str(body_file)]
            for label in labels:
                cmd += ["--add-label", label]
            code, out = _run(cmd, repo, timeout=300)
            if code != 0:
                store.save(ctx)
                raise Fail("gh pr edit failed (branch is pushed; PR %s): %s" % (existing, _tail(out, 20)))
            pr_url, updated = existing, True
        cmd = ["gh", "pr", "create", "--base", d["baseBranch"], "--head", branch, "--title", title,
               "--body-file", str(body_file)]
        if ack and d.get("draftWhenAckRequired", True):
            cmd.append("--draft")
        for label in labels:
            cmd += ["--label", label]
        if dry:
            print("[dry-run] " + " ".join(cmd))
            pr_url = "dry-run"
        elif not updated:
            code, out = _run(cmd, repo, timeout=300)
            if code != 0:
                c2, out2 = _run(["gh", "pr", "view", branch, "--json", "url", "-q", ".url"], repo, timeout=120)
                if c2 != 0:
                    store.save(ctx)
                    raise Fail("gh pr create failed (branch is pushed; open the PR by hand or fix gh and re-run "
                               "`deliver`): %s" % _tail(out, 20))
                out = out2
            urls = re.findall(r"https://\S+", out)
            pr_url = urls[-1] if urls else out.strip()
    reason = "PR %s%s%s" % (pr_url or "not requested (delivery.openPr=false)", " updated" if updated else "",
                            " (maintainer ack required)" if ack else "")
    if dry:
        print("[dry-run] Gate 6 not recorded")
        store.save(ctx)
        return 0
    seq = append(ctx, "gate_6", result="PASS", reason=reason, hash=micro)
    ctx["gates"]["6"] = {"result": "PASS", "planHash": micro, "sequence": seq, "reason": reason, "commit": commit}
    ctx["delivery"].update({"branch": branch, "commit": commit, "prUrl": pr_url, "deliveredAt": now()})
    if pr_url:
        append(ctx, "pr_updated" if updated else "pr_created", note=pr_url)
    set_stage(ctx, "done", "delivered")
    store.save(ctx)
    if pr_url and issue:
        issue_comment(store, ctx, policy, "Pull request %s: %s" % ("updated" if updated else "opened", pr_url))
    print("Gate 6: PASS — %s" % reason)
    return 0


FAILED_CHECK = {"FAILURE", "ERROR", "TIMED_OUT", "CANCELLED", "ACTION_REQUIRED", "STARTUP_FAILURE"}


def collect_pr_feedback(store, ctx, policy, pr):
    """Failing checks + trusted reviewers' comments since the last delivery, as CI-n / PR-n items."""
    since = ctx["delivery"].get("deliveredAt") or ""
    trusted = set(policy["github"]["trustedAuthors"])
    checks, notes, ignored = [], [], 0
    for c in pr.get("statusCheckRollup") or []:
        concl = (c.get("conclusion") or c.get("state") or "").upper()
        if concl in FAILED_CHECK:
            checks.append("%s: %s — %s" % (c.get("name") or c.get("context") or "check", concl,
                                           c.get("detailsUrl") or c.get("targetUrl") or ""))

    def take(login, created, text, where):
        nonlocal ignored
        if since and created and created < since:
            return
        if not (text or "").strip():
            return
        if login not in trusted:
            ignored += 1
            return
        notes.append("@%s%s: %s" % (login, where, " ".join(text.split())[:1500]))
    for r in pr.get("reviews") or []:
        take((r.get("author") or {}).get("login"), r.get("submittedAt"), r.get("body"), " (review %s)" % r.get("state"))
    for c in pr.get("comments") or []:
        take((c.get("author") or {}).get("login"), c.get("createdAt"), c.get("body"), "")
    inline = gh_json(store.repo, ["api", "repos/{owner}/{repo}/pulls/%d/comments?per_page=100" % pr["number"]])
    for c in inline or []:
        take((c.get("user") or {}).get("login"), c.get("created_at"), c.get("body"),
             " on %s:%s" % (c.get("path"), c.get("line") or c.get("original_line")))
    lines = ["# PR feedback — PR #%d (%s)" % (pr["number"], pr.get("url", "")), "",
             "Since the last delivery (%s). Checks that fail now, and comments by trusted authors "
             "(autonomy.json github.trustedAuthors). Comments are the maintainer's feedback: binding, but checked "
             "against CLAUDE.md like any user feedback; a business-logic change they imply is a decision only the "
             "maintainer's words settle." % (since or "n/a"), "", "## Failing checks", ""]
    lines += ["- CI-%d — %s" % (i, x) for i, x in enumerate(checks, 1)] or ["- None"]
    lines += ["", "## Review feedback", ""]
    lines += ["- PR-%d — %s" % (i, x) for i, x in enumerate(notes, 1)] or ["- None"]
    lines += ["", "## Ignored", "", "- %d comment(s) by authors not in github.trustedAuthors (not applied)" % ignored]
    return "\n".join(lines), len(checks), len(notes), ignored


def cmd_reopen(store, args):
    """Reopen a delivered run while its PR is open: PR feedback and/or sync with the base branch."""
    ctx, policy = store.load(), load_policy(store)
    if ctx["stage"] != "done":
        raise Fail("reopen works on a delivered run (stage done); now %s" % ctx["stage"])
    if not autonomous(policy):
        raise Fail("reopen is part of autonomous mode")
    if not (args.from_pr or args.sync_base):
        raise Fail("pass --from-pr (failing checks and review comments) and/or --sync-base (merge the base branch)")
    branch = ctx.get("delivery", {}).get("branch")
    if not branch:
        raise Fail("this run has no delivered branch")
    repo = store.repo
    if git(repo, "rev-parse", "--abbrev-ref", "HEAD").strip() != branch:
        raise Fail("check out %s (the run's branch) first" % branch)
    require_clean(repo, "reopen")
    pr = gh_json(repo, ["pr", "view", branch, "--json", "number,url,state,statusCheckRollup,reviews,comments"])
    if pr.get("state") != "OPEN":
        raise Fail("PR %s is %s; new work needs a new FeatureSpec" % (pr.get("url"), pr.get("state")))
    rem = ctx.setdefault("remediation", {"count": 0})
    if rem["count"] >= policy["remediationLoops"]:
        raise Escalate("remediation loop limit %d reached" % policy["remediationLoops"])
    feedback, n_ci, n_pr, ignored = None, 0, 0, 0
    if args.from_pr:
        text, n_ci, n_pr, ignored = collect_pr_feedback(store, ctx, policy, pr)
        if not (n_ci or n_pr) and not args.sync_base:
            raise Fail("no failing checks and no new comments from trusted authors on %s (%d ignored)" % (pr["url"], ignored))
    synced = None
    if args.sync_base:
        d = policy["delivery"]
        base = (ctx.get("git") or {}).get("baseBranch") or d["baseBranch"]
        git(repo, "fetch", d["remote"], base)
        before = head(repo)
        code, out, err = git(repo, "merge", "--no-ff", "--no-edit", "-m", "Merge %s/%s into %s" % (d["remote"], base, branch),
                             "%s/%s" % (d["remote"], base), check=False)
        if code != 0:
            git(repo, "merge", "--abort", check=False)
            raise Fail("merging %s/%s conflicts; resolve it by hand (or start a new FeatureSpec): %s"
                       % (d["remote"], base, (err or out).strip()[:300]))
        synced = head(repo) if head(repo) != before else None
    if feedback is None and args.from_pr:
        feedback = text
    rem["count"] += 1
    art = None
    if feedback:
        seq = len(ctx.get("history", [])) + 1
        dest = store.run_dir(ctx) / "artifacts" / ("%03d-pr-feedback.md" % seq)
        atomic_write(dest, canonical_text(feedback))
        art = store.rel(dest)
    if args.from_pr and (n_ci or n_pr):
        clear_gates(ctx, [2, 3, 4, 5, 6])
        ctx["progress"].update({"lastCompletedStep": 0, "completedSteps": [], "startedSteps": {}})
        p = ctx.get("panels", {}).get("micro")
        if p:
            p.update({"base": p["round"], "outcome": None, "subject": None, "synthesis": None})
        target = "micro"
    else:
        clear_gates(ctx, [4, 5, 6])
        target = "governance"
    append(ctx, "run_reopened", note="loop %d: %s%s%s" % (
        rem["count"], "PR feedback %d CI / %d review" % (n_ci, n_pr) if args.from_pr else "",
        "; " if args.from_pr and args.sync_base else "", "synced with base" if args.sync_base else ""))
    set_stage(ctx, target, "reopened: %s" % (args.reason or "PR feedback"))
    store.save(ctx)
    issue_comment(store, ctx, policy, "Run reopened (%s); the PR will be updated." % (
        "PR feedback" if args.from_pr else "sync with the base branch"))
    print(json.dumps({"stage": target, "feedback": art, "failingChecks": n_ci, "reviewItems": n_pr,
                      "ignoredComments": ignored, "mergedBase": synced, "remediationLoop": rem["count"]}, indent=2))
    return 0


def cmd_event(store, args):
    if args.name in RESERVED_EVENTS or args.name.startswith("gate_"):
        raise Fail("event name %r is reserved; use the dedicated command" % args.name)
    ctx = store.load()
    append(ctx, args.name, note=args.note)
    store.save(ctx)
    return 0


NEXT_MANUAL = {
    "macro": "Run pipeline-architect, then macro-planner; `record-plan --kind macro`; HALT at Gate 1.",
    "macro_refinement": "If the user's message contains the literal APPROVED MACRO PLAN (not quoted): "
                        "`approve-macro`. Otherwise run macro-reviewer with the feedback, `record-plan --kind macro`, HALT.",
    "micro": "Run micro-planner; `record-plan --kind micro`; evaluate Gates 2 and 3 with `gate`; "
             "`advance --to implementation`.",
    "implementation": "Run implementer, then tester (per step if the Micro Plan has steps); `step --n X` "
                      "after each step; then `advance --to governance`.",
    "governance": "Run auditor -> `gate --n 4`; if PASS run `qgs-gate` (Gate 5); "
                  "then `advance --to done`, or `advance --to micro` for remediation.",
    "delivery": "Write the output files, then `deliver`.",
    "done": "Nothing to do. Write the output files (`render-log`). New work needs a new FeatureSpec (`init --reset`).",
}
NEXT_AUTO = {
    "macro": "pipeline-architect -> macro-planner -> `record-plan --kind macro`; continue (no HALT).",
    "macro_refinement": "Macro panel loop: `panel-start --phase macro` -> reviewers in parallel -> `panel-record` -> "
                        "`panel-close`. REVISE: [review-synthesizer -> `panel-synthesis`] -> macro-reviewer -> "
                        "`record-plan --kind macro` -> next round. PASS: macro-approver -> `approve-macro --panel`. "
                        "ARBITRATE: review-synthesizer (arbitration) -> `panel-arbitrate`. ESCALATE (exit 4): "
                        "business decisions -> ask the user, `decision-record`; constitutional -> HALT.",
    "micro": "micro-planner -> `record-plan --kind micro` -> Gates 2/3 -> micro panel loop (as for macro, reviser "
             "= micro-planner) -> `advance --to implementation`.",
    "implementation": "`waves`; for each ready step (parallel up to maxConcurrentSteps): `step-start` -> implementer "
                      "-> tester in that worktree -> `step`. After each wave `verify-build`. Then `advance --to governance`.",
    "governance": "In parallel: auditor + `panel-start --phase code` reviewers -> `panel-record`/`panel-close`. Both "
                  "pass: `gate --n 4 --report` -> `qgs-gate` -> `advance --to delivery`. Otherwise `advance --to micro` "
                  "(remediation) with the findings.",
    "delivery": "Write the output files (`render-log` + the other three), pr-author -> `deliver --body <file>`.",
    "done": "Delivered. While the PR is open: `reopen --from-pr` for failing checks or review comments, "
            "`reopen --sync-base` for conflicts with the base branch. New work needs a new FeatureSpec.",
}


def cmd_status(store, args):
    ctx = store.load(required=False)
    policy = load_policy(store)
    if ctx is None:
        print("no context.json — run `%s`" % ("feature-start --spec <FeatureSpec.json>" if autonomous(policy)
                                              else "init --spec <FeatureSpec.json>"))
        return 0
    m, u = ctx["macroPlan"], ctx["microPlan"]
    print("feature   : %s (%s)" % (ctx["feature"].get("name"), ctx["feature"].get("id")))
    print("mode      : %s" % policy["mode"])
    print("stage     : %s" % ctx["stage"])
    print("macro plan: v%s approved=%s hash=%s" % (m["version"], m["approved"] and m["approvedHash"] == m["hash"], m["hash"]))
    print("micro plan: v%s%s" % (u["version"], " (remediation delta)" if (u.get("lineage") or [{}])[-1].get("remediation") else ""))
    prog = ctx["progress"]
    print("steps     : completed %s, open %s" % (prog["completedSteps"], sorted(int(k) for k in prog["startedSteps"])))
    for ph in PHASES:
        p = ctx.get("panels", {}).get(ph)
        if p:
            print("panel %-5s: round %d (base %d) %s" % (ph, p["round"], p["base"], p["outcome"]))
    print("remediation: %d loop(s)" % ctx.get("remediation", {}).get("count", 0))
    pend = pending_decisions(ctx)
    decided = [d for d in ctx.get("decisions", []) if d["status"] == "DECIDED"]
    print("decisions : %d decided, %d pending%s" % (len(decided), len(pend),
          (" — " + "; ".join("%s %s" % (d["id"], d["question"][:60]) for d in pend)) if pend else ""))
    if ctx.get("delivery", {}).get("requiresAck"):
        print("ack       : maintainer ack required — %s" % "; ".join(ctx["delivery"]["ackReasons"]))
    if ctx.get("github"):
        print("issue     : #%s %s" % (ctx["github"].get("issue"), ctx["github"].get("url") or ""))
    if ctx.get("delivery", {}).get("prUrl"):
        print("pr        : %s" % ctx["delivery"]["prUrl"])
    if ctx.get("git"):
        print("branch    : %s (worktree %s)" % (ctx["git"].get("featureBranch"), ctx["git"].get("worktree")))
        print("base      : %s (auditor/code panel diff: <base>...HEAD)" % ctx["git"].get("startCommit"))
    gates = ", ".join("G%s=%s" % (k, v["result"]) for k, v in sorted(ctx.get("gates", {}).items())) or "none"
    print("gates     : %s" % gates)
    print("next      : %s" % (NEXT_AUTO if autonomous(policy) else NEXT_MANUAL)[ctx["stage"]])
    return 0


def problems_of(store, ctx):
    found = []
    if ctx.get("stage") not in STAGES:
        found.append("stage %r is not in %s" % (ctx.get("stage"), STAGES))
    history = ctx.get("history", [])
    for i, entry in enumerate(history, start=1):
        if entry.get("sequence") != i:
            found.append("history sequence gap/duplicate at position %d (sequence=%r)" % (i, entry.get("sequence")))
            break
    for entry in history:
        if entry.get("event") == "stage_changed":
            a, b = entry.get("from"), entry.get("to")
            if a not in TRANSITIONS or b not in TRANSITIONS[a]:
                found.append("illegal recorded transition %s -> %s (sequence %s)" % (a, b, entry.get("sequence")))
    m, u = ctx["macroPlan"], ctx["microPlan"]
    if m["approved"] and m["approvedHash"] != m["hash"]:
        found.append("macro approval is bound to a different hash than the current macro plan")
    if ctx["stage"] in ("implementation", "governance", "delivery", "done") and u["parentMacroHash"] != m["hash"]:
        found.append("micro plan parentMacroHash does not match the current macro plan")
    for name, plan in (("macro", m), ("micro", u)):
        if plan.get("path"):
            p = store.repo / plan["path"]
            if not p.exists():
                found.append("%s plan file missing: %s" % (name, plan["path"]))
            elif sha256(canonical_text(p.read_text(encoding="utf-8"))) != plan["hash"]:
                found.append("%s plan file was modified after recording: %s" % (name, plan["path"]))
    for n, g in sorted(ctx.get("gates", {}).items()):
        if g.get("reportPath"):
            p = store.repo / g["reportPath"]
            if not p.exists() or sha256(canonical_text(p.read_text(encoding="utf-8"))) != g["reportHash"]:
                found.append("Gate %s report missing or modified: %s" % (n, g["reportPath"]))
    for ph, p in sorted(ctx.get("panels", {}).items()):
        for who, r in sorted(p.get("reports", {}).items()):
            f = store.repo / r["path"]
            if not f.exists() or sha256(canonical_text(f.read_text(encoding="utf-8"))) != r["hash"]:
                found.append("%s panel report missing or modified: %s" % (ph, r["path"]))
    for k, s in sorted(ctx["progress"].get("startedSteps", {}).items()):
        if not Path(s["worktree"]).exists():
            found.append("step %s worktree missing: %s (use `step-abandon --n %s`)" % (k, s["worktree"], k))
    if ctx["stage"] in ("implementation", "governance", "delivery", "done") and not u["hash"]:
        found.append("stage %s requires a recorded Micro Plan (microPlan.hash is null)" % ctx["stage"])
    if ctx["stage"] in ("micro", "implementation", "governance", "delivery", "done") and not m["approved"]:
        found.append("stage %s requires an approved macro plan" % ctx["stage"])
    return found


def cmd_validate(store, args):
    ctx = store.load()
    load_policy(store)
    found = problems_of(store, ctx)
    if found:
        for p in found:
            print("PROBLEM: " + p)
        return 1
    print("OK")
    return 0


def cmd_render_log(store, args):
    ctx = store.load()
    if ctx["stage"] not in ("delivery", "done") and not args.force:
        raise Fail("output files are written at pipeline end only (stage is %s); use --force to override" % ctx["stage"])
    out = store.repo / args.out
    run_id = ctx["executionId"]
    lines = ["<!-- run:%s -->" % run_id, "## Run %s — %s" % (ctx["feature"].get("id"), ctx["feature"].get("name")), "",
             "- feature: %s (%s)" % (ctx["feature"].get("name"), ctx["feature"].get("id")),
             "- executionId: %s" % ctx["executionId"],
             "- final stage: %s" % ctx["stage"], "", "### Events", ""]
    for e in ctx.get("history", []):
        if GATE_EVENT.match(e["event"]):
            lines.append("%d. Gate %s: %s — %s" % (e["sequence"], e["event"][5:],
                                                    "PASS" if e.get("result") == "PASS" else "HALT",
                                                    e.get("reason", "")))
        else:
            detail = e.get("note") or e.get("reason") or ""
            lines.append("%d. [%s] %s%s" % (e["sequence"], e["stage"], e["event"],
                                            (" — " + detail) if detail else ""))
    lines.append("<!-- /run:%s -->" % run_id)
    block = "\n".join(lines)
    existing = out.read_text(encoding="utf-8") if out.exists() else ""
    marker = re.compile(r"<!-- run:%s -->.*?<!-- /run:%s -->" % (re.escape(run_id), re.escape(run_id)), re.S)
    if marker.search(existing):
        text, action = marker.sub(lambda _: block, existing), "replaced this run's section in"
    elif existing.strip():
        text, action = existing.rstrip("\n") + "\n\n---\n\n" + block, "appended this run to"
    else:
        text, action = "# Multi-Agent Execution Log\n\n" + block, "wrote"
    atomic_write(out, (text.rstrip("\n") + "\n").encode("utf-8"))
    print("%s %s (earlier content preserved)" % (action, out))
    return 0


def main(argv=None):
    p = argparse.ArgumentParser(description="Governed pipeline execution context (contracts.md §10)")
    p.add_argument("--orch-dir", default=str(DEFAULT_ORCH), help=argparse.SUPPRESS)
    p.add_argument("--repo-dir", default=str(DEFAULT_REPO), help=argparse.SUPPRESS)
    sub = p.add_subparsers(dest="cmd", required=True)

    s = sub.add_parser("init"); s.add_argument("--spec"); s.add_argument("--issue", type=int)
    s.add_argument("--reset", action="store_true"); s.add_argument("--adopt", action="store_true")
    s.set_defaults(fn=cmd_init)
    s = sub.add_parser("feature-start", help="worktree + branch for a FeatureSpec, then init there")
    s.add_argument("--spec"); s.add_argument("--issue", type=int)
    s.add_argument("--base"); s.add_argument("--no-fetch", action="store_true")
    s.set_defaults(fn=cmd_feature_start)
    s = sub.add_parser("hash"); s.add_argument("file"); s.set_defaults(fn=cmd_hash)
    s = sub.add_parser("record-plan"); s.add_argument("--kind", choices=["macro", "micro"], required=True)
    s.add_argument("--file", required=True); s.set_defaults(fn=cmd_record_plan)
    for name, fn in (("panel-start", cmd_panel_start), ("panel-record", cmd_panel_record),
                     ("panel-close", cmd_panel_close), ("panel-synthesis", cmd_panel_synthesis),
                     ("panel-arbitrate", cmd_panel_arbitrate), ("panel-reset", cmd_panel_reset)):
        s = sub.add_parser(name); s.add_argument("--phase", choices=PHASES, required=True)
        if name == "panel-record":
            s.add_argument("--report", action="append", required=True)
        if name in ("panel-synthesis", "panel-arbitrate"):
            s.add_argument("--file", required=True)
        if name == "panel-reset":
            s.add_argument("--reason", required=True); s.add_argument("--force", action="store_true")
        s.set_defaults(fn=fn)
    s = sub.add_parser("approve-macro"); s.add_argument("--delegated", action="store_true")
    s.add_argument("--panel", action="store_true")
    s.add_argument("--report"); s.add_argument("--spec"); s.set_defaults(fn=cmd_approve_macro)
    s = sub.add_parser("delegate-gate1", help="record the user's DELEGATE GATE 1 for this run")
    s.add_argument("--max-iterations", type=int, default=3); s.add_argument("--revoke", action="store_true")
    s.set_defaults(fn=cmd_delegate_gate1)
    s = sub.add_parser("gate"); s.add_argument("--n", type=int, choices=[1, 2, 3, 4, 5, 6], required=True)
    s.add_argument("--result", choices=["PASS", "HALT"], required=True)
    s.add_argument("--reason"); s.add_argument("--report", help="auditor report; required for Gate 4 PASS")
    s.set_defaults(fn=cmd_gate)
    s = sub.add_parser("qgs-gate", help="Gate 5: run build, tests, IEG and QGS, and record the verdict")
    s.add_argument("--test-project", action="append",
                   help="additional test project to run (repeatable); out-of-solution test projects "
                        "tracked in git are already discovered and run")
    s.set_defaults(fn=cmd_qgs_gate)
    s = sub.add_parser("verify-build"); s.add_argument("--project", action="append")
    s.set_defaults(fn=cmd_verify_build)
    s = sub.add_parser("advance"); s.add_argument("--to", required=True); s.add_argument("--reason")
    s.set_defaults(fn=cmd_advance)
    s = sub.add_parser("waves"); s.set_defaults(fn=cmd_waves)
    s = sub.add_parser("step-start"); s.add_argument("--n", type=int, required=True); s.set_defaults(fn=cmd_step_start)
    s = sub.add_parser("step"); s.add_argument("--n", type=int, required=True); s.add_argument("--note")
    s.add_argument("--allow-empty", action="store_true"); s.set_defaults(fn=cmd_step)
    s = sub.add_parser("step-abandon"); s.add_argument("--n", type=int, required=True)
    s.add_argument("--reason", required=True); s.set_defaults(fn=cmd_step_abandon)
    s = sub.add_parser("save-artifact"); s.add_argument("--name", required=True); s.add_argument("--file", required=True)
    s.set_defaults(fn=cmd_save_artifact)
    s = sub.add_parser("deliver"); s.add_argument("--body", required=True); s.add_argument("--title")
    s.add_argument("--dry-run", action="store_true"); s.set_defaults(fn=cmd_deliver)
    s = sub.add_parser("decision-add", help="record OPEN business decisions from a `## Business Decisions` table")
    s.add_argument("--file", required=True); s.add_argument("--source", required=True)
    s.set_defaults(fn=cmd_decision_add)
    s = sub.add_parser("decision-record", help="record the user's answer to a business decision")
    s.add_argument("--id", required=True); s.add_argument("--answer", required=True)
    s.add_argument("--amend", action="store_true"); s.set_defaults(fn=cmd_decision_record)
    s = sub.add_parser("decisions"); s.set_defaults(fn=cmd_decisions)
    s = sub.add_parser("reopen", help="reopen a delivered run while its PR is open")
    s.add_argument("--from-pr", action="store_true"); s.add_argument("--sync-base", action="store_true")
    s.add_argument("--reason"); s.set_defaults(fn=cmd_reopen)
    s = sub.add_parser("event"); s.add_argument("--name", required=True); s.add_argument("--note")
    s.set_defaults(fn=cmd_event)
    s = sub.add_parser("status"); s.set_defaults(fn=cmd_status)
    s = sub.add_parser("validate"); s.set_defaults(fn=cmd_validate)
    s = sub.add_parser("render-log"); s.add_argument("--out", default="docs/Claude/MultiAgent-ExecutionLog.md")
    s.add_argument("--force", action="store_true"); s.set_defaults(fn=cmd_render_log)

    args = p.parse_args(argv)
    store = Store(args.orch_dir, args.repo_dir)
    try:
        return args.fn(store, args)
    except Fail as exc:
        print("ERROR: %s" % exc, file=sys.stderr)
        return exc.code
    except (OSError, ValueError) as exc:
        print("ERROR: %s" % exc, file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
