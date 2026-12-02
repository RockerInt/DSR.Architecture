"""Markdown and JSON rendering of the preflight result (stdlib only)."""
from __future__ import annotations

import json
from typing import Any, Dict, List, Optional, Sequence

from preflight import (ADDED_MEMBER_PREFIX, CHANGED_MEMBER_PREFIX, CONFLICT, IDENTICAL, NEW,
                       REMOVED_MEMBER_PREFIX, Classified, Closure, is_informational)

REPORT_SCHEMA = 1
VERDICT_RELEASABLE = "releasable"
VERDICT_BLOCKED = "blocked"
MAX_SUMMARY_MEMBERS_SHOWN = 20
MEMBER_PREFIXES = (REMOVED_MEMBER_PREFIX, ADDED_MEMBER_PREFIX, CHANGED_MEMBER_PREFIX)


def build(classified: Sequence[Classified], closure_result: Closure, order: Sequence[str], dry_run: bool,
          discovered: int, register_blocks: Optional[Sequence[Dict[str, str]]] = None) -> Dict[str, Any]:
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
    blocks = [dict(b) for b in (register_blocks or ())]
    blocked = any(p["classification"] == CONFLICT for p in packages) or bool(all_failures) or bool(blocks)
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
        "register_blocks": blocks,
        "packages": packages,
    }


def to_json(report: Dict[str, Any]) -> str:
    return json.dumps(report, indent=2, sort_keys=True) + "\n"


def _abbreviate_members(reasons: Sequence[str]) -> List[str]:
    """Show the first MAX_SUMMARY_MEMBERS_SHOWN lines of each run of one member kind and state the omitted count."""
    out: List[str] = []
    index = 0
    while index < len(reasons):
        prefix = next((p for p in MEMBER_PREFIXES if reasons[index].startswith(p)), None)
        if prefix is None:
            out.append(reasons[index])
            index += 1
            continue
        end = index
        while end < len(reasons) and reasons[end].startswith(prefix):
            end += 1
        run = reasons[index:end]
        out.extend(run[:MAX_SUMMARY_MEMBERS_SHOWN])
        if len(run) > MAX_SUMMARY_MEMBERS_SHOWN:
            out.append("  \u2026 and %d more, see the report artifact" % (len(run) - MAX_SUMMARY_MEMBERS_SHOWN))
        index = end
    return out


def to_summary(report: Dict[str, Any]) -> str:
    """Like to_markdown, but member lists longer than MAX_SUMMARY_MEMBERS_SHOWN are abbreviated
    with an exact omitted count, and conflict reasons sit in a text fence (shown literally)."""
    return _render(report, summary=True)


def to_markdown(report: Dict[str, Any]) -> str:
    return _render(report, summary=False)


def _render(report: Dict[str, Any], summary: bool) -> str:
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
            if summary:
                lines.append("")
                lines.append("```text")
                lines.extend(_abbreviate_members(p["reasons"]))
                lines.append("```")
            else:
                lines.extend("  - %s" % r for r in p["reasons"])
    informational = [(p, [r for r in p["reasons"] if is_informational(r)])
                     for p in report["packages"] if p["classification"] != CONFLICT]
    informational = [(p, rs) for p, rs in informational if rs]
    if informational:
        lines += ["", "### Informational"]
        for p, rs in informational:
            lines.append("- %s %s" % (p["id"], p["version"]))
            lines.extend("  - %s" % r for r in rs)
    if report["closure_failures"]:
        lines += ["", "### Dependency closure failures"]
        lines.extend("- %s" % m for m in report["closure_failures"])
    if report.get("register_blocks"):
        lines += ["", "### Register blocks (CLAUDE.md \u00a7R.7)"]
        lines.extend("- %s %s: %s %s" % (b["package"], b["version"], b["rel"], b["title"]) for b in report["register_blocks"])
    lines += ["", "Push order: " + (" -> ".join(report["push_order"]) if report["push_order"] else "(nothing to push)"), ""]
    return "\n".join(lines)
