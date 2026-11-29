"""Pushes the plan's NEW packages, one at a time, in plan order (stdlib only).

Never prints the command line or the environment. The API key comes only from the
environment variable named API_KEY_ENV. A duplicate push is never tolerated: the
first failing push stops the run.
"""
from __future__ import annotations

import hashlib
import json
import os
import subprocess
from typing import Any, Dict, List, Optional

API_KEY_ENV = "NUGET_API_KEY"
DEFAULT_SOURCE = "https://api.nuget.org/v3/index.json"
PUSH_TIMEOUT_SECONDS = 900


class PushError(Exception):
    """A push could not start or failed (tool failure, exit 1)."""


def sha256_of(path: str) -> str:
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def load_plan(plan_path: str) -> Dict[str, Any]:
    try:
        with open(plan_path, "r", encoding="utf-8") as handle:
            plan = json.load(handle)
    except (OSError, ValueError) as exc:
        raise PushError("cannot read plan %s: %s" % (plan_path, exc))
    if plan.get("verdict") != "releasable":
        raise PushError("plan verdict is %r, refusing to push" % plan.get("verdict"))
    if plan.get("dry_run"):
        raise PushError("plan was produced by a dry run, refusing to push")
    return plan


def push_plan(plan_path: str, source: Optional[str] = None) -> List[str]:
    """Push every plan entry in order. Returns the 'id version' strings pushed."""
    plan = load_plan(plan_path)
    target = source or DEFAULT_SOURCE
    entries = plan.get("packages", [])
    for entry in plan.get("already_published", []):
        print("already published (skipped): %s" % entry)
    key = os.environ.get(API_KEY_ENV, "")
    is_remote = "://" in target
    if is_remote and not key:
        raise PushError("%s is not set" % API_KEY_ENV)
    for entry in entries:  # verify everything before the first push
        path = entry["file"]
        if not os.path.isfile(path):
            raise PushError("package file missing: %s" % path)
        if sha256_of(path) != entry["sha256"]:
            raise PushError("SHA-256 mismatch for %s %s, refusing to push" % (entry["id"], entry["version"]))
    pushed: List[str] = []
    for entry in entries:
        label = "%s %s" % (entry["id"], entry["version"])
        if sha256_of(entry["file"]) != entry["sha256"]:
            raise PushError("SHA-256 mismatch for %s, refusing to push" % label)
        command = ["dotnet", "nuget", "push", entry["file"], "--source", target]
        if key:
            command += ["--api-key", key]
        print("pushing %s" % label, flush=True)
        try:
            result = subprocess.run(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                    universal_newlines=True, timeout=PUSH_TIMEOUT_SECONDS)
        except (OSError, subprocess.TimeoutExpired) as exc:
            raise PushError("push failed for %s (%s)" % (label, type(exc).__name__))
        output = result.stdout.replace(key, "***") if key else result.stdout
        if result.returncode != 0:
            raise PushError("push failed for %s (exit %d):\n%s" % (label, result.returncode, output))
        pushed.append(label)
    return pushed
