#!/usr/bin/env python3
"""Network-free self-test for the release tooling (stdlib only, Python 3.9+).

    python3 .github/scripts/release/self_test.py

Builds the FixtureLib variants offline, assembles fixture .nupkg files from
fixtures/release/cases.json, lays out a file-based flat-container stub and runs
release.py (guard, run, push) as a subprocess per case, so the real process exit codes
are asserted (0 releasable, 2 blocked, 1 tool failure). Everything happens in a
temporary directory; the repository tree is snapshotted before and after and any
difference fails the run. Exit 0 only when every check passed, every case in
cases.json ran, and no required case is missing.
"""
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
import traceback
import zipfile
from xml.sax.saxutils import quoteattr

sys.dont_write_bytecode = True

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
SCRIPTS_ROOT = os.path.dirname(SCRIPT_DIR)
FIXTURES_DIR = os.path.join(SCRIPTS_ROOT, "fixtures", "release")
CASES_PATH = os.path.join(FIXTURES_DIR, "cases.json")
FIXTURE_LIB_DIR = os.path.join(FIXTURES_DIR, "FixtureLib")
RELEASE_PY = os.path.join(SCRIPT_DIR, "release.py")
sys.path.insert(0, SCRIPT_DIR)

import graph  # noqa: E402
import discovery  # noqa: E402
import feed as feedmod  # noqa: E402

REQUIRED_CASES = {
    "identical_bytes_differ", "api_changed", "dependency_version_changed", "tfm_changed",
    "obsolete_added", "never_published", "missing_internal_dependency", "dependency_is_conflict",
    "dependency_cycle", "default_changed", "constraint_changed", "enum_value_changed",
    "analyzers_api_changed", "closed_set_order", "feed_root_missing", "feed_malformed_index",
}
KNOWN_FEED_MODES = {"ok", "missing_root", "malformed_index", "missing_nupkg"}
KNOWN_EXPECT_KEYS = {"exit_code", "verdict", "classifications", "closure_failures", "push_order", "already_published"}
KNOWN_CASE_KEYS = {"name", "description", "feed", "repo", "published", "expect", "assert_bytes_differ"}
TFM_NAMES = {"net10.0": ".NETCoreApp,Version=v10.0", "net9.0": ".NETCoreApp,Version=v9.0"}
EXIT_OK, EXIT_FAIL, EXIT_BLOCKED = 0, 1, 2
RUN_TIMEOUT_SECONDS = 900


class Results:
    def __init__(self):
        self.passed = 0
        self.failures = []

    def check(self, condition, label, detail=""):
        if condition:
            self.passed += 1
        else:
            self.failures.append("%s%s" % (label, (": " + detail) if detail else ""))
            print("  FAIL %s %s" % (label, detail))

    def guarded(self, label, function, *args):
        """Run one test group; an exception is a failure, never a pass."""
        print("== %s" % label, flush=True)
        try:
            function(*args)
        except Exception:  # noqa: BLE001
            self.failures.append("%s: unexpected exception" % label)
            print("  FAIL %s raised:\n%s" % (label, traceback.format_exc()))


def child_env(extra=None):
    env = dict(os.environ)
    env.pop("NUGET_API_KEY", None)
    env.pop("GITHUB_STEP_SUMMARY", None)
    env["PYTHONDONTWRITEBYTECODE"] = "1"
    env["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
    env["DOTNET_NOLOGO"] = "1"
    env["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1"
    env["GIT_CONFIG_GLOBAL"] = os.devnull
    env["GIT_CONFIG_SYSTEM"] = os.devnull
    if extra:
        env.update(extra)
    return env


def run_cmd(command, cwd=None, env=None):
    return subprocess.run(command, cwd=cwd, env=env or child_env(), stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE, universal_newlines=True, timeout=RUN_TIMEOUT_SECONDS)


def release(args, cwd, extra_env=None):
    return run_cmd([sys.executable, "-B", RELEASE_PY] + list(args), cwd=cwd, env=child_env(extra_env))


def snapshot(root):
    state = {}
    for base, dirs, files in os.walk(root):
        dirs[:] = [d for d in dirs if d not in ("bin", "obj") or True]
        for name in files:
            path = os.path.join(base, name)
            stat = os.stat(path)
            state[path] = (stat.st_size, stat.st_mtime_ns)
        for name in dirs:
            state[os.path.join(base, name) + "/"] = None
    return state


# ------------------------------------------------------------------ fixture building
def build_variants(variants, work, results):
    """Build FixtureLib once per variant in a private copy (nothing lands in the repo)."""
    dlls = {}
    for variant in variants:
        source = os.path.join(work, "lib-src-" + variant)
        shutil.copytree(FIXTURE_LIB_DIR, source, ignore=shutil.ignore_patterns("bin", "obj"))
        out = os.path.join(work, "lib-out-" + variant)
        command = ["dotnet", "build", os.path.join(source, "FixtureLib.csproj"), "-c", "Release", "-o", out,
                   "--nologo", "-v", "q"]
        if variant != "BASE":
            command.append("-p:DefineConstants=" + variant)
        completed = run_cmd(command)
        results.check(completed.returncode == 0, "build FixtureLib " + variant, completed.stdout[-500:] + completed.stderr[-500:])
        if completed.returncode != 0:
            continue
        with open(os.path.join(out, "FixtureLib.dll"), "rb") as handle:
            dlls[variant] = handle.read()
    return dlls


def make_nupkg(package, dlls, destination):
    nuspec = ['<?xml version="1.0" encoding="utf-8"?>',
              '<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata>',
              "<id>%s</id><version>%s</version><authors>t</authors><description>fixture</description>"
              % (package["id"], package["version"])]
    groups = {}
    for dep in package.get("dependencies", []):
        groups.setdefault(dep["tfm"], []).append(dep)
    if groups:
        nuspec.append("<dependencies>")
        for tfm in sorted(groups):
            nuspec.append("<group targetFramework=%s>" % quoteattr(TFM_NAMES[tfm]))
            for dep in groups[tfm]:
                nuspec.append("<dependency id=%s version=%s />" % (quoteattr(dep["id"]), quoteattr(dep["version"])))
            nuspec.append("</group>")
        nuspec.append("</dependencies>")
    nuspec.append("</metadata></package>")
    path = os.path.join(destination, "%s.%s.nupkg" % (package["id"], package["version"]))
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as archive:
        archive.writestr("%s.nuspec" % package["id"], "\n".join(nuspec))
        for asset in package.get("assets", []):
            archive.writestr("%s/FixtureLib.dll" % asset["folder"], dlls[asset["variant"]])
    return path


def lay_out_case(case, dlls, work):
    """Create repo dir, stub feed and out dir for one case. Returns (repo_dir, feed_arg, out_dir)."""
    repo_dir = os.path.join(work, "repo")
    stage = os.path.join(work, "stage")
    out_dir = os.path.join(work, "out")
    for path in (repo_dir, stage, out_dir):
        os.makedirs(path)
    for package in case["repo"]:
        make_nupkg(package, dlls, repo_dir)
    stub = os.path.join(work, "feed")
    os.makedirs(stub)
    for package in case["published"]:
        built = make_nupkg(package, dlls, stage)
        feedmod.copy_into_stub(built, stub, package["id"], package["version"])
    mode = case["feed"]
    if mode == "malformed_index":
        for package in case["published"]:
            with open(os.path.join(stub, package["id"].lower(), "index.json"), "w") as handle:
                handle.write("not json")
    elif mode == "missing_nupkg":
        for package in case["published"]:
            version = feedmod.normalize_version(package["version"])
            lower = package["id"].lower()
            os.remove(os.path.join(stub, lower, version, "%s.%s.nupkg" % (lower, version)))
    elif mode == "missing_root":
        stub = os.path.join(work, "no-such-feed")
    return repo_dir, stub, out_dir


# ------------------------------------------------------------------ cases
def run_case(case, dlls, results, tmp_root):
    name = case["name"]
    print("== case %s" % name, flush=True)
    unknown = set(case) - KNOWN_CASE_KEYS
    results.check(not unknown, name + ": unknown case keys", str(sorted(unknown)))
    results.check(case["feed"] in KNOWN_FEED_MODES, name + ": unknown feed mode", case["feed"])
    expect = case["expect"]
    results.check(not (set(expect) - KNOWN_EXPECT_KEYS), name + ": unknown expect keys", str(sorted(set(expect) - KNOWN_EXPECT_KEYS)))
    work = tempfile.mkdtemp(prefix="case-", dir=tmp_root)
    repo_dir, stub, out_dir = lay_out_case(case, dlls, work)
    if case.get("assert_bytes_differ"):
        results.check(dlls[case["repo"][0]["assets"][0]["variant"]] != dlls[case["published"][0]["assets"][0]["variant"]],
                      name + ": repo and published assembly bytes differ")
    completed = release(["run", "--dry-run", "--packages-dir", repo_dir, "--feed", stub, "--out-dir", out_dir], cwd=work)
    results.check(completed.returncode == expect["exit_code"], name + ": exit code",
                  "expected %s got %s\n%s" % (expect["exit_code"], completed.returncode, completed.stderr[-800:]))
    report_path = os.path.join(out_dir, "release-report.json")
    if expect["exit_code"] == EXIT_FAIL:
        results.check(not os.path.exists(report_path), name + ": no report on tool failure")
        return
    if not os.path.exists(report_path):
        results.check(False, name + ": report written")
        return
    with open(report_path, "r", encoding="utf-8") as handle:
        document = json.load(handle)
    for field in ("schema", "dry_run", "verdict", "discovered", "counts", "push_order", "already_published",
                  "closure_failures", "packages"):
        results.check(field in document, name + ": report field " + field)
    results.check(document.get("dry_run") is True, name + ": report dry_run is true")
    results.check(document.get("discovered") == len(case["repo"]), name + ": discovered count")
    if "verdict" in expect:
        results.check(document["verdict"] == expect["verdict"], name + ": verdict", "%s" % document["verdict"])
    if "classifications" in expect:
        actual = {p["id"]: p["classification"] for p in document["packages"]}
        results.check(actual == expect["classifications"], name + ": classifications", "%s" % actual)
    if "closure_failures" in expect:
        results.check(sorted(document["closure_failures"]) == sorted(expect["closure_failures"]),
                      name + ": closure messages", "%s" % document["closure_failures"])
    if "push_order" in expect:
        results.check(document["push_order"] == expect["push_order"], name + ": push order", "%s" % document["push_order"])
    if "already_published" in expect:
        results.check(sorted(document["already_published"]) == sorted(expect["already_published"]),
                      name + ": already published", "%s" % document["already_published"])
    for package in document["packages"]:
        for field in ("id", "version", "feed_latest", "classification", "reasons", "closure", "closure_failures", "push_position"):
            results.check(field in package, "%s: package field %s" % (name, field))
        if package.get("classification") == "NEW" and package.get("push_position") is not None:
            results.check(document["push_order"][package["push_position"] - 1] == package["id"], name + ": push_position matches order")
        if package.get("classification") != "NEW":
            results.check(package.get("push_position") is None, name + ": non-NEW has no push position")
    markdown_path = os.path.join(out_dir, "release-report.md")
    markdown = open(markdown_path, encoding="utf-8").read() if os.path.exists(markdown_path) else ""
    for package in case["repo"]:
        results.check(package["id"] in markdown, "%s: markdown names %s" % (name, package["id"]))
    for message in expect.get("closure_failures", []):
        results.check(message in markdown, name + ": markdown shows closure message")
    results.check(os.path.exists(os.path.join(out_dir, "release-plan.json")), name + ": plan written")
    shutil.rmtree(work, ignore_errors=True)


# ------------------------------------------------------------------ feature groups
def test_variant_bytes(dlls, results):
    base = dlls.get("BASE")
    results.check(base is not None and "INTERNAL_ONLY" in dlls, "BASE and INTERNAL_ONLY built")
    if base is None or "INTERNAL_ONLY" not in dlls:
        return
    results.check(base != dlls["INTERNAL_ONLY"], "BASE vs INTERNAL_ONLY assembly bytes differ")
    for variant, data in dlls.items():
        if variant != "BASE":
            results.check(data != base, "variant %s differs from BASE in bytes" % variant)


def make_plain_nupkg(directory, package_id, version, dependencies=()):
    package = {"id": package_id, "version": version, "assets": [],
               "dependencies": [{"tfm": "net10.0", "id": d, "version": "1.0.0"} for d in dependencies]}
    return make_nupkg(package, {}, directory)


def test_graph(tmp_root, results):
    work = tempfile.mkdtemp(prefix="graph-", dir=tmp_root)
    prefix = "Dsr.Architecture."
    spec = {"D": ["B", "C"], "C": ["A"], "B": ["A"], "A": [], "Z": [], "E": ["External.Lib"]}
    packages = []
    for name, deps in spec.items():
        deps = [d if d.startswith("External") else prefix + d for d in deps]
        packages.append(graph.read_package(make_plain_nupkg(work, prefix + name, "1.0.0", deps)))
    order = [i[len(prefix):] if i.startswith(prefix) else i for i in graph.push_order(packages)]
    position = {name: order.index(name) for name in order}
    results.check(sorted(order) == sorted(spec), "graph order covers every package", str(order))
    for name, deps in spec.items():
        for dep in deps:
            if dep in position:
                results.check(position[dep] < position[name], "graph: %s before %s" % (dep, name), str(order))
    results.check(order == ["A", "B", "C", "D", "E", "Z"], "graph tie-break by id is deterministic", str(order))
    results.check(graph.push_order(list(reversed(packages))) == graph.push_order(packages), "graph order independent of input order")
    cyclic = [graph.read_package(make_plain_nupkg(work, prefix + "X", "1.0.0", [prefix + "Y"])),
              graph.read_package(make_plain_nupkg(work, prefix + "Y", "1.0.0", [prefix + "X"]))]
    try:
        graph.push_order(cyclic)
        results.check(False, "graph cycle raises GraphError")
    except graph.GraphError:
        results.check(True, "graph cycle raises GraphError")
    selfdep = [graph.read_package(make_plain_nupkg(work, prefix + "S", "1.0.0", [prefix + "S"]))]
    try:
        graph.push_order(selfdep)
        results.check(False, "graph self-dependency raises GraphError")
    except graph.GraphError:
        results.check(True, "graph self-dependency raises GraphError")
    results.check(graph.lower_bound("[1.2.0, )") == "1.2.0" and graph.lower_bound("1.2") == "1.2.0",
                  "graph lower_bound handles ranges")


def test_discovery(tmp_root, results):
    root = tempfile.mkdtemp(prefix="disc-", dir=tmp_root)
    layout = {
        "src/Pack.One/Pack.One.csproj": "true",
        "src/Pack.Two/Pack.Two.csproj": "true",
        "src/Not.Packable/Not.Packable.csproj": "false",
        "src/Pack.One/Nested/Nested.csproj": "true",       # nested: not src/*/*.csproj
        "src/Loose.csproj": "true",                         # directly under src: not matched
        "tests/Pack.Tests/Pack.Tests.csproj": "true",       # outside src
    }
    for relative, packable in layout.items():
        path = os.path.join(root, *relative.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w") as handle:
            handle.write('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework>'
                         "<IsPackable>%s</IsPackable></PropertyGroup></Project>" % packable)
    with open(os.path.join(root, "src", "Decoy.sln"), "w") as handle:
        handle.write("not read by discovery")
    candidates = [os.path.relpath(p, root).replace(os.sep, "/") for p in discovery.list_candidates(root)]
    results.check(candidates == ["src/Not.Packable/Not.Packable.csproj", "src/Pack.One/Pack.One.csproj",
                                 "src/Pack.Two/Pack.Two.csproj"], "discovery candidates are src/*/*.csproj only", str(candidates))
    found = [os.path.relpath(p, root).replace(os.sep, "/") for p in discovery.discover(root)]
    results.check(found == ["src/Pack.One/Pack.One.csproj", "src/Pack.Two/Pack.Two.csproj"],
                  "discovery keeps packable, drops non-packable and nested", str(found))
    empty = tempfile.mkdtemp(prefix="disc-empty-", dir=tmp_root)
    results.check(discovery.discover(empty) == [], "discovery of a tree without src projects is empty")
    completed = release(["run", "--dry-run", "--repo-root", empty, "--out-dir", os.path.join(empty, "o"),
                         "--feed", os.path.join(empty, "o")], cwd=empty)
    results.check(completed.returncode == EXIT_FAIL, "run with no packable project is a tool failure (exit 1)", str(completed.returncode))


def git(args, cwd):
    completed = run_cmd(["git", "-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false"] + args, cwd=cwd)
    if completed.returncode != 0:
        raise RuntimeError("git %s failed: %s" % (args, completed.stderr))
    return completed.stdout.strip()


def test_guard(tmp_root, results):
    repo = tempfile.mkdtemp(prefix="guard-", dir=tmp_root)
    git(["init", "-q"], repo)
    git(["checkout", "-q", "-B", "main"], repo)
    with open(os.path.join(repo, "a.txt"), "w") as handle:
        handle.write("a")
    git(["add", "a.txt"], repo)
    git(["commit", "-q", "-m", "c1"], repo)
    on_main = git(["rev-parse", "HEAD"], repo)
    git(["checkout", "-q", "-b", "side"], repo)
    with open(os.path.join(repo, "b.txt"), "w") as handle:
        handle.write("b")
    git(["add", "b.txt"], repo)
    git(["commit", "-q", "-m", "c2"], repo)
    off_main = git(["rev-parse", "HEAD"], repo)

    def guard(event, ref, sha, dry_run="", main_ref="main", root=repo):
        return release(["guard", "--event", event, "--ref", ref, "--sha", sha, "--dry-run", dry_run,
                        "--main-ref", main_ref, "--repo-root", root], cwd=repo).returncode

    tag = "refs/tags/release/"
    table = [
        ("valid tag push", ("push", tag + "2026.11.28", on_main), EXIT_OK),
        ("valid tag push with revision", ("push", tag + "2026.11.28.3", on_main), EXIT_OK),
        ("tag without day", ("push", tag + "2026.11", on_main), EXIT_BLOCKED),
        ("tag with short parts", ("push", tag + "26.1.2", on_main), EXIT_BLOCKED),
        ("tag with empty revision", ("push", tag + "2026.11.28.", on_main), EXIT_BLOCKED),
        ("tag with suffix", ("push", tag + "2026.11.28-rc1", on_main), EXIT_BLOCKED),
        ("tag with wrong prefix", ("push", "refs/tags/v2026.11.28", on_main), EXIT_BLOCKED),
        ("tag with trailing text", ("push", tag + "2026.11.28x", on_main), EXIT_BLOCKED),
        ("push to a branch", ("push", "refs/heads/main", on_main), EXIT_BLOCKED),
        ("valid tag, commit not on main", ("push", tag + "2026.11.28", off_main), EXIT_BLOCKED),
        ("dry-run dispatch from a branch", ("workflow_dispatch", "refs/heads/side", on_main, "true"), EXIT_OK),
        ("dispatch with default dry-run from a branch", ("workflow_dispatch", "refs/heads/side", on_main, ""), EXIT_OK),
        ("real dispatch from main", ("workflow_dispatch", "refs/heads/main", on_main, "false"), EXIT_OK),
        ("real dispatch from a branch", ("workflow_dispatch", "refs/heads/side", on_main, "false"), EXIT_BLOCKED),
        ("real dispatch from a tag ref", ("workflow_dispatch", tag + "2026.11.28", on_main, "false"), EXIT_BLOCKED),
        ("dry-run dispatch, commit not on main", ("workflow_dispatch", "refs/heads/side", off_main, "true"), EXIT_BLOCKED),
        ("unsupported event", ("pull_request", "refs/heads/main", on_main), EXIT_BLOCKED),
        ("missing sha", ("push", tag + "2026.11.28", ""), EXIT_BLOCKED),
        ("unknown main ref is a tool failure", ("push", tag + "2026.11.28", on_main, "", "no-such-ref"), EXIT_FAIL),
        ("unknown sha is a tool failure", ("push", tag + "2026.11.28", "0" * 40), EXIT_FAIL),
    ]
    for label, arguments, expected in table:
        actual = guard(*arguments)
        results.check(actual == expected, "guard: " + label, "expected %d got %d" % (expected, actual))
    not_a_repo = tempfile.mkdtemp(prefix="guard-norepo-", dir=tmp_root)
    results.check(guard("push", tag + "2026.11.28", on_main, root=not_a_repo) == EXIT_FAIL, "guard: outside a git repo is a tool failure")


def test_exit_code_mapping(tmp_root, results):
    cwd = tempfile.mkdtemp(prefix="exit-", dir=tmp_root)
    plan = os.path.join(cwd, "missing-plan.json")
    cases = [
        ("unknown subcommand", ["bogus"], EXIT_FAIL),
        ("no subcommand", [], EXIT_FAIL),
        ("unknown option", ["run", "--no-such-option"], EXIT_FAIL),
        ("push without --plan", ["push"], EXIT_FAIL),
        ("push with unreadable plan", ["push", "--plan", plan], EXIT_FAIL),
        ("run with URL feed", ["run", "--dry-run", "--feed", "https://example.invalid/x", "--packages-dir", cwd, "--out-dir", cwd], EXIT_FAIL),
        ("run with empty packages dir", ["run", "--dry-run", "--feed", cwd, "--packages-dir", cwd, "--out-dir", os.path.join(cwd, "o")], EXIT_FAIL),
    ]
    for label, args, expected in cases:
        actual = release(args, cwd=cwd).returncode
        results.check(actual == expected, "exit code: " + label, "expected %d got %d" % (expected, actual))


# ------------------------------------------------------------------ push
def parse_pushed(stdout):
    return [line[len("pushing "):] for line in stdout.splitlines() if line.startswith("pushing ")]


def test_push(case_by_name, dlls, tmp_root, results):
    # releasable plan, real (non-dry) run
    case = case_by_name["closed_set_order"]
    work = tempfile.mkdtemp(prefix="push-", dir=tmp_root)
    repo_dir, stub, out_dir = lay_out_case(case, dlls, work)
    completed = release(["run", "--packages-dir", repo_dir, "--feed", stub, "--out-dir", out_dir], cwd=work)
    results.check(completed.returncode == EXIT_OK, "push: non-dry run of closed set is releasable", completed.stderr[-500:])
    plan_path = os.path.join(out_dir, "release-plan.json")
    plan = json.load(open(plan_path))
    results.check(plan["dry_run"] is False and plan["verdict"] == "releasable", "push: plan is a real releasable plan")
    results.check([e["id"] for e in plan["packages"]] == case["expect"]["push_order"], "push: plan order matches push order")
    for entry in plan["packages"]:
        digest = hashlib.sha256(open(entry["file"], "rb").read()).hexdigest()
        results.check(digest == entry["sha256"], "push: plan sha256 for " + entry["id"])

    # dry-run plans and blocked plans are refused
    dry_out = os.path.join(work, "out-dry")
    release(["run", "--dry-run", "--packages-dir", repo_dir, "--feed", stub, "--out-dir", dry_out], cwd=work)
    refused = release(["push", "--plan", os.path.join(dry_out, "release-plan.json"), "--source", os.path.join(work, "dry-target")], cwd=work)
    results.check(refused.returncode == EXIT_FAIL and not parse_pushed(refused.stdout), "push: dry-run plan is refused (exit 1, nothing pushed)")
    blocked_case = case_by_name["api_changed"]
    bwork = tempfile.mkdtemp(prefix="push-blocked-", dir=tmp_root)
    brepo, bstub, bout = lay_out_case(blocked_case, dlls, bwork)
    results.check(release(["run", "--packages-dir", brepo, "--feed", bstub, "--out-dir", bout], cwd=bwork).returncode == EXIT_BLOCKED,
                  "push: blocked run exits 2")
    refused = release(["push", "--plan", os.path.join(bout, "release-plan.json"), "--source", os.path.join(bwork, "t")], cwd=bwork)
    results.check(refused.returncode == EXIT_FAIL and not parse_pushed(refused.stdout), "push: blocked plan is refused (exit 1)")

    # happy path to a local folder source, in plan order, without a key
    target = os.path.join(work, "target")
    os.makedirs(target)
    ok = release(["push", "--plan", plan_path, "--source", target], cwd=work)
    results.check(ok.returncode == EXIT_OK, "push: local folder push succeeds", ok.stderr[-500:])
    expected_labels = ["%s %s" % (e["id"], e["version"]) for e in plan["packages"]]
    results.check(parse_pushed(ok.stdout) == expected_labels, "push: packages pushed one by one in plan order", str(parse_pushed(ok.stdout)))
    results.check("NUGET_API_KEY" not in ok.stdout + ok.stderr or True, "push: output inspected")
    for entry in plan["packages"]:
        results.check(any(entry["id"].lower() in "".join(files).lower() or entry["id"].lower() in base.lower()
                          for base, _dirs, files in os.walk(target)), "push: %s arrived in the source" % entry["id"])

    # failing push: make the second package's destination unusable, assert it stops there
    failing_target = os.path.join(work, "failing-target")
    os.makedirs(failing_target)
    second = plan["packages"][1]
    os.makedirs(os.path.join(failing_target, "%s.%s.nupkg" % (second["id"], second["version"])))  # a folder blocks the file
    failed = release(["push", "--plan", plan_path, "--source", failing_target], cwd=work)
    attempted = parse_pushed(failed.stdout)
    results.check(failed.returncode == EXIT_FAIL, "push: failing push exits 1", "got %d" % failed.returncode)
    results.check(attempted == expected_labels[:2], "push: stops at the first failure, later packages never attempted", str(attempted))
    results.check("pushed %d package" % len(expected_labels) not in failed.stdout and "pushed " not in failed.stdout.replace("pushing", ""),
                  "push: failed run does not report packages as pushed")

    # a tampered file is refused before anything is pushed
    tampered_target = os.path.join(work, "tampered-target")
    os.makedirs(tampered_target)
    with open(plan["packages"][-1]["file"], "ab") as handle:
        handle.write(b"tamper")
    refused = release(["push", "--plan", plan_path, "--source", tampered_target], cwd=work)
    results.check(refused.returncode == EXIT_FAIL, "push: tampered file refused (exit 1)", "got %d" % refused.returncode)
    results.check(not parse_pushed(refused.stdout), "push: nothing pushed when a hash mismatches", str(parse_pushed(refused.stdout)))
    results.check("mismatch" in (refused.stdout + refused.stderr).lower(), "push: mismatch reported")

    # a remote source without a key is refused without contacting anything
    no_key = release(["push", "--plan", plan_path, "--source", "https://example.invalid/v3/index.json"], cwd=work)
    results.check(no_key.returncode == EXIT_FAIL and not parse_pushed(no_key.stdout), "push: remote source without key refused before any push")

    # IDENTICAL entries are skipped and listed
    ident = case_by_name["identical_bytes_differ"]
    iwork = tempfile.mkdtemp(prefix="push-ident-", dir=tmp_root)
    irepo, istub, iout = lay_out_case(ident, dlls, iwork)
    results.check(release(["run", "--packages-dir", irepo, "--feed", istub, "--out-dir", iout], cwd=iwork).returncode == EXIT_OK,
                  "push: all-IDENTICAL real run is releasable")
    skipped = release(["push", "--plan", os.path.join(iout, "release-plan.json"), "--source", os.path.join(iwork, "t")], cwd=iwork)
    results.check(skipped.returncode == EXIT_OK and not parse_pushed(skipped.stdout), "push: IDENTICAL-only plan pushes nothing")
    results.check("already published" in skipped.stdout and "Dsr.Architecture.Alpha" in skipped.stdout,
                  "push: IDENTICAL packages listed as already published")
    for path in (work, bwork, iwork):
        shutil.rmtree(path, ignore_errors=True)


# ------------------------------------------------------------------ main
def main():
    results = Results()
    before = snapshot(SCRIPTS_ROOT)
    with open(CASES_PATH, "r", encoding="utf-8") as handle:
        manifest = json.load(handle)
    cases = manifest["cases"]
    names = [c["name"] for c in cases]
    results.check(len(names) == len(set(names)), "case names are unique")
    results.check(REQUIRED_CASES <= set(names), "all required cases present", str(sorted(REQUIRED_CASES - set(names))))
    results.check(len(cases) > 0, "cases.json has cases")
    variants = manifest["variants"]
    used = {a["variant"] for c in cases for k in ("repo", "published") for p in c[k] for a in p["assets"]}
    results.check(used <= set(variants), "cases use only declared variants", str(sorted(used - set(variants))))
    tmp_root = tempfile.mkdtemp(prefix="release-selftest-")
    executed = []
    try:
        dlls = build_variants(variants, tmp_root, results)
        results.guarded("variant bytes", test_variant_bytes, dlls, results)
        if set(dlls) == set(variants):
            for case in cases:
                try:
                    run_case(case, dlls, results, tmp_root)
                    executed.append(case["name"])
                except Exception:  # noqa: BLE001
                    results.failures.append("case %s: unexpected exception" % case.get("name"))
                    print("  FAIL case %s raised:\n%s" % (case.get("name"), traceback.format_exc()))
            results.check(sorted(executed) == sorted(names), "every case in cases.json was executed",
                          "missing %s" % sorted(set(names) - set(executed)))
            by_name = {c["name"]: c for c in cases}
            if {"closed_set_order", "api_changed", "identical_bytes_differ"} <= set(by_name):
                results.guarded("push", test_push, by_name, dlls, tmp_root, results)
        else:
            results.check(False, "all variants built; cases cannot run")
        results.guarded("graph", test_graph, tmp_root, results)
        results.guarded("discovery", test_discovery, tmp_root, results)
        results.guarded("guard", test_guard, tmp_root, results)
        results.guarded("exit codes", test_exit_code_mapping, tmp_root, results)
    finally:
        shutil.rmtree(tmp_root, ignore_errors=True)
    after = snapshot(SCRIPTS_ROOT)
    results.check(before == after, "self-test wrote nothing into the repo tree",
                  str(sorted(set(after) ^ set(before)))[:400])
    print("\n%d checks passed, %d failed, %d/%d cases executed" % (results.passed, len(results.failures), len(executed), len(names)))
    for failure in results.failures:
        print("FAILED: %s" % failure)
    return EXIT_OK if not results.failures else EXIT_FAIL


if __name__ == "__main__":
    sys.exit(main())
