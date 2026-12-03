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
  consumer-restore.py [--no-build] [--report FILE] [--work-dir DIR]
  consumer-restore.py --self-test
Exit: 0 all packages PASS, 1 any FAIL or tool failure.
"""
from __future__ import annotations

import argparse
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


def pack_all(no_build: bool, feed_dir: str) -> List[Tuple[str, str]]:
    sys.path.insert(0, os.path.join(HERE, "release"))
    import discovery  # type: ignore  # imported, not modified

    projects = discovery.discover(REPO_ROOT)
    if not projects:
        raise RuntimeError("discovery found no packable projects")
    if no_build:
        os.makedirs(feed_dir, exist_ok=True)
        for project in projects:
            print("  pack %s" % os.path.relpath(project, REPO_ROOT), flush=True)
            code, output = _run_dotnet("pack", ["dotnet", "pack", project, "-c", "Release", "--no-build",
                                                "-o", feed_dir], REPO_ROOT, PACK_TIMEOUT_SECONDS)
            if code != 0:
                raise RuntimeError("pack failed for %s:\n%s" % (project, output))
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


def run(no_build: bool, report: Optional[str], work_dir: Optional[str]) -> int:
    root = work_dir or tempfile.mkdtemp(prefix="consumer-restore-")
    feed_dir = os.path.join(root, "feed")
    packages_dir = os.path.join(root, "nuget-packages")
    http_dir = os.path.join(root, "nuget-http")
    for path in (root, packages_dir, http_dir):
        os.makedirs(path, exist_ok=True)
    try:
        packages = pack_all(no_build, feed_dir)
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
    args = parser.parse_args()
    if args.self_test:
        return self_test()
    return run(args.no_build, args.report, args.work_dir)


if __name__ == "__main__":
    sys.exit(main())
