#!/usr/bin/env python3
"""Test-filter guard (FS-REL-01a-QUARANTINE, criterion e).

Offline, read-only, Python 3 standard library only. Every `dotnet test` invocation in
.github/workflows/*.yml must carry `KnownDefect!~REL-` inside its `--filter` argument, so a
quarantined repro (trait KnownDefect=REL-NNN) can never run in a required job. The only
exempt file is known-defects.yml, which runs the quarantined tests on purpose.

Filter grammar (fail closed). The filter value passes only when, after stripping parentheses
that wrap the whole expression, it has no top-level `|` (a `|` outside parentheses) and
`KnownDefect!~REL-` is exactly one of its top-level `&` conjuncts. Findings: a top-level OR
(which would let the exclusion be bypassed), the exclusion absent or not a top-level conjunct,
unbalanced parentheses, or a `\\` escape inside the filter value.

Parsing: comment lines (`# ...`) are ignored; a trailing `\\` joins a line with the next one
(multi-line `run: |` blocks); a command counts when `dotnet test` starts a (joined) line or
follows `&&` / `;`. `assert-tests-ran.sh` probe lines and echo text never start with
`dotnet test`, so they are not counted.

Usage:
  check-test-filters.py [--root DIR]
  check-test-filters.py --self-test [--fixtures FILE]

Exit codes: 0 all invocations carry the exclusion, 1 at least one finding, 2 usage or I/O error.
Output per finding: <file>:<line>: test-filter: <message>

Self-test input (default .github/scripts/fixtures/test-filters/cases.json):
  {
    "cases": [
      {
        "name": "unique case name",
        "file": "ci.yml",              // base name of the workflow the content stands for
                                       //   ("known-defects.yml" is the exempt file)
        "content": "<workflow YAML text>",
        "expect": {
          "exit": 0 or 1,
          "findings": ["<substring of the message>", ...]   // optional; one entry per finding,
                                                            // matched in line order
        }
      }
    ]
  }
"""
from __future__ import annotations

import argparse
import glob
import json
import os
import re
import sys
from typing import List, Optional, Tuple

EXEMPT_FILES = ("known-defects.yml",)
REQUIRED_TOKEN = "KnownDefect!~REL-"
CHECK_ID = "test-filter"
DOTNET_TEST = re.compile(r"(?:^|&&|;)\s*dotnet\s+test\b")
FILTER_ARG = re.compile(r"""--filter(?:\s+|=)(?:"([^"]*)"|'([^']*)'|(\S+))""")
RUN_PREFIX = re.compile(r"^\s*(?:-\s+)?(?:run:\s*)?(?:[|>][-+]?\s*)?")

Finding = Tuple[str, int, str]


def split_top_level(expression: str, separator: str) -> List[str]:
    """Split on `separator` outside parentheses. The parentheses must already be balanced."""
    parts: List[str] = []
    depth = 0
    current: List[str] = []
    for char in expression:
        if char == "(":
            depth += 1
        elif char == ")":
            depth -= 1
        if char == separator and depth == 0:
            parts.append("".join(current))
            current = []
        else:
            current.append(char)
    parts.append("".join(current))
    return parts


def parentheses_balanced(expression: str) -> bool:
    depth = 0
    for char in expression:
        if char == "(":
            depth += 1
        elif char == ")":
            depth -= 1
            if depth < 0:
                return False
    return depth == 0


def wraps_whole_expression(expression: str) -> bool:
    """True when the first `(` closes at the last character."""
    if not (expression.startswith("(") and expression.endswith(")")):
        return False
    depth = 0
    for index, char in enumerate(expression):
        if char == "(":
            depth += 1
        elif char == ")":
            depth -= 1
            if depth == 0:
                return index == len(expression) - 1
    return False


def filter_problem(value: str) -> Optional[str]:
    """Return why a --filter value does not guarantee the exclusion, or None when it does."""
    if "\\" in value:
        return "--filter \"%s\" contains a backslash escape; the guard cannot prove %s" % (value, REQUIRED_TOKEN)
    if not parentheses_balanced(value):
        return "--filter \"%s\" has unbalanced parentheses" % value
    expression = value.strip()
    while wraps_whole_expression(expression):
        expression = expression[1:-1].strip()
    if len(split_top_level(expression, "|")) > 1:
        return "--filter \"%s\" has a top-level OR (|) that can bypass %s" % (value, REQUIRED_TOKEN)
    if REQUIRED_TOKEN not in (part.strip() for part in split_top_level(expression, "&")):
        return "--filter \"%s\" lacks %s as a top-level conjunct" % (value, REQUIRED_TOKEN)
    return None


class UsageError(Exception):
    pass


def logical_lines(text: str) -> List[Tuple[int, str]]:
    """Return (first physical line number, joined text) with comments dropped and `\\` joined."""
    result: List[Tuple[int, str]] = []
    pending: Optional[Tuple[int, str]] = None
    for number, raw in enumerate(text.splitlines(), start=1):
        stripped = raw.strip()
        if pending is None and stripped.startswith("#"):
            continue
        if pending is not None:
            start, acc = pending
            piece = stripped
        else:
            start, acc, piece = number, "", stripped
        if piece.endswith("\\"):
            pending = (start, acc + piece[:-1].rstrip() + " ")
            continue
        pending = None
        result.append((start, acc + piece))
    if pending is not None:
        result.append(pending)
    return result


def check_text(file_name: str, text: str) -> List[Finding]:
    if os.path.basename(file_name) in EXEMPT_FILES:
        return []
    findings: List[Finding] = []
    for number, line in logical_lines(text):
        command = RUN_PREFIX.sub("", line, count=1)
        if not DOTNET_TEST.search(command):
            continue
        match = FILTER_ARG.search(command)
        if match is None:
            findings.append((file_name, number, "dotnet test has no --filter; add \"%s\"" % REQUIRED_TOKEN))
            continue
        value = next(group for group in match.groups() if group is not None)
        problem = filter_problem(value)
        if problem is not None:
            findings.append((file_name, number, problem))
    return findings


def run_tree(root: str) -> List[Finding]:
    pattern = os.path.join(root, ".github", "workflows", "*.yml")
    paths = sorted(glob.glob(pattern))
    if not paths:
        raise UsageError("no workflow files found under %s" % pattern)
    findings: List[Finding] = []
    for path in paths:
        try:
            with open(path, encoding="utf-8") as handle:
                text = handle.read()
        except OSError as exc:
            raise UsageError("cannot read %s: %s" % (path, exc))
        findings.extend(check_text(os.path.relpath(path, root).replace(os.sep, "/"), text))
    return findings


def default_fixtures_path() -> str:
    return os.path.join(os.path.dirname(os.path.abspath(__file__)), "fixtures", "test-filters", "cases.json")


def self_test(fixtures_path: str) -> int:
    try:
        with open(fixtures_path, encoding="utf-8") as handle:
            manifest = json.load(handle)
        cases = manifest["cases"]
    except (OSError, ValueError, KeyError) as exc:
        raise UsageError("cannot read fixtures %s: %s" % (fixtures_path, exc))
    failures: List[str] = []
    names = [case.get("name", "") for case in cases]
    if not cases:
        failures.append("manifest has no cases")
    if len(set(names)) != len(names):
        failures.append("duplicate case names in manifest")
    for case in cases:
        name = case.get("name", "<unnamed>")
        findings = check_text(case["file"], case["content"])
        expected = case["expect"]
        exit_code = 1 if findings else 0
        if exit_code != expected["exit"]:
            failures.append("%s: expected exit %d, got %d (%s)" % (name, expected["exit"], exit_code, findings))
            continue
        wanted = expected.get("findings", [])
        if len(wanted) != len(findings):
            failures.append("%s: expected %d finding(s), got %d: %s" % (name, len(wanted), len(findings), findings))
            continue
        for want, have in zip(wanted, findings):
            if want not in have[2]:
                failures.append("%s: expected message containing '%s', got '%s'" % (name, want, have[2]))
    if failures:
        for failure in failures:
            print("SELF-TEST FAIL  %s" % failure)
        print("check-test-filters --self-test: %d failure(s)" % len(failures))
        return 1
    print("check-test-filters --self-test: %d cases passed" % len(cases))
    return 0


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="Test-filter guard (offline, read-only).")
    parser.add_argument("--root", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."),
                        help="repository root (default: derived from this script)")
    parser.add_argument("--self-test", action="store_true", help="run the offline self-test against the fixture manifest")
    parser.add_argument("--fixtures", default=None, help="fixture manifest for --self-test")
    return parser


def main(argv: Optional[List[str]] = None) -> int:
    args = build_parser().parse_args(argv)
    try:
        if args.self_test:
            return self_test(args.fixtures or default_fixtures_path())
        findings = run_tree(os.path.abspath(args.root))
    except UsageError as exc:
        print("check-test-filters: %s" % exc, file=sys.stderr)
        return 2
    for file_name, number, message in findings:
        print("%s:%d: %s: %s" % (file_name, number, CHECK_ID, message))
    if findings:
        print("check-test-filters: %d finding(s)" % len(findings))
        return 1
    print("check-test-filters: all dotnet test invocations carry %s" % REQUIRED_TOKEN)
    return 0


if __name__ == "__main__":
    sys.exit(main())
