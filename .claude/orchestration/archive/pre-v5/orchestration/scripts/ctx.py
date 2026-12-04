#!/usr/bin/env python3
"""Execution context tool for the governed multi-agent pipeline.

Implements `.claude/orchestration/contracts.md §10`. The orchestrator (the main
Claude session) calls this script instead of editing `context.json` by hand.
Agents under `.claude/agents/` never call it and never read `context.json`.

Python 3.8+, standard library only.

Usage (from the repository root):
    python3 .claude/orchestration/scripts/ctx.py status
    python3 .claude/orchestration/scripts/ctx.py init --spec path/to/FeatureSpec.json
    python3 .claude/orchestration/scripts/ctx.py record-plan --kind macro --file macro.md
    python3 .claude/orchestration/scripts/ctx.py approve-macro          # user wrote APPROVED MACRO PLAN
    python3 .claude/orchestration/scripts/ctx.py delegate-gate1 --max-iterations 3   # user wrote DELEGATE GATE 1
    python3 .claude/orchestration/scripts/ctx.py approve-macro --delegated --report approver.md --spec spec.json
    python3 .claude/orchestration/scripts/ctx.py record-plan --kind micro --file micro.md
    python3 .claude/orchestration/scripts/ctx.py gate --n 2 --result PASS --reason "..."
    python3 .claude/orchestration/scripts/ctx.py advance --to implementation
    python3 .claude/orchestration/scripts/ctx.py step --n 1
    python3 .claude/orchestration/scripts/ctx.py advance --to governance
    python3 .claude/orchestration/scripts/ctx.py gate --n 4 --result PASS --report audit-report.md
    python3 .claude/orchestration/scripts/ctx.py qgs-gate          # Gate 5: runs build, tests, IEG, QGS
    python3 .claude/orchestration/scripts/ctx.py advance --to done
    python3 .claude/orchestration/scripts/ctx.py render-log
    python3 .claude/orchestration/scripts/ctx.py validate

Exit codes: 0 ok, 1 validation problems, 2 contract/usage violation,
3 FeatureSpec drift (re-run init with --reset).
"""
import argparse
import datetime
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

SCHEMA = "execution-context/v4"
STAGES = ["macro", "macro_refinement", "micro", "implementation", "governance", "done"]

# Legal stage transitions (contracts.md §10.4).
TRANSITIONS = {
    "macro": {"macro_refinement"},
    "macro_refinement": {"micro"},
    "micro": {"implementation", "macro_refinement"},
    "implementation": {"governance", "micro", "macro_refinement"},
    "governance": {"micro", "done", "macro_refinement"},
    "done": set(),
}

SCRIPT_DIR = Path(__file__).resolve().parent
DEFAULT_ORCH = SCRIPT_DIR.parent
DEFAULT_REPO = DEFAULT_ORCH.parent.parent


class Fail(Exception):
    def __init__(self, message, code=2):
        super().__init__(message)
        self.code = code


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
    with open(path, encoding="utf-8-sig") as fh:
        return json.load(fh, object_pairs_hook=_no_duplicate_keys)


def now():
    return datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="microseconds").replace("+00:00", "Z")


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
        if not isinstance(ctx, dict) or ctx.get("schema") != SCHEMA:
            raise Fail("context.json is not %s; restore it or run `init --reset`" % SCHEMA)
        return ctx

    def save(self, ctx):
        ctx["lastUpdated"] = now()
        text = json.dumps(ctx, indent=2, sort_keys=True, ensure_ascii=False) + "\n"
        atomic_write(self.ctx_path, text.encode("utf-8"))

    def run_dir(self, ctx):
        return self.orch / "runs" / ctx["feature"]["id"]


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


RESERVED_EVENTS = {"gate1_delegated", "gate1_delegation_revoked", "context_initialized", "feature_spec_adopted", "stage_changed", "approval_revoked",
                   "macro_plan_recorded", "micro_plan_recorded", "step_completed", "context_migrated"}
GATE_EVENT = re.compile(r"^gate_[1-5]$")


def planned_steps(store, ctx):
    """Number of steps in the recorded Micro Plan (1 if it has no `## Execution Steps`)."""
    path = ctx["microPlan"].get("path")
    if not path or not (store.repo / path).exists():
        raise Fail("the recorded Micro Plan file is missing; re-plan with `advance --to micro` "
                   "and `record-plan --kind micro`")
    text = (store.repo / path).read_text(encoding="utf-8")
    m = re.search(r"^## Execution Steps[^\n]*\n(.*?)(?=^## |\Z)", text, re.M | re.S)
    if not m:
        return 1
    steps = sorted({int(c.group(1)) for c in re.finditer(r"^\|\s*(\d+)\s*\|", m.group(1), re.M)})
    if not steps or steps != list(range(1, len(steps) + 1)):
        raise Fail("`## Execution Steps` must number steps 1..N without gaps (found %s)" % steps)
    return len(steps)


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
        "microPlan": {"version": 0, "hash": None, "path": None, "parentMacroHash": None},
        "progress": {"lastCompletedStep": 0},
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


# ---------------------------------------------------------------- commands

def cmd_init(store, args):
    spec = load_json(args.spec)
    validate_spec(spec)
    fid = "feat-" + sha256(spec["id"].encode("utf-8"))[:12]
    spec_hash = sha256(canonical_json(spec))
    ctx = store.load(required=False)

    if ctx is not None and ctx["feature"].get("specId") is None and args.adopt:
        ctx["feature"].update({"id": fid, "specId": spec["id"], "name": spec["title"], "specHash": spec_hash})
        append(ctx, "feature_spec_adopted", hash=spec_hash)
        store.save(ctx)
        print("adopted FeatureSpec %s into legacy context (stage=%s)" % (fid, ctx["stage"]))
        return 0

    if ctx is not None and ctx["feature"].get("specHash") == spec_hash:
        print("context already initialized for %s (stage=%s)" % (fid, ctx["stage"]))
        return 0

    if ctx is not None and not args.reset:
        raise Fail("FeatureSpecDrift: the FeatureSpec differs from the one in context.json "
                   "(stored %s, given %s). Re-run with --reset to archive the old context "
                   "and start Stage 1 again." % (ctx["feature"].get("specHash"), spec_hash), code=3)

    if ctx is not None:
        stamp = datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%dT%H%M%SZ")
        archive = store.orch / "archive" / ("context-%s-%s.json" % (ctx["feature"].get("id"), stamp))
        atomic_write(archive, store.ctx_path.read_bytes())
        print("archived previous context -> %s" % archive)

    ctx = new_context(spec, fid, spec_hash)
    store.save(ctx)
    print("initialized %s (stage=macro)" % fid)
    return 0


def cmd_hash(store, args):
    print(sha256(canonical_text(Path(args.file).read_text(encoding="utf-8-sig"))))
    return 0


def cmd_record_plan(store, args):
    ctx = store.load()
    body = canonical_text(Path(args.file).read_text(encoding="utf-8-sig"))
    h = sha256(body)
    macro, micro = ctx["macroPlan"], ctx["microPlan"]

    if args.kind == "macro":
        if ctx["stage"] == "done":
            raise Fail("feature is done; new work needs a new FeatureSpec (init --reset)")
        if h == macro["hash"]:
            print("macro plan unchanged (v%d)" % macro["version"])
            return 0
        macro["version"] += 1
        dest = store.run_dir(ctx) / ("macro-plan-v%d.md" % macro["version"])
        atomic_write(dest, body)
        macro["hash"], macro["path"] = h, dest.relative_to(store.repo).as_posix()
        if macro["approved"]:
            macro.update({"approved": False, "approvedHash": None, "approvedAt": None})
            append(ctx, "approval_revoked", reason="macro plan changed after approval")
        clear_gates(ctx, [1, 2, 3, 4, 5])
        set_stage(ctx, "macro_refinement", "macro plan v%d recorded" % macro["version"])
        append(ctx, "macro_plan_recorded", hash=h, version=macro["version"])
    else:
        if not (macro["approved"] and macro["approvedHash"] == macro["hash"]):
            raise Fail("Gate 1 not passed for the current macro plan; cannot record a micro plan")
        if ctx["stage"] == "governance":
            set_stage(ctx, "micro", "remediation: new micro plan")
        if ctx["stage"] != "micro":
            raise Fail("micro plans can only be recorded in stage micro (now %s)" % ctx["stage"])
        if h == micro["hash"] and micro["parentMacroHash"] == macro["hash"]:
            print("micro plan unchanged (v%d)" % micro["version"])
            return 0
        micro["version"] += 1
        dest = store.run_dir(ctx) / ("micro-plan-v%d.md" % micro["version"])
        atomic_write(dest, body)
        micro.update({"hash": h, "path": dest.relative_to(store.repo).as_posix(),
                      "parentMacroHash": macro["hash"]})
        ctx["progress"]["lastCompletedStep"] = 0
        clear_gates(ctx, [2, 3, 4, 5])
        append(ctx, "micro_plan_recorded", hash=h, version=micro["version"])

    store.save(ctx)
    print("%s plan v%d recorded: %s" % (args.kind, (macro if args.kind == "macro" else micro)["version"], h))
    return 0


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


def approver_verdict(text, plan_hash):
    quoted, _ = _section_first_line(text, r"^## Plan Hash")
    if quoted != plan_hash:
        raise Fail("ESCALATE: approver report is for plan hash %r, the recorded Macro Plan is %s" % (quoted, plan_hash))
    verdict, _ = _section_first_line(text, r"^## Verdict")
    if verdict != "APPROVE":
        raise Fail("ESCALATE: macro-approver verdict is %r, not APPROVE" % verdict)
    level, _ = _section_first_line(text, r"^## Change Level")
    if level not in APPROVER_LEVELS:
        raise Fail("ESCALATE: change level %r is above L1; Gate 1 needs the user" % level)
    _, rules = _section_first_line(text, r"^## Cardinal Rule Review")
    if not rules.strip():
        raise Fail("ESCALATE: approver report has no Cardinal Rule Review section")
    if re.search(r"\b(AT_RISK|VIOLATION)\b", rules):
        raise Fail("ESCALATE: a cardinal rule is AT_RISK or VIOLATION; Gate 1 needs the user")
    return level


def cmd_approve_macro(store, args):
    ctx = store.load()
    macro = ctx["macroPlan"]
    if ctx["stage"] != "macro_refinement" or not macro["hash"]:
        raise Fail("approve-macro needs a recorded macro plan in stage macro_refinement (now %s)" % ctx["stage"])
    entry_extra, reason = {}, "literal APPROVED MACRO PLAN received"
    if args.delegated:
        grant = (ctx.get("delegation") or {}).get("gate1")
        if not grant:
            raise Fail("no Gate 1 delegation recorded; the user must write DELEGATE GATE 1 first")
        used = macro["version"] - grant["baseVersion"]
        if used > grant["maxIterations"]:
            raise Fail("ESCALATE: %d reviewer iterations used, limit is %d" % (used, grant["maxIterations"]))
        if not args.report or not args.spec:
            raise Fail("delegated approval needs --report <macro-approver output> and --spec <FeatureSpec>")
        spec = load_json(args.spec)
        if sha256(canonical_json(spec)) != ctx["feature"].get("specHash"):
            raise Fail("the given FeatureSpec is not the one this run was initialised with")
        if (spec.get("constraints") or {}).get("public_surface_delta") != "none":
            raise Fail("ESCALATE: public_surface_delta is not 'none'; Gate 1 needs the user")
        body = canonical_text(Path(args.report).read_text(encoding="utf-8-sig"))
        level = approver_verdict(body.decode("utf-8"), macro["hash"])
        dest = store.run_dir(ctx) / ("gate-1-approval-%d.md" % (len(ctx.get("history", [])) + 1))
        atomic_write(dest, body)
        entry_extra = {"approvedBy": "agent:macro-approver", "changeLevel": level,
                       "reportPath": dest.relative_to(store.repo).as_posix(), "reportHash": sha256(body)}
        reason = "delegated: macro-approver APPROVE (%s, iteration %d of %d)" % (level, used, grant["maxIterations"])
    elif args.report or args.spec:
        raise Fail("--report/--spec are only used with --delegated")
    macro.update({"approved": True, "approvedHash": macro["hash"], "approvedAt": now()})
    seq = append(ctx, "gate_1", result="PASS", reason=reason, hash=macro["hash"], report=entry_extra.get("reportPath"))
    ctx.setdefault("gates", {})["1"] = dict({"result": "PASS", "planHash": macro["hash"], "sequence": seq,
                                             "reason": reason, "approvedBy": "user"}, **entry_extra)
    set_stage(ctx, "micro", "Gate 1 passed")
    store.save(ctx)
    print("Gate 1 PASS bound to macro plan v%d (%s) — %s" % (macro["version"], macro["hash"], reason))
    return 0


def _section_first_line(text, heading_regex):
    m = re.search(heading_regex + r"[^\n]*\n(.*?)(?=^#{1,6} |\Z)", text, re.M | re.S)
    if not m:
        return None, ""
    for line in m.group(1).splitlines():
        line = line.strip().lstrip("-* ").strip("`* ")
        if line:
            return line.split()[0], m.group(1)
    return None, m.group(1)


def report_verdict(n, text):
    """Verdict read from the agent report itself (contracts §6 / §7)."""
    if n == 4:
        verdict, _ = _section_first_line(text, r"^## Final Decision")
        if verdict not in ("APPROVE", "CONDITIONAL_APPROVE"):
            raise Fail("Gate 4 cannot PASS: the report's Final Decision is %r" % verdict)
        if verdict == "CONDITIONAL_APPROVE":
            _, actions = _section_first_line(text, r"^## Required Actions")
            if not actions.strip() or re.search(r"status:\s*OPEN", actions):
                raise Fail("Gate 4 cannot PASS: CONDITIONAL_APPROVE with Required Actions not all DONE")
        return verdict
    verdict, _ = _section_first_line(text, r"^#{2,4}\s*(?:\d+\.\s*)?Final Recommendation")
    if verdict != "READY":
        raise Fail("Gate 5 cannot PASS: the report's Final Recommendation is %r" % verdict)
    return verdict


def cmd_gate(store, args):
    ctx = store.load()
    n = args.n
    if n == 1 and args.result == "PASS":
        raise Fail("use `approve-macro` to record a Gate 1 PASS")
    allowed = {1: "macro_refinement", 2: "micro", 3: "micro", 4: "governance", 5: "governance"}
    if ctx["stage"] != allowed[n]:
        raise Fail("Gate %d is evaluated in stage %s (now %s)" % (n, allowed[n], ctx["stage"]))
    if n == 5 and args.result == "PASS":
        raise Fail("Gate 5 PASS can only be recorded by `qgs-gate`, which runs the real checks")
    plan_hash = ctx["macroPlan"]["hash"] if n == 1 else ctx["microPlan"]["hash"]
    if not plan_hash:
        raise Fail("Gate %d needs a recorded plan; none is recorded" % n)
    report_path = report_hash = None
    if args.result == "PASS" and n == 4:
        if not args.report:
            raise Fail("Gate 4 PASS needs --report <file> with the auditor output")
        body = canonical_text(Path(args.report).read_text(encoding="utf-8-sig"))
        verdict = report_verdict(n, body.decode("utf-8"))
        args.reason = args.reason or verdict
        report_hash = sha256(body)
        dest = store.run_dir(ctx) / ("gate-%d-report-%d.md" % (n, len(ctx.get("history", [])) + 1))
        atomic_write(dest, body)
        report_path = dest.relative_to(store.repo).as_posix()
    if not args.reason:
        raise Fail("--reason is required")
    seq = append(ctx, "gate_%d" % n, result=args.result, reason=args.reason, hash=plan_hash, report=report_path)
    entry = {"result": args.result, "planHash": plan_hash, "sequence": seq, "reason": args.reason}
    if report_path:
        entry.update({"reportPath": report_path, "reportHash": report_hash})
    ctx.setdefault("gates", {})[str(n)] = entry
    store.save(ctx)
    print("Gate %d: %s — %s" % (n, args.result, args.reason))
    return 0


# Gate 5: real checks (build, tests, IEG, QGS). Order matters; stop at the first failure.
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
    sys.stderr.write("[qgs-gate] $ %s\n" % " ".join(cmd))
    if log_path:
        sys.stderr.write("[qgs-gate]   log: %s\n" % log_path)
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
        output += "\n[qgs-gate] killed after %d s (step timeout)\n" % timeout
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
                sys.stderr.write("[qgs-gate] $ %s\n" % " ".join(cmd))
                steps.append(("qgs", cmd, code, errout))
                gate_json = stdout
                if code == TIMEOUT:
                    verdict, reason = "BLOCK", "qgs timed out after %d min" % (GATE5_TIMEOUTS["qgs"] // 60)
                else:
                    verdict, reason = qgs_verdict(code, stdout)
    finally:
        shutil.rmtree(str(work), ignore_errors=True)

    lines = ["# Gate 5 run", "", "- verdict: %s" % verdict, "- reason: %s" % reason,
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
    report_path, report_hash = (out_dir / "summary.md").relative_to(repo).as_posix(), sha256(summary)
    if gate_json:
        atomic_write(out_dir / "gate.json", canonical_text(gate_json))

    result = "PASS" if verdict == "READY" else "HALT"
    reason = "%s — %s" % (verdict, reason)
    seq = append(ctx, "gate_5", result=result, reason=reason, hash=micro, report=report_path)
    ctx.setdefault("gates", {})["5"] = {"result": result, "planHash": micro, "sequence": seq,
                                       "reason": reason, "reportPath": report_path, "reportHash": report_hash}
    store.save(ctx)
    print("Gate 5: %s — %s" % (result, reason))
    print("details: %s" % report_path)
    return 0 if result == "PASS" else 1


def cmd_advance(store, args):
    ctx = store.load()
    to, macro, micro = args.to, ctx["macroPlan"], ctx["microPlan"]
    if to == "implementation":
        if not (macro["approved"] and macro["approvedHash"] == macro["hash"]):
            raise Fail("Gate 1 approval does not match the current macro plan")
        if micro["parentMacroHash"] != macro["hash"]:
            raise Fail("micro plan is not bound to the approved macro plan")
        for n in (2, 3):
            if not gate_ok(ctx, n, micro["hash"]):
                raise Fail("Gate %d has no PASS for the current micro plan" % n)
    elif to == "governance":
        total = planned_steps(store, ctx)
        if ctx["progress"]["lastCompletedStep"] != total:
            raise Fail("Micro Plan has %d step(s); %d completed" % (total, ctx["progress"]["lastCompletedStep"]))
        clear_gates(ctx, [4, 5])
    elif to == "done":
        for n in (4, 5):
            if not gate_ok(ctx, n, micro["hash"]):
                raise Fail("Gate %d has no PASS in this governance run" % n)
    elif to == "micro":
        clear_gates(ctx, [2, 3, 4, 5])
        ctx["progress"]["lastCompletedStep"] = 0
    else:
        raise Fail("advance supports: micro (remediation), implementation, governance, done")
    set_stage(ctx, to, args.reason or "advance")
    store.save(ctx)
    print("stage -> %s" % to)
    return 0


def cmd_step(store, args):
    ctx = store.load()
    if ctx["stage"] != "implementation":
        raise Fail("steps are recorded in stage implementation (now %s)" % ctx["stage"])
    expected = ctx["progress"]["lastCompletedStep"] + 1
    total = planned_steps(store, ctx)
    if args.n > total:
        raise Fail("Micro Plan has only %d step(s)" % total)
    if args.n != expected:
        raise Fail("next step must be %d (got %d)" % (expected, args.n))
    ctx["progress"]["lastCompletedStep"] = args.n
    append(ctx, "step_completed", step=args.n, note=args.note)
    store.save(ctx)
    print("step %d completed" % args.n)
    return 0


def cmd_event(store, args):
    if args.name in RESERVED_EVENTS or args.name.startswith("gate_"):
        raise Fail("event name %r is reserved; use the dedicated command" % args.name)
    ctx = store.load()
    append(ctx, args.name, note=args.note)
    store.save(ctx)
    return 0


NEXT = {
    "macro": "Run pipeline-architect, then macro-planner; `record-plan --kind macro`; HALT at Gate 1.",
    "macro_refinement": "If the user's message contains the literal APPROVED MACRO PLAN (not quoted): "
                        "`approve-macro`. Otherwise run macro-reviewer with the feedback, `record-plan --kind macro`, HALT.",
    "micro": "Run micro-planner; `record-plan --kind micro`; evaluate Gates 2 and 3 with `gate`; "
             "`advance --to implementation`.",
    "implementation": "Run implementer, then tester (per step if the Micro Plan has steps); `step --n X` "
                      "after each step; then `advance --to governance`.",
    "governance": "Run auditor -> `gate --n 4`; if PASS run `qgs-gate` (Gate 5); "
                  "then `advance --to done`, or `advance --to micro` for remediation.",
    "done": "Nothing to do. Write the output files (`render-log`). New work needs a new FeatureSpec (`init --reset`).",
}


def cmd_status(store, args):
    ctx = store.load(required=False)
    if ctx is None:
        print("no context.json — run `init --spec <FeatureSpec.json>`")
        return 0
    m, u = ctx["macroPlan"], ctx["microPlan"]
    print("feature   : %s (%s)" % (ctx["feature"].get("name"), ctx["feature"].get("id")))
    print("stage     : %s" % ctx["stage"])
    print("macro plan: v%s approved=%s hash=%s" % (m["version"], m["approved"] and m["approvedHash"] == m["hash"], m["hash"]))
    print("micro plan: v%s" % u["version"])
    print("last step : %s" % ctx["progress"]["lastCompletedStep"])
    gates = ", ".join("G%s=%s" % (k, v["result"]) for k, v in sorted(ctx.get("gates", {}).items())) or "none"
    print("gates     : %s" % gates)
    print("next      : %s" % NEXT[ctx["stage"]])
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
    if ctx["stage"] in ("implementation", "governance", "done") and u["parentMacroHash"] != m["hash"]:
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
    if ctx["stage"] in ("implementation", "governance", "done") and not u["hash"]:
        found.append("stage %s requires a recorded Micro Plan (microPlan.hash is null)" % ctx["stage"])
    if ctx["stage"] in ("micro", "implementation", "governance", "done") and not m["approved"]:
        found.append("stage %s requires an approved macro plan" % ctx["stage"])
    return found


def cmd_validate(store, args):
    ctx = store.load()
    found = problems_of(store, ctx)
    if found:
        for p in found:
            print("PROBLEM: " + p)
        return 1
    print("OK")
    return 0


def cmd_render_log(store, args):
    ctx = store.load()
    if ctx["stage"] != "done" and not args.force:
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

    s = sub.add_parser("init"); s.add_argument("--spec", required=True)
    s.add_argument("--reset", action="store_true"); s.add_argument("--adopt", action="store_true")
    s.set_defaults(fn=cmd_init)
    s = sub.add_parser("hash"); s.add_argument("file"); s.set_defaults(fn=cmd_hash)
    s = sub.add_parser("record-plan"); s.add_argument("--kind", choices=["macro", "micro"], required=True)
    s.add_argument("--file", required=True); s.set_defaults(fn=cmd_record_plan)
    s = sub.add_parser("approve-macro"); s.add_argument("--delegated", action="store_true")
    s.add_argument("--report"); s.add_argument("--spec"); s.set_defaults(fn=cmd_approve_macro)
    s = sub.add_parser("delegate-gate1", help="record the user's DELEGATE GATE 1 for this run")
    s.add_argument("--max-iterations", type=int, default=3); s.add_argument("--revoke", action="store_true")
    s.set_defaults(fn=cmd_delegate_gate1)
    s = sub.add_parser("gate"); s.add_argument("--n", type=int, choices=[1, 2, 3, 4, 5], required=True)
    s.add_argument("--result", choices=["PASS", "HALT"], required=True)
    s.add_argument("--reason"); s.add_argument("--report", help="agent report; required for Gate 4/5 PASS")
    s.set_defaults(fn=cmd_gate)
    s = sub.add_parser("qgs-gate", help="Gate 5: run build, tests, IEG and QGS, and record the verdict")
    s.add_argument("--test-project", action="append",
                   help="additional test project to run (repeatable); out-of-solution test projects "
                        "tracked in git are already discovered and run")
    s.set_defaults(fn=cmd_qgs_gate)
    s = sub.add_parser("advance"); s.add_argument("--to", required=True); s.add_argument("--reason")
    s.set_defaults(fn=cmd_advance)
    s = sub.add_parser("step"); s.add_argument("--n", type=int, required=True); s.add_argument("--note")
    s.set_defaults(fn=cmd_step)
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
