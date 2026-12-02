"""Defect-register gate (CLAUDE.md section R.7), stdlib only.

parse_register reads only the "## Summary" table of docs/Refactors/Reliability/DefectRegister.md, locating
columns by header name (ID, Severity, Status, Affected packages; Component, when present, is the title).
parse_exceptions / load_exceptions read .github/release-exceptions.json. compute_blocks returns one entry per
(planned package, REL) pair that is CRITICAL and REPRODUCES, unless an exact exception and a matching single
"## Known issues" bullet in docs/Releases/<major>.0/RELEASE-NOTES.md exist.

Every malformed input raises RegisterError, which release.py maps to a tool failure (exit 1), never to
the blocked verdict (exit 2).
"""
from __future__ import annotations

import json
import re
from typing import Any, Callable, Dict, Iterable, List, Optional, Sequence

EXCEPTIONS_SCHEMA = 1
SEVERITY_BLOCKING = "CRITICAL"
STATUS_TOKEN = re.compile(r"(?<![\w-])REPRODUCES(?![\w-])")
REL_PATTERN = re.compile(r"^REL-[0-9]{3,}$")
NO_PACKAGES = "none"
REQUIRED_COLUMNS = ("ID", "Severity", "Status", "Affected packages")
TITLE_COLUMN = "Component"
EXCEPTION_FIELDS = ("package", "version", "rel", "reason", "signed_off_by", "date")
SUMMARY_HEADING = re.compile(r"^##\s+Summary\s*$")
KNOWN_ISSUES_HEADING = re.compile(r"^##\s+Known issues\b", re.IGNORECASE)
SECTION_HEADING = re.compile(r"^##\s")
BULLET = re.compile(r"^\s{0,3}[-*+]\s")
CELL_SPLIT = re.compile(r"(?<!\\)\|")


class RegisterError(Exception):
    """The register or the exceptions file is unreadable or malformed (tool failure, exit 1)."""


def _cells(line: str) -> List[str]:
    body = line.strip()
    if body.startswith("|"):
        body = body[1:]
    if body.endswith("|") and not body.endswith("\\|"):
        body = body[:-1]
    return [c.strip() for c in CELL_SPLIT.split(body)]


def _summary_table(lines: Sequence[str]) -> List[str]:
    start = next((i for i, l in enumerate(lines) if SUMMARY_HEADING.match(l.strip())), None)
    if start is None:
        raise RegisterError("register has no '## Summary' section")
    table: List[str] = []
    for line in lines[start + 1:]:
        if SECTION_HEADING.match(line):
            break
        if line.strip().startswith("|"):
            table.append(line)
        elif table:
            break
    if len(table) < 3:
        raise RegisterError("register '## Summary' has no table with a header, separator and rows")
    return table


def parse_register(text: str, known_ids: Optional[Iterable[str]]) -> List[Dict[str, Any]]:
    """Entries {rel, title, severity, status, packages} from the Summary table.
    known_ids None skips the unknown-package check (release.py, self-test packages with the default register)."""
    known = None if known_ids is None else set(known_ids)
    table = _summary_table(text.splitlines())
    header = _cells(table[0])
    missing = [c for c in REQUIRED_COLUMNS if c not in header]
    if missing:
        raise RegisterError("register Summary table lacks column(s): %s" % ", ".join(missing))
    index = {name: header.index(name) for name in REQUIRED_COLUMNS}
    title_index = header.index(TITLE_COLUMN) if TITLE_COLUMN in header else None
    if not re.fullmatch(r"\|?[\s:|-]+\|?", table[1]) or len(_cells(table[1])) != len(header):
        raise RegisterError("register Summary table has no valid separator row")
    entries: List[Dict[str, Any]] = []
    seen = set()
    for line in table[2:]:
        cells = _cells(line)
        if len(cells) != len(header):
            raise RegisterError("register row has %d cells, header has %d: %s" % (len(cells), len(header), line.strip()[:120]))
        rel = cells[index["ID"]]
        if not REL_PATTERN.match(rel):
            raise RegisterError("register row has a malformed ID %r" % rel)
        if rel in seen:
            raise RegisterError("register lists %s twice" % rel)
        seen.add(rel)
        for name in ("Severity", "Status", "Affected packages"):
            if not cells[index[name]]:
                raise RegisterError("%s has an empty %s cell" % (rel, name))
        raw = cells[index["Affected packages"]]
        packages = [] if raw.lower() == NO_PACKAGES else [p.strip() for p in raw.split(",")]
        if any(not p for p in packages):
            raise RegisterError("%s has an empty entry in Affected packages: %r" % (rel, raw))
        unknown = [] if known is None else sorted(p for p in packages if p not in known)
        if unknown:
            raise RegisterError("%s names unknown package id(s): %s" % (rel, ", ".join(unknown)))
        entries.append({"rel": rel, "title": cells[title_index] if title_index is not None else "",
                        "severity": cells[index["Severity"]], "status": cells[index["Status"]], "packages": packages})
    if not entries:
        raise RegisterError("register Summary table has no rows")
    return entries


def parse_exceptions(text: str, known_ids: Optional[Iterable[str]]) -> List[Dict[str, str]]:
    known = None if known_ids is None else set(known_ids)
    try:
        document = json.loads(text)
    except ValueError as exc:
        raise RegisterError("exceptions file is not valid JSON: %s" % exc)
    if not isinstance(document, dict) or document.get("schema") != EXCEPTIONS_SCHEMA:
        raise RegisterError("exceptions file must be an object with schema %d" % EXCEPTIONS_SCHEMA)
    items = document.get("exceptions")
    if not isinstance(items, list):
        raise RegisterError("exceptions file: 'exceptions' must be a list")
    result: List[Dict[str, str]] = []
    for position, item in enumerate(items):
        if not isinstance(item, dict):
            raise RegisterError("exception #%d is not an object" % position)
        for field in EXCEPTION_FIELDS:
            value = item.get(field)
            if not isinstance(value, str) or not value.strip():
                raise RegisterError("exception #%d: field %r is missing or empty" % (position, field))
        if not REL_PATTERN.match(item["rel"]):
            raise RegisterError("exception #%d: malformed rel %r" % (position, item["rel"]))
        if known is not None and item["package"] not in known:
            raise RegisterError("exception #%d: unknown package id %r" % (position, item["package"]))
        result.append({field: item[field] for field in EXCEPTION_FIELDS})
    return result


def load_exceptions(path: str, known_ids: Optional[Iterable[str]]) -> List[Dict[str, str]]:
    try:
        with open(path, "r", encoding="utf-8") as handle:
            text = handle.read()
    except OSError as exc:
        raise RegisterError("cannot read exceptions file %s: %s" % (path, exc))
    return parse_exceptions(text, known_ids)


def _blocking(entry: Dict[str, Any]) -> bool:
    return entry["severity"].strip().upper() == SEVERITY_BLOCKING and bool(STATUS_TOKEN.search(entry["status"]))


def _token(value: str) -> "re.Pattern[str]":
    return re.compile(r"(?<![\w.\-])" + re.escape(value) + r"(?![\w\-]|\.\w)")


def known_issue_bullets(notes: str) -> List[str]:
    """Each bullet (with its indented continuation lines) under a '## Known issues' heading, as one string."""
    bullets: List[List[str]] = []
    current: Optional[List[str]] = None
    inside = False
    for line in notes.splitlines():
        if SECTION_HEADING.match(line):
            inside = bool(KNOWN_ISSUES_HEADING.match(line))
            current = None
        elif not inside:
            continue
        elif BULLET.match(line):
            current = [line]
            bullets.append(current)
        elif current is not None and line.strip() and line[:1] in (" ", "\t"):
            current.append(line)
        else:
            current = None
    return [" ".join(b) for b in bullets]


def _documented(notes: Optional[str], package: str, version: str, rel: str) -> bool:
    if not notes:
        return False
    patterns = [_token(package), _token(version), _token(rel)]
    return any(all(p.search(b) for p in patterns) for b in known_issue_bullets(notes))


def compute_blocks(entries: Sequence[Dict[str, Any]], plan: Sequence[Dict[str, str]],
                   exceptions: Sequence[Dict[str, str]],
                   notes_for_major: Callable[[int], Optional[str]]) -> List[Dict[str, str]]:
    """Blocks {package, version, rel, title} for the planned (NEW) packages, ordered by plan, then REL."""
    allowed = {(e["package"], e["version"], e["rel"]) for e in exceptions}
    blocks: List[Dict[str, str]] = []
    for item in plan:
        package, version = item["id"], item["version"]
        for entry in entries:
            if not _blocking(entry) or package not in entry["packages"]:
                continue
            if (package, version, entry["rel"]) in allowed and _documented(_notes(notes_for_major, version), package, version, entry["rel"]):
                continue
            blocks.append({"package": package, "version": version, "rel": entry["rel"], "title": entry["title"]})
    return blocks


def _notes(notes_for_major: Callable[[int], Optional[str]], version: str) -> Optional[str]:
    head = version.split(".")[0]
    return notes_for_major(int(head)) if head.isdigit() else None
