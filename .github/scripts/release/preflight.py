"""Preflight: classify every package NEW / IDENTICAL / CONFLICT, then check closure.

C.3: the version number never decides IDENTICAL, and bytes/hashes are never compared.
Equivalence is (a) public-API dumps of every assembly under lib/ref/analyzers in both
directions, (b) normalized nuspec dependency groups, (c) the assembly pairing across target frameworks and the asset folder set.
Informational reasons (is_informational) never make a package CONFLICT.
No known debt is whitelisted.
"""
from __future__ import annotations

import os
import re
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
API_HEADER_PREFIX = "public API of "
TFM_PREFIX = "target framework "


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
    with tempfile.TemporaryDirectory() as workdir:
        out_path = os.path.join(workdir, "apidump.txt")
        command = ["dotnet", "run", apidump, "--", "--out", out_path] + list(assemblies)
        try:
            result = subprocess.run(command, timeout=DUMP_TIMEOUT_SECONDS)
        except (OSError, subprocess.TimeoutExpired) as exc:
            raise PreflightError("cannot run ApiDump: %s" % exc)
        if result.returncode != 0:
            raise PreflightError("ApiDump failed (exit %d); see the output above" % result.returncode)
        if not os.path.isfile(out_path):
            raise PreflightError("ApiDump wrote no dump file: %s" % out_path)
        with open(out_path, "r", encoding="utf-8", newline="") as handle:
            dump_text = handle.read()
    if not dump_text:
        raise PreflightError("ApiDump dump file is empty: %s" % out_path)
    sections: List[List[str]] = []
    for line in dump_text.split("\n"):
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


class _Asset(NamedTuple):
    path: str
    root: str        # lower-cased first segment (lib, ref, analyzers)
    tfm: str         # target framework folder of a lib/ref asset, "" when the path has none
    file_key: str    # lower-cased path below the TFM folder (below the root for analyzers)


class AssemblyPairing(NamedTuple):
    pairs: Tuple[Tuple[str, str], ...]   # (published path, repo path), sorted
    removed: Tuple[str, ...]             # published paths whose file name has no repo counterpart under the root
    added: Tuple[str, ...]               # repo paths whose file name has no published counterpart under the root


_TFM_PATTERN = re.compile(r"^([a-z]+)(\d+(?:\.\d+)*)(.*)$")
_TFM_ROOTS = ("lib", "ref")
_TFM_ADDED_SUFFIX = " (informational)"
_TFM_FAMILY_RANK = {"netstandard": 1, "netcoreapp": 2}
_NET_FRAMEWORK_RANK = 0
_NET_MODERN_RANK = 3
_UNKNOWN_RANK = 4
_FIRST_MODERN_NET_MAJOR = 5


def tfm_order_key(tfm: str) -> Tuple[object, ...]:
    """Version-aware ordering of target framework monikers (net9.0 < net10.0, net48 < netstandard2.0 <
    netcoreapp3.1 < net5.0). The empty moniker (no TFM folder) sorts first; unknown shapes sort last by name."""
    text = tfm.lower()
    if not text:
        return (-1, (), "", text)
    match = _TFM_PATTERN.match(text)
    if match is None:
        return (_UNKNOWN_RANK, (), "", text)
    family, version, suffix = match.groups()
    if family == "net":
        if "." in version:
            parts = tuple(int(x) for x in version.split("."))
            rank = _NET_MODERN_RANK if parts[0] >= _FIRST_MODERN_NET_MAJOR else _NET_FRAMEWORK_RANK
        else:
            parts = tuple(int(c) for c in version)   # net472 -> (4, 7, 2), net48 -> (4, 8)
            rank = _NET_FRAMEWORK_RANK
    elif family in _TFM_FAMILY_RANK:
        rank = _TFM_FAMILY_RANK[family]
        parts = tuple(int(x) for x in version.split("."))
    else:
        return (_UNKNOWN_RANK, (), "", text)
    return (rank, parts, suffix, text)


def _parse_asset(path: str) -> _Asset:
    segments = path.split("/")
    root = segments[0].lower()
    if root in _TFM_ROOTS and len(segments) >= 3:
        return _Asset(path, root, segments[1], "/".join(segments[2:]).lower())
    return _Asset(path, root, "", "/".join(segments[1:]).lower())


def _nearest_tfm(tfm: str, candidates: Sequence[str]) -> str:
    """The lowest candidate that is not lower than tfm, otherwise the highest candidate."""
    ordered = sorted(candidates, key=tfm_order_key)
    key = tfm_order_key(tfm)
    for candidate in ordered:
        if tfm_order_key(candidate) >= key:
            return candidate
    return ordered[-1]


def tfm_changes(repo_paths: Sequence[str], published_paths: Sequence[str]) -> Tuple[Tuple[str, ...], Tuple[str, ...]]:
    """(dropped, added) target framework folders of the lib/ref roots, each de-duplicated and in TFM order.
    dropped: published, no folder of that name in the repo build. added: only in the repo build."""
    def tfms(paths: Sequence[str]) -> Dict[str, str]:
        found: Dict[str, str] = {}
        for item in map(_parse_asset, paths):
            if item.tfm:
                found.setdefault(item.tfm.lower(), item.tfm)
        return found
    repo_tfms = tfms(repo_paths)
    pub_tfms = tfms(published_paths)
    dropped = sorted((v for k, v in pub_tfms.items() if k not in repo_tfms), key=tfm_order_key)
    added = sorted((v for k, v in repo_tfms.items() if k not in pub_tfms), key=tfm_order_key)
    return tuple(dropped), tuple(added)


def pair_assemblies(repo_paths: Sequence[str], published_paths: Sequence[str]) -> AssemblyPairing:
    """Pure pairing of assembly paths by asset root, TFM folder and file name, all case-insensitive.

    1. Same root, same TFM folder and same file name pair.
    2. A published assembly still unpaired pairs, when the repo has its file name under the root, with the repo
       TFM that replaces its folder (dropped folder: the lowest repo TFM not lower than it, otherwise the highest;
       among the repo TFMs that hold that file name).
    3. A repo assembly still unpaired pairs the same way with the published side.
    A file name with no counterpart under the root in any TFM is one-sided (removed / added)."""
    repo = [_parse_asset(p) for p in repo_paths]
    pub = [_parse_asset(p) for p in published_paths]
    repo_by_name: Dict[Tuple[str, str], List[_Asset]] = {}
    pub_by_name: Dict[Tuple[str, str], List[_Asset]] = {}
    for item in repo:
        repo_by_name.setdefault((item.root, item.file_key), []).append(item)
    for item in pub:
        pub_by_name.setdefault((item.root, item.file_key), []).append(item)
    pairs = set()
    paired_pub = set()
    paired_repo = set()
    for old in pub:
        for new in repo_by_name.get((old.root, old.file_key), ()):
            if new.tfm.lower() == old.tfm.lower():
                pairs.add((old.path, new.path))
                paired_pub.add(old.path)
                paired_repo.add(new.path)
    for old in pub:
        candidates = repo_by_name.get((old.root, old.file_key), [])
        if old.path in paired_pub or not candidates:
            continue
        target = _nearest_tfm(old.tfm, [c.tfm for c in candidates])
        new = next(c for c in candidates if c.tfm == target)
        pairs.add((old.path, new.path))
        paired_pub.add(old.path)
        paired_repo.add(new.path)
    for new in repo:
        candidates = pub_by_name.get((new.root, new.file_key), [])
        if new.path in paired_repo or not candidates:
            continue
        target = _nearest_tfm(new.tfm, [c.tfm for c in candidates])
        old = next(c for c in candidates if c.tfm == target)
        pairs.add((old.path, new.path))
        paired_pub.add(old.path)
        paired_repo.add(new.path)
    removed = tuple(sorted(o.path for o in pub if (o.root, o.file_key) not in repo_by_name))
    added = tuple(sorted(n.path for n in repo if (n.root, n.file_key) not in pub_by_name))
    return AssemblyPairing(tuple(sorted(pairs)), removed, added)


def is_informational(reason: str) -> bool:
    """The only place that says which reasons do not make a package CONFLICT."""
    return reason.startswith(TFM_PREFIX) and reason.endswith(_TFM_ADDED_SUFFIX)


def _unexplained_folders(folders: Sequence[str], explained_tfms: Sequence[str], one_sided: Sequence[str]) -> List[str]:
    tfm_set = {t.lower() for t in explained_tfms}
    sided_folders = {p.rsplit("/", 1)[0].lower() for p in one_sided if "/" in p}
    out: List[str] = []
    for folder in folders:
        segments = folder.split("/")
        if segments[0].lower() in _TFM_ROOTS and len(segments) >= 2 and segments[1].lower() in tfm_set:
            continue
        if folder.lower() in sided_folders:
            continue
        out.append(folder)
    return out


def compare(repo: PackageInfo, published: PackageInfo, apidump: str) -> List[str]:
    """Reasons the packages differ; empty list means equivalent. Informational reasons (is_informational)
    may be present on an otherwise equivalent package."""
    reasons: List[str] = []
    if _dependency_view(repo) != _dependency_view(published):
        old = set(_dependency_view(published))
        new = set(_dependency_view(repo))
        for item in sorted(old - new):
            reasons.append("dependency removed or changed: %s" % (item,))
        for item in sorted(new - old):
            reasons.append("dependency added or changed: %s" % (item,))
    dropped, added_tfms = tfm_changes(repo.assembly_paths, published.assembly_paths)
    for tfm in dropped:
        reasons.append("%s%s dropped" % (TFM_PREFIX, tfm))
    for tfm in added_tfms:
        reasons.append("%s%s added%s" % (TFM_PREFIX, tfm, _TFM_ADDED_SUFFIX))
    pairing = pair_assemblies(repo.assembly_paths, published.assembly_paths)
    reasons.extend("assembly removed: %s" % path for path in pairing.removed)
    reasons.extend("assembly added: %s" % path for path in pairing.added)
    only_pub = [f for f in published.asset_folders if f not in repo.asset_folders]
    only_repo = [f for f in repo.asset_folders if f not in published.asset_folders]
    explained = list(dropped) + list(added_tfms)
    one_sided = pairing.removed + pairing.added
    residual_pub = _unexplained_folders(only_pub, explained, one_sided)
    residual_repo = _unexplained_folders(only_repo, explained, one_sided)
    if residual_pub or residual_repo:
        reasons.append("asset folders differ: only in repo=%s only in published=%s" % (residual_repo, residual_pub))
    if not pairing.pairs:
        return reasons
    with tempfile.TemporaryDirectory() as work:
        repo_dir = os.path.join(work, "repo")
        pub_dir = os.path.join(work, "published")
        os.makedirs(repo_dir)
        os.makedirs(pub_dir)
        repo_files = dict(zip(repo.assembly_paths, extract_assemblies(repo, repo_dir)))
        pub_files = dict(zip(published.assembly_paths, extract_assemblies(published, pub_dir)))
        repo_dumps = dump_assemblies(apidump, [repo_files[new] for _, new in pairing.pairs])
        pub_dumps = dump_assemblies(apidump, [pub_files[old] for old, _ in pairing.pairs])
    for (old_path, new_path), new_lines, old_lines in zip(pairing.pairs, repo_dumps, pub_dumps):
        added = sorted(set(new_lines) - set(old_lines))
        removed = sorted(set(old_lines) - set(new_lines))
        if added or removed:
            reasons.append("%s%s (published) vs %s (repo) differs: %d added, %d removed" % (
                API_HEADER_PREFIX, old_path, new_path, len(added), len(removed)))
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
        if any(not is_informational(r) for r in reasons):
            results.append(Classified(package, CONFLICT, tuple(["changed without version bump"] + reasons), latest))
        else:
            results.append(Classified(package, IDENTICAL, tuple(reasons), latest))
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
