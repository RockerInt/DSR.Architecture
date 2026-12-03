#!/usr/bin/env python3
"""Cardinal Rule 1/2 dependency gates and package-management guards (FS-DR-04, stdlib only).

Subcommands (all read allowed-edges.json, the single versioned matrix):
  rule1              project/package edges vs the matrix; expired or stale exceptions
  rule2              per-project third-party PackageReferences of the Rule 2 targets
  cpm                central package management hygiene for src/
  newtonsoft         Newtonsoft.Json must not appear in any restored src/ graph
  legacy-comparison  print legacy-comparison.md (--check verifies the committed copy)
  --self-test        run the fixture cases (.github/scripts/fixtures/dependency-graph/cases.json)

Exit: 0 pass, 1 any FAIL or tool failure. Python 3.9+.
"""
from __future__ import annotations

import argparse
import datetime
import fnmatch
import json
import os
import re
import shutil
import sys
import tempfile
from typing import Any, Dict, List, Optional, Set, Tuple

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import csproj_graph as graph  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
MATRIX_PATH = os.path.join(HERE, "allowed-edges.json")
COMPARISON_PATH = os.path.join(HERE, "legacy-comparison.md")
FIXTURE_PATH = os.path.join(HERE, "..", "fixtures", "dependency-graph", "cases.json")
PROJECT_REF = "ProjectReference"
PACKAGE_REF = "PackageReference"
DEFAULT_EQUAL_REQUIRED = ("Result", "Observability", "Domain", "Application", "TryCatch")
EXACT_VERSION = re.compile(r"^\d+(\.\d+){1,3}(-[0-9A-Za-z][0-9A-Za-z.\-]*)?(\+[0-9A-Za-z.\-]+)?$")
OVERRIDE_LINE = re.compile(
    r"^\s*VersionOverride\s+(\S+)\s+(\S+):\s+(\d{4}-\d{2}-\d{2})\s+(\S.*?)\s*$")


class CheckError(Exception):
    """Tool failure (bad matrix, unreadable file)."""


# ------------------------------------------------------------------ matrix

def load_matrix(path: str) -> Dict[str, Any]:
    try:
        with open(path, encoding="utf-8") as handle:
            matrix = json.load(handle)
    except (OSError, ValueError) as exc:
        raise CheckError("cannot read matrix %s: %s" % (path, exc))
    problems = validate_matrix(matrix)
    if problems:
        raise CheckError("invalid matrix %s:\n  %s" % (path, "\n  ".join(problems)))
    return matrix


def _parse_date(text: Any) -> Optional[datetime.date]:
    try:
        return datetime.date.fromisoformat(text)
    except (TypeError, ValueError):
        return None


def validate_matrix(matrix: Any) -> List[str]:
    if not isinstance(matrix, dict) or matrix.get("schema") != 1:
        return ["schema must be 1"]
    problems: List[str] = []
    for key in ("projects", "dsr_package_references", "rule2", "exceptions"):
        if key not in matrix:
            problems.append("missing key '%s'" % key)
    if problems:
        return problems
    for name, spec in matrix["projects"].items():
        for target in spec.get("project_references", []):
            if target not in matrix["projects"]:
                problems.append("%s allows unknown project %s" % (name, target))
    for target in matrix["rule2"].get("targets", []):
        if target not in matrix["projects"]:
            problems.append("rule2 target %s is not a listed project" % target)
    seen: Set[str] = set()
    for exc in matrix["exceptions"]:
        exc_id = exc.get("id", "?")
        if exc_id in seen:
            problems.append("duplicate exception id %s" % exc_id)
        seen.add(exc_id)
        if exc.get("kind") not in (PROJECT_REF, PACKAGE_REF):
            problems.append("exception %s has invalid kind" % exc_id)
        for field in ("from", "to", "reason"):
            if not exc.get(field):
                problems.append("exception %s lacks '%s'" % (exc_id, field))
        has_expires, has_tracking = "expires" in exc, "tracking" in exc
        if has_expires == has_tracking:
            problems.append("exception %s needs exactly one of expires/tracking" % exc_id)
        if has_expires and _parse_date(exc["expires"]) is None:
            problems.append("exception %s has an invalid expires date" % exc_id)
    return problems


def resolve_today(text: Optional[str]) -> datetime.date:
    if text is None:
        return datetime.datetime.now(datetime.timezone.utc).date()
    parsed = _parse_date(text)
    if parsed is None:
        raise CheckError("--today must be YYYY-MM-DD")
    return parsed


def _edge(source: str, target: str, kind: str) -> str:
    return "%s -> %s (%s)" % (source, target, kind)


def _active_exceptions(matrix: Dict[str, Any], kind: str, today: datetime.date,
                       present: Set[Tuple[str, str]], failures: List[str]) -> Set[Tuple[str, str]]:
    """Exceptions of one kind that are unexpired and match a real edge. Reports expired/stale."""
    active: Set[Tuple[str, str]] = set()
    for exc in matrix["exceptions"]:
        if exc["kind"] != kind:
            continue
        key = (exc["from"], exc["to"])
        label = _edge(exc["from"], exc["to"], kind)
        expires = _parse_date(exc.get("expires")) if "expires" in exc else None
        if expires is not None and today > expires:
            failures.append("FAIL: exception %s expired on %s: %s" % (exc["id"], expires.isoformat(), label))
        elif key not in present:
            failures.append("FAIL: stale exception %s matches no real edge: %s" % (exc["id"], label))
        else:
            active.add(key)
    return active


# ------------------------------------------------------------------ rule 1

def run_rule1(root: str, matrix: Dict[str, Any], today: datetime.date) -> List[str]:
    projects = graph.load_projects(root)
    failures: List[str] = []
    listed = matrix["projects"]
    for name in sorted(projects):
        if name not in listed:
            failures.append("FAIL: %s (project) is not listed in allowed-edges.json" % name)
    for name in sorted(listed):
        if name not in projects:
            failures.append("FAIL: %s (project) is listed in allowed-edges.json but missing from src/" % name)
    present = {(e.source, e.target) for p in projects.values() for e in p.project_refs}
    active = _active_exceptions(matrix, PROJECT_REF, today, present, failures)
    dsr = matrix["dsr_package_references"]
    for name in sorted(projects):
        project = projects[name]
        allowed = set(listed.get(name, {}).get("project_references", []))
        for edge in project.project_refs:
            if edge.target in allowed or (edge.source, edge.target) in active:
                continue
            failures.append("FAIL: %s is not allowed by allowed-edges.json (Cardinal Rule 1)"
                            % _edge(edge.source, edge.target, PROJECT_REF))
        for pkg in project.package_refs:
            if pkg.is_dsr and pkg.package_id not in dsr.get("allowed", []):
                failures.append("FAIL: %s: Dsr.Architecture.* packages must be ProjectReferences"
                                % _edge(pkg.project, pkg.package_id, PACKAGE_REF))
    return failures


# ------------------------------------------------------------------ rule 2

def _forbidden(package_id: str, patterns: List[str]) -> bool:
    return any(fnmatch.fnmatchcase(package_id.lower(), p.lower()) for p in patterns)


def run_rule2(root: str, matrix: Dict[str, Any], today: datetime.date) -> List[str]:
    projects = graph.load_projects(root)
    failures: List[str] = []
    rule2 = matrix["rule2"]
    present = {(p.project, p.package_id) for t in rule2["targets"] if t in projects
               for p in projects[t].package_refs if not p.is_dsr}
    active = _active_exceptions(matrix, PACKAGE_REF, today, present, failures)
    for target in rule2["targets"]:
        if target not in projects:
            failures.append("FAIL: Rule 2 target %s (project) is missing from src/" % target)
            continue
        for pkg in projects[target].package_refs:
            if pkg.is_dsr or not _forbidden(pkg.package_id, rule2["forbidden_packages"]):
                continue
            if (pkg.project, pkg.package_id) in active:
                continue
            failures.append("FAIL: %s: provider package is forbidden in a Rule 2 target (Cardinal Rule 2)"
                            % _edge(pkg.project, pkg.package_id, PACKAGE_REF))
    return failures


# ------------------------------------------------------------------ cpm

def run_cpm(root: str) -> List[str]:
    projects = graph.load_projects(root)
    props = graph.load_props(root)
    failures: List[str] = []
    if props is None:
        return ["FAIL: src/Directory.Packages.props is missing"]
    if props.manage_centrally != "true":
        failures.append("FAIL: src/Directory.Packages.props must set ManagePackageVersionsCentrally=true")
    central = {}
    for package_id, version in props.package_versions:
        central[package_id] = version
        if not EXACT_VERSION.match(version):
            failures.append("FAIL: src/Directory.Packages.props: PackageVersion %s has non-exact version '%s'"
                            % (package_id, version))
    dated = set()
    for comment in props.comments:
        for line in comment.splitlines():
            match = OVERRIDE_LINE.match(line)
            if match and _parse_date(match.group(3)) is not None:
                dated.add((match.group(1), match.group(2)))
    for name in sorted(projects):
        for pkg in projects[name].package_refs:
            where = "%s: PackageReference %s" % (name, pkg.package_id)
            if pkg.version is not None:
                failures.append("FAIL: %s has a Version (%s); versions live in src/Directory.Packages.props"
                                % (where, pkg.version))
            if pkg.version_override is not None:
                if not EXACT_VERSION.match(pkg.version_override):
                    failures.append("FAIL: %s has non-exact VersionOverride '%s'" % (where, pkg.version_override))
                if (name, pkg.package_id) not in dated:
                    failures.append("FAIL: %s has a VersionOverride without a dated '<!-- VersionOverride %s %s: "
                                    "YYYY-MM-DD <reason> -->' entry in src/Directory.Packages.props"
                                    % (where, name, pkg.package_id))
            elif pkg.package_id not in central:
                failures.append("FAIL: %s has no PackageVersion in src/Directory.Packages.props" % where)
    return failures


# ------------------------------------------------------------------ newtonsoft

def run_newtonsoft(root: str) -> List[str]:
    failures: List[str] = []
    for name, project in sorted(graph.load_projects(root).items()):
        if project.packable_disabled:
            continue
        assets = os.path.join(project.directory, "obj", "project.assets.json")
        if not os.path.isfile(assets):
            failures.append("FAIL: %s: obj/project.assets.json is missing; run dotnet restore first" % name)
            continue
        try:
            with open(assets, encoding="utf-8") as handle:
                libraries = json.load(handle)["libraries"]
        except (OSError, ValueError, KeyError, TypeError) as exc:
            failures.append("FAIL: %s: cannot read libraries from project.assets.json (%s)" % (name, exc))
            continue
        for key in sorted(libraries):
            if key.lower().startswith("newtonsoft.json/"):
                failures.append("FAIL: %s: %s is in the restored graph (Newtonsoft.Json is forbidden)" % (name, key))
    return failures


# ------------------------------------------------------------------ legacy comparison

def _short(name: str) -> str:
    return name[len(graph.DSR_PREFIX):] if name.startswith(graph.DSR_PREFIX) else name


def _legacy_allowed(rule: Optional[Dict[str, Any]], project: str, names: List[str]) -> Optional[Set[str]]:
    """Concrete allowed set of a legacy grep rule; None when the legacy job did not check it."""
    if rule is None:
        return None
    flags = re.IGNORECASE if rule.get("ignore_case") else 0
    patterns = [re.compile(p, flags) for p in rule["patterns"]]
    result: Set[str] = set()
    for name in names:
        if name == project:
            continue
        line = '<ProjectReference Include="..\\%s\\%s.csproj" />' % (name, name)
        hit = any(p.search(line) for p in patterns)
        if (rule["mode"] == "allow" and hit) or (rule["mode"] == "deny" and not hit):
            result.add(name)
    return result


def _matrix_allowed(matrix: Dict[str, Any], project: str) -> Set[str]:
    allowed = set(matrix["projects"][project]["project_references"])
    allowed.update(e["to"] for e in matrix["exceptions"] if e["kind"] == PROJECT_REF and e["from"] == project)
    return allowed


def comparison_rows(matrix: Dict[str, Any], fixtures: Dict[str, Any]) -> List[Dict[str, Any]]:
    names = sorted(matrix["projects"])
    rules = {r["project"]: r for r in fixtures.get("legacy_rules", [])}
    rows = []
    for name in names:
        rule = rules.get(name)
        legacy = _legacy_allowed(rule, name, names)
        new = _matrix_allowed(matrix, name)
        if legacy is None:
            relation = "tighter (subset)"
        elif new == legacy:
            relation = "equal"
        elif new < legacy:
            relation = "tighter (subset)"
        else:
            relation = "looser"
        rows.append({"project": name, "rule": rule, "legacy": legacy, "matrix": new, "relation": relation})
    return rows


def _cell(text: str) -> str:
    return text.replace("|", "\\|")


def _set_text(values: Optional[Set[str]]) -> str:
    if values is None:
        return "(not checked: any project)"
    return ", ".join(sorted(_short(v) for v in values)) if values else "(none)"


def render_comparison(matrix: Dict[str, Any], fixtures: Dict[str, Any]) -> str:
    rows = comparison_rows(matrix, fixtures)
    out = [
        "# Legacy comparison (R-DEP-4)",
        "",
        "Generated by `python3 .github/scripts/dependency-graph/check.py legacy-comparison`. Do not edit by hand.",
        "",
        "Old rule: the grep script of the parent `ci.yml` `dependency-direction` job. New rule: "
        "`allowed-edges.json`. The legacy set is each grep regex applied to every `src/` project name.",
        "",
        "| Project | Legacy rule (parent ci.yml) | Legacy allowed set | Matrix allowed set | Relation |",
        "|---------|-----------------------------|--------------------|--------------------|----------|",
    ]
    for row in rows:
        rule = row["rule"]
        text = "not checked by the legacy job" if rule is None else "%s (ci.yml %s)" % (rule["text"], rule["ci_lines"])
        out.append("| %s | %s | %s | %s | %s |" % (
            _short(row["project"]), _cell(text), _cell(_set_text(row["legacy"])),
            _cell(_set_text(row["matrix"])), row["relation"]))
    out += ["", "## Injected-edge failures (self-test)", ""]
    cases = {c["id"]: c for c in fixtures.get("cases", [])}
    for case_id in fixtures.get("injected_edges", []):
        failures = run_case(cases[case_id], matrix) if case_id in cases else ["(missing case %s)" % case_id]
        for line in failures:
            out.append("- `%s`" % line)
    out.append("")
    return "\n".join(out)


def load_fixtures(path: str) -> Dict[str, Any]:
    try:
        with open(path, encoding="utf-8") as handle:
            return json.load(handle)
    except (OSError, ValueError) as exc:
        raise CheckError("cannot read fixtures %s: %s" % (path, exc))


# ------------------------------------------------------------------ self-test tree synthesis

def _csproj(refs: List[str], packages: List[str]) -> str:
    body = "".join('    <ProjectReference Include="..\\%s\\%s.csproj" />\n' % (t, t) for t in refs)
    body += "".join('    <PackageReference Include="%s" />\n' % p for p in packages)
    return '<Project Sdk="Microsoft.NET.Sdk">\n  <ItemGroup>\n%s  </ItemGroup>\n</Project>\n' % body


def _props(package_ids: List[str]) -> str:
    items = "".join('    <PackageVersion Include="%s" Version="1.0.0" />\n' % p for p in sorted(set(package_ids)))
    return ("<Project>\n  <PropertyGroup>\n    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>\n"
            "  </PropertyGroup>\n  <ItemGroup>\n%s  </ItemGroup>\n</Project>\n" % items)


def _write(root: str, relative: str, text: str) -> None:
    path = os.path.join(root, relative)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as handle:
        handle.write(text)


def synthesize_base(root: str, matrix: Dict[str, Any]) -> None:
    """A tree that exactly matches the matrix (allowed edges + active exceptions), with empty assets."""
    package_ids: List[str] = []
    for name, spec in matrix["projects"].items():
        refs = list(spec["project_references"])
        refs += [e["to"] for e in matrix["exceptions"] if e["kind"] == PROJECT_REF and e["from"] == name]
        pkgs = [e["to"] for e in matrix["exceptions"] if e["kind"] == PACKAGE_REF and e["from"] == name]
        package_ids += pkgs
        _write(root, "src/%s/%s.csproj" % (name, name), _csproj(refs, pkgs))
        _write(root, "src/%s/obj/project.assets.json" % name, '{"libraries": {}}\n')
    _write(root, "src/Directory.Packages.props", _props(package_ids))


def _insert_item(root: str, relative: str, item: str, condition: Optional[str] = None) -> None:
    path = os.path.join(root, relative)
    with open(path, encoding="utf-8") as handle:
        text = handle.read()
    opening = "<ItemGroup Condition=\"%s\">" % condition if condition else "<ItemGroup>"
    text = text.replace("</Project>", "  %s\n%s  </ItemGroup>\n</Project>" % (opening, item))
    with open(path, "w", encoding="utf-8") as handle:
        handle.write(text)


def _props_add(root: str, package_id: str) -> None:
    path = os.path.join(root, "src", "Directory.Packages.props")
    with open(path, encoding="utf-8") as handle:
        text = handle.read()
    entry = '    <PackageVersion Include="%s" Version="1.0.0" />\n' % package_id
    with open(path, "w", encoding="utf-8") as handle:
        handle.write(text.replace("  </ItemGroup>\n</Project>", entry + "  </ItemGroup>\n</Project>"))


def apply_op(root: str, op: Dict[str, Any]) -> None:
    kind = op["op"]
    if kind == "add_project_reference":
        target = op["to"]
        _insert_item(root, "src/%s/%s.csproj" % (op["from"], op["from"]),
                     '    <ProjectReference Include="..\\%s\\%s.csproj" />\n' % (target, target))
    elif kind == "add_package_reference":
        attr = "Update" if op.get("update") else "Include"
        extra = ""
        if op.get("version") is not None and not op.get("child_version"):
            extra += ' Version="%s"' % op["version"]
        if op.get("version_override") is not None:
            extra += ' VersionOverride="%s"' % op["version_override"]
        if op.get("child_version") and op.get("version") is not None:
            item = '    <PackageReference %s="%s"%s>\n      <Version>%s</Version>\n    </PackageReference>\n' % (
                attr, op["id"], extra, op["version"])
        else:
            item = '    <PackageReference %s="%s"%s />\n' % (attr, op["id"], extra)
        _insert_item(root, "src/%s/%s.csproj" % (op["project"], op["project"]), item, op.get("condition"))
        if op.get("central", True) and op.get("version_override") is None:
            _props_add(root, op["id"])
    elif kind == "remove_package_reference":
        path = os.path.join(root, "src", op["project"], "%s.csproj" % op["project"])
        with open(path, encoding="utf-8") as handle:
            lines = [ln for ln in handle.read().splitlines(True) if 'Include="%s"' % op["id"] not in ln]
        with open(path, "w", encoding="utf-8") as handle:
            handle.write("".join(lines))
    elif kind == "remove_project":
        shutil.rmtree(os.path.join(root, "src", op["project"]))
    elif kind == "write_file":
        _write(root, op["path"], op["text"])
    elif kind == "delete_file":
        os.remove(os.path.join(root, op["path"]))
    else:
        raise CheckError("unknown fixture op '%s'" % kind)


def run_case(case: Dict[str, Any], real_matrix: Dict[str, Any]) -> List[str]:
    """Run one fixture case in a temp tree and return its FAIL lines."""
    matrix = case.get("matrix", real_matrix)
    root = tempfile.mkdtemp(prefix="dep-graph-case-")
    try:
        if case.get("base", "matrix") == "matrix":
            synthesize_base(root, matrix)
        for op in case.get("ops", []):
            apply_op(root, op)
        today = resolve_today(case.get("today"))
        command = case["command"]
        if command == "rule1":
            return run_rule1(root, matrix, today)
        if command == "rule2":
            return run_rule2(root, matrix, today)
        if command == "cpm":
            return run_cpm(root)
        if command == "newtonsoft":
            return run_newtonsoft(root)
        raise CheckError("unknown fixture command '%s'" % command)
    finally:
        shutil.rmtree(root, ignore_errors=True)


# ------------------------------------------------------------------ self-test

def self_test(fixture_path: str) -> int:
    matrix = load_matrix(MATRIX_PATH)
    fixtures = load_fixtures(fixture_path)
    errors: List[str] = []

    for case in fixtures.get("cases", []):
        try:
            failures = run_case(case, matrix)
        except (CheckError, graph.GraphError, KeyError, OSError) as exc:
            errors.append("case %s raised %r" % (case.get("id"), exc))
            continue
        expect_fail = case.get("expect") == "fail"
        if expect_fail != bool(failures):
            errors.append("case %s expected %s but got %s" % (
                case.get("id"), "fail" if expect_fail else "pass", failures or "pass"))
        for needle in case.get("messages", []):
            if not any(needle in line for line in failures):
                errors.append("case %s: no failure line contains %r (got %s)" % (case.get("id"), needle, failures))

    case_ids = {c.get("id") for c in fixtures.get("cases", [])}
    injected = fixtures.get("injected_edges", [])
    if len(injected) != 3 or not set(injected) <= case_ids:
        errors.append("fixtures must name exactly three existing injected_edges cases")

    for label, failures in (("real rule1", run_rule1(REPO_ROOT, matrix, resolve_today(None))),
                            ("real rule2", run_rule2(REPO_ROOT, matrix, resolve_today(None))),
                            ("real cpm", run_cpm(REPO_ROOT))):
        if failures:
            errors.append("%s on the real src/ failed: %s" % (label, failures))

    rows = comparison_rows(matrix, fixtures)
    required = fixtures.get("legacy_equal", list(DEFAULT_EQUAL_REQUIRED))
    for row in rows:
        short = _short(row["project"])
        if row["relation"] == "looser":
            errors.append("legacy comparison: %s is looser than the legacy rule" % short)
        if short in required and row["relation"] != "equal":
            errors.append("legacy comparison: %s must be equal, is %s" % (short, row["relation"]))
    errors += _comparison_freshness(matrix, fixtures)

    for line in errors:
        print("SELF-TEST FAIL: %s" % line)
    print("dependency-graph self-test: %s (%d cases)" % ("FAILED" if errors else "OK", len(fixtures.get("cases", []))))
    return 1 if errors else 0


def _comparison_freshness(matrix: Dict[str, Any], fixtures: Dict[str, Any]) -> List[str]:
    expected = render_comparison(matrix, fixtures)
    try:
        with open(COMPARISON_PATH, encoding="utf-8") as handle:
            committed = handle.read()
    except OSError:
        return ["legacy-comparison.md is missing; run check.py legacy-comparison --write"]
    if committed != expected:
        return ["legacy-comparison.md is stale; regenerate with check.py legacy-comparison --write"]
    return []


# ------------------------------------------------------------------ cli

def _report(failures: List[str], ok_message: str) -> int:
    for line in failures:
        print(line)
    if failures:
        return 1
    print(ok_message)
    return 0


def main(argv: Optional[List[str]] = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--self-test", action="store_true", help="run the fixture cases")
    parser.add_argument("--fixtures", default=FIXTURE_PATH, help="fixture file (default: the committed one)")
    common = argparse.ArgumentParser(add_help=False)
    common.add_argument("--root", default=REPO_ROOT, help="repository root (default: this checkout)")
    common.add_argument("--matrix", default=MATRIX_PATH)
    common.add_argument("--today", default=None, help="YYYY-MM-DD, for tests only")
    sub = parser.add_subparsers(dest="command")
    sub.add_parser("rule1", parents=[common])
    sub.add_parser("rule2", parents=[common])
    sub.add_parser("cpm", parents=[common])
    sub.add_parser("newtonsoft", parents=[common])
    legacy = sub.add_parser("legacy-comparison", parents=[common])
    legacy.add_argument("--check", action="store_true", help="verify the committed legacy-comparison.md")
    legacy.add_argument("--write", action="store_true", help="regenerate legacy-comparison.md")
    args = parser.parse_args(argv)
    try:
        if args.self_test:
            return self_test(args.fixtures)
        if args.command is None:
            parser.error("a subcommand or --self-test is required")
        root = os.path.abspath(args.root)
        if args.command == "cpm":
            return _report(run_cpm(root), "cpm: ALL CHECKS PASSED")
        if args.command == "newtonsoft":
            return _report(run_newtonsoft(root), "newtonsoft: no Newtonsoft.Json in any restored src/ graph")
        matrix = load_matrix(args.matrix)
        if args.command == "rule1":
            return _report(run_rule1(root, matrix, resolve_today(args.today)),
                           "Dependency direction (Cardinal Rule 1): ALL CHECKS PASSED")
        if args.command == "rule2":
            return _report(run_rule2(root, matrix, resolve_today(args.today)),
                           "Provider package leakage (Cardinal Rule 2): ALL CHECKS PASSED")
        text = render_comparison(matrix, load_fixtures(args.fixtures))
        if args.write:
            with open(COMPARISON_PATH, "w", encoding="utf-8") as handle:
                handle.write(text)
            return 0
        if args.check:
            return _report(_comparison_freshness(matrix, load_fixtures(args.fixtures)), "legacy-comparison.md is fresh")
        sys.stdout.write(text)
        return 0
    except (CheckError, graph.GraphError) as exc:
        print("ERROR: %s" % exc)
        return 1


if __name__ == "__main__":
    sys.exit(main())
