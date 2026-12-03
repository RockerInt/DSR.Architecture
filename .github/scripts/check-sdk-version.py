#!/usr/bin/env python3
"""SDK pin check (FS-DR-04-FIX2): the SDK the host resolves must equal the global.json pin.

Python 3 standard library only. By default it reads the repo-root `global.json`, runs
`dotnet --version` with cwd = repo root, prints both values and exits non-zero unless the pin
policy holds and the two strings are exactly equal.

Pin policy (exact pin, maintainer ruling of 2026-12-03 overriding FS-DR-04-FIX3 criterion a):
`sdk.version` is a full `N.N.NNN` without prerelease suffix, `rollForward` is `disable` and
`allowPrerelease` is false. `dotnet --version` must equal `sdk.version` exactly, so any other
SDK fails, including another patch of the same feature band.

Usage:
  check-sdk-version.py [--root DIR]
  check-sdk-version.py --self-test [--fixtures FILE]

The self-test never runs dotnet and reads no file except the fixture.

Exit codes: 0 pass, 1 finding, 2 usage or I/O error.

Self-test input (default .github/scripts/fixtures/sdk-version/cases.json):
  {
    "cases": [
      {
        "name": "unique case name",
        "global_json": "{...}",       // string with the global.json text, or null when missing
        "reported": "10.0.103\\n",     // string: raw `dotnet --version` output ("" = unresolved)
        "expect": {
          "exit": 0,                  // 0 or 1
          "messages": ["..."]         // optional; each must be a substring of the output
        }
      }
    ]
  }
"""
from __future__ import annotations

import json
import re
import subprocess
import sys
from pathlib import Path

GLOBAL_JSON = "global.json"
DEFAULT_FIXTURES = ".github/scripts/fixtures/sdk-version/cases.json"
FULL_VERSION_RE = re.compile(r"[0-9]+\.[0-9]+\.[0-9]+")


def evaluate(global_json_text: str | None, reported_version: str) -> tuple[int, list[str]]:
    """Return (exit code, messages). Pure function over the file text and the dotnet output."""
    reported = reported_version.strip()
    if global_json_text is None:
        return 1, [f"{GLOBAL_JSON}: file is missing (dotnet reported {reported!r})"]
    try:
        document = json.loads(global_json_text)
    except ValueError as exc:
        return 1, [f"{GLOBAL_JSON}: malformed JSON: {exc}"]
    sdk = document.get("sdk") if isinstance(document, dict) else None
    version = sdk.get("version") if isinstance(sdk, dict) else None
    if not isinstance(version, str):
        return 1, [f"{GLOBAL_JSON}: 'sdk.version' is missing (dotnet reported {reported!r})"]
    if not FULL_VERSION_RE.fullmatch(version):
        return 1, [f"{GLOBAL_JSON}: sdk.version {version!r} must be a full N.N.NNN "
                   f"without prerelease suffix (dotnet reported {reported!r})"]
    if sdk.get("rollForward") != "disable":
        return 1, [f"{GLOBAL_JSON}: sdk.rollForward must be 'disable', got "
                   f"{sdk.get('rollForward')!r} (sdk.version {version!r})"]
    if sdk.get("allowPrerelease") is not False:
        return 1, [f"{GLOBAL_JSON}: sdk.allowPrerelease must be false, got "
                   f"{sdk.get('allowPrerelease')!r} (sdk.version {version!r})"]
    if not reported:
        return 1, [f"{GLOBAL_JSON}: pin is {version!r} but `dotnet --version` reported nothing "
                   f"(the host could not resolve the SDK)"]
    if reported != version:
        return 1, [f"{GLOBAL_JSON}: pin is {version!r} but `dotnet --version` reported "
                   f"{reported!r}"]
    return 0, [f"{GLOBAL_JSON}: pin {version!r} equals dotnet --version {reported!r}"]


def run_real(root: Path) -> int:
    path = root / GLOBAL_JSON
    try:
        text = path.read_text(encoding="utf-8") if path.is_file() else None
    except OSError as exc:
        print(f"check-sdk-version: cannot read {path}: {exc}", file=sys.stderr)
        return 2
    try:
        run = subprocess.run(["dotnet", "--version"], cwd=root, capture_output=True,
                             text=True, check=False)
    except OSError as exc:
        print(f"check-sdk-version: cannot run dotnet: {exc}", file=sys.stderr)
        return 2
    reported = run.stdout if run.returncode == 0 else ""
    if run.returncode != 0:
        print(f"check-sdk-version: dotnet --version exited {run.returncode}: "
              f"{run.stderr.strip()}", file=sys.stderr)
    code, messages = evaluate(text, reported)
    for message in messages:
        print(message, file=sys.stderr if code else sys.stdout)
    return code


def run_self_test(fixtures: Path) -> int:
    try:
        cases = json.loads(fixtures.read_text(encoding="utf-8"))["cases"]
    except (OSError, ValueError, KeyError) as exc:
        print(f"check-sdk-version: cannot read fixtures {fixtures}: {exc}", file=sys.stderr)
        return 2
    if not cases:
        print("check-sdk-version: fixtures contain no cases", file=sys.stderr)
        return 2
    failed = 0
    seen: set[str] = set()
    for case in cases:
        name = case["name"]
        problems: list[str] = []
        if name in seen:
            problems.append("duplicate case name")
        seen.add(name)
        code, messages = evaluate(case.get("global_json"), case.get("reported", ""))
        expect = case["expect"]
        if code != expect["exit"]:
            problems.append(f"exit {code}, expected {expect['exit']}")
        output = "\n".join(messages)
        for needle in expect.get("messages", []):
            if needle not in output:
                problems.append(f"message lacks {needle!r}: {output!r}")
        print(f"{'FAIL' if problems else 'PASS'}: {name}"
              + (f" ({'; '.join(problems)})" if problems else ""))
        failed += 1 if problems else 0
    print(f"check-sdk-version self-test: {len(cases) - failed}/{len(cases)} passed")
    return 1 if failed else 0


def main(argv: list[str]) -> int:
    root = Path(__file__).resolve().parents[2]
    fixtures: Path | None = None
    self_test = False
    i = 0
    while i < len(argv):
        arg = argv[i]
        if arg == "--self-test":
            self_test = True
        elif arg in ("--root", "--fixtures") and i + 1 < len(argv):
            i += 1
            if arg == "--root":
                root = Path(argv[i])
            else:
                fixtures = Path(argv[i])
        else:
            print(f"check-sdk-version: unknown or incomplete argument {arg!r}", file=sys.stderr)
            return 2
        i += 1
    if self_test:
        return run_self_test(fixtures or root / DEFAULT_FIXTURES)
    return run_real(root)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
