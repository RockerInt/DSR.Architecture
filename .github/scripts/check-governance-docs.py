#!/usr/bin/env python3
"""Governance-docs check (FS-CLOSE-HYGIENE, criteria e1-e3).

Offline, read-only, Python 3 standard library only. Reads the governance
documents of the repository and runs four checks with stable ids:

  interim-rule  the interim-failure rule is stated in six documents and agrees
  ctx-cli       every `ctx.py <subcommand>` and `--flag` exists in ctx.py --help
  agent-names   agent names in SKILL.md, pipeline.md and contracts.md section 8
                exist as `name:` front-matter of .claude/agents/*.md
  repo-paths    every backticked repository path exists (placeholders skipped,
                RUNTIME_PATHS allowed)

Known findings in documents outside the six interim-rule documents are listed
in governance-docs-exceptions.txt (one line per distinct finding, matched
without line numbers). A stale line or an unknown backlog id fails the run.

Usage:
  check-governance-docs.py [--root DIR] [--exceptions FILE] [--backlog FILE]
  check-governance-docs.py --self-test [--fixtures FILE]

Exit codes: 0 all checks pass, 1 at least one finding, 2 usage or I/O error.
Output per finding: <file>:<line>: <check id>: <message>

ctx-cli only ever runs `ctx.py --help` and `ctx.py <subcommand> --help`.
"""
from __future__ import annotations

import argparse
import glob
import json
import os
import re
import subprocess
import sys
import tempfile
from typing import Callable, Dict, Iterable, List, Optional, Set, Tuple

CHECK_INTERIM = "interim-rule"
CHECK_CTX = "ctx-cli"
CHECK_AGENTS = "agent-names"
CHECK_PATHS = "repo-paths"
CHECK_EXCEPTIONS = "exceptions"
CHECK_IDS = (CHECK_INTERIM, CHECK_CTX, CHECK_AGENTS, CHECK_PATHS)

SECTION = "## Expected Interim Failures"
STEPS_SECTION = "## Execution Steps"
TESTER_LIST = "Interim failures (listed)"

CTX_SCRIPT = ".claude/orchestration/scripts/ctx.py"
CONTRACTS = ".claude/orchestration/contracts.md"
STAGE_GATES = ".claude/orchestration/stage-gates.md"
PIPELINE = ".claude/orchestration/pipeline.md"
SKILL = ".claude/skills/multi-agent-governed-execution/SKILL.md"
MICRO_PLANNER = ".claude/agents/micro-planner.md"
TESTER = ".claude/agents/tester.md"
SIX_DOCS = (CONTRACTS, STAGE_GATES, PIPELINE, SKILL, MICRO_PLANNER, TESTER)

PATH_PREFIXES = (".claude/", ".github/", "docs/", "src/", "tests/")
PLACEHOLDER_CHARS = "<>{}*"
# Paths the governed pipeline creates at run time and that are kept out of git on
# purpose (.gitignore). repo-paths accepts exactly these, with their reason; the list
# is explicit, not read from .gitignore. Not findings, so they are not exceptions.
RUNTIME_PATHS = {
    ".claude/orchestration/context.json":
        "execution state written by ctx.py on every run; never committed (contracts.md §10.1)",
    ".claude/orchestration/runs/":
        "per-feature run artifacts written by ctx.py; never committed (contracts.md §10.3)",
}
HELP_TIMEOUT_SECONDS = 60

Finding = Tuple[str, int, str, str, str]  # file, line, check id, message, key text
HelpSource = Callable[[Tuple[str, ...]], Optional[str]]


class UsageError(Exception):
    """Usage or I/O problem (exit code 2)."""


# --------------------------------------------------------------------------
# Document set (e1)
# --------------------------------------------------------------------------
def document_set(root: str) -> List[str]:
    """Repo-relative paths: CLAUDE.md, tests/CLAUDE.md, orchestration/*.md
    (top level only), skills/**/SKILL.md, agents/*.md."""
    found: Set[str] = set()
    for rel in ("CLAUDE.md", "tests/CLAUDE.md"):
        if os.path.isfile(os.path.join(root, rel)):
            found.add(rel)
    for pattern in (
        ".claude/orchestration/*.md",
        ".claude/skills/**/SKILL.md",
        ".claude/agents/*.md",
    ):
        for hit in glob.glob(os.path.join(root, pattern), recursive=True):
            if os.path.isfile(hit):
                found.add(os.path.relpath(hit, root).replace(os.sep, "/"))
    return sorted(found)


def read_text(root: str, rel: str) -> str:
    try:
        with open(os.path.join(root, rel), encoding="utf-8") as handle:
            return handle.read()
    except (OSError, UnicodeDecodeError) as exc:
        raise UsageError("cannot read %s: %s" % (rel, exc))


# --------------------------------------------------------------------------
# Markdown helpers
# --------------------------------------------------------------------------
FENCE_RE = re.compile(r"^\s*(```|~~~)")


def split_lines(text: str) -> List[Tuple[int, str, bool]]:
    """(line number, text, in_fence) for each line. Fence marker lines count as in a fence."""
    result: List[Tuple[int, str, bool]] = []
    in_fence = False
    for number, line in enumerate(text.split("\n"), start=1):
        if FENCE_RE.match(line):
            result.append((number, line, True))
            in_fence = not in_fence
            continue
        result.append((number, line, in_fence))
    return result


def inline_spans(line: str) -> List[str]:
    return re.findall(r"`([^`\n]+)`", line)


# --------------------------------------------------------------------------
# Check 1: interim-rule
# --------------------------------------------------------------------------
OPS = {"<": "<", ">": ">", "<=": "<=", ">=": ">=", "≤": "<=", "≥": ">="}
FLIP = {"<": ">", ">": "<", "<=": ">=", ">=": "<="}
REL_RE = re.compile(
    r"\b(resolved_by_step|step)\s*(<=|>=|<|>|≤|≥)\s*(resolved_by_step|step)\b"
)
WINDOW_RE = re.compile(
    r"\bstep\s*(<=|<|≤)\s*X\s*(<=|<|≤)\s*resolved_by_step\b"
)
HEADER_RE = re.compile(r"^\s*\|([^|]*\|)+\s*$")
PRECONDITION_WORDS = re.compile(r"\b(only|absent|without|no)\b", re.IGNORECASE)


def line_of(text: str, offset: int) -> int:
    return text.count("\n", 0, offset) + 1


def interim_findings(root: str, docs: Set[str]) -> List[Finding]:
    findings: List[Finding] = []

    def add(rel: str, line: int, message: str) -> None:
        findings.append((rel, line, CHECK_INTERIM, message, ""))

    for rel in SIX_DOCS:
        if rel not in docs:
            add(rel, 1, "required document is missing")
            continue
        raw = read_text(root, rel)
        text = raw.replace("`", "")  # offsets and line numbers are preserved per line
        raw_lines = raw.split("\n")

        def has(pattern: str) -> bool:
            return re.search(pattern, text) is not None

        if SECTION not in text:
            add(rel, 1, "does not name '%s'" % SECTION)

        # Relations must be the canonical ones in every document.
        for match in REL_RE.finditer(text):
            left, op, right = match.group(1), OPS[match.group(2)], match.group(3)
            if left == right:
                continue
            if left == "step":
                op = FLIP[op]
            if op != ">":
                add(
                    rel,
                    line_of(text, match.start()),
                    "states '%s' but the rule is resolved_by_step > step" % match.group(0),
                )
        for match in WINDOW_RE.finditer(text):
            first, second = OPS[match.group(1)], OPS[match.group(2)]
            if (first, second) != ("<=", "<"):
                add(
                    rel,
                    line_of(text, match.start()),
                    "states '%s' but the halt window is step <= X < resolved_by_step" % match.group(0),
                )
        # Table headers that carry the new columns must match exactly.
        for number, line in enumerate(text.split("\n"), start=1):
            if "resolved_by_step" in line and HEADER_RE.match(line):
                cells = [cell.strip() for cell in line.strip().strip("|").split("|")]
                if cells != ["step", "check", "resolved_by_step"] and "check" in cells:
                    add(rel, number, "table columns must be step | check | resolved_by_step, found: %s" % " | ".join(cells))

        needs_relation = rel in (CONTRACTS, STAGE_GATES, MICRO_PLANNER)
        needs_window = rel in (PIPELINE, SKILL)
        if needs_relation and not has(r"\bresolved_by_step\s*>\s*step\b"):
            add(rel, 1, "does not state resolved_by_step > step")
        if needs_window and not WINDOW_RE.search(text):
            add(rel, 1, "does not state the halt window step <= X < resolved_by_step")
        if rel == CONTRACTS and not has(r"\|\s*step\s*\|\s*check\s*\|\s*resolved_by_step\s*\|"):
            add(rel, 1, "does not define the columns step | check | resolved_by_step")
        if rel in (CONTRACTS, STAGE_GATES, MICRO_PLANNER):
            if not _states_precondition(raw_lines):
                add(rel, 1, "does not state that %s requires %s" % (SECTION, STEPS_SECTION))
        if rel == TESTER:
            if TESTER_LIST not in text:
                add(rel, 1, "does not name the list '%s'" % TESTER_LIST)
            if "resolved_by_step" not in text:
                add(rel, 1, "does not require the tester to report resolved_by_step")
        if rel == PIPELINE and TESTER_LIST not in text:
            add(rel, 1, "does not name the list '%s'" % TESTER_LIST)
    return findings


def _states_precondition(lines: List[str]) -> bool:
    for line in lines:
        flat = line.replace("`", "")
        if STEPS_SECTION in flat and PRECONDITION_WORDS.search(flat):
            return True
    return False


# --------------------------------------------------------------------------
# Check 2: ctx-cli
# --------------------------------------------------------------------------
SUBCOMMAND_RE = re.compile(r"\bctx\.py\s+([a-z][a-z0-9-]*)\b([^`\n]*)")
FLAG_RE = re.compile(r"(?<![\w-])(--[a-z][a-z0-9-]*)")


def subprocess_help_source(root: str) -> HelpSource:
    script = os.path.join(root, CTX_SCRIPT)

    def run(args: Tuple[str, ...]) -> Optional[str]:
        if args and args[-1] != "--help":
            raise UsageError("refusing to run ctx.py with arguments other than --help")
        if not os.path.isfile(script):
            raise UsageError("ctx.py not found at %s" % CTX_SCRIPT)
        env = dict(os.environ, PYTHONDONTWRITEBYTECODE="1")
        try:
            done = subprocess.run(
                [sys.executable, "-B", script] + list(args),
                cwd=root,
                env=env,
                stdout=subprocess.PIPE,
                stderr=subprocess.PIPE,
                timeout=HELP_TIMEOUT_SECONDS,
                check=False,
            )
        except (OSError, subprocess.SubprocessError) as exc:
            raise UsageError("cannot run ctx.py %s: %s" % (" ".join(args), exc))
        if done.returncode != 0:
            return None
        return done.stdout.decode("utf-8", "replace")

    return run


def parse_subcommands(help_text: str) -> Set[str]:
    match = re.search(r"\{([a-z0-9,-]+)\}", help_text)
    if not match:
        return set()
    return set(match.group(1).split(","))


def ctx_references(text: str) -> List[Tuple[int, str, List[str]]]:
    """(line, subcommand, flags written next to it) from inline code and fenced blocks."""
    refs: List[Tuple[int, str, List[str]]] = []
    for number, line, in_fence in split_lines(text):
        segments = [line] if in_fence else inline_spans(line)
        for segment in segments:
            for match in SUBCOMMAND_RE.finditer(segment):
                refs.append((number, match.group(1), FLAG_RE.findall(match.group(2))))
    return refs


def ctx_findings(root: str, docs: Iterable[str], help_source: HelpSource) -> List[Finding]:
    findings: List[Finding] = []
    references: List[Tuple[str, int, str, List[str]]] = []
    for rel in docs:
        for number, sub, flags in ctx_references(read_text(root, rel)):
            references.append((rel, number, sub, flags))
    if not references:
        return findings
    top = help_source(("--help",))
    if top is None:
        raise UsageError("ctx.py --help failed")
    known = parse_subcommands(top)
    sub_help: Dict[str, Optional[str]] = {}
    for rel, number, sub, flags in references:
        if sub not in known:
            findings.append((rel, number, CHECK_CTX, "ctx.py has no subcommand '%s'" % sub, "ctx.py " + sub))
            continue
        if not flags:
            continue
        if sub not in sub_help:
            sub_help[sub] = help_source((sub, "--help"))
        text = sub_help[sub]
        if text is None:
            raise UsageError("ctx.py %s --help failed" % sub)
        available = set(FLAG_RE.findall(text))
        for flag in flags:
            if flag not in available:
                findings.append(
                    (rel, number, CHECK_CTX, "ctx.py %s has no flag '%s'" % (sub, flag), "ctx.py %s %s" % (sub, flag))
                )
    return findings


# --------------------------------------------------------------------------
# Check 3: agent-names
# --------------------------------------------------------------------------
NAME_FRONT_RE = re.compile(r"^name:\s*([A-Za-z0-9_.-]+)\s*$", re.MULTILINE)
AGENT_TOKEN_RE = re.compile(r"^[a-z]+(-[a-z]+)*$")
ROLE_SUFFIXES = ("er", "or")
NON_AGENT_WORDS = {
    "new", "modify", "delete", "unit", "integration", "conformance", "fuzz", "property",
    "high", "medium", "low", "none", "macro", "micro", "implementation", "governance",
    "done", "stage", "status", "other", "user", "number", "order", "after", "before",
    "answer", "owner", "helper", "manager", "operator", "iterator", "parser", "reader",
    "writer", "hasher", "counter", "filter", "buffer", "marker", "layer", "folder",
    "header", "member", "number", "parameter", "versioner", "never",
}


def agent_names(root: str, docs: Set[str]) -> Set[str]:
    names: Set[str] = set()
    for rel in docs:
        if not (rel.startswith(".claude/agents/") and rel.endswith(".md")):
            continue
        text = read_text(root, rel)
        head = text.split("\n---", 2)[0] if text.startswith("---") else ""
        match = NAME_FRONT_RE.search(head)
        if match:
            names.add(match.group(1))
    return names


def skill_names(root: str, docs: Set[str]) -> Set[str]:
    return {rel.split("/")[2] for rel in docs if rel.startswith(".claude/skills/") and rel.endswith("/SKILL.md")}


def contracts_section_8(text: str) -> Tuple[int, int]:
    """(first line, last line) of the '## 8.' section, or (0, 0)."""
    start = end = 0
    for number, line in enumerate(text.split("\n"), start=1):
        if re.match(r"^## 8\.", line):
            start = number
        elif start and not end and re.match(r"^## ", line):
            end = number - 1
    if start and not end:
        end = len(text.split("\n"))
    return start, end


def agent_findings(
    root: str, docs: Set[str], ctx_subcommands: Set[str]
) -> List[Finding]:
    findings: List[Finding] = []
    known = agent_names(root, docs)
    skills = skill_names(root, docs)
    for rel in (SKILL, PIPELINE, CONTRACTS):
        if rel not in docs:
            continue
        text = read_text(root, rel)
        first, last = 1, len(text.split("\n"))
        if rel == CONTRACTS:
            first, last = contracts_section_8(text)
            if not first:
                continue
        for number, line, in_fence in split_lines(text):
            if in_fence or number < first or number > last:
                continue
            for span in inline_spans(line):
                token = span.strip()
                if not AGENT_TOKEN_RE.match(token):
                    continue
                if token in known or token in skills or token in ctx_subcommands:
                    continue
                if token in NON_AGENT_WORDS:
                    continue
                if "-" not in token and not token.endswith(ROLE_SUFFIXES):
                    continue
                findings.append(
                    (rel, number, CHECK_AGENTS, "'%s' is not an agent name in .claude/agents/*.md" % token, token)
                )
    return findings


# --------------------------------------------------------------------------
# Check 4: repo-paths
# --------------------------------------------------------------------------
def path_candidates(span: str) -> List[str]:
    candidates: List[str] = []
    for token in re.split(r"[\s,]+", span):
        token = token.strip("()[]\"'").rstrip(".;:")
        if token.startswith(PATH_PREFIXES):
            candidates.append(token)
    return candidates


def clean_path(token: str) -> str:
    token = token.split("#", 1)[0]
    return re.sub(r":\d+(-\d+)?$", "", token)


def path_findings(root: str, docs: Iterable[str]) -> List[Finding]:
    findings: List[Finding] = []
    for rel in docs:
        for number, line, in_fence in split_lines(read_text(root, rel)):
            if in_fence:
                continue
            for span in inline_spans(line):
                for token in path_candidates(span):
                    if any(ch in token for ch in PLACEHOLDER_CHARS):
                        continue
                    target = clean_path(token)
                    if not target or target in RUNTIME_PATHS or os.path.exists(os.path.join(root, target)):
                        continue
                    findings.append((rel, number, CHECK_PATHS, "path does not exist: %s" % token, token))
    return findings


# --------------------------------------------------------------------------
# Exceptions (e2)
# --------------------------------------------------------------------------
BACKLOG_HEADING_RE = re.compile(r"^### ([A-Z][A-Z0-9-]*):", re.MULTILINE)
EXCEPTION_SEPARATOR = " | "


def backlog_ids(text: str) -> Set[str]:
    return set(BACKLOG_HEADING_RE.findall(text))


def parse_exceptions(text: str, label: str) -> Tuple[List[Tuple[int, str, str, str, str]], List[Finding]]:
    """Return ([(line, check, file, offending text, backlog id)], format problems)."""
    entries: List[Tuple[int, str, str, str, str]] = []
    problems: List[Finding] = []
    for number, line in enumerate(text.split("\n"), start=1):
        stripped = line.strip()
        if not stripped or stripped.startswith("#"):
            continue
        parts = [part.strip() for part in stripped.split(EXCEPTION_SEPARATOR)]
        if len(parts) != 4 or not all(parts):
            problems.append(
                (label, number, CHECK_EXCEPTIONS, "expected '<check id> | <file> | <offending text> | <backlog id>'", "")
            )
            continue
        entries.append((number, parts[0], parts[1], parts[2], parts[3]))
    return entries, problems


def apply_exceptions(
    findings: List[Finding], exceptions_text: str, label: str, backlog: Set[str]
) -> List[Finding]:
    entries, problems = parse_exceptions(exceptions_text, label)
    remaining: List[Finding] = list(problems)
    matched: Set[Tuple[str, str, str]] = set()
    excepted: Set[Tuple[str, str, str]] = set()
    for number, check, rel, text, backlog_id in entries:
        key = (check, rel, text)
        if check not in CHECK_IDS:
            remaining.append((label, number, CHECK_EXCEPTIONS, "unknown check id '%s'" % check, ""))
            continue
        if check == CHECK_INTERIM or rel in SIX_DOCS:
            remaining.append(
                (label, number, CHECK_EXCEPTIONS, "findings in the six interim-rule documents are fixed, never excepted", "")
            )
            continue
        if backlog_id not in backlog:
            remaining.append(
                (label, number, CHECK_EXCEPTIONS, "backlog id '%s' is not a '### <ID>:' item in ARCHITECTURE_BACKLOG.md" % backlog_id, "")
            )
        excepted.add(key)
    for finding in findings:
        rel, _line, check, _message, text = finding
        key = (check, rel, text)
        if key in excepted:
            matched.add(key)
            continue
        remaining.append(finding)
    for number, check, rel, text, _backlog_id in entries:
        key = (check, rel, text)
        if check in CHECK_IDS and rel not in SIX_DOCS and key not in matched:
            remaining.append(
                (label, number, CHECK_EXCEPTIONS, "stale exception, no finding matches: %s | %s | %s" % key, "")
            )
    return remaining


# --------------------------------------------------------------------------
# Orchestration
# --------------------------------------------------------------------------
def run_checks(
    root: str,
    exceptions_text: str,
    exceptions_label: str,
    backlog_text: str,
    help_source: HelpSource,
) -> List[Finding]:
    docs_list = document_set(root)
    docs = set(docs_list)
    findings: List[Finding] = []
    findings.extend(interim_findings(root, docs))
    findings.extend(ctx_findings(root, docs_list, help_source))
    subcommands = set()
    if any(ctx_references(read_text(root, rel)) for rel in docs_list):
        subcommands = parse_subcommands(help_source(("--help",)) or "")
    findings.extend(agent_findings(root, docs, subcommands))
    findings.extend(path_findings(root, docs_list))
    return apply_exceptions(findings, exceptions_text, exceptions_label, backlog_ids(backlog_text))


def format_finding(finding: Finding) -> str:
    rel, line, check, message, _text = finding
    return "%s:%d: %s: %s" % (rel, line, check, message)


def sort_findings(findings: List[Finding]) -> List[Finding]:
    return sorted(findings, key=lambda f: (f[0], f[1], f[2], f[3]))


def real_run(args: argparse.Namespace) -> int:
    root = os.path.abspath(args.root)
    if not os.path.isdir(root):
        raise UsageError("root is not a directory: %s" % root)
    exceptions_path = args.exceptions or os.path.join(os.path.dirname(os.path.abspath(__file__)), "governance-docs-exceptions.txt")
    backlog_path = args.backlog or os.path.join(root, "ARCHITECTURE_BACKLOG.md")
    for label, path in (("exceptions file", exceptions_path), ("backlog", backlog_path)):
        if not os.path.isfile(path):
            raise UsageError("%s not found: %s" % (label, path))
    with open(exceptions_path, encoding="utf-8") as handle:
        exceptions_text = handle.read()
    with open(backlog_path, encoding="utf-8") as handle:
        backlog_text = handle.read()
    label = os.path.relpath(exceptions_path, root).replace(os.sep, "/")
    findings = run_checks(root, exceptions_text, label, backlog_text, subprocess_help_source(root))
    for finding in sort_findings(findings):
        print(format_finding(finding))
    if findings:
        print("check-governance-docs: %d finding(s)" % len(findings), file=sys.stderr)
        return 1
    print("check-governance-docs: all checks passed")
    return 0


# --------------------------------------------------------------------------
# Self-test (e3)
# --------------------------------------------------------------------------
REQUIRED_CASES = (
    "base-pass",
    "interim-fail-missing-section",
    "interim-fail-window-disagrees",
    "interim-fail-columns",
    "interim-fail-missing-document",
    "ctx-cli-pass",
    "ctx-cli-fail-subcommand",
    "ctx-cli-fail-flag",
    "agent-names-pass",
    "agent-names-fail",
    "repo-paths-pass",
    "repo-paths-fail",
    "repo-paths-placeholder-skip",
    "repo-paths-runtime-allow-list",
    "exception-suppresses-finding",
    "exception-stale",
    "exception-unknown-backlog",
    "exception-on-six-docs",
    "doc-set-exclusions",
)


def default_fixtures_path() -> str:
    return os.path.join(os.path.dirname(os.path.abspath(__file__)), "fixtures", "governance-docs", "cases.json")


def stub_help_source(help_map: Dict[str, str], calls: List[Tuple[str, ...]]) -> HelpSource:
    def run(args: Tuple[str, ...]) -> Optional[str]:
        calls.append(args)
        if not args or args[-1] != "--help" or len(args) > 2:
            raise AssertionError("ctx.py must only be run with --help, got %r" % (args,))
        key = "" if len(args) == 1 else args[0]
        return help_map.get(key)

    return run


def materialize(base: Dict[str, str], overrides: Dict[str, Optional[str]], root: str) -> None:
    files = dict(base)
    for rel, content in overrides.items():
        if content is None:
            files.pop(rel, None)
        else:
            files[rel] = content
    for rel, content in files.items():
        target = os.path.join(root, rel)
        os.makedirs(os.path.dirname(target), exist_ok=True)
        with open(target, "w", encoding="utf-8") as handle:
            handle.write(content)


def self_test(fixtures_path: str) -> int:
    try:
        with open(fixtures_path, encoding="utf-8") as handle:
            manifest = json.load(handle)
    except (OSError, ValueError) as exc:
        raise UsageError("cannot read fixtures %s: %s" % (fixtures_path, exc))
    base = manifest["base_files"]
    help_map = manifest["help"]
    base_backlog = manifest["backlog"]
    cases = manifest["cases"]
    failures: List[str] = []
    names = [case["name"] for case in cases]
    for required in REQUIRED_CASES:
        if required not in names:
            failures.append("required case missing from manifest: %s" % required)
    if len(set(names)) != len(names):
        failures.append("duplicate case names in manifest")
    ran: Set[str] = set()
    tmp_root = os.path.realpath(tempfile.gettempdir())
    for case in cases:
        name = case["name"]
        with tempfile.TemporaryDirectory(prefix="govdocs-") as root:
            if not os.path.realpath(root).startswith(tmp_root):
                failures.append("%s: temp root is not under the system temp directory" % name)
                continue
            materialize(base, case.get("overrides", {}), root)
            calls: List[Tuple[str, ...]] = []
            findings = run_checks(
                root,
                case.get("exceptions", ""),
                "governance-docs-exceptions.txt",
                case.get("backlog", base_backlog),
                stub_help_source(case.get("help", help_map), calls),
            )
        ran.add(name)
        got = sorted("%s|%s|%s" % (f[0], f[2], f[3]) for f in findings)
        expected = case["expect"]
        exit_code = 1 if findings else 0
        if exit_code != expected["exit"]:
            failures.append("%s: expected exit %d, got %d (%s)" % (name, expected["exit"], exit_code, got))
            continue
        wanted = sorted(expected.get("findings", []))
        if len(got) != len(wanted):
            failures.append("%s: expected %d finding(s), got %d: %s" % (name, len(wanted), len(got), got))
            continue
        for want, have in zip(wanted, got):
            file_part, check_part, text_part = want.split("|", 2)
            have_file, have_check, have_message = have.split("|", 2)
            if (file_part, check_part) != (have_file, have_check) or text_part not in have_message:
                failures.append("%s: expected '%s', got '%s'" % (name, want, have))
    for name in names:
        if name not in ran:
            failures.append("case was not run: %s" % name)
    if failures:
        for failure in failures:
            print("SELF-TEST FAIL  %s" % failure)
        print("check-governance-docs --self-test: %d failure(s)" % len(failures))
        return 1
    print("check-governance-docs --self-test: %d cases passed" % len(ran))
    return 0


# --------------------------------------------------------------------------
def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="Governance-docs check (offline, read-only).")
    parser.add_argument("--root", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."),
                        help="repository root (default: two levels above this script)")
    parser.add_argument("--exceptions", help="exceptions file (default: governance-docs-exceptions.txt next to this script)")
    parser.add_argument("--backlog", help="ARCHITECTURE_BACKLOG.md path (default: <root>/ARCHITECTURE_BACKLOG.md)")
    parser.add_argument("--self-test", action="store_true", help="run the offline self-test against the fixture manifest")
    parser.add_argument("--fixtures", default=None, help="fixture manifest for --self-test")
    return parser


def main(argv: Optional[List[str]] = None) -> int:
    parser = build_parser()
    try:
        args = parser.parse_args(argv)
    except SystemExit as exc:
        return 2 if exc.code not in (0, None) else 0
    try:
        if args.self_test:
            return self_test(args.fixtures or default_fixtures_path())
        return real_run(args)
    except UsageError as exc:
        print("check-governance-docs: error: %s" % exc, file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
