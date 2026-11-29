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
MEMBERS_SUMMARY_PREFIX = "  members: "
REMOVED_MEMBER_PREFIX = "  removed member: "
ADDED_MEMBER_PREFIX = "  added member: "
CHANGED_MEMBER_PREFIX = "  changed member: "
ASSEMBLY_LINE_PREFIX = "assembly "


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


def _method_name(rest: str) -> str:
    """Name of a method line body '<vis> [mods] <Name><generics>(...'. A compiler-synthesized name
    that itself starts with '<' (the record '<Clone>$') runs from that '<' through its matching '>'
    and the following characters up to the generic list."""
    start = rest.find("<")
    if start < 0:
        return ""
    if start > 0 and rest[start - 1] != " ":
        return rest[:start].rsplit(" ", 1)[-1]
    depth = 0
    end = start
    while end < len(rest):
        if rest[end] == "<":
            depth += 1
        elif rest[end] == ">":
            depth -= 1
            if depth == 0:
                break
        end += 1
    end += 1
    while end < len(rest) and rest[end] not in "<( ":
        end += 1
    return rest[start:end]


def member_key(line: str) -> str:
    """The member a dump line belongs to (an overload set, accessor, ctor or type is one member).

    assembly <n> -> assembly;  <T>|type|... -> <T>|type;  <O>|method|<vis> [mods] <Name><...>(...
    -> <O>|method|<Name>;  <O>|field|<vis> [mods] <Name> : ... -> <O>|field|<Name>;
    <O>|property|<Name>(...) -> <O>|property|<Name>;  <O>|event|<Name> : ... -> <O>|event|<Name>.
    Any other shape raises PreflightError; a line is never skipped."""
    if line.startswith(ASSEMBLY_LINE_PREFIX):
        return "assembly"
    parts = line.split("|", 2)
    if len(parts) != 3 or not parts[0] or not parts[2]:
        raise PreflightError("unparseable ApiDump line: %r" % line)
    owner, kind, rest = parts
    name = ""
    if kind == "type":
        return "%s|type" % owner
    if kind == "method":
        name = _method_name(rest)
    elif kind == "field":
        head = rest.split(" : ", 1)[0] if " : " in rest else ""
        name = head.rsplit(" ", 1)[-1]
    elif kind == "property":
        name = rest.split("(", 1)[0] if "(" in rest else ""
    elif kind == "event":
        name = rest.split(" : ", 1)[0] if " : " in rest else ""
    else:
        raise PreflightError("unknown member kind %r in ApiDump line: %r" % (kind, line))
    if not name or " " in name:
        raise PreflightError("unparseable ApiDump line: %r" % line)
    return "%s|%s|%s" % (owner, kind, name)


def member_changes(old_lines: Sequence[str], new_lines: Sequence[str]) -> Tuple[Tuple[str, ...], Tuple[str, ...], Tuple[str, ...]]:
    """(removed, added, changed) member keys, each sorted and de-duplicated.
    removed: only in old (published). added: only in new (repo). changed: on both sides with different line sets."""
    old_by_key: Dict[str, set] = {}
    new_by_key: Dict[str, set] = {}
    for line in old_lines:
        old_by_key.setdefault(member_key(line), set()).add(line)
    for line in new_lines:
        new_by_key.setdefault(member_key(line), set()).add(line)
    removed = tuple(sorted(set(old_by_key) - set(new_by_key)))
    added = tuple(sorted(set(new_by_key) - set(old_by_key)))
    changed = tuple(sorted(k for k in set(old_by_key) & set(new_by_key) if old_by_key[k] != new_by_key[k]))
    return removed, added, changed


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
            removed_keys, added_keys, changed_keys = member_changes(old_lines, new_lines)
            reasons.append("%s%d removed, %d added, %d changed" % (
                MEMBERS_SUMMARY_PREFIX, len(removed_keys), len(added_keys), len(changed_keys)))
            reasons.extend(REMOVED_MEMBER_PREFIX + key for key in removed_keys)
            reasons.extend(ADDED_MEMBER_PREFIX + key for key in added_keys)
            reasons.extend(CHANGED_MEMBER_PREFIX + key for key in changed_keys)
            for line in removed[:MAX_DIFF_LINES_SHOWN]:
                reasons.append("  - %s" % line)
            if len(removed) > MAX_DIFF_LINES_SHOWN:
                reasons.append("  (%d more removed signature lines not shown)" % (len(removed) - MAX_DIFF_LINES_SHOWN))
            for line in added[:MAX_DIFF_LINES_SHOWN]:
                reasons.append("  + %s" % line)
            if len(added) > MAX_DIFF_LINES_SHOWN:
                reasons.append("  (%d more added signature lines not shown)" % (len(added) - MAX_DIFF_LINES_SHOWN))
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
