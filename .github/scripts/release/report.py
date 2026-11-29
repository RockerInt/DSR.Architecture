"""Markdown and JSON rendering of the preflight result (stdlib only)."""
from __future__ import annotations

import json
from typing import Any, Dict, List, Optional, Sequence

from preflight import CONFLICT, IDENTICAL, NEW, Classified, Closure

REPORT_SCHEMA = 1
VERDICT_RELEASABLE = "releasable"
VERDICT_BLOCKED = "blocked"


def build(classified: Sequence[Classified], closure_result: Closure, order: Sequence[str], dry_run: bool,
          discovered: int) -> Dict[str, Any]:
    """The report document. Packages are ordered by push order (all ids, then id)."""
    position_of = {pid: i for i, pid in enumerate(order)}
    new_ids = [pid for pid in order if any(c.package.id == pid and c.classification == NEW for c in classified)]
    push_position = {pid: i + 1 for i, pid in enumerate(new_ids)}
    packages: List[Dict[str, Any]] = []
    for item in sorted(classified, key=lambda c: (position_of[c.package.id], c.package.id)):
        failures = list(closure_result.failures.get(item.package.id, ()))
        if item.classification != NEW:
            closure_status = "n/a"
        else:
            closure_status = "failed" if failures else "ok"
        packages.append({
            "id": item.package.id,
            "version": item.package.version,
            "feed_latest": item.feed_latest,
            "classification": item.classification,
            "reasons": list(item.reasons),
            "closure": closure_status,
            "closure_failures": failures,
            "push_position": push_position.get(item.package.id),
        })
    all_failures = [m for p in packages for m in p["closure_failures"]]
    blocked = any(p["classification"] == CONFLICT for p in packages) or bool(all_failures)
    return {
        "schema": REPORT_SCHEMA,
        "dry_run": dry_run,
        "verdict": VERDICT_BLOCKED if blocked else VERDICT_RELEASABLE,
        "discovered": discovered,
        "counts": {
            NEW: sum(1 for p in packages if p["classification"] == NEW),
            IDENTICAL: sum(1 for p in packages if p["classification"] == IDENTICAL),
            CONFLICT: sum(1 for p in packages if p["classification"] == CONFLICT),
        },
        "push_order": new_ids,
        "already_published": [p["id"] for p in packages if p["classification"] == IDENTICAL],
        "closure_failures": all_failures,
        "packages": packages,
    }


def to_json(report: Dict[str, Any]) -> str:
    return json.dumps(report, indent=2, sort_keys=True) + "\n"


def to_markdown(report: Dict[str, Any]) -> str:
    counts = report["counts"]
    lines = [
        "## Release preflight%s" % (" (dry run)" if report["dry_run"] else ""),
        "",
        "Discovered: %d | NEW: %d | IDENTICAL: %d | CONFLICT: %d | Verdict: **%s**" % (
            report["discovered"], counts[NEW], counts[IDENTICAL], counts[CONFLICT], report["verdict"]),
        "",
        "| Package | Repo version | nuget.org latest | Classification | Closure | Push position |",
        "|---|---|---|---|---|---|",
    ]
    for p in report["packages"]:
        lines.append("| %s | %s | %s | %s | %s | %s |" % (
            p["id"], p["version"], p["feed_latest"] or "-", p["classification"], p["closure"],
            p["push_position"] if p["push_position"] is not None else "-"))
    if report["already_published"]:
        lines += ["", "Already published (skipped): " + ", ".join(report["already_published"])]
    conflicts = [p for p in report["packages"] if p["classification"] == CONFLICT]
    if conflicts:
        lines += ["", "### Conflicts"]
        for p in conflicts:
            lines.append("- %s %s" % (p["id"], p["version"]))
            lines.extend("  - %s" % r for r in p["reasons"])
    if report["closure_failures"]:
        lines += ["", "### Dependency closure failures"]
        lines.extend("- %s" % m for m in report["closure_failures"])
    lines += ["", "Push order: " + (" -> ".join(report["push_order"]) if report["push_order"] else "(nothing to push)"), ""]
    return "\n".join(lines)
