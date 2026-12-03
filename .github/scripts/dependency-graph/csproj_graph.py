"""Shared csproj / Directory.Packages.props reader for check.py (FS-DR-04, stdlib only).

Parses every src/*/*.csproj into immutable records. Everything is read with xml.etree and
the MSBuild namespace is ignored, so Include/Update attributes, child-element <Version> forms
and references inside conditional ItemGroups are all seen: a reference must not be able to
escape the Cardinal Rule 1/2 gates by its syntax.
"""
from __future__ import annotations

import glob
import os
import re
import xml.etree.ElementTree as ET
from dataclasses import dataclass
from typing import Dict, List, Optional, Tuple

DSR_PREFIX = "Dsr.Architecture."
PROPS_RELATIVE_PATH = os.path.join("src", "Directory.Packages.props")


class GraphError(Exception):
    """A project or props file cannot be read (tool failure, exit 1)."""


@dataclass(frozen=True)
class ProjectEdge:
    source: str
    target: str


@dataclass(frozen=True)
class PackageEdge:
    project: str
    package_id: str
    version: Optional[str]
    version_override: Optional[str]

    @property
    def is_dsr(self) -> bool:
        return self.package_id.lower().startswith(DSR_PREFIX.lower())


@dataclass(frozen=True)
class Project:
    name: str
    csproj_path: str
    project_refs: Tuple[ProjectEdge, ...]
    package_refs: Tuple[PackageEdge, ...]
    packable_disabled: bool

    @property
    def directory(self) -> str:
        return os.path.dirname(self.csproj_path)


@dataclass(frozen=True)
class CentralProps:
    path: str
    manage_centrally: Optional[str]
    package_versions: Tuple[Tuple[str, str], ...]
    comments: Tuple[str, ...]


def _local(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def _child_text(element: ET.Element, name: str) -> Optional[str]:
    for child in element:
        if _local(child.tag) == name:
            return (child.text or "").strip()
    return None


def _item_id(element: ET.Element) -> Optional[str]:
    return element.get("Include") or element.get("Update")


def _parse(path: str) -> ET.Element:
    try:
        return ET.parse(path).getroot()
    except (ET.ParseError, OSError) as exc:
        raise GraphError("cannot parse %s: %s" % (path, exc))


def _target_name(csproj_path: str, include: str) -> str:
    resolved = os.path.normpath(os.path.join(os.path.dirname(csproj_path), include.strip().replace("\\", "/")))
    return os.path.splitext(os.path.basename(resolved))[0]


def load_project(csproj_path: str) -> Project:
    root = _parse(csproj_path)
    name = os.path.splitext(os.path.basename(csproj_path))[0]
    project_refs: List[ProjectEdge] = []
    package_refs: List[PackageEdge] = []
    packable_disabled = False
    for element in root.iter():
        tag = _local(element.tag)
        if tag == "ProjectReference":
            include = _item_id(element)
            if include:
                project_refs.append(ProjectEdge(name, _target_name(csproj_path, include)))
        elif tag == "PackageReference":
            package_id = _item_id(element)
            if package_id:
                version = element.get("Version") or _child_text(element, "Version")
                override = element.get("VersionOverride") or _child_text(element, "VersionOverride")
                package_refs.append(PackageEdge(name, package_id.strip(), version, override))
        elif tag == "IsPackable" and (element.text or "").strip().lower() == "false":
            packable_disabled = True
    return Project(name, csproj_path, tuple(project_refs), tuple(package_refs), packable_disabled)


def load_projects(repo_root: str) -> Dict[str, Project]:
    pattern = os.path.join(repo_root, "src", "*", "*.csproj")
    projects: Dict[str, Project] = {}
    for path in sorted(glob.glob(pattern)):
        project = load_project(path)
        projects[project.name] = project
    return projects


def load_props(repo_root: str) -> Optional[CentralProps]:
    path = os.path.join(repo_root, PROPS_RELATIVE_PATH)
    if not os.path.isfile(path):
        return None
    root = _parse(path)
    manage: Optional[str] = None
    versions: List[Tuple[str, str]] = []
    for element in root.iter():
        tag = _local(element.tag)
        if tag == "ManagePackageVersionsCentrally":
            manage = (element.text or "").strip().lower()
        elif tag == "PackageVersion":
            package_id = _item_id(element)
            if package_id:
                version = element.get("Version") or _child_text(element, "Version") or ""
                versions.append((package_id.strip(), version.strip()))
    with open(path, encoding="utf-8") as handle:
        text = handle.read()
    comments = tuple(re.findall(r"<!--(.*?)-->", text, flags=re.DOTALL))
    return CentralProps(path, manage, tuple(versions), comments)
