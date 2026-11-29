"""Packed-package metadata and the internal dependency graph (stdlib only).

Reads .nupkg files: nuspec (id, version, dependency groups) and the asset layout
(files under lib/, ref/ and analyzers/). Computes a deterministic topological order
over dependencies whose id starts with the internal prefix. A cycle is an error.
"""
from __future__ import annotations

import heapq
import re
import xml.etree.ElementTree as ET
import zipfile
from typing import Dict, List, NamedTuple, Optional, Sequence, Set, Tuple

from feed import normalize_version

INTERNAL_PREFIX = "Dsr.Architecture."
ASSET_ROOTS = ("lib/", "ref/", "analyzers/")
MAX_NUSPEC_BYTES = 1024 * 1024
_RANGE_LOWER_RE = re.compile(r"^[\[(]\s*([^,\])\s]*)\s*(?:,.*)?[\])]$")


class GraphError(Exception):
    """Unreadable package metadata or a dependency cycle (tool failure)."""


class Dependency(NamedTuple):
    group: str          # target framework moniker of the group, "" when ungrouped
    id: str
    range: str
    include: str
    exclude: str


class PackageInfo(NamedTuple):
    path: str
    id: str
    version: str                      # normalized
    dependencies: Tuple[Dependency, ...]
    assembly_paths: Tuple[str, ...]   # *.dll under lib/, ref/, analyzers/ (sorted)
    asset_folders: Tuple[str, ...]    # directories holding any file under those roots (sorted)


def _local(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def lower_bound(version_range: str) -> str:
    """Declared (minimum) version of a NuGet version range: '1.0.0', '[1.0.0, )', '(1.0.0, 2.0.0)'."""
    text = version_range.strip()
    if not text:
        raise GraphError("empty dependency version range")
    if text[0] in "[(":
        match = _RANGE_LOWER_RE.match(text)
        if not match or not match.group(1):
            raise GraphError("dependency range has no lower bound: %r" % version_range)
        return normalize_version(match.group(1))
    return normalize_version(text)


def read_package(path: str) -> PackageInfo:
    try:
        with zipfile.ZipFile(path) as archive:
            nuspecs = [i for i in archive.infolist() if "/" not in i.filename and i.filename.endswith(".nuspec")]
            if len(nuspecs) != 1:
                raise GraphError("%s: expected exactly one root .nuspec, found %d" % (path, len(nuspecs)))
            if nuspecs[0].file_size > MAX_NUSPEC_BYTES:
                raise GraphError("%s: nuspec larger than %d bytes" % (path, MAX_NUSPEC_BYTES))
            data = archive.read(nuspecs[0])
            names = [i.filename for i in archive.infolist() if not i.filename.endswith("/")]
    except (zipfile.BadZipFile, OSError) as exc:
        raise GraphError("%s: unreadable package (%s)" % (path, exc))
    package_id, version, dependencies = parse_nuspec(data, path)
    assets = sorted(n for n in names if n.startswith(ASSET_ROOTS))
    return PackageInfo(
        path=path,
        id=package_id,
        version=version,
        dependencies=dependencies,
        assembly_paths=tuple(n for n in assets if n.lower().endswith(".dll")),
        asset_folders=tuple(sorted({n.rsplit("/", 1)[0] for n in assets})),
    )


def parse_nuspec(data: bytes, origin: str = "nuspec") -> Tuple[str, str, Tuple[Dependency, ...]]:
    if len(data) > MAX_NUSPEC_BYTES:
        raise GraphError("%s: nuspec too large" % origin)
    head = data.upper()
    if b"<!DOCTYPE" in head or b"<!ENTITY" in head:
        raise GraphError("%s: DTD/entities are not allowed in a nuspec" % origin)
    try:
        root = ET.fromstring(data)
    except ET.ParseError as exc:
        raise GraphError("%s: invalid nuspec XML (%s)" % (origin, exc))
    metadata = next((e for e in root if _local(e.tag) == "metadata"), None)
    if metadata is None:
        raise GraphError("%s: nuspec has no metadata" % origin)
    package_id: Optional[str] = None
    version: Optional[str] = None
    dependencies: List[Dependency] = []
    for element in metadata:
        name = _local(element.tag)
        if name == "id":
            package_id = (element.text or "").strip()
        elif name == "version":
            version = (element.text or "").strip()
        elif name == "dependencies":
            for child in element:
                if _local(child.tag) == "group":
                    group = child.get("targetFramework", "")
                    for dep in child:
                        if _local(dep.tag) == "dependency":
                            dependencies.append(_dependency(group, dep, origin))
                elif _local(child.tag) == "dependency":
                    dependencies.append(_dependency("", child, origin))
    if not package_id or not version:
        raise GraphError("%s: nuspec lacks id or version" % origin)
    try:
        normalized = normalize_version(version)
    except Exception as exc:
        raise GraphError("%s: %s" % (origin, exc))
    return package_id, normalized, tuple(sorted(dependencies))


def _dependency(group: str, element: ET.Element, origin: str) -> Dependency:
    dep_id = element.get("id")
    if not dep_id:
        raise GraphError("%s: dependency without id" % origin)
    return Dependency(group, dep_id, element.get("version", ""), element.get("include", ""), element.get("exclude", ""))


def internal_dependencies(package: PackageInfo) -> List[Dependency]:
    return [d for d in package.dependencies if d.id.startswith(INTERNAL_PREFIX)]


def push_order(packages: Sequence[PackageInfo]) -> List[str]:
    """Deterministic topological order of package ids (dependencies first, ties by id).
    Edges to ids outside the run are ignored here (the closure check owns them)."""
    ids: Set[str] = {p.id for p in packages}
    if len(ids) != len(packages):
        raise GraphError("duplicate package ids in the run")
    needs: Dict[str, Set[str]] = {p.id: {d.id for d in internal_dependencies(p) if d.id in ids and d.id != p.id} for p in packages}
    for package in packages:
        if any(d.id == package.id for d in internal_dependencies(package)):
            raise GraphError("dependency cycle: %s depends on itself" % package.id)
    dependents: Dict[str, Set[str]] = {i: set() for i in ids}
    for pid, deps in needs.items():
        for dep in deps:
            dependents[dep].add(pid)
    remaining = {pid: len(deps) for pid, deps in needs.items()}
    ready = [pid for pid, count in remaining.items() if count == 0]
    heapq.heapify(ready)
    order: List[str] = []
    while ready:
        current = heapq.heappop(ready)
        order.append(current)
        for dependent in dependents[current]:
            remaining[dependent] -= 1
            if remaining[dependent] == 0:
                heapq.heappush(ready, dependent)
    if len(order) != len(ids):
        stuck = sorted(pid for pid, count in remaining.items() if count > 0)
        raise GraphError("dependency cycle among: " + ", ".join(stuck))
    return order
