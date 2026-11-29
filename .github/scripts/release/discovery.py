"""Project discovery, CI-form build and pack (stdlib only).

Discovery never reads a solution file and never uses a hand-maintained list: the set
is every src/*/*.csproj whose evaluated IsPackable is true. Build and pack are
all-or-nothing and stop at the first failure.
"""
from __future__ import annotations

import glob
import json
import os
import subprocess
from typing import List

BUILD_ARGS = ["-c", "Release", "--no-restore", "-p:TreatWarningsAsErrors=true"]
MSBUILD_TIMEOUT_SECONDS = 300
BUILD_TIMEOUT_SECONDS = 3600


class DiscoveryError(Exception):
    """Discovery, build or pack failed (tool failure, exit 1)."""


def list_candidates(repo_root: str) -> List[str]:
    pattern = os.path.join(repo_root, "src", "*", "*.csproj")
    return sorted(glob.glob(pattern))


def _run(command: List[str], cwd: str, timeout: int) -> subprocess.CompletedProcess:
    try:
        return subprocess.run(command, cwd=cwd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                              universal_newlines=True, timeout=timeout)
    except (OSError, subprocess.TimeoutExpired) as exc:
        raise DiscoveryError("cannot run %s: %s" % (" ".join(command[:3]), exc))


def is_packable(project: str, repo_root: str) -> bool:
    result = _run(["dotnet", "msbuild", project, "-getProperty:IsPackable,PackageId"], repo_root, MSBUILD_TIMEOUT_SECONDS)
    if result.returncode != 0:
        raise DiscoveryError("cannot evaluate IsPackable for %s:\n%s" % (project, result.stdout))
    try:
        text = result.stdout[result.stdout.index("{"):]
        value = json.loads(text)["Properties"]["IsPackable"]
    except (ValueError, KeyError) as exc:
        raise DiscoveryError("unexpected msbuild output for %s: %s" % (project, exc))
    return value.strip().lower() == "true"


def discover(repo_root: str) -> List[str]:
    """Absolute paths of every packable src/*/*.csproj, sorted."""
    return [p for p in list_candidates(repo_root) if is_packable(p, repo_root)]


def build_and_pack(projects: List[str], repo_root: str, packages_dir: str) -> List[str]:
    """Restore + CI-form build + pack --no-build for every project. Stops at the first
    failure with DiscoveryError, so no preflight ever sees a partial set."""
    os.makedirs(packages_dir, exist_ok=True)
    for project in projects:
        steps = [
            ("restore", ["dotnet", "restore", project]),
            ("build", ["dotnet", "build", project] + BUILD_ARGS),
            ("pack", ["dotnet", "pack", project, "-c", "Release", "--no-build", "-o", packages_dir]),
        ]
        for name, command in steps:
            print("  %s %s" % (name, os.path.relpath(project, repo_root)), flush=True)
            result = _run(command, repo_root, BUILD_TIMEOUT_SECONDS)
            if result.returncode != 0:
                raise DiscoveryError("%s failed for %s (exit %d):\n%s" % (name, project, result.returncode, result.stdout))
    return sorted(glob.glob(os.path.join(packages_dir, "*.nupkg")))
