#!/usr/bin/env python3
"""Release preflight CLI (stdlib only, Python 3.9+).

    release.py guard [--event E] [--ref R] [--sha S] [--dry-run true|false] [--main-ref origin/main] [--repo-root DIR]
    release.py run   [--dry-run] [--repo-root DIR] [--out-dir DIR] [--feed STUB_DIR] [--packages-dir DIR] [--apidump FILE]
                      [--register FILE] [--exceptions FILE] [--release-notes-root DIR]
    release.py push  --plan FILE [--source SOURCE]

Exit codes
    0  releasable (run) / guard accepted / push finished
    2  blocked: CONFLICT or dependency-closure failure (run), guard rule violated
    1  tool failure: ANY unexpected exception, bad arguments, unreachable or malformed feed,
       build/pack failure, dependency cycle, push failure

`run` writes into --out-dir (default ./release-out):
    release-report.json  release-report.md  release-plan.json  packages/ (when it packs)
and appends report.to_summary(...) to $GITHUB_STEP_SUMMARY when that variable is set.
release-report.md/.json and stdout always hold the complete lists; the step summary may abbreviate a
long member list, always with an exact "... and N more" line.
--feed (a local directory with the flat-container layout) and --packages-dir (pre-packed
.nupkg input, skips discovery/build/pack) exist for the self-test only; the workflows
never pass them. Without --feed the live nuget.org feed is used.

release-report.json fields: schema, dry_run, verdict (releasable|blocked), discovered,
counts{NEW,IDENTICAL,CONFLICT}, push_order[ids of NEW packages], already_published[ids],
closure_failures[messages], packages[{id, version, feed_latest, classification, reasons[],
closure (ok|failed|n/a), closure_failures[], push_position (1-based, NEW only, else null)}].
A CONFLICT's reasons (compare order): dependency lines; "target framework <tfm> dropped" (CONFLICT);
"target framework <tfm> added (informational)"; "assembly removed: <path>" (published only) and
"assembly added: <path>" (repo only), both CONFLICT; a residual "asset folders differ: ..." line; then, per
differing assembly pair (paired by root, TFM folder and file name; a dropped TFM pairs with the repo TFM that
replaces it), the header "public API of <published path> (published) vs <repo path> (repo) differs: <a> added,
<r> removed", "  members: <R> removed, <A> added, <C> changed", then every member key as
"  removed member: <key>" / "  added member: <key>" / "  changed member: <key>" (complete, sorted), then up
to 5 "  - <line>" and "  + <line>" signature lines each followed, when capped, by
"(<k> more ... lines not shown)". Informational lines (preflight.is_informational) can also appear on an
IDENTICAL package; they never change the verdict or the counts, and the Markdown report and job summary list
them under "### Informational".
register_blocks[{package, version, rel, title}] (always present, empty when none): every NEW package of
the push set that a CRITICAL REPRODUCES entry of the defect register names (CLAUDE.md section R.7) and that has no
exception. A non-empty list forces verdict blocked (exit 2). Inputs: --register (default
docs/Refactors/Reliability/DefectRegister.md), --exceptions (default .github/release-exceptions.json) and
--release-notes-root (default docs/Releases), all under --repo-root; they exist for the self-test only. A
malformed register or exceptions file is a tool failure (exit 1). Unknown package ids are checked against
the packed set (the nupkgs under --packages-dir, else the discovered projects), except when --packages-dir is
given without --register (self-test fixtures against the real register).
Packages are listed in dependency order. release-plan.json repeats verdict and dry_run and
lists packages[{id, version, file, sha256}] in push order; push refuses a plan that is not
releasable or came from a dry run.

Fixture schema: .github/scripts/fixtures/release/cases.json documents the self-test cases.
"""
from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
import tempfile
from typing import List, Optional

import discovery
import graph
import preflight
import push
import register
import report
from feed import Feed

EXIT_OK = 0
EXIT_TOOL_FAILURE = 1
EXIT_BLOCKED = 2
TAG_PATTERN = re.compile(r"^release/[0-9]{4}\.[0-9]{2}\.[0-9]{2}(\.[0-9]+)?$")
TAG_REF_PREFIX = "refs/tags/"
MAIN_REF = "refs/heads/main"
SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(SCRIPT_DIR, "..", "..", ".."))
DEFAULT_REGISTER = os.path.join("docs", "Refactors", "Reliability", "DefectRegister.md")
DEFAULT_EXCEPTIONS = os.path.join(".github", "release-exceptions.json")
DEFAULT_NOTES_ROOT = os.path.join("docs", "Releases")


class _Parser(argparse.ArgumentParser):
    def error(self, message: str):  # argparse would exit 2, which means "blocked" here
        self.print_usage(sys.stderr)
        sys.stderr.write("error: %s\n" % message)
        sys.exit(EXIT_TOOL_FAILURE)


# ---------------------------------------------------------------- guard
def guard(event: str, ref: str, sha: str, dry_run: str, main_ref: str, repo_root: str) -> int:
    problems: List[str] = []
    if event == "push":
        if not ref.startswith(TAG_REF_PREFIX):
            problems.append("push event outside a tag ref: %s" % ref)
        elif not TAG_PATTERN.match(ref[len(TAG_REF_PREFIX):]):
            problems.append("tag %r does not match %s" % (ref[len(TAG_REF_PREFIX):], TAG_PATTERN.pattern))
    elif event == "workflow_dispatch":
        if dry_run.strip().lower() == "false" and ref != MAIN_REF:
            problems.append("a non-dry-run dispatch must run from %s, got %s" % (MAIN_REF, ref))
    else:
        problems.append("unsupported event %r" % event)
    if not sha:
        problems.append("no commit sha given")
    else:
        completed = subprocess.run(["git", "merge-base", "--is-ancestor", sha, main_ref], cwd=repo_root,
                                   stdout=subprocess.PIPE, stderr=subprocess.PIPE, universal_newlines=True)
        if completed.returncode == 1:
            problems.append("commit %s is not an ancestor of %s" % (sha, main_ref))
        elif completed.returncode != 0:
            raise RuntimeError("git merge-base failed (exit %d): %s" % (completed.returncode, completed.stderr.strip()))
    for problem in problems:
        print("guard: %s" % problem, file=sys.stderr)
    if problems:
        return EXIT_BLOCKED
    print("guard: ok (%s %s)" % (event, ref))
    return EXIT_OK


# ---------------------------------------------------------------- run
def run(args: argparse.Namespace) -> int:
    repo_root = os.path.abspath(args.repo_root)
    out_dir = os.path.abspath(args.out_dir)
    os.makedirs(out_dir, exist_ok=True)
    feed = Feed(args.feed)
    if args.packages_dir:
        nupkgs = sorted(os.path.join(args.packages_dir, f) for f in os.listdir(args.packages_dir) if f.endswith(".nupkg"))
        discovered = len(nupkgs)
    else:
        projects = discovery.discover(repo_root)
        if not projects:
            raise discovery.DiscoveryError("no packable src/*/*.csproj found")
        print("discovered %d packable projects:" % len(projects))
        for project in projects:
            print("  " + os.path.relpath(project, repo_root))
        nupkgs = discovery.build_and_pack(projects, repo_root, os.path.join(out_dir, "packages"))
        discovered = len(projects)
        if len(nupkgs) != discovered:
            raise discovery.DiscoveryError("packed %d packages for %d projects" % (len(nupkgs), discovered))
    if not nupkgs:
        raise discovery.DiscoveryError("no packages to evaluate")
    packages = [graph.read_package(p) for p in nupkgs]
    order = graph.push_order(packages)  # a cycle stops the run before any network access
    with tempfile.TemporaryDirectory() as scratch:
        classified = preflight.classify(packages, feed, os.path.abspath(args.apidump), scratch)
    closure = preflight.closure(classified, feed)
    blocks = _register_blocks(args, repo_root, packages, classified)
    document = report.build(classified, closure, order, args.dry_run, discovered, register_blocks=blocks)
    markdown = report.to_markdown(document)
    _write(os.path.join(out_dir, "release-report.json"), report.to_json(document))
    _write(os.path.join(out_dir, "release-report.md"), markdown)
    _write(os.path.join(out_dir, "release-plan.json"), json.dumps(_plan(document, classified), indent=2) + "\n")
    print(markdown)
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as handle:
            handle.write(report.to_summary(document) + "\n")
    return EXIT_OK if document["verdict"] == report.VERDICT_RELEASABLE else EXIT_BLOCKED


def _register_blocks(args: argparse.Namespace, repo_root: str, packages: List[graph.PackageInfo],
                     classified: List[preflight.Classified]) -> List[dict]:
    register_path = args.register or os.path.join(REPO_ROOT, DEFAULT_REGISTER)
    exceptions_path = args.exceptions or os.path.join(REPO_ROOT, DEFAULT_EXCEPTIONS)
    notes_root = args.release_notes_root or os.path.join(REPO_ROOT, DEFAULT_NOTES_ROOT)
    # The default register names the repo's real packages. With the self-test-only --packages-dir and no
    # explicit --register the packed ids are fixtures, so the unknown-id check is skipped there; it is
    # covered by the real-register self-test against the discovery ids.
    known_ids = None if (args.packages_dir and not args.register) else {p.id for p in packages}
    try:
        with open(register_path, "r", encoding="utf-8") as handle:
            entries = register.parse_register(handle.read(), known_ids)
    except OSError as exc:
        raise register.RegisterError("cannot read register %s: %s" % (register_path, exc))
    exceptions = register.load_exceptions(exceptions_path, known_ids)
    plan = [{"id": c.package.id, "version": c.package.version} for c in classified if c.classification == preflight.NEW]

    def notes_for_major(major: int) -> Optional[str]:
        path = os.path.join(notes_root, "%d.0" % major, "RELEASE-NOTES.md")
        try:
            with open(path, "r", encoding="utf-8") as handle:
                return handle.read()
        except FileNotFoundError:
            return None

    return register.compute_blocks(entries, plan, exceptions, notes_for_major)


def _plan(document: dict, classified: List[preflight.Classified]) -> dict:
    by_id = {c.package.id: c.package for c in classified}
    entries = []
    for pid in document["push_order"]:
        package = by_id[pid]
        entries.append({"id": pid, "version": package.version, "file": os.path.abspath(package.path),
                        "sha256": push.sha256_of(package.path)})
    return {"schema": 1, "verdict": document["verdict"], "dry_run": document["dry_run"],
            "already_published": document["already_published"], "packages": entries}


def _write(path: str, text: str) -> None:
    with open(path, "w", encoding="utf-8") as handle:
        handle.write(text)


# ---------------------------------------------------------------- cli
def _parser() -> argparse.ArgumentParser:
    parser = _Parser(description="Release preflight")
    sub = parser.add_subparsers(dest="command", required=True, parser_class=_Parser)
    g = sub.add_parser("guard")
    g.add_argument("--event", default=os.environ.get("GITHUB_EVENT_NAME", ""))
    g.add_argument("--ref", default=os.environ.get("GITHUB_REF", ""))
    g.add_argument("--sha", default=os.environ.get("GITHUB_SHA", ""))
    g.add_argument("--dry-run", default="", help="dispatch input: 'false' means a real release, anything else a dry run")
    g.add_argument("--main-ref", default="origin/main")
    g.add_argument("--repo-root", default=".")
    r = sub.add_parser("run")
    r.add_argument("--dry-run", action="store_true")
    r.add_argument("--repo-root", default=".")
    r.add_argument("--out-dir", default="release-out")
    r.add_argument("--feed", default=None, help="local flat-container directory (self-test only)")
    r.add_argument("--packages-dir", default=None, help="pre-packed .nupkg directory (self-test only)")
    r.add_argument("--register", default=None, help="defect register file (self-test only)")
    r.add_argument("--exceptions", default=None, help="release exceptions file (self-test only)")
    r.add_argument("--release-notes-root", default=None, help="directory holding <major>.0/RELEASE-NOTES.md (self-test only)")
    r.add_argument("--apidump", default=os.path.join(SCRIPT_DIR, "ApiDump.cs"))
    p = sub.add_parser("push")
    p.add_argument("--plan", required=True)
    p.add_argument("--source", default=None, help="push source (default nuget.org); a local folder for self-tests")
    return parser


def main(argv: Optional[List[str]] = None) -> int:
    try:
        args = _parser().parse_args(argv)
        if args.command == "guard":
            return guard(args.event, args.ref, args.sha, args.dry_run, args.main_ref, args.repo_root)
        if args.command == "run":
            return run(args)
        pushed = push.push_plan(args.plan, args.source)
        print("pushed %d package(s)" % len(pushed))
        return EXIT_OK
    except SystemExit:
        raise
    except Exception as exc:  # any unexpected failure is a tool failure, never 0 or 2
        print("release tool failure: %s: %s" % (type(exc).__name__, exc), file=sys.stderr)
        return EXIT_TOOL_FAILURE


if __name__ == "__main__":
    sys.exit(main())
