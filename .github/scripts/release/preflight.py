"""Preflight: classify every package NEW / IDENTICAL / CONFLICT, then check closure.

C.3: the version number never decides IDENTICAL, and bytes/hashes are never compared.
Equivalence is (a) public-API dumps of every assembly under lib/ref/analyzers in both
directions, (b) normalized nuspec dependency groups, (c) the asset folder set.
No known debt is whitelisted.
"""
from __future__ import annotations

import os
import subprocess
import tempfile
from typing import Dict, List, NamedTuple, Optional, Sequence, Tuple

from feed import Feed, normalize_version
from graph import INTERNAL_PREFIX, PackageInfo, internal_dependencies, lower_bound, read_package

NEW = "NEW"
IDENTICAL = "IDENTICAL"
CONFLICT = "CONFLICT"
DUMP_TIMEOUT_SECONDS = 600
MAX_DIFF_LINES_SHOWN = 5
DUMP_HEADER_PREFIX = "# apidump-format "


class PreflightError(Exception):
    """The comparison itself could not run (tool failure, exit 1)."""


class Classified(NamedTuple):
    package: PackageInfo
    classification: str
    reasons: Tuple[str, ...]
    feed_latest: Optional[str]


class Closure(NamedTuple):
    failures: Dict[str, Tuple[str, ...]]   # package id -> messages


def dump_assemblies(apidump: str, assemblies: Sequence[str]) -> List[List[str]]:
    """One ApiDump invocation for several assemblies; returns the sorted lines per assembly."""
    if not assemblies:
        return []
    command = ["dotnet", "run", apidump, "--"] + list(assemblies)
    try:
        result = subprocess.run(command, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                universal_newlines=True, timeout=DUMP_TIMEOUT_SECONDS)
    except (OSError, subprocess.TimeoutExpired) as exc:
        raise PreflightError("cannot run ApiDump: %s" % exc)
    if result.returncode != 0:
        raise PreflightError("ApiDump failed (exit %d):\n%s" % (result.returncode, result.stderr or result.stdout))
    sections: List[List[str]] = []
    for line in result.stdout.split("\n"):
        if not line:
            continue
        if line.startswith(DUMP_HEADER_PREFIX):
            continue
        if line.startswith("=== "):
            sections.append([])
        elif sections:
            sections[-1].append(line)
        else:
            raise PreflightError("unexpected ApiDump output: %r" % line)
    if len(sections) != len(assemblies):
        raise PreflightError("ApiDump returned %d sections for %d assemblies" % (len(sections), len(assemblies)))
    return sections


def extract_assemblies(package: PackageInfo, destination: str) -> List[str]:
    import zipfile
    paths: List[str] = []
    with zipfile.ZipFile(package.path) as archive:
        for index, name in enumerate(package.assembly_paths):
            target = os.path.join(destination, "%d.dll" % index)
            with open(target, "wb") as handle:
                handle.write(archive.read(name))
            paths.append(target)
    return paths


def _dependency_view(package: PackageInfo) -> List[Tuple[str, str, str, str, str]]:
    return sorted((d.group.lower(), d.id.lower(), d.range, d.include, d.exclude) for d in package.dependencies)


def compare(repo: PackageInfo, published: PackageInfo, apidump: str) -> List[str]:
    """Reasons the packages differ; empty list means equivalent."""
    reasons: List[str] = []
    if _dependency_view(repo) != _dependency_view(published):
        old = set(_dependency_view(published))
        new = set(_dependency_view(repo))
        for item in sorted(old - new):
            reasons.append("dependency removed or changed: %s" % (item,))
        for item in sorted(new - old):
            reasons.append("dependency added or changed: %s" % (item,))
    if repo.asset_folders != published.asset_folders:
        reasons.append("asset folders differ: repo=%s published=%s" % (list(repo.asset_folders), list(published.asset_folders)))
    if repo.assembly_paths != published.assembly_paths:
        reasons.append("assembly set differs: repo=%s published=%s" % (list(repo.assembly_paths), list(published.assembly_paths)))
        return reasons
    with tempfile.TemporaryDirectory() as work:
        repo_dir = os.path.join(work, "repo")
        pub_dir = os.path.join(work, "published")
        os.makedirs(repo_dir)
        os.makedirs(pub_dir)
        repo_files = extract_assemblies(repo, repo_dir)
        pub_files = extract_assemblies(published, pub_dir)
        repo_dumps = dump_assemblies(apidump, repo_files)
        pub_dumps = dump_assemblies(apidump, pub_files)
    for name, new_lines, old_lines in zip(repo.assembly_paths, repo_dumps, pub_dumps):
        added = sorted(set(new_lines) - set(old_lines))
        removed = sorted(set(old_lines) - set(new_lines))
        if added or removed:
            reasons.append("public API of %s differs: %d added, %d removed" % (name, len(added), len(removed)))
            for line in removed[:MAX_DIFF_LINES_SHOWN]:
                reasons.append("  - %s" % line)
            for line in added[:MAX_DIFF_LINES_SHOWN]:
                reasons.append("  + %s" % line)
    return reasons


def classify(packages: Sequence[PackageInfo], feed: Feed, apidump: str, scratch: str) -> List[Classified]:
    results: List[Classified] = []
    for package in packages:
        listed = feed.versions(package.id)
        latest = feed.latest(package.id) if listed else None
        if listed is None or package.version not in listed:
            results.append(Classified(package, NEW, (), latest))
            continue
        target = os.path.join(scratch, "%s.%s.published.nupkg" % (package.id, package.version))
        feed.download(package.id, package.version, target)
        published = read_package(target)
        if published.id.lower() != package.id.lower() or published.version != package.version:
            raise PreflightError("published package identity mismatch for %s %s" % (package.id, package.version))
        reasons = compare(package, published, apidump)
        if reasons:
            results.append(Classified(package, CONFLICT, tuple(["changed without version bump"] + reasons), latest))
        else:
            results.append(Classified(package, IDENTICAL, (), latest))
    return results


def closure(classified: Sequence[Classified], feed: Feed) -> Closure:
    """Every internal dependency of every NEW package must, at its declared (lower-bound)
    version, be NEW or IDENTICAL in this run, or exist on the feed. Collects all failures."""
    by_id = {c.package.id: c for c in classified}
    failures: Dict[str, List[str]] = {}
    for item in classified:
        if item.classification != NEW:
            continue
        seen = set()
        for dep in internal_dependencies(item.package):
            declared = lower_bound(dep.range)
            key = (dep.id, declared)
            if key in seen:
                continue
            seen.add(key)
            reason = _closure_reason(dep.id, declared, by_id, feed)
            if reason is not None:
                failures.setdefault(item.package.id, []).append(
                    "dependency closure: %s %s requires %s %s (%s)" % (item.package.id, item.package.version, dep.id, declared, reason))
    return Closure({k: tuple(v) for k, v in failures.items()})


def _closure_reason(dep_id: str, declared: str, by_id: Dict[str, Classified], feed: Feed) -> Optional[str]:
    in_run = by_id.get(dep_id)
    if in_run is not None and in_run.package.version == declared:
        if in_run.classification == CONFLICT:
            return "dependency is CONFLICT: changed without version bump"
        return None
    if feed.has_version(dep_id, declared):
        return None
    return "not in this release and not on nuget.org"
