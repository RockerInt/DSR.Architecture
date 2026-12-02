#!/usr/bin/env python3
"""Fitness-function floor guard, non-decreasing check (FS-TESTING-GOVERNANCE-005, criterion d).

Offline, Python 3 standard library only. The committed floor
`.github/scripts/fitness-function-floor.txt` holds one positive integer: the number of
fitness-function tests (trait Category=FitnessFunction, KnownDefect excluded) that CI must
execute. The inventory `docs/Claude/FitnessFunctionInventory.md` has exactly one machine line
`Fitness-function test total: <N>`. This script keeps the two consistent and stops the floor
from going down silently.

Rules, applied in order (first failing rule wins):
  1. head floor must be a positive integer (surrounding whitespace allowed);
  2. head inventory must contain exactly one line `Fitness-function test total: <N>`;
  3. head floor must equal that total;
  4. with an empty base ref (push to main): print the reason, exit 0;
  5. a non-empty base ref that does not resolve to a commit fails closed (exit 1, the message
     names the ref), so a missing fetch can never turn the check into a skip;
  6. a base that resolves but lacks the floor file (the PR that introduces it): print the
     reason, exit 0. These are the only two skip paths;
  7. a base floor that is not a positive integer fails (exit 1);
  8. head floor below base floor fails unless the base inventory has a total and the
     inventory total dropped by at least as much as the floor did (a reviewed removal).
Every failure message names `.github/scripts/fitness-function-floor.txt` and the old and
new values.

Usage:
  check-fitness-floor.py [--base-ref REF] [--root DIR]
  check-fitness-floor.py --self-test [--fixtures FILE]

  --base-ref REF  git ref to compare with (e.g. origin/main). Empty or omitted: no base check
                  (push to main). A non-empty ref must resolve
                  (`git rev-parse --verify --quiet REF^{commit}`), otherwise exit 1. Base files
                  are read with `git show REF:<path>` in --root; a path absent at the resolved
                  ref means "no floor file", any other git failure is exit 2.
  --root DIR      repository root (default: two levels above this script).

Exit codes: 0 pass, 1 finding, 2 usage or I/O error (including git failures other than an
unresolvable base ref or a path absent at the base).

Self-test input (default .github/scripts/fixtures/fitness-floor/cases.json):
  {
    "cases": [
      {
        "name": "unique case name",
        "base_ref": "origin/main",   // string; "" stands for "no base ref" (push to main)
        "base_resolves": true,       // optional boolean, default true; false: the ref does not
                                     // resolve to a commit (fails closed, exit 1)
        "base_floor": "113\\n",      // string, or null when the base lacks the floor file
        "base_inventory": "Fitness-function test total: 113\\n",  // string, or null (absent)
        "head_floor": "113\\n",      // string, or null when the head floor file is missing
        "head_inventory": "Fitness-function test total: 113\\n",  // string, or null (missing)
        "expect": {
          "exit": 0,                 // 0 or 1
          "messages": ["..."]        // optional; every entry must be a substring of the
                                     // combined output (stdout+stderr) of the check
        }
      }
    ]
  }
The case data replaces the file contents; no git or filesystem access happens in the self-test.
A missing head file (null) is a finding (exit 1) that names the file. Case names must be unique
and the table must be non-empty.
"""
from __future__ import annotations

import json
import re
import subprocess
import sys
from pathlib import Path

FLOOR_PATH = ".github/scripts/fitness-function-floor.txt"
INVENTORY_PATH = "docs/Claude/FitnessFunctionInventory.md"
TOTAL_RE = re.compile(r"^Fitness-function test total: (\d+)[ \t]*$", re.MULTILINE)
DEFAULT_FIXTURES = ".github/scripts/fixtures/fitness-floor/cases.json"


def parse_floor(text: str | None) -> int | None:
    if text is None:
        return None
    stripped = text.strip()
    if not re.fullmatch(r"[0-9]+", stripped):
        return None
    value = int(stripped)
    return value if value > 0 else None


def parse_total(text: str | None) -> int | None:
    if text is None:
        return None
    found = TOTAL_RE.findall(text)
    return int(found[0]) if len(found) == 1 else None


def evaluate(base_ref: str, base_floor: str | None, base_inventory: str | None,
             head_floor: str | None, head_inventory: str | None,
             base_resolves: bool = True) -> tuple[int, list[str]]:
    """Return (exit code, messages). Pure function over the file contents."""
    if head_floor is None:
        return 1, [f"{FLOOR_PATH}: file is missing"]
    floor = parse_floor(head_floor)
    if floor is None:
        return 1, [f"{FLOOR_PATH}: floor must be a positive integer, got {head_floor.strip()!r}"]
    if head_inventory is None:
        return 1, [f"{INVENTORY_PATH}: file is missing (floor {FLOOR_PATH} is {floor})"]
    total = parse_total(head_inventory)
    if total is None:
        return 1, [f"{INVENTORY_PATH}: expected exactly one line 'Fitness-function test total: <N>'"]
    if floor != total:
        return 1, [f"{FLOOR_PATH}: floor {floor} differs from inventory total {total} in {INVENTORY_PATH}"]
    if not base_ref:
        return 0, [f"{FLOOR_PATH}: floor {floor} ok; no base ref, non-decreasing check skipped"]
    if not base_resolves:
        return 1, [f"{FLOOR_PATH}: base ref {base_ref!r} does not resolve to a commit; "
                   f"the non-decreasing check cannot run (fetch the ref or fix --base-ref)"]
    if base_floor is None:
        return 0, [f"{FLOOR_PATH}: floor {floor} ok; base {base_ref} has no floor file, "
                   f"non-decreasing check skipped"]
    old = parse_floor(base_floor)
    if old is None:
        return 1, [f"{FLOOR_PATH}: base {base_ref} floor must be a positive integer, "
                   f"got {base_floor.strip()!r}"]
    if floor >= old:
        return 0, [f"{FLOOR_PATH}: floor {old} -> {floor}, not decreasing "
                   f"(non-decreasing check enforced against {base_ref})"]
    old_total = parse_total(base_inventory)
    if old_total is not None and old_total - total >= old - floor:
        return 0, [f"{FLOOR_PATH}: floor {old} -> {floor} accompanied by inventory total "
                   f"{old_total} -> {total} in {INVENTORY_PATH}"]
    return 1, [f"{FLOOR_PATH}: floor decreased from {old} to {floor} but the inventory total "
               f"{INVENTORY_PATH} did not drop by at least {old - floor} "
               f"(base total {old_total if old_total is not None else 'unknown'}, head total {total})"]


def read_head(root: Path, rel: str) -> str | None:
    path = root / rel
    return path.read_text(encoding="utf-8") if path.is_file() else None


class GitError(Exception):
    """A git failure that is neither an unresolvable ref nor a path absent at the ref."""


def _git(root: Path, *args: str) -> subprocess.CompletedProcess[str]:
    try:
        return subprocess.run(["git", *args], cwd=root, capture_output=True, text=True,
                              check=False)
    except OSError as exc:
        raise GitError(f"cannot run git: {exc}") from exc


def ref_resolves(root: Path, ref: str) -> bool:
    return _git(root, "rev-parse", "--verify", "--quiet", f"{ref}^{{commit}}").returncode == 0


def read_base(root: Path, ref: str, rel: str) -> str | None:
    """Content of rel at a resolved ref; None only when the path is absent at that ref."""
    listing = _git(root, "ls-tree", "--name-only", ref, "--", rel)
    if listing.returncode != 0:
        raise GitError(f"git ls-tree {ref} -- {rel} failed: {listing.stderr.strip()}")
    if not listing.stdout.strip():
        return None
    shown = _git(root, "show", f"{ref}:{rel}")
    if shown.returncode != 0:
        raise GitError(f"git show {ref}:{rel} failed: {shown.stderr.strip()}")
    return shown.stdout


def run_real(base_ref: str, root: Path) -> int:
    base_floor = base_inv = None
    resolves = True
    if base_ref:
        try:
            resolves = ref_resolves(root, base_ref)
            if resolves:
                base_floor = read_base(root, base_ref, FLOOR_PATH)
                base_inv = read_base(root, base_ref, INVENTORY_PATH)
        except GitError as exc:
            print(f"check-fitness-floor: {exc}", file=sys.stderr)
            return 2
    code, messages = evaluate(base_ref, base_floor, base_inv,
                              read_head(root, FLOOR_PATH), read_head(root, INVENTORY_PATH),
                              resolves)
    for message in messages:
        print(message, file=sys.stderr if code else sys.stdout)
    return code


def run_self_test(fixtures: Path) -> int:
    try:
        cases = json.loads(fixtures.read_text(encoding="utf-8"))["cases"]
    except (OSError, ValueError, KeyError) as exc:
        print(f"check-fitness-floor: cannot read fixtures {fixtures}: {exc}", file=sys.stderr)
        return 2
    if not cases:
        print("check-fitness-floor: fixtures contain no cases", file=sys.stderr)
        return 2
    failed = 0
    seen: set[str] = set()
    for case in cases:
        name = case["name"]
        problems: list[str] = []
        if name in seen:
            problems.append("duplicate case name")
        seen.add(name)
        code, messages = evaluate(case.get("base_ref", ""), case.get("base_floor"),
                                  case.get("base_inventory"), case.get("head_floor"),
                                  case.get("head_inventory"), case.get("base_resolves", True))
        expect = case["expect"]
        if code != expect["exit"]:
            problems.append(f"exit {code}, expected {expect['exit']}")
        output = "\n".join(messages)
        for needle in expect.get("messages", []):
            if needle not in output:
                problems.append(f"message lacks {needle!r}: {output!r}")
        print(f"{'FAIL' if problems else 'PASS'}: {name}" + (f" ({'; '.join(problems)})" if problems else ""))
        failed += 1 if problems else 0
    print(f"check-fitness-floor self-test: {len(cases) - failed}/{len(cases)} passed")
    return 1 if failed else 0


def main(argv: list[str]) -> int:
    base_ref = ""
    root = Path(__file__).resolve().parents[2]
    fixtures: Path | None = None
    self_test = False
    i = 0
    while i < len(argv):
        arg = argv[i]
        if arg == "--self-test":
            self_test = True
        elif arg in ("--base-ref", "--root", "--fixtures") and i + 1 < len(argv):
            i += 1
            if arg == "--base-ref":
                base_ref = argv[i]
            elif arg == "--root":
                root = Path(argv[i])
            else:
                fixtures = Path(argv[i])
        else:
            print(f"check-fitness-floor: unknown or incomplete argument {arg!r}", file=sys.stderr)
            return 2
        i += 1
    if self_test:
        return run_self_test(fixtures or root / DEFAULT_FIXTURES)
    return run_real(base_ref, root)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
