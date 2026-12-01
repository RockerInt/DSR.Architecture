#!/usr/bin/env python3
"""Testcontainers image extractor, pre-pull and drift guard (FS-REL-01a-CI-FIX, criterion b).

Offline except for --pull, Python 3 standard library only. Every container image a test fixture
references under tests/**/*.cs is extracted from the C# source, so the CI jobs that need Docker
pull one single, derived list and no hand-written second list can drift.

Image forms resolved (fail closed on anything else):
  1. unqualified constant   `.WithImage(Image)`: the `const string Image = "...";` declared in the
                            innermost enclosing type (a file may declare several types that each
                            declare a const with the same name; they are told apart by type).
  2. qualified constant     `.WithImage(NatsTestImage.Reference)`: the `const string Reference`
                            declared in a type named NatsTestImage (same tests/<project> first,
                            then any project).
  3. inline literal         `.WithImage("repo:tag")`, also across several lines of a builder chain.
Comments are ignored. `$"..."`, `@"..."`, concatenation, a variable or any other expression is
reported as unresolved. A constant must be a plain `const string X = "literal";`.

Reference validation: non-empty, no whitespace, lowercase repository (path components of
[a-z0-9] separated by `.`, `_`, `-` or `/`), explicit tag after the last `/`
([A-Za-z0-9_][A-Za-z0-9_.-]*, at most 128 chars). Floating tags (`2022-latest`, `7`) are valid.

Builders: in a file that has a `using ...Testcontainers...;` directive, every
`new <Name>Builder()` statement is a Testcontainers builder and must carry `.WithImage(` in its
chain (up to the terminating `;`). Every `.WithImage(` in any file is resolved regardless.

Workflow wiring: in ci.yml the job named 'Integration Tests (Testcontainers)', and in
known-defects.yml the whole file, must have a step (a `      - ` item under `steps:`) whose
non-comment lines contain `container-images.py --pull`, placed in an earlier step than the first
step that contains `dotnet test`.

Usage:
  container-images.py [--root DIR]             real-tree guard (extractor + workflow wiring)
  container-images.py --list [--root DIR]      print the sorted, unique image list
  container-images.py --pull [--root DIR]      `docker pull` each image (3 attempts, fixed backoff)
  container-images.py --self-test [--fixtures FILE]

Exit codes: 0 ok, 1 at least one finding or a pull that still failed after retries, 2 usage or
I/O error. Output per finding: <file>:<line>: container-images: <message>

Finding messages (a manifest `findings` entry is a substring of one of these):
  WithImage argument '<expr>' is not a string literal or a const reference
  unresolved const '<name>' (no const string of that name in the enclosing type)
  unresolved const '<Type.name>' (no const string of that name in a type named <Type>)
  ambiguous const '<name>' (<n> declarations)
  Testcontainers builder '<Name>Builder' has no WithImage
  invalid image reference '<ref>': empty | contains whitespace | missing explicit tag |
                                   repository must be lowercase ... | invalid tag
  job '<job>' has no step running container-images.py --pull
  container-images.py --pull step comes after the first dotnet test step
  no tests/**/*.cs files found                       (real tree only; exit 2 as a usage error)

Self-test input (default .github/scripts/fixtures/container-images/cases.json):
  {
    "cases": [
      { "name": "unique case name", "kind": "extract",
        "sources": { "tests/ProjA/Fixture.cs": "<C# text>", ... },   // path -> content; the path
                                                                      // decides the project
                                                                      // (second segment)
        "expect": {
          "exit": 0 or 1,
          "images": ["repo:tag", ...],            // optional; the sorted unique list, compared
                                                  // when present
          "findings": ["<substring>", ...]        // optional; one per finding, sorted by
        } },                                      // (file, line)
      { "name": "...", "kind": "workflow",
        "file": "ci.yml",                         // base name: ci.yml or known-defects.yml
        "content": "<workflow YAML text>",
        "expect": { "exit": 0 or 1, "findings": ["<substring>", ...] } },
      { "name": "...", "kind": "retry",
        "images": ["a:1", "b:2"],                 // pulled in this order
        "outcomes": { "a:1": [false, true] },     // scripted pull results per image, in attempt
                                                  // order; once exhausted every attempt fails
        "expect": {
          "exit": 0 or 1,                         // 1 when any image still failed
          "calls": { "a:1": 2 },                  // optional; pull attempts per image
          "sleeps": [5],                          // optional; backoff delays requested, in order
          "failed": ["b:2"]                       // optional; images that never succeeded
        } }
    ]
  }
"""
from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
import time
from typing import Callable, Dict, List, Optional, Sequence, Tuple

CHECK_ID = "container-images"
PULL_ATTEMPTS = 3
BACKOFF_SECONDS = (5, 15)
INTEGRATION_JOB_NAME = "Integration Tests (Testcontainers)"
PULL_COMMAND = "container-images.py --pull"
WORKFLOW_SCOPES = ("ci.yml", "known-defects.yml")

TESTCONTAINERS_USING = re.compile(r"^\s*using\s+(?:static\s+)?[\w.]*Testcontainers[\w.]*\s*;", re.MULTILINE)
BUILDER_NEW = re.compile(r"\bnew\s+(\w*Builder)\s*\(\s*\)")
WITH_IMAGE = re.compile(r"\.\s*WithImage\s*\(")
TYPE_DECL = re.compile(r"\b(?:class|record|struct)\s+(\w+)")
CONST_STRING = re.compile(r'\bconst\s+string\s+(\w+)\s*=\s*"([^"\\\n]*)"\s*;')
LITERAL = re.compile(r'^"([^"\\\n]*)"$')
CONST_REF = re.compile(r"^([A-Za-z_]\w*)(?:\.([A-Za-z_]\w*))?$")
REPOSITORY = re.compile(r"^[a-z0-9]+(?:[._-][a-z0-9]+)*(?:/[a-z0-9]+(?:[._-][a-z0-9]+)*)*$")
TAG = re.compile(r"^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}$")
STEP_START = re.compile(r"^      - ")
DOTNET_TEST = re.compile(r"\bdotnet\s+test\b")

Finding = Tuple[str, int, str]


class UsageError(Exception):
    pass


# --- C# scanning ----------------------------------------------------------------------------


def blank_comments(text: str) -> Tuple[str, str]:
    """Return (clean, masked), both the same length as `text`.

    clean: comments replaced by spaces (newlines kept). masked: clean with the content of string
    and char literals replaced by 'x', so braces, parentheses and `;` inside strings never count.
    """
    clean: List[str] = []
    masked: List[str] = []
    index = 0
    length = len(text)

    def emit(char: str, mask: Optional[str] = None) -> None:
        clean.append(char)
        masked.append(char if mask is None else mask)

    while index < length:
        char = text[index]
        pair = text[index:index + 2]
        if pair == "//":
            while index < length and text[index] != "\n":
                emit(" ")
                index += 1
        elif pair == "/*":
            while index < length and text[index:index + 2] != "*/":
                emit("\n" if text[index] == "\n" else " ")
                index += 1
            for _ in range(min(2, length - index)):
                emit(" ")
                index += 1
        elif char == '"':
            verbatim = index > 0 and text[index - 1] == "@"
            emit(char)
            index += 1
            while index < length:
                current = text[index]
                if verbatim and text[index:index + 2] == '""':
                    emit('"', "x")
                    emit('"', "x")
                    index += 2
                    continue
                if not verbatim and current == "\\" and index + 1 < length:
                    emit(current, "x")
                    emit(text[index + 1], "x")
                    index += 2
                    continue
                if current == '"':
                    emit(current)
                    index += 1
                    break
                emit(current, "\n" if current == "\n" else "x")
                index += 1
        elif char == "'":
            emit(char)
            index += 1
            while index < length and text[index] != "'" and text[index] != "\n":
                if text[index] == "\\" and index + 1 < length:
                    emit(text[index], "x")
                    index += 1
                emit(text[index], "x")
                index += 1
            if index < length and text[index] == "'":
                emit("'")
                index += 1
        else:
            emit(char)
            index += 1
    return "".join(clean), "".join(masked)


def line_of(text: str, position: int) -> int:
    return text.count("\n", 0, position) + 1


def matching_close(masked: str, open_index: int) -> int:
    """Index of the bracket closing masked[open_index], or -1."""
    pairs = {"(": ")", "{": "}", "[": "]"}
    stack: List[str] = []
    for index in range(open_index, len(masked)):
        char = masked[index]
        if char in pairs:
            stack.append(pairs[char])
        elif char in ")}]":
            if not stack or stack.pop() != char:
                return -1
            if not stack:
                return index
    return -1


class TypeSpan:
    def __init__(self, name: str, start: int, end: int) -> None:
        self.name = name
        self.start = start
        self.end = end


def type_spans(masked: str) -> List[TypeSpan]:
    spans: List[TypeSpan] = []
    for match in TYPE_DECL.finditer(masked):
        before = masked[:match.start()].rstrip()
        if before.endswith((":", ",")):
            continue  # generic constraint `where T : class`
        depth = 0
        body = -1
        for index in range(match.end(), len(masked)):
            char = masked[index]
            if char in "([":
                depth += 1
            elif char in ")]":
                depth -= 1
            elif depth == 0 and char == "{":
                body = index
                break
            elif depth == 0 and char == ";":
                break
        if body < 0:
            continue
        end = matching_close(masked, body)
        if end > body:
            spans.append(TypeSpan(match.group(1), body, end))
    return spans


class ConstDecl:
    def __init__(self, path: str, value: str, owner: str) -> None:
        self.path = path
        self.value = value
        self.owner = owner


def project_of(path: str) -> str:
    parts = path.replace(os.sep, "/").split("/")
    return parts[1] if len(parts) > 2 and parts[0] == "tests" else ""


class SourceFile:
    def __init__(self, path: str, text: str) -> None:
        self.path = path
        self.clean, self.masked = blank_comments(text)
        self.spans = type_spans(self.masked)

    def enclosing_types(self, position: int) -> List[TypeSpan]:
        """Types containing `position`, innermost first."""
        inside = [span for span in self.spans if span.start < position < span.end]
        return sorted(inside, key=lambda span: span.end - span.start)

    def consts(self) -> List[Tuple[str, ConstDecl]]:
        """(const name, declaration) for every plain string const, owner = innermost type."""
        result: List[Tuple[str, ConstDecl]] = []
        for match in CONST_STRING.finditer(self.clean):
            owners = self.enclosing_types(match.start())
            owner = owners[0].name if owners else ""
            result.append((match.group(1), ConstDecl(self.path, match.group(2), owner)))
        return result


def validate_reference(reference: str) -> Optional[str]:
    if not reference:
        return "empty"
    if re.search(r"\s", reference):
        return "contains whitespace"
    last = reference.rsplit("/", 1)[-1]
    if ":" not in last:
        return "missing explicit tag"
    repository, tag = reference.rsplit(":", 1)
    if not REPOSITORY.match(repository):
        return "repository must be lowercase [a-z0-9] components separated by . _ - or /"
    if not TAG.match(tag):
        return "invalid tag"
    return None


class Extraction:
    def __init__(self) -> None:
        self.images: List[str] = []
        self.findings: List[Finding] = []


def argument_at(source: SourceFile, open_index: int) -> str:
    close = matching_close(source.masked, open_index)
    if close < 0:
        return ""
    return source.clean[open_index + 1:close].strip()


def chain_end(masked: str, start: int) -> int:
    depth = 0
    for index in range(start, len(masked)):
        char = masked[index]
        if char in "([{":
            depth += 1
        elif char in ")]}":
            depth -= 1
            if depth < 0:
                return index
        elif char == ";" and depth == 0:
            return index
    return len(masked)


def resolve_const(sources: Sequence[SourceFile], source: SourceFile, position: int,
                  match: "re.Match[str]") -> Tuple[Optional[str], Optional[str]]:
    """Return (value, problem) for an unqualified or qualified const reference."""
    first, second = match.group(1), match.group(2)
    if second is None:
        for owner in source.enclosing_types(position):
            found = [decl for name, decl in source.consts() if name == first and decl.owner == owner.name]
            if len(found) == 1:
                return found[0].value, None
            if len(found) > 1:
                return None, "ambiguous const '%s' (%d declarations)" % (first, len(found))
        return None, "unresolved const '%s' (no const string of that name in the enclosing type)" % first
    candidates = [(src.path, decl) for src in sources for name, decl in src.consts()
                  if name == second and decl.owner == first]
    local = [item for item in candidates if project_of(item[0]) == project_of(source.path)]
    chosen = local or candidates
    if not chosen:
        return None, "unresolved const '%s.%s' (no const string of that name in a type named %s)" % (first, second, first)
    if len(chosen) > 1:
        return None, "ambiguous const '%s.%s' (%d declarations)" % (first, second, len(chosen))
    return chosen[0][1].value, None


def extract_sources(files: Dict[str, str]) -> Extraction:
    sources = [SourceFile(path, text) for path, text in sorted(files.items())]
    result = Extraction()
    found: Dict[str, None] = {}
    for source in sources:
        for match in WITH_IMAGE.finditer(source.masked):
            open_index = match.end() - 1
            line = line_of(source.clean, match.start())
            argument = argument_at(source, open_index)
            literal = LITERAL.match(argument)
            reference = CONST_REF.match(argument)
            if literal is not None:
                value: Optional[str] = literal.group(1)
            elif reference is not None:
                value, problem = resolve_const(sources, source, match.start(), reference)
                if value is None:
                    result.findings.append((source.path, line, problem or "unresolved const"))
                    continue
            else:
                result.findings.append((source.path, line,
                                        "WithImage argument '%s' is not a string literal or a const reference"
                                        % " ".join(argument.split())))
                continue
            problem = validate_reference(value)
            if problem is not None:
                result.findings.append((source.path, line, "invalid image reference '%s': %s" % (value, problem)))
                continue
            found[value] = None
        if not TESTCONTAINERS_USING.search(source.clean):
            continue
        for builder in BUILDER_NEW.finditer(source.masked):
            end = chain_end(source.masked, builder.end())
            if not WITH_IMAGE.search(source.masked, builder.end(), end):
                result.findings.append((source.path, line_of(source.clean, builder.start()),
                                        "Testcontainers builder '%s' has no WithImage" % builder.group(1)))
    result.images = sorted(found)
    result.findings.sort(key=lambda item: (item[0], item[1]))
    return result


def read_tree_sources(root: str) -> Dict[str, str]:
    files: Dict[str, str] = {}
    base = os.path.join(root, "tests")
    for directory, subdirs, names in os.walk(base):
        subdirs[:] = [name for name in subdirs if name not in ("bin", "obj")]
        for name in names:
            if not name.endswith(".cs"):
                continue
            path = os.path.join(directory, name)
            try:
                with open(path, encoding="utf-8-sig") as handle:
                    files[os.path.relpath(path, root).replace(os.sep, "/")] = handle.read()
            except OSError as exc:
                raise UsageError("cannot read %s: %s" % (path, exc))
    if not files:
        raise UsageError("no tests/**/*.cs files found under %s" % base)
    return files


# --- Workflow wiring --------------------------------------------------------------------------


def code_lines(text: str) -> List[Tuple[int, str]]:
    return [(number, line) for number, line in enumerate(text.splitlines(), start=1)
            if not line.strip().startswith("#")]


def job_scope(file_name: str, text: str) -> Tuple[str, List[Tuple[int, str]]]:
    """Return (job label, non-comment lines of the job that must pre-pull)."""
    lines = code_lines(text)
    if os.path.basename(file_name) != "ci.yml":
        return os.path.basename(file_name), lines
    start = next((i for i, (_, line) in enumerate(lines)
                  if re.match(r"^    name:\s*%s\s*$" % re.escape(INTEGRATION_JOB_NAME), line)), None)
    if start is None:
        return INTEGRATION_JOB_NAME, []
    end = len(lines)
    for i in range(start + 1, len(lines)):
        if re.match(r"^  \S", lines[i][1]):
            end = i
            break
    return INTEGRATION_JOB_NAME, lines[start:end]


def check_workflow(file_name: str, text: str) -> List[Finding]:
    label, lines = job_scope(file_name, text)
    steps: List[List[Tuple[int, str]]] = []
    for number, line in lines:
        if STEP_START.match(line):
            steps.append([])
        if steps:
            steps[-1].append((number, line))
    pull_step = next((i for i, step in enumerate(steps) if any(PULL_COMMAND in line for _, line in step)), None)
    if pull_step is None:
        return [(file_name, lines[0][0] if lines else 1, "job '%s' has no step running %s" % (label, PULL_COMMAND))]
    test_step = next((i for i, step in enumerate(steps) if any(DOTNET_TEST.search(line) for _, line in step)), None)
    if test_step is not None and pull_step >= test_step:
        return [(file_name, steps[pull_step][0][0],
                 "%s step comes after the first dotnet test step" % PULL_COMMAND)]
    return []


def check_workflows_tree(root: str) -> List[Finding]:
    findings: List[Finding] = []
    for name in WORKFLOW_SCOPES:
        path = os.path.join(root, ".github", "workflows", name)
        try:
            with open(path, encoding="utf-8") as handle:
                text = handle.read()
        except OSError as exc:
            raise UsageError("cannot read %s: %s" % (path, exc))
        findings.extend(check_workflow(".github/workflows/" + name, text))
    return findings


# --- Pull with retry --------------------------------------------------------------------------


def pull_images(images: Sequence[str], runner: Callable[[str], bool], sleeper: Callable[[float], None],
                attempts: int = PULL_ATTEMPTS, backoff: Sequence[float] = BACKOFF_SECONDS) -> List[str]:
    """Pull every image, retrying with a fixed backoff; return the images that never succeeded."""
    failed: List[str] = []
    for image in images:
        for attempt in range(1, attempts + 1):
            if runner(image):
                break
            if attempt == attempts:
                failed.append(image)
            else:
                sleeper(backoff[min(attempt - 1, len(backoff) - 1)])
    return failed


def docker_pull(image: str) -> bool:
    print("Pulling %s" % image, flush=True)
    try:
        return subprocess.run(["docker", "pull", image], check=False).returncode == 0
    except OSError as exc:
        print("container-images: cannot run docker: %s" % exc, file=sys.stderr)
        return False


# --- Self-test --------------------------------------------------------------------------------


def default_fixtures_path() -> str:
    return os.path.join(os.path.dirname(os.path.abspath(__file__)), "fixtures", "container-images", "cases.json")


def compare_findings(name: str, expected: dict, findings: List[Finding], failures: List[str]) -> None:
    exit_code = 1 if findings else 0
    if exit_code != expected["exit"]:
        failures.append("%s: expected exit %d, got %d (%s)" % (name, expected["exit"], exit_code, findings))
        return
    wanted = expected.get("findings", [])
    if len(wanted) != len(findings):
        failures.append("%s: expected %d finding(s), got %d: %s" % (name, len(wanted), len(findings), findings))
        return
    for want, have in zip(wanted, findings):
        if want not in have[2]:
            failures.append("%s: expected message containing '%s', got '%s'" % (name, want, have[2]))


def run_retry_case(case: dict, failures: List[str]) -> None:
    name = case["name"]
    scripted = {image: list(results) for image, results in case.get("outcomes", {}).items()}
    calls: Dict[str, int] = {}
    sleeps: List[float] = []

    def runner(image: str) -> bool:
        calls[image] = calls.get(image, 0) + 1
        queue = scripted.get(image, [])
        return bool(queue.pop(0)) if queue else False

    failed = pull_images(case["images"], runner, sleeps.append)
    expected = case["expect"]
    exit_code = 1 if failed else 0
    if exit_code != expected["exit"]:
        failures.append("%s: expected exit %d, got %d (failed %s)" % (name, expected["exit"], exit_code, failed))
    if "calls" in expected and expected["calls"] != calls:
        failures.append("%s: expected calls %s, got %s" % (name, expected["calls"], calls))
    if "sleeps" in expected and [float(item) for item in expected["sleeps"]] != [float(item) for item in sleeps]:
        failures.append("%s: expected sleeps %s, got %s" % (name, expected["sleeps"], sleeps))
    if "failed" in expected and expected["failed"] != failed:
        failures.append("%s: expected failed %s, got %s" % (name, expected["failed"], failed))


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
        kind = case.get("kind")
        if kind == "extract":
            extraction = extract_sources(case["sources"])
            compare_findings(name, case["expect"], extraction.findings, failures)
            if "images" in case["expect"] and case["expect"]["images"] != extraction.images:
                failures.append("%s: expected images %s, got %s" % (name, case["expect"]["images"], extraction.images))
        elif kind == "workflow":
            compare_findings(name, case["expect"], check_workflow(case["file"], case["content"]), failures)
        elif kind == "retry":
            run_retry_case(case, failures)
        else:
            failures.append("%s: unknown kind '%s'" % (name, kind))
    if failures:
        for failure in failures:
            print("SELF-TEST FAIL  %s" % failure)
        print("container-images --self-test: %d failure(s)" % len(failures))
        return 1
    print("container-images --self-test: %d cases passed" % len(cases))
    return 0


# --- CLI --------------------------------------------------------------------------------------


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="Testcontainers image extractor, pre-pull and guard.")
    parser.add_argument("--root", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."),
                        help="repository root (default: derived from this script)")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--list", action="store_true", help="print the sorted, unique image list")
    mode.add_argument("--pull", action="store_true", help="docker pull every image with retries")
    mode.add_argument("--self-test", action="store_true", help="run the offline self-test against the fixture manifest")
    parser.add_argument("--fixtures", default=None, help="fixture manifest for --self-test")
    return parser


def report(findings: List[Finding]) -> None:
    for file_name, number, message in findings:
        print("%s:%d: %s: %s" % (file_name, number, CHECK_ID, message))


def main(argv: Optional[List[str]] = None) -> int:
    args = build_parser().parse_args(argv)
    try:
        if args.self_test:
            return self_test(args.fixtures or default_fixtures_path())
        root = os.path.abspath(args.root)
        extraction = extract_sources(read_tree_sources(root))
        if args.list or args.pull:
            if extraction.findings:
                report(extraction.findings)
                print("container-images: %d finding(s); the image list is incomplete" % len(extraction.findings))
                return 1
            if args.list:
                print("\n".join(extraction.images))
                return 0
            failed = pull_images(extraction.images, docker_pull, time.sleep)
            if failed:
                for image in failed:
                    print("::error::docker pull %s failed after %d attempts" % (image, PULL_ATTEMPTS))
                return 1
            print("container-images: pulled %d image(s)" % len(extraction.images))
            return 0
        findings = extraction.findings + check_workflows_tree(root)
    except UsageError as exc:
        print("container-images: %s" % exc, file=sys.stderr)
        return 2
    report(findings)
    if findings:
        print("container-images: %d finding(s)" % len(findings))
        return 1
    print("container-images: %d image(s) resolved; pre-pull wired in ci.yml and known-defects.yml" % len(extraction.images))
    return 0


if __name__ == "__main__":
    sys.exit(main())
