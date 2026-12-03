#!/usr/bin/env python3
"""Consumer restore check (REL-073 repro; FS-DR-04, stdlib only, Python 3.9+).

Packs every packable src/ project (set from release/discovery.py) to a temp local feed and
restores, for each package, a fresh net10.0 consumer that references only that package at its
packed version. NU1605/NU1603/NU1608 are errors, so a package whose dependency closure does not
restore for a consumer fails here.

Determinism: the consumer nuget.config clears all sources, lists the local feed and nuget.org
only, and maps Dsr.Architecture.* to the local feed (packageSourceMapping), so published
nuget.org packages with the same id/version can never shadow the same-commit ones. The
global-packages folder and the HTTP cache are isolated per run.

Usage:
  consumer-restore.py [--no-build] [--report FILE] [--work-dir DIR] [--today YYYY-MM-DD]
  consumer-restore.py --self-test

Packable projects outside src/Dsr.Architecture.sln must be listed, with tracking and expiry, in
consumer-restore-exceptions.json. In --no-build mode they are restored and built explicitly
before any pack, and every packable project's output assembly must exist.
Exit: 0 all packages PASS, 1 any FAIL or tool failure.
"""
from __future__ import annotations

import argparse
import datetime
import glob
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time
import zipfile
import xml.etree.ElementTree as ET
from typing import Callable, Dict, List, Optional, Sequence, Tuple

HERE = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
FIXTURE = os.path.join(HERE, "fixtures", "consumer-restore", "cases.json")
EXCEPTIONS_FILE = os.path.join(HERE, "consumer-restore-exceptions.json")
SOLUTION_FILE = os.path.join(REPO_ROOT, "src", "Dsr.Architecture.sln")
REGISTER_FIELDS = ("project", "tracking", "reason", "expires")

TARGET_FRAMEWORK = "net10.0"
WATCHED_CODES = ("NU1605", "NU1603", "NU1608")
RETRYABLE_CODES = ("NU1301",)
MAX_ATTEMPTS = 3
BACKOFF_SECONDS = (2, 5)
LOCAL_SOURCE_KEY = "local"
NUGET_SOURCE_KEY = "nuget.org"
NUGET_SOURCE_URL = "https://api.nuget.org/v3/index.json"
OWN_PATTERN = "Dsr.Architecture.*"
RESTORE_TIMEOUT_SECONDS = 600
PACK_TIMEOUT_SECONDS = 1800

_DATE_RE = re.compile(r"^\d{4}-\d{2}-\d{2}$")
_SLN_PROJECT_RE = re.compile(r'^Project\("\{[^}]+\}"\)\s*=\s*"[^"]*",\s*"([^"]+)"', re.MULTILINE)
_CODE_RE = re.compile(r"\b(?:error|warning)\s+(NU\d{4})\b")
_PACKAGE_RES = (
    re.compile(r"Detected package downgrade:\s+(\S+)\s+from"),
    re.compile(r"depends on\s+(\S+)\s+\(>="),
    re.compile(r"Detected package version outside of dependency constraint:.*?requires\s+(\S+)\s+\("),
)


# ---------------------------------------------------------------- pure functions

def classify_output(exit_code: int, output: str) -> Dict[str, object]:
    """Classify one restore run: result PASS|FAIL, NU codes, named packages, messages."""
    codes: List[str] = []
    messages: List[str] = []
    packages: List[str] = []
    for line in output.splitlines():
        match = _CODE_RE.search(line)
        if not match:
            continue
        if match.group(1) not in codes:
            codes.append(match.group(1))
        text = line.strip()
        if text not in messages:
            messages.append(text)
        for regex in _PACKAGE_RES:
            found = regex.search(line)
            if found and found.group(1) not in packages:
                packages.append(found.group(1))
    failed = exit_code != 0 or any(code in WATCHED_CODES for code in codes)
    return {"result": "FAIL" if failed else "PASS", "codes": sorted(codes),
            "packages": packages, "messages": messages}


def is_retryable(output: str) -> bool:
    """Retry only network errors (NU1301) and never when a NU16xx code is present."""
    codes = set(_CODE_RE.findall(output))
    if any(code.startswith("NU16") for code in codes):
        return False
    return any(code in RETRYABLE_CODES for code in codes)


def run_with_retry(runner: Callable[[], Tuple[int, str]],
                   sleeper: Callable[[float], None] = time.sleep) -> Tuple[int, str, int]:
    """Run until success, a non-retryable failure or MAX_ATTEMPTS. Returns (exit, output, attempts)."""
    attempts = 0
    while True:
        attempts += 1
        exit_code, output = runner()
        if exit_code == 0 or not is_retryable(output) or attempts >= MAX_ATTEMPTS:
            return exit_code, output, attempts
        sleeper(BACKOFF_SECONDS[min(attempts - 1, len(BACKOFF_SECONDS) - 1)])


def build_nuget_config(local_feed: str) -> str:
    """nuget.config: clear, local feed + nuget.org only, Dsr.Architecture.* mapped to local."""
    root = ET.Element("configuration")
    sources = ET.SubElement(root, "packageSources")
    ET.SubElement(sources, "clear")
    ET.SubElement(sources, "add", key=LOCAL_SOURCE_KEY, value=local_feed)
    ET.SubElement(sources, "add", key=NUGET_SOURCE_KEY, value=NUGET_SOURCE_URL)
    mapping = ET.SubElement(root, "packageSourceMapping")
    local = ET.SubElement(mapping, "packageSource", key=LOCAL_SOURCE_KEY)
    ET.SubElement(local, "package", pattern=OWN_PATTERN)
    remote = ET.SubElement(mapping, "packageSource", key=NUGET_SOURCE_KEY)
    ET.SubElement(remote, "package", pattern="*")
    ET.indent(root) if hasattr(ET, "indent") else None
    return '<?xml version="1.0" encoding="utf-8"?>\n' + ET.tostring(root, encoding="unicode") + "\n"


def build_consumer_csproj(package_id: str, version: str) -> str:
    return (
        '<Project Sdk="Microsoft.NET.Sdk">\n'
        "  <PropertyGroup>\n"
        "    <TargetFramework>%s</TargetFramework>\n"
        "    <OutputType>Library</OutputType>\n"
        "  </PropertyGroup>\n"
        "  <ItemGroup>\n"
        '    <PackageReference Include="%s" Version="%s" />\n'
        "  </ItemGroup>\n"
        "</Project>\n" % (TARGET_FRAMEWORK, package_id, version)
    )


DOTNET_KINDS = ("restore", "build", "pack", "consumer-restore")
ISOLATED_KINDS = ("consumer-restore",)
FORCED_LANGUAGE = "en"


def dotnet_env(kind: str, base: Dict[str, str], packages_dir: Optional[str] = None,
               http_dir: Optional[str] = None) -> Dict[str, str]:
    """The one place that builds the environment of every dotnet subprocess.

    DOTNET_CLI_UI_LANGUAGE=en is forced for every kind so NU codes and package names parse the
    same in any locale. The isolated NUGET_PACKAGES / HTTP cache apply to consumer restores only.
    """
    if kind not in DOTNET_KINDS:
        raise ValueError("unknown dotnet invocation kind: %s" % kind)
    env = dict(base)
    env["DOTNET_CLI_UI_LANGUAGE"] = FORCED_LANGUAGE
    env["DOTNET_NOLOGO"] = "1"
    env["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
    if kind in ISOLATED_KINDS:
        if not packages_dir or not http_dir:
            raise ValueError("%s requires packages_dir and http_dir" % kind)
        env["NUGET_PACKAGES"] = packages_dir
        env["NUGET_HTTP_CACHE_PATH"] = http_dir
    return env


def restore_command() -> List[str]:
    return ["dotnet", "restore", "-p:WarningsAsErrors=" + "%3B".join(WATCHED_CODES)]


class ToolError(ValueError):
    """Malformed input to the tool itself (register, solution): the run must fail, not guess."""


def _parse_date(text: str) -> datetime.date:
    if not isinstance(text, str) or not _DATE_RE.match(text):
        raise ToolError("not a YYYY-MM-DD date: %r" % (text,))
    try:
        return datetime.date.fromisoformat(text)
    except ValueError:
        raise ToolError("not a valid date: %r" % (text,))


def resolve_today(text: Optional[str]) -> datetime.date:
    """UTC date by default, same semantics as dependency-graph/check.py resolve_today."""
    if text is None:
        return datetime.datetime.now(datetime.timezone.utc).date()
    return _parse_date(text)


def validate_register(data: object) -> List[Dict[str, str]]:
    """Validate a parsed exceptions register and return its entries. Raises ToolError."""
    if not isinstance(data, dict) or not isinstance(data.get("exceptions"), list):
        raise ToolError("register must be an object with an 'exceptions' list")
    seen: List[str] = []
    for index, entry in enumerate(data["exceptions"]):
        label = "exceptions[%d]" % index
        if not isinstance(entry, dict):
            raise ToolError("%s must be an object" % label)
        for field in REGISTER_FIELDS:
            value = entry.get(field)
            if not isinstance(value, str) or not value.strip():
                raise ToolError("%s: missing or empty '%s'" % (label, field))
        project = entry["project"]
        if "\\" in project or project.startswith("/") or not project.endswith(".csproj"):
            raise ToolError("%s: project must be a repo-relative forward-slash csproj path: %s"
                            % (label, project))
        _parse_date(entry["expires"])
        if project in seen:
            raise ToolError("%s: duplicate project %s" % (label, project))
        seen.append(project)
    return list(data["exceptions"])


def load_register_text(text: str) -> List[Dict[str, str]]:
    try:
        data = json.loads(text)
    except ValueError as exc:
        raise ToolError("register is not valid JSON: %s" % exc)
    return validate_register(data)


def load_register(path: str) -> List[Dict[str, str]]:
    try:
        with open(path, encoding="utf-8") as handle:
            return load_register_text(handle.read())
    except OSError as exc:
        raise ToolError("cannot read register %s: %s" % (path, exc))


def parse_solution_members(sln_text: str, sln_dir: str = "src") -> List[str]:
    """Repo-relative forward-slash csproj paths of the solution's projects (folders ignored)."""
    members: List[str] = []
    for raw in _SLN_PROJECT_RE.findall(sln_text):
        path = raw.replace("\\", "/")
        if not path.endswith(".csproj"):
            continue
        members.append(posixpath_normalize(sln_dir + "/" + path))
    return sorted(set(members))


def posixpath_normalize(path: str) -> str:
    import posixpath
    return posixpath.normpath(path.replace("\\", "/"))


def reconcile_exceptions(discovered: Sequence[str], members: Sequence[str],
                         register: Sequence[Dict[str, str]], today: datetime.date) -> List[str]:
    """Packable projects outside the solution vs the register. Returns failure messages."""
    outside = sorted(set(discovered) - set(members))
    listed = {entry["project"]: entry for entry in register}
    failures: List[str] = []
    for project in outside:
        entry = listed.get(project)
        if entry is None:
            failures.append("unlisted: %s is packable but not in src/Dsr.Architecture.sln; add it to the "
                            "solution or list it in consumer-restore-exceptions.json" % project)
        elif today > _parse_date(entry["expires"]):
            failures.append("expired: %s exception %s expired on %s"
                            % (project, entry["tracking"], entry["expires"]))
    for project, entry in sorted(listed.items()):
        if project not in outside:
            failures.append("stale: exception %s (%s) matches no packable project outside the solution"
                            % (entry["tracking"], project))
    return failures


def plan_no_build_steps(excepted: Sequence[str], projects: Sequence[str],
                        build_args: Sequence[str], feed_dir: str) -> List[Tuple[str, List[str]]]:
    """Excepted projects are restored and built first, then every project is packed --no-build."""
    steps: List[Tuple[str, List[str]]] = []
    for project in excepted:
        steps.append(("restore", ["dotnet", "restore", project]))
        steps.append(("build", ["dotnet", "build", project] + list(build_args)))
    for project in projects:
        steps.append(("pack", ["dotnet", "pack", project, "-c", "Release", "--no-build", "-o", feed_dir]))
    return steps


def verify_outputs(projects: Sequence[str], target_path: Callable[[str], str],
                   exists: Callable[[str], bool]) -> List[str]:
    """Each packable project's expected assembly must exist before packing."""
    failures: List[str] = []
    for project in projects:
        path = target_path(project)
        if not path:
            failures.append("missing output: %s has no resolvable TargetPath" % project)
        elif not exists(path):
            failures.append("missing output: %s expected assembly %s does not exist" % (project, path))
    return failures


# ---------------------------------------------------------------- pack and restore

def read_nuspec_identity(nupkg: str) -> Tuple[str, str]:
    with zipfile.ZipFile(nupkg) as archive:
        name = next(n for n in archive.namelist() if n.endswith(".nuspec") and "/" not in n)
        root = ET.fromstring(archive.read(name))
    namespace = root.tag[: root.tag.index("}") + 1] if root.tag.startswith("{") else ""
    metadata = root.find(namespace + "metadata")
    return (metadata.find(namespace + "id").text.strip(),
            metadata.find(namespace + "version").text.strip())


def _run(command: Sequence[str], cwd: str, env: Optional[Dict[str, str]], timeout: int) -> Tuple[int, str]:
    try:
        completed = subprocess.run(list(command), cwd=cwd, env=env, stdout=subprocess.PIPE,
                                   stderr=subprocess.STDOUT, universal_newlines=True, timeout=timeout)
    except (OSError, subprocess.TimeoutExpired) as exc:
        return 1, "cannot run %s: %s" % (command[0], exc)
    return completed.returncode, completed.stdout


def _run_dotnet(kind: str, command: Sequence[str], cwd: str, timeout: int,
                packages_dir: Optional[str] = None, http_dir: Optional[str] = None) -> Tuple[int, str]:
    """The only way this script starts dotnet: the env always comes from dotnet_env."""
    env = dotnet_env(kind, os.environ, packages_dir, http_dir)
    return _run(command, cwd, env, timeout)


def build_and_pack(projects: List[str], feed_dir: str) -> None:
    """Restore + CI-form build + pack --no-build per project (discovery's steps and BUILD_ARGS,
    run here so every dotnet process gets dotnet_env)."""
    import discovery  # type: ignore
    os.makedirs(feed_dir, exist_ok=True)
    for project in projects:
        steps = [
            ("restore", ["dotnet", "restore", project]),
            ("build", ["dotnet", "build", project] + list(discovery.BUILD_ARGS)),
            ("pack", ["dotnet", "pack", project, "-c", "Release", "--no-build", "-o", feed_dir]),
        ]
        for kind, command in steps:
            print("  %s %s" % (kind, os.path.relpath(project, REPO_ROOT)), flush=True)
            code, output = _run_dotnet(kind, command, REPO_ROOT, discovery.BUILD_TIMEOUT_SECONDS)
            if code != 0:
                raise RuntimeError("%s failed for %s (exit %d):\n%s" % (kind, project, code, output))


def _relative(project: str) -> str:
    return os.path.relpath(project, REPO_ROOT).replace(os.sep, "/")


def _target_path(project: str, discovery: object) -> str:
    code, output = _run_dotnet("build", ["dotnet", "msbuild", project, "-getProperty:TargetPath",
                                         "-p:Configuration=Release"], REPO_ROOT,
                               discovery.BUILD_TIMEOUT_SECONDS)  # type: ignore[attr-defined]
    lines = [line.strip() for line in output.splitlines() if line.strip()]
    if code != 0 or len(lines) != 1 or lines[0].startswith("{"):
        raise RuntimeError("cannot resolve a single TargetPath for %s (multi-target?):\n%s" % (project, output))
    return lines[0]


def pack_all(no_build: bool, feed_dir: str, today: Optional[datetime.date] = None) -> List[Tuple[str, str]]:
    sys.path.insert(0, os.path.join(HERE, "release"))
    import discovery  # type: ignore  # imported, not modified

    projects = discovery.discover(REPO_ROOT)
    if not projects:
        raise RuntimeError("discovery found no packable projects")
    register = load_register(EXCEPTIONS_FILE)
    with open(SOLUTION_FILE, encoding="utf-8") as handle:
        members = parse_solution_members(handle.read())
    problems = reconcile_exceptions([_relative(p) for p in projects], members, register,
                                    today or resolve_today(None))
    if problems:
        raise RuntimeError("consumer restore exceptions:\n  " + "\n  ".join(problems))
    if no_build:
        os.makedirs(feed_dir, exist_ok=True)
        tracking = {entry["project"]: entry["tracking"] for entry in register}
        excepted = [p for p in projects if _relative(p) not in members]
        for kind, command in plan_no_build_steps(excepted, projects, discovery.BUILD_ARGS, feed_dir):
            project = command[2]
            if kind == "pack":
                continue
            if kind == "build":
                print("  build (exception %s) %s" % (tracking[_relative(project)], _relative(project)),
                      flush=True)
            code, output = _run_dotnet(kind, command, REPO_ROOT, discovery.BUILD_TIMEOUT_SECONDS)
            if code != 0:
                raise RuntimeError("%s failed for %s (exit %d):\n%s" % (kind, project, code, output))
        missing = verify_outputs(projects, lambda p: _target_path(p, discovery), os.path.isfile)
        if missing:
            raise RuntimeError("\n".join(missing))
        for kind, command in plan_no_build_steps([], projects, discovery.BUILD_ARGS, feed_dir):
            print("  pack %s" % _relative(command[2]), flush=True)
            code, output = _run_dotnet("pack", command, REPO_ROOT, PACK_TIMEOUT_SECONDS)
            if code != 0:
                raise RuntimeError("pack failed for %s:\n%s" % (command[2], output))
    else:
        build_and_pack(projects, feed_dir)
    packages = [read_nuspec_identity(p) for p in sorted(glob.glob(os.path.join(feed_dir, "*.nupkg")))
                if not p.endswith(".symbols.nupkg")]
    if len(packages) != len(projects):
        raise RuntimeError("packed %d packages for %d projects" % (len(packages), len(projects)))
    return packages


def restore_consumer(package_id: str, version: str, work_dir: str, feed_dir: str,
                     packages_dir: str, http_dir: str) -> Dict[str, object]:
    consumer = os.path.join(work_dir, "consumers", package_id)
    os.makedirs(consumer, exist_ok=True)
    with open(os.path.join(consumer, "nuget.config"), "w", encoding="utf-8") as handle:
        handle.write(build_nuget_config(feed_dir))
    with open(os.path.join(consumer, "Consumer.csproj"), "w", encoding="utf-8") as handle:
        handle.write(build_consumer_csproj(package_id, version))
    exit_code, output, attempts = run_with_retry(
        lambda: _run_dotnet("consumer-restore", restore_command(), consumer, RESTORE_TIMEOUT_SECONDS,
                            packages_dir, http_dir))
    outcome = classify_output(exit_code, output)
    outcome.update({"id": package_id, "version": version, "attempts": attempts})
    if outcome["result"] == "FAIL" and not outcome["codes"]:
        outcome["messages"] = [line for line in output.splitlines() if line.strip()][-10:]
    if outcome["result"] == "FAIL" and "NU1301" in outcome["codes"]:
        outcome["network_failure"] = True
    return outcome


def _git(*args: str) -> str:
    code, output = _run(["git"] + list(args), REPO_ROOT, None, 60)
    return output.strip() if code == 0 else ""


def run(no_build: bool, report: Optional[str], work_dir: Optional[str],
        today: Optional[datetime.date] = None) -> int:
    root = work_dir or tempfile.mkdtemp(prefix="consumer-restore-")
    feed_dir = os.path.join(root, "feed")
    packages_dir = os.path.join(root, "nuget-packages")
    http_dir = os.path.join(root, "nuget-http")
    for path in (root, packages_dir, http_dir):
        os.makedirs(path, exist_ok=True)
    try:
        packages = pack_all(no_build, feed_dir, today)
    except Exception as exc:  # tool failure is reported, never hidden
        print("ERROR: %s" % exc, file=sys.stderr)
        return 1
    results = []
    for package_id, version in packages:
        outcome = restore_consumer(package_id, version, root, feed_dir, packages_dir, http_dir)
        results.append(outcome)
        print("%s %s %s %s" % (outcome["result"], package_id, version, ",".join(outcome["codes"]) or "-"),
              flush=True)
        if outcome["result"] == "FAIL":
            for message in outcome["messages"][:5]:
                print("    " + message)
            if outcome.get("network_failure"):
                print("    network failure (NU1301): nuget.org unreachable, not a dependency defect")
    src_clean = subprocess.run(["git", "diff", "--quiet", "HEAD", "--", "src"], cwd=REPO_ROOT).returncode == 0
    document = {"head_sha": _git("rev-parse", "HEAD"), "src_clean": src_clean, "mode":
                "no-build" if no_build else "build", "packages": results}
    if report:
        with open(report, "w", encoding="utf-8") as handle:
            json.dump(document, handle, indent=2)
            handle.write("\n")
    failed = [r for r in results if r["result"] == "FAIL"]
    print("%d package(s), %d FAIL" % (len(results), len(failed)))
    if not work_dir:
        shutil.rmtree(root, ignore_errors=True)
    return 1 if failed else 0


# ---------------------------------------------------------------- self-test

def _raises(action: Callable[[], object]) -> bool:
    try:
        action()
    except ValueError:
        return True
    return False


def _exception_case(case: Dict[str, object], check: Callable[..., None]) -> None:
    """Fixture schema (cases.json "exception_cases"), every case has name and kind:
      reconcile: today, solution (sln text), discovered [paths], register (object),
                 expect_failures [substrings; [] means no failure]
      register:  register (any JSON value) or register_text (raw string), expect_error bool
      sln:       solution, expect_members [paths]
      plan:      excepted [paths], projects [paths], expect_steps ["kind path", ...]
      outputs:   projects [paths], target_paths {project: path}, existing [paths],
                 expect_failures [substrings]
    """
    name = "exceptions.%s" % case["name"]
    kind = case["kind"]
    if kind == "reconcile":
        try:
            register = validate_register(case["register"])
            members = parse_solution_members(case["solution"])
            got = reconcile_exceptions(case["discovered"], members, register, _parse_date(case["today"]))
        except ToolError as exc:
            check(name, False, "unexpected tool error: %s" % exc)
            return
        _check_failures(name, got, case["expect_failures"], check)
    elif kind == "register":
        try:
            if "register_text" in case:
                load_register_text(case["register_text"])
            else:
                validate_register(case["register"])
            raised = False
        except ToolError:
            raised = True
        check(name, raised == bool(case["expect_error"]), "raised=%s" % raised)
    elif kind == "sln":
        check(name, parse_solution_members(case["solution"]) == sorted(case["expect_members"]),
              str(parse_solution_members(case["solution"])))
    elif kind == "plan":
        steps = plan_no_build_steps(case["excepted"], case["projects"], ["-c", "Release", "--no-restore"], "feed")
        got_steps = ["%s %s" % (k, c[2]) for k, c in steps]
        check(name, got_steps == case["expect_steps"], str(got_steps))
        first_pack = next((i for i, (k, _) in enumerate(steps) if k == "pack"), len(steps))
        check(name + ".before-pack", all(k != "pack" for k, _ in steps[:first_pack]) and
              all(k in ("restore", "build") for k, _ in steps[:len(case["excepted"]) * 2]))
    elif kind == "outputs":
        targets = case["target_paths"]
        existing = set(case["existing"])
        got = verify_outputs(case["projects"], lambda p: targets.get(p, ""), existing.__contains__)
        _check_failures(name, got, case["expect_failures"], check)
    else:
        check(name, False, "unknown case kind %r" % kind)


def _check_failures(name: str, got: List[str], expected: Sequence[str], check: Callable[..., None]) -> None:
    check(name + ".count", (len(got) == 0) == (len(expected) == 0), str(got))
    for needle in expected:
        check(name + ".mentions", any(needle in message for message in got), "%r not in %s" % (needle, got))


def self_test() -> int:
    failures: List[str] = []

    def check(name: str, condition: bool, detail: str = "") -> None:
        if not condition:
            failures.append("%s %s" % (name, detail))

    # Retry policy (offline, no fixture needed).
    sleeps: List[float] = []
    calls = {"n": 0}

    def network() -> Tuple[int, str]:
        calls["n"] += 1
        return 1, "error NU1301: Unable to load the service index"

    _, _, attempts = run_with_retry(network, sleeps.append)
    check("retry.nu1301-max-3", attempts == MAX_ATTEMPTS and calls["n"] == MAX_ATTEMPTS, str(attempts))
    check("retry.backoff", len(sleeps) == MAX_ATTEMPTS - 1, str(sleeps))
    calls["n"] = 0

    def downgrade() -> Tuple[int, str]:
        calls["n"] += 1
        return 1, "error NU1605: Detected package downgrade: X from 2.0.0 to 1.0.0"

    _, _, attempts = run_with_retry(downgrade, sleeps.append)
    check("retry.nu1605-never", attempts == 1 and calls["n"] == 1, str(attempts))
    check("retry.mixed-never", not is_retryable("error NU1301: x\nerror NU1605: y"))

    # Every dotnet invocation path goes through _run_dotnet and so gets the forced language.
    seen: List[Tuple[str, Optional[Dict[str, str]]]] = []
    real_run = globals()["_run"]
    globals()["_run"] = lambda command, cwd, env, timeout: (seen.append((command[0], env)) or (0, ""))
    try:
        for kind in DOTNET_KINDS:
            _run_dotnet(kind, ["dotnet", kind], ".", 1, "/p", "/h")
    finally:
        globals()["_run"] = real_run
    check("env.paths-covered", len(seen) == len(DOTNET_KINDS), str(seen))
    check("env.paths-language", all(e and e.get("DOTNET_CLI_UI_LANGUAGE") == "en" for _, e in seen), str(seen))
    check("env.unknown-kind-rejected", _raises(lambda: dotnet_env("x", {})))

    # Committed register: shape only, never expiry (no wall clock).
    try:
        load_register(EXCEPTIONS_FILE)
    except ToolError as exc:
        failures.append("register.committed-shape %s" % exc)

    if not os.path.isfile(FIXTURE):
        failures.append("fixture missing: %s" % FIXTURE)
    else:
        with open(FIXTURE, encoding="utf-8") as handle:
            cases = json.load(handle)
        for case in cases.get("restore_outputs", []):
            got = classify_output(case["exit_code"], case["output"])
            want = case["expect"]
            check("classify.%s.result" % case["name"], got["result"] == want["result"], str(got))
            check("classify.%s.codes" % case["name"], got["codes"] == sorted(want.get("codes", [])), str(got))
            for package in want.get("packages", []):
                check("classify.%s.package" % case["name"], package in got["packages"], str(got))
        for case in cases.get("retry", []):
            check("retry.%s" % case["name"], is_retryable(case["output"]) == case["retryable"])
        config_case = cases.get("nuget_config")
        if config_case:
            root = ET.fromstring(build_nuget_config(config_case["local_feed"]))
            sources = root.find("packageSources")
            tags = [child.tag for child in sources]
            check("config.clear-first", tags and tags[0] == "clear", str(tags))
            adds = {a.get("key"): a.get("value") for a in sources.findall("add")}
            check("config.two-sources", adds == config_case["expected_sources"], str(adds))
            mapped = {s.get("key"): [p.get("pattern") for p in s.findall("package")]
                      for s in root.find("packageSourceMapping").findall("packageSource")}
            check("config.mapping", mapped == config_case["expected_mapping"], str(mapped))
        env_case = cases.get("dotnet_env") or cases.get("isolated_env")
        if env_case:
            base = {"PATH": "x", "DOTNET_CLI_UI_LANGUAGE": "de"}
            for kind in DOTNET_KINDS:
                env = dotnet_env(kind, base, env_case["packages_dir"], env_case["http_dir"])
                check("env.%s.language" % kind, env.get("DOTNET_CLI_UI_LANGUAGE") == "en", str(env))
                isolated = kind in ISOLATED_KINDS
                check("env.%s.packages" % kind,
                      (env.get("NUGET_PACKAGES") == env_case["packages_dir"]) == isolated)
                check("env.%s.http" % kind,
                      (env.get("NUGET_HTTP_CACHE_PATH") == env_case["http_dir"]) == isolated)
            check("env.base-untouched", base["DOTNET_CLI_UI_LANGUAGE"] == "de")
        csproj_case = cases.get("consumer_csproj")
        if csproj_case:
            root = ET.fromstring(build_consumer_csproj(csproj_case["id"], csproj_case["version"]))
            refs = root.findall(".//PackageReference")
            check("csproj.single-reference", len(refs) == 1, str(len(refs)))
            check("csproj.reference", refs and refs[0].get("Include") == csproj_case["id"]
                  and refs[0].get("Version") == csproj_case["version"])
            check("csproj.tfm", root.findtext(".//TargetFramework") == TARGET_FRAMEWORK)
        for case in cases.get("exception_cases", []):
            _exception_case(case, check)
    check("restore.flags", restore_command()[-1] == "-p:WarningsAsErrors=NU1605%3BNU1603%3BNU1608")

    for failure in failures:
        print("FAIL " + failure)
    print("consumer-restore self-test: %s" % ("FAILED" if failures else "OK"))
    return 1 if failures else 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--no-build", action="store_true", help="pack only (CI, after the solution build)")
    parser.add_argument("--report", help="write the per-package JSON report here")
    parser.add_argument("--work-dir", help="keep feed, caches and consumers here (default: temp, removed)")
    parser.add_argument("--self-test", action="store_true", help="run the offline fixture cases")
    parser.add_argument("--today", help="YYYY-MM-DD used for exception expiry (default: UTC date)")
    args = parser.parse_args()
    if args.self_test:
        return self_test()
    try:
        today = resolve_today(args.today)
    except ToolError as exc:
        print("ERROR: --today: %s" % exc, file=sys.stderr)
        return 1
    return run(args.no_build, args.report, args.work_dir, today)


if __name__ == "__main__":
    sys.exit(main())
