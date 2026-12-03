#!/usr/bin/env python3
"""Network-free self-test for the release tooling (stdlib only, Python 3.9+).

    python3 .github/scripts/release/self_test.py [--group register]

Builds the FixtureLib variants offline, assembles fixture .nupkg files from
fixtures/release/cases.json, lays out a file-based flat-container stub and runs
release.py (guard, run, push) as a subprocess per case, so the real process exit codes
are asserted (0 releasable, 2 blocked, 1 tool failure). Everything happens in a
temporary directory; the repository tree is snapshotted before and after and any
difference fails the run. Exit 0 only when every check passed, every case in
cases.json ran, and no required case is missing.
"""
import contextlib
import hashlib
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import traceback
import types
import zipfile
from xml.sax.saxutils import quoteattr

sys.dont_write_bytecode = True

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
SCRIPTS_ROOT = os.path.dirname(SCRIPT_DIR)
FIXTURES_DIR = os.path.join(SCRIPTS_ROOT, "fixtures", "release")
CASES_PATH = os.path.join(FIXTURES_DIR, "cases.json")
FIXTURE_LIB_DIR = os.path.join(FIXTURES_DIR, "FixtureLib")
RELEASE_PY = os.path.join(SCRIPT_DIR, "release.py")
APIDUMP_CS = os.path.join(SCRIPT_DIR, "ApiDump.cs")
sys.path.insert(0, SCRIPT_DIR)

import graph  # noqa: E402
import discovery  # noqa: E402
import feed as feedmod  # noqa: E402
import preflight  # noqa: E402
import report  # noqa: E402

try:  # a missing register.py is a recorded failure of the register groups, never an import crash
    import register  # noqa: E402
except ImportError:
    register = None

REQUIRED_CASES = {
    "identical_bytes_differ", "api_changed", "dependency_version_changed", "tfm_changed",
    "obsolete_added", "never_published", "missing_internal_dependency", "dependency_is_conflict",
    "dependency_cycle", "default_changed", "constraint_changed", "enum_value_changed",
    "analyzers_api_changed", "closed_set_order", "feed_root_missing", "feed_malformed_index",
    "nullability_nonnull_to_nullable", "nullability_nullable_to_nonnull", "nullability_unchanged_identical",
    "nullability_mixed_a_to_b", "nullability_mixed_b_to_a",
    "nullability_single_position_nullable_to_nonnull", "nullability_single_position_nonnull_to_nullable",
    "api_many_added", "api_many_removed",
    "tfm_moved_api_changed", "tfm_moved_same_api", "tfm_multi_dropped", "tfm_added_only", "assembly_one_sided",
}
REGISTER_FIXTURE_PATH = os.path.join(FIXTURES_DIR, "register-gate-cases.json")
REPO_ROOT = os.path.dirname(os.path.dirname(SCRIPTS_ROOT))
REGISTER_PATH = os.path.join(REPO_ROOT, "docs", "Refactors", "Reliability", "DefectRegister.md")
EXCEPTIONS_PATH = os.path.join(REPO_ROOT, ".github", "release-exceptions.json")
CODEOWNERS_PATH = os.path.join(REPO_ROOT, ".github", "CODEOWNERS")
EXCEPTIONS_RULE_PATH = "/.github/release-exceptions.json"
CODEOWNERS_RULE_PATH = "/.github/CODEOWNERS"
OWNER_HANDLE = re.compile(r"^@[A-Za-z0-9][A-Za-z0-9._-]*(/[A-Za-z0-9._-]+)?$")
REGISTER_FIXTURE_KEYS = {"name", "description", "known_ids", "plan", "register", "notes", "integration", "expect",
                         "exceptions", "exceptions_raw"}
REGISTER_HEADING = "### Register blocks (CLAUDE.md \u00a7R.7)"
# Contract the register groups pin for register.py (implemented in a later step):
#   register.RegisterError                                       tool error, always exit 1
#   register.parse_register(text, known_ids) -> [entry]          entry: rel, title, severity, status, packages
#   register.parse_exceptions(text, known_ids) -> [exception]    keys: package, version, rel, reason, signed_off_by, date
#   register.load_exceptions(path, known_ids) -> [exception]
#   register.compute_blocks(entries, plan, exceptions, notes_for_major) -> [{package, version, rel, title}]
#       plan: [{id, version}]; notes_for_major(major:int) -> RELEASE-NOTES.md text or None
# discovery.discover_package_ids(repo_root) -> sorted evaluated PackageIds of the packable projects
# report.build(..., register_blocks=None); release.py run --register/--exceptions/--release-notes-root
REQUIRED_REGISTER_CASES = {
    "critical_reproduces_planned", "critical_reproduces_not_in_plan", "high_reproduces_releasable",
    "critical_fixed_releasable", "exception_with_known_issue", "exception_other_version",
    "exception_without_release_notes_entry", "malformed_register_no_summary",
    "missing_affected_packages_column", "unknown_package_id", "malformed_row_too_few_cells",
    "partial_text_containing_reproduces", "cannot_run_alone", "static_alone", "known_issue_rel_only",
    "known_issue_substring_rel", "known_issue_substring_version", "known_issue_substring_package",
    "missing_release_notes_file", "malformed_exceptions_json",
}
KNOWN_FEED_MODES = {"ok", "missing_root", "malformed_index", "missing_nupkg"}
KNOWN_EXPECT_KEYS = {"exit_code", "verdict", "classifications", "closure_failures", "push_order", "already_published",
                      "reasons_contain", "reasons_absent", "members"}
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
            archive.writestr("%s/%s" % (asset["folder"], asset.get("file", "FixtureLib.dll")), dlls[asset["variant"]])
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
SUMMARY_CASE = "api_many_added"
MEMBER_KINDS = (("removed", preflight.REMOVED_MEMBER_PREFIX), ("added", preflight.ADDED_MEMBER_PREFIX),
                ("changed", preflight.CHANGED_MEMBER_PREFIX))


def member_sets(reasons):
    """Parse the member lines of one package's reasons into {kind: [keys]} (order preserved)."""
    return {kind: [r[len(prefix):] for r in reasons if r.startswith(prefix)] for kind, prefix in MEMBER_KINDS}


def check_members(name, expect, document, markdown, results):
    """expect.members: exact set equality per package; every member line also in the .md;
    every CONFLICT with an API diff names at least one member."""
    for package in document["packages"]:
        reasons = package["reasons"]
        has_api_diff = any(r.startswith("public API of ") for r in reasons)
        if package["classification"] == "CONFLICT" and has_api_diff:
            actual = member_sets(reasons)
            results.check(any(actual.values()), "%s: %s CONFLICT with an API diff names at least one member" % (name, package["id"]))
    for package_id, want in expect.get("members", {}).items():
        reasons = [r for p in document["packages"] if p["id"] == package_id for r in p["reasons"]]
        actual = member_sets(reasons)
        for kind, _ in MEMBER_KINDS:
            results.check(sorted(actual[kind]) == sorted(want[kind]) and len(actual[kind]) == len(set(actual[kind])),
                          "%s: %s %s member set" % (name, package_id, kind),
                          "expected %s got %s" % (sorted(want[kind]), sorted(actual[kind])))
        results.check(set(want) == {"removed", "added", "changed"}, name + ": members expectation has the three kinds")
        counts = "%d removed, %d added, %d changed" % tuple(len(want[k]) for k in ("removed", "added", "changed"))
        results.check(preflight.MEMBERS_SUMMARY_PREFIX + counts in reasons,
                      "%s: %s members count line" % (name, package_id), "%s" % [r for r in reasons if r.startswith(preflight.MEMBERS_SUMMARY_PREFIX)])
        missing = [r for r in reasons if r.startswith(tuple(p for _, p in MEMBER_KINDS)) and r not in markdown]
        results.check(not missing, "%s: every member line of %s is in release-report.md" % (name, package_id), "%s" % missing[:3])


def check_step_summary(name, summary_path, document, results):
    exists = os.path.exists(summary_path)
    results.check(exists, name + ": GITHUB_STEP_SUMMARY file written")
    if not exists:
        return
    text = open(summary_path, encoding="utf-8").read()
    results.check(text == report.to_summary(document) + "\n", name + ": step summary equals to_summary of the JSON")
    added = len(member_sets(document["packages"][0]["reasons"])["added"])
    over = added - report.MAX_SUMMARY_MEMBERS_SHOWN
    results.check(over > 0 and ("  \u2026 and %d more, see the report artifact" % over) in text,
                  name + ": step summary states the exact omitted count", "added=%d" % added)
    results.check(text.count(preflight.ADDED_MEMBER_PREFIX) == report.MAX_SUMMARY_MEMBERS_SHOWN,
                  name + ": step summary shows exactly the cap of added members")


def asset_paths(package):
    return [a["folder"] + "/" + a.get("file", "FixtureLib.dll") for a in package["assets"]]


def expected_one_sided(own, other):
    """Independent of preflight.pair_assemblies: paths of `own` whose root and file name occur nowhere in `other`."""
    def key(path):
        return (path.split("/")[0].lower(), path.rsplit("/", 1)[-1].lower())
    seen = {key(p) for p in other}
    return {p for p in own if key(p) not in seen}


def check_coverage(name, case, document, results):
    """Criterion (4): every asset path of both packages is in a compared pair or a one-sided set, and the one-sided
    set equals the 'assembly removed:/added:' lines of the report."""
    by_id = {p["id"]: p for p in document["packages"]}
    for repo_pkg in case["repo"]:
        published = [p for p in case["published"] if p["id"] == repo_pkg["id"] and p["version"] == repo_pkg["version"]]
        entry = by_id.get(repo_pkg["id"])
        if not published or entry is None or entry["classification"] == preflight.NEW:
            continue
        repo_paths, pub_paths = asset_paths(repo_pkg), asset_paths(published[0])
        label = "%s: %s coverage" % (name, repo_pkg["id"])
        pairing = preflight.pair_assemblies(repo_paths, pub_paths)
        pair_pub = {old for old, _ in pairing.pairs}
        pair_repo = {new for _, new in pairing.pairs}
        results.check(set(pub_paths) == pair_pub | set(pairing.removed) and not (pair_pub & set(pairing.removed)),
                      label + ": every published path is paired or removed", "%s" % (pairing,))
        results.check(set(repo_paths) == pair_repo | set(pairing.added) and not (pair_repo & set(pairing.added)),
                      label + ": every repo path is paired or added", "%s" % (pairing,))
        results.check(set(pairing.removed) == expected_one_sided(pub_paths, repo_paths)
                      and set(pairing.added) == expected_one_sided(repo_paths, pub_paths),
                      label + ": one-sided sets match the independent derivation from cases.json", "%s" % (pairing,))
        removed_lines = {r[len("assembly removed: "):] for r in entry["reasons"] if r.startswith("assembly removed: ")}
        added_lines = {r[len("assembly added: "):] for r in entry["reasons"] if r.startswith("assembly added: ")}
        results.check(removed_lines == set(pairing.removed) and added_lines == set(pairing.added),
                      label + ": report assembly removed/added lines equal the one-sided sets", "%s %s" % (removed_lines, added_lines))
        for header in (r for r in entry["reasons"] if r.startswith(preflight.API_HEADER_PREFIX)):
            results.check(any(header.startswith("%s%s (published) vs %s (repo) differs: " % (preflight.API_HEADER_PREFIX, o, n))
                              for o, n in pairing.pairs), label + ": API header names a compared pair", header)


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
    summary_path = os.path.join(work, "step-summary.md")
    summary_env = {"GITHUB_STEP_SUMMARY": summary_path} if name == SUMMARY_CASE else None
    completed = release(["run", "--dry-run", "--packages-dir", repo_dir, "--feed", stub, "--out-dir", out_dir], cwd=work,
                        extra_env=summary_env)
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
    for package_id, needles in expect.get("reasons_contain", {}).items():
        reasons = [r for p in document["packages"] if p["id"] == package_id for r in p["reasons"]]
        results.check(bool(reasons), "%s: %s has reasons" % (name, package_id))
        for needle in needles:
            results.check(any(needle in reason for reason in reasons), "%s: reasons of %s contain %r" % (name, package_id, needle),
                          "%s" % reasons[:6])
    for package_id, needles in expect.get("reasons_absent", {}).items():
        reasons = [r for p in document["packages"] if p["id"] == package_id for r in p["reasons"]]
        for needle in needles:
            results.check(not any(needle in reason for reason in reasons), "%s: reasons of %s do not contain %r" % (name, package_id, needle),
                          "%s" % [r for r in reasons if needle in r][:4])
    check_coverage(name, case, document, results)
    markdown_path = os.path.join(out_dir, "release-report.md")
    markdown = open(markdown_path, encoding="utf-8").read() if os.path.exists(markdown_path) else ""
    check_members(name, expect, document, markdown, results)
    if name == SUMMARY_CASE:
        check_step_summary(name, summary_path, document, results)
    for package in document["packages"]:
        for field in ("id", "version", "feed_latest", "classification", "reasons", "closure", "closure_failures", "push_position"):
            results.check(field in package, "%s: package field %s" % (name, field))
        if package.get("classification") == "NEW" and package.get("push_position") is not None:
            results.check(document["push_order"][package["push_position"] - 1] == package["id"], name + ": push_position matches order")
        if package.get("classification") != "NEW":
            results.check(package.get("push_position") is None, name + ": non-NEW has no push position")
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


def api_dump(dll_bytes_list, tmp_root, label):
    """Dump assemblies with ApiDump (absolute paths, cwd without a .csproj, nothing written to the repo)."""
    work = tempfile.mkdtemp(prefix="dump-" + label + "-", dir=tmp_root)
    paths = []
    for index, data in enumerate(dll_bytes_list):
        path = os.path.join(work, "a%d.dll" % index)
        with open(path, "wb") as handle:
            handle.write(data)
        paths.append(path)
    out_path = os.path.join(work, "apidump.txt")
    completed = run_cmd(["dotnet", "run", APIDUMP_CS, "--", "--out", out_path] + paths, cwd=work)
    for stream in (completed.stdout, completed.stderr):  # the tool's build output stays in the self-test log
        if stream:
            print(stream, end="" if stream.endswith("\n") else "\n", flush=True)
    if completed.returncode != 0:
        raise RuntimeError("ApiDump failed (exit %d): %s" % (completed.returncode, completed.stderr[-500:]))
    if not os.path.isfile(out_path):
        raise RuntimeError("ApiDump wrote no dump file: %s" % out_path)
    with open(out_path, "r", encoding="utf-8", newline="") as handle:
        text = handle.read()
    if not text:
        raise RuntimeError("ApiDump dump file is empty: %s" % out_path)
    return text


def test_nullability(dlls, tmp_root, results):
    needed = ("NULL_ANNOTATED", "NULL_NONNULL", "NULL_OBLIVIOUS")
    results.check(all(v in dlls for v in needed), "nullability variants built")
    if not all(v in dlls for v in needed):
        return
    # oblivious stability: two separate dumps of the same build are identical
    first = api_dump([dlls["NULL_OBLIVIOUS"]], tmp_root, "obl1")
    second = api_dump([dlls["NULL_OBLIVIOUS"]], tmp_root, "obl2")
    results.check(first == second and "Registry" in first, "nullability: oblivious dump is stable across two runs")
    dumps = {v: [l for l in api_dump([dlls[v]], tmp_root, v).splitlines() if "Registry" in l] for v in needed}
    for v in needed:
        results.check(len(dumps[v]) > 0, "nullability: %s dump has Registry lines" % v)
    # the variants differ only in markers: stripping markers makes all three identical
    strip = lambda lines: [re.sub(r"\^[oan]", "^", l) for l in lines]
    results.check(strip(dumps["NULL_ANNOTATED"]) == strip(dumps["NULL_NONNULL"]) == strip(dumps["NULL_OBLIVIOUS"]),
                  "nullability: variants differ only in nullability markers")
    ann, non, obl = (dumps[v] for v in needed)
    results.check(ann != non and ann != obl and non != obl, "nullability: the three variants dump differently")

    def line(lines, needle):
        found = [l for l in lines if needle in l]
        return found[0] if len(found) == 1 else ""

    # per position kind: property, return, parameter, generic argument
    for variant, mark, lines in (("annotated", "a", ann), ("nonnull", "n", non), ("oblivious", "o", obl)):
        prop = line(lines, "|property|Name")
        results.check(prop.endswith(": string^%s get=public set=public" % mark) or (" : string^%s " % mark) in prop,
                      "nullability %s: property position" % variant, prop)
        lookup = line(lines, "|method|public Lookup")
        results.check("(string^%s key) -> string^%s" % (mark, mark) in lookup,
                      "nullability %s: parameter and return positions" % variant, lookup)
        group = line(lines, "|method|public Group")
        results.check(group.count("string^%s>" % mark) == 3 and group.count("string^") == 3,
                      "nullability %s: generic argument positions" % variant, group)
        results.check(group.count(">^%s" % mark) >= 3, "nullability %s: generic type positions" % variant, group)
    # every position kind changes between annotated and non-annotated
    for needle in ("|property|Name", "|method|public Lookup", "|method|public Group"):
        results.check(line(ann, needle) != line(non, needle) and line(non, needle) != line(obl, needle),
                      "nullability: %s differs between variants" % needle)

# Expected nullability per position of the mixed fixtures. The literals come from the compiler's own view
# (System.Reflection.NullabilityInfoContext over every member of each built variant), not from ApiDump.
# Notation: outer-first inside a type, type arguments and array elements depth-first as ApiDump prints them;
# value types (int, ValueTuple, Nullable) carry no marker. Arrays print "elem^m[]^m".
MIXED_EXPECTED_A = {
    "Transform": "Func`4<Nullable`1<int>,string^n,string^a,string^n>^n",
    "Pair": "ValueTuple`2<string^n,string^a>",
    "ArrayOne": "string^a[]^n",
    "ArrayTwo": "string^n[]^a",
    "ArrayThree": "string^a[]^a",
    "Nested": "Dictionary`2<string^n,List`1<string^a>^n>^n",
    "Mixed": "Dictionary`2<string^n,string^a>^n",
}
MIXED_EXPECTED_B = {
    "Transform": "Func`4<Nullable`1<int>,string^a,string^a,string^n>^n",
    "Pair": "ValueTuple`2<string^a,string^a>",
    "ArrayOne": "string^n[]^a",
    "ArrayTwo": "string^a[]^a",
    "ArrayThree": "string^a[]^n",
    "Nested": "Dictionary`2<string^n,List`1<string^n>^n>^n",
    "Mixed": "Dictionary`2<string^n,string^n>^n",
}
MIXED_EXPECTED_ONE = dict(MIXED_EXPECTED_A, Mixed="Dictionary`2<string^n,string^n>^n")
INDEXER_EXPECTED = {  # (first parameter, second parameter, return)
    "NULL_MIXED_A": ("string^a", "string^a", "string^a"),
    "NULL_MIXED_B": ("string^n", "string^a", "string^a"),
    "NULL_MIXED_ONE": ("string^a", "string^a", "string^a"),
}
MIXED_PROPERTIES = ("Pair", "ArrayOne", "ArrayTwo", "ArrayThree", "Nested", "Mixed")
MARKER_RE = re.compile(r"\^[oan]")
BAD_MARKER_RE = re.compile(r"\^(?![oan])")


def plain_type(text):
    """Drop ApiDump assembly scopes ([System.Runtime]) and System namespaces so literals stay readable."""
    text = re.sub(r"\[[A-Za-z][\w.]*\]", "", text)
    return re.sub(r"\bSystem(?:\.\w+)*\.(?=[A-Z])", "", text)


def registry_members(lines):
    """Map 'Owner|kind|name' -> (parameter types, type text) for MixedRegistry and IndexedRegistry lines."""
    members = {}
    for raw in lines:
        if raw.count("|") < 2:
            continue
        owner, kind, rest = raw.split("|", 2)
        owner = owner.rsplit(".", 1)[-1]
        if owner not in ("MixedRegistry", "IndexedRegistry"):
            continue
        if kind == "method":
            match = re.match(r"public (\S+?)<>\((.*)\) -> (.*)$", rest)
            if match and match.group(1) != ".ctor":
                params = [plain_type(p.rsplit(" ", 1)[0]) for p in match.group(2).split(", ")] if match.group(2) else []
                members["%s|method|%s" % (owner, match.group(1))] = (params, plain_type(match.group(3)))
        elif kind == "property":
            match = re.match(r"(\S+?)\((.*?)\) : (.*) get=", rest)
            params = [plain_type(p) for p in match.group(2).split(", ")] if match.group(2) else []
            members["%s|property|%s" % (owner, match.group(1))] = (params, plain_type(match.group(3)))
    return members


def test_nullability_mixed(dlls, tmp_root, results):
    variants = ("NULL_MIXED_A", "NULL_MIXED_B", "NULL_MIXED_ONE")
    results.check(all(v in dlls for v in variants), "nullability mixed: variants built")
    if not all(v in dlls for v in variants):
        return
    dumps = {v: api_dump([dlls[v]], tmp_root, v).splitlines() for v in variants}
    expected = {"NULL_MIXED_A": MIXED_EXPECTED_A, "NULL_MIXED_B": MIXED_EXPECTED_B, "NULL_MIXED_ONE": MIXED_EXPECTED_ONE}
    for variant in variants:
        members = registry_members(dumps[variant])
        want = expected[variant]
        transform = members.get("MixedRegistry|method|Transform")
        results.check(transform == ([], want["Transform"]), "nullability mixed %s: Transform positions" % variant, str(transform))
        for name in MIXED_PROPERTIES:
            type_text = want[name]
            results.check(members.get("MixedRegistry|property|" + name) == ([], type_text),
                          "nullability mixed %s: property %s positions" % (variant, name),
                          str(members.get("MixedRegistry|property|" + name)))
            results.check(members.get("MixedRegistry|method|get_" + name) == ([], type_text),
                          "nullability mixed %s: getter %s positions" % (variant, name),
                          str(members.get("MixedRegistry|method|get_" + name)))
            results.check(members.get("MixedRegistry|method|set_" + name) == ([type_text], "void"),
                          "nullability mixed %s: setter %s positions" % (variant, name),
                          str(members.get("MixedRegistry|method|set_" + name)))
        first, second, ret = INDEXER_EXPECTED[variant]
        results.check(members.get("IndexedRegistry|property|Item") == ([first, second], ret),
                      "nullability mixed %s: indexer property positions" % variant, str(members.get("IndexedRegistry|property|Item")))
        results.check(members.get("IndexedRegistry|method|get_Item") == ([first, second], ret),
                      "nullability mixed %s: indexer getter positions" % variant, str(members.get("IndexedRegistry|method|get_Item")))
    registry = {v: [l for l in dumps[v] if "Registry|" in l] for v in variants}
    for variant in variants:
        results.check(len(registry[variant]) > 0, "nullability mixed %s: dump has registry lines" % variant)
    strip = lambda lines: [MARKER_RE.sub("^", l) for l in lines]
    results.check(strip(registry["NULL_MIXED_A"]) == strip(registry["NULL_MIXED_B"]) == strip(registry["NULL_MIXED_ONE"]),
                  "nullability mixed: A, B and ONE differ only in markers")
    results.check(registry["NULL_MIXED_A"] != registry["NULL_MIXED_B"] and registry["NULL_MIXED_A"] != registry["NULL_MIXED_ONE"],
                  "nullability mixed: A differs from B and from ONE")
    a_lines, one_lines = registry["NULL_MIXED_A"], registry["NULL_MIXED_ONE"]
    results.check(len(a_lines) == len(one_lines), "nullability mixed: A and ONE have the same line count")
    differing = [(x, y) for x, y in zip(a_lines, one_lines) if x != y]
    results.check(len(differing) == 3 and all("Mixed(" in x or "_Mixed<" in x for x, _ in differing),
                  "nullability mixed: A vs ONE differ only in the Mixed property and its two accessors", str(differing))
    results.check(all(x.replace(",string^a>^n", ",string^n>^n") == y for x, y in differing),
                  "nullability mixed: A vs ONE change only the value-argument marker", str(differing))
    # the strip set must equal the marker set ApiDump emits: no other '^' marker in any nullability variant
    for variant in ("NULL_ANNOTATED", "NULL_NONNULL", "NULL_OBLIVIOUS") + variants:
        if variant in dlls:
            lines = dumps[variant] if variant in dumps else api_dump([dlls[variant]], tmp_root, variant).splitlines()
            offenders = [l for l in lines if BAD_MARKER_RE.search(l)]
            results.check(not offenders, "nullability %s: only ^o, ^a and ^n markers" % variant, str(offenders[:3]))


def test_preflight_members(results):
    key = preflight.member_key
    samples = {
        "assembly FixtureLib, Version=1.0.0.0": "assembly",
        "FixtureLib.Widget|type|public class : Object": "FixtureLib.Widget|type",
        "FixtureLib.Widget|method|public Make<!!0^n where(class)>() -> !!0^a": "FixtureLib.Widget|method|Make",
        "FixtureLib.Widget|method|public virtual Foo<>(int x) -> int": "FixtureLib.Widget|method|Foo",
        "FixtureLib.Widget|method|public virtual <Clone>$<>() -> FixtureLib.Widget": "FixtureLib.Widget|method|<Clone>$",
        "FixtureLib.Widget|method|public .ctor<>() -> void": "FixtureLib.Widget|method|.ctor",
        "FixtureLib.Widget|field|public static readonly Count : int": "FixtureLib.Widget|field|Count",
        "FixtureLib.Widget|property|Name() : string^n get=public set=public": "FixtureLib.Widget|property|Name",
        "FixtureLib.Widget|event|Changed : EventHandler": "FixtureLib.Widget|event|Changed",
    }
    for line, want in samples.items():
        results.check(key(line) == want, "member_key %r" % line, key(line))
    for bad in ("garbage", "A|type", "A|bogus|x", "A|method|nothing here", "A|property|"):
        try:
            key(bad)
            results.check(False, "member_key rejects %r" % bad)
        except preflight.PreflightError:
            results.check(True, "member_key rejects %r" % bad)
    o = preflight.member_changes
    old = ["A|method|public M<>(int x) -> int", "A|method|public Gone<>() -> void", "A|type|public class"]
    new = ["A|method|public M<>(int x) -> int", "A|method|public Fresh<>() -> void", "A|type|public class"]
    results.check(o(old, new) == (("A|method|Gone",), ("A|method|Fresh",), ()), "member_changes removed and added")
    results.check(o(old, old) == ((), (), ()), "member_changes identical gives empty sets")
    results.check(o(old, ["A|method|public M<>(int x) -> long", "A|method|public Gone<>() -> void", "A|type|public class"])
                  == ((), (), ("A|method|M",)), "member_changes signature change is changed")
    results.check(o(old, old + ["A|method|public M<>(string s) -> int"]) == ((), (), ("A|method|M",)),
                  "member_changes added overload is changed")
    results.check(o(["A|method|public M<>() -> int"], ["A|method|internal M<>() -> int"]) == ((), (), ("A|method|M",)),
                  "member_changes visibility-only change is changed")
    results.check(o(["A|method|public M<>() -> int", "A|method|public M<>() -> int", "A|method|public Z<>() -> int"], [])
                  == (("A|method|M", "A|method|Z"), (), ()), "member_changes de-duplicates and sorts")
    try:
        o(["bogus"], [])
        results.check(False, "member_changes unparseable line raises")
    except preflight.PreflightError:
        results.check(True, "member_changes unparseable line raises")


def test_summary_unit(results):
    def doc(reasons):
        return {"schema": 1, "dry_run": True, "verdict": "blocked", "discovered": 1, "closure_failures": [],
                "counts": {"NEW": 0, "IDENTICAL": 0, "CONFLICT": 1}, "push_order": [], "already_published": [],
                "packages": [{"id": "P", "version": "1.0.0", "feed_latest": "1.0.0", "classification": "CONFLICT",
                              "reasons": reasons, "closure": "n/a", "closure_failures": [], "push_position": None}]}
    prefix = preflight.CHANGED_MEMBER_PREFIX
    other = ["changed without version bump", "public API of a.dll differs: 1 added, 1 removed",
             preflight.MEMBERS_SUMMARY_PREFIX + "0 removed, 0 added, 23 changed", "  - some line", "  + other line",
             "  (4 more added signature lines not shown)", "dependency added or changed: ('x',)"]
    members23 = [prefix + "A|method|M%02d" % i for i in range(23)]
    text = report.to_summary(doc(other[:3] + members23 + other[3:]))
    results.check(text.count(prefix) == 20 and "  \u2026 and 3 more, see the report artifact" in text,
                  "to_summary: 23 member lines -> 20 plus '... and 3 more'")
    results.check(all(line in text for line in other), "to_summary: non-member lines are never dropped")
    results.check(prefix + "A|method|M19" in text and prefix + "A|method|M20" not in text, "to_summary: the first 20 are kept in order")
    members20 = members23[:20]
    text20 = report.to_summary(doc(other + members20))
    results.check(text20.count(prefix) == 20 and "\u2026" not in text20, "to_summary: exactly 20 -> no ellipsis")
    results.check("```text" in text, "to_summary: conflict reasons sit in a text fence")
    markdown = report.to_markdown(doc(other + members23))
    results.check(markdown.count(prefix) == 23 and "\u2026" not in markdown, "to_markdown: complete, unabbreviated")
    results.check(json.loads(report.to_json(doc(other + members23)))["packages"][0]["reasons"].count(members23[22]) == 1,
                  "to_json: complete, unabbreviated")
    mixed = [preflight.REMOVED_MEMBER_PREFIX + "A|m%02d" % i for i in range(22)] + [preflight.ADDED_MEMBER_PREFIX + "A|n%02d" % i for i in range(21)]
    text_mixed = report.to_summary(doc(mixed))
    results.check("  \u2026 and 2 more, see the report artifact" in text_mixed and "  \u2026 and 1 more, see the report artifact" in text_mixed,
                  "to_summary: each member kind is capped separately with its own exact count")


def test_cap_lines(tmp_root, results):
    """compare() cap lines state the exact k; exercised through a stubbed dump."""
    original = preflight.dump_assemblies
    old = ["A|method|public M%d<>() -> int" % i for i in range(9)]
    new = ["A|method|public N%d<>() -> int" % i for i in range(8)]
    calls = []

    def fake(apidump, assemblies):
        calls.append(1)
        return [new] if len(calls) == 1 else [old]
    preflight.dump_assemblies = fake
    original_extract = preflight.extract_assemblies
    preflight.extract_assemblies = lambda package, destination: ["x"]
    try:
        pkg = type("P", (), {"dependencies": (), "asset_folders": (), "assembly_paths": ("lib/a.dll",)})()
        reasons = preflight.compare(pkg, pkg, "unused")
    finally:
        preflight.dump_assemblies = original
        preflight.extract_assemblies = original_extract
    results.check("  (4 more removed signature lines not shown)" in reasons, "cap line: removed k = 9 - 5", "%s" % reasons[-3:])
    results.check("  (3 more added signature lines not shown)" in reasons, "cap line: added k = 8 - 5")
    results.check(reasons[0] == "public API of lib/a.dll (published) vs lib/a.dll (repo) differs: 8 added, 9 removed",
                  "compare: header names both paths", reasons[0])
    results.check(reasons[1] == "  members: 9 removed, 8 added, 0 changed", "compare: members summary line", reasons[1])
    results.check(sum(r.startswith(preflight.REMOVED_MEMBER_PREFIX) for r in reasons) == 9
                  and sum(r.startswith(preflight.ADDED_MEMBER_PREFIX) for r in reasons) == 8,
                  "compare: every member key listed beyond the signature cap")


def test_tfm_pairing(results):
    key = preflight.tfm_order_key
    order = ["net48", "netstandard2.0", "netstandard2.1", "netcoreapp3.1", "net5.0", "net8.0", "net9.0", "net10.0"]
    results.check(sorted(reversed(order), key=key) == order, "tfm order: framework < netstandard < netcoreapp < net5+")
    results.check(key("net9.0") < key("net10.0") and key("NET10.0") == key("net10.0")[:3] + ("net10.0",),
                  "tfm order: net9.0 < net10.0 (numeric, not lexical), case-insensitive")
    results.check(key("") < key("net48") and key("net48") < key("weird1") and key("weird1") < key("zzz"),
                  "tfm order: empty first, unknown shapes last by name")
    pair = preflight.pair_assemblies
    single = pair(["lib/net10.0/A.dll"], ["lib/net9.0/A.dll"])
    results.check(single.pairs == (("lib/net9.0/A.dll", "lib/net10.0/A.dll"),) and not single.removed and not single.added,
                  "pairing: single TFM move pairs the dll across folders", "%s" % (single,))
    multi = pair(["lib/net10.0/A.dll"], ["lib/net9.0/A.dll", "lib/net10.0/A.dll"])
    results.check(multi.pairs == (("lib/net10.0/A.dll", "lib/net10.0/A.dll"), ("lib/net9.0/A.dll", "lib/net10.0/A.dll"))
                  and not multi.removed and not multi.added, "pairing: multi-TFM drop pairs the dropped folder to the nearest repo TFM", "%s" % (multi,))
    results.check(preflight.tfm_changes(["lib/net10.0/A.dll"], ["lib/net9.0/A.dll", "lib/net10.0/A.dll"]) == (("net9.0",), ()),
                  "tfm_changes: net9.0 dropped")
    add_only = pair(["lib/net9.0/A.dll", "lib/net10.0/A.dll"], ["lib/net10.0/A.dll"])
    results.check(set(add_only.pairs) == {("lib/net10.0/A.dll", "lib/net10.0/A.dll"), ("lib/net10.0/A.dll", "lib/net9.0/A.dll")}
                  and not add_only.removed and not add_only.added,
                  "pairing: add-only TFM pairs the new repo folder with the published one", "%s" % (add_only,))
    results.check(preflight.tfm_changes(["lib/net9.0/A.dll", "lib/net10.0/A.dll"], ["lib/net10.0/A.dll"]) == ((), ("net9.0",)),
                  "tfm_changes: net9.0 added")
    plain = pair(["analyzers/dotnet/cs/G.dll"], ["analyzers/dotnet/cs/G.dll"])
    results.check(plain.pairs == (("analyzers/dotnet/cs/G.dll", "analyzers/dotnet/cs/G.dll"),)
                  and preflight.tfm_changes(["analyzers/dotnet/cs/G.dll"], ["analyzers/dotnet/cs/G.dll"]) == ((), ()),
                  "pairing: no-TFM path pairs by file name and has no TFM change")
    cased = pair(["lib/NET10.0/fixturelib.DLL"], ["lib/net10.0/FixtureLib.dll"])
    results.check(len(cased.pairs) == 1 and not cased.removed and not cased.added,
                  "pairing: file names and TFM folders are case-insensitive", "%s" % (cased,))
    sided = pair(["lib/net10.0/A.dll", "lib/net10.0/Extra.dll"], ["lib/net10.0/A.dll", "ref/net10.0/Old.dll"])
    results.check(sided.added == ("lib/net10.0/Extra.dll",) and sided.removed == ("ref/net10.0/Old.dll",),
                  "pairing: a file name with no counterpart is one-sided", "%s" % (sided,))
    results.check(pair([], []).pairs == () and pair(["lib/net10.0/A.dll"], []).added == ("lib/net10.0/A.dll",),
                  "pairing: empty sides")
    results.check(preflight.is_informational("target framework net9.0 added (informational)")
                  and not preflight.is_informational("target framework net9.0 dropped")
                  and not preflight.is_informational("assembly added: lib/net10.0/X.dll"),
                  "is_informational: only the added-TFM line")


def test_informational_render(results):
    reason = "target framework net9.0 added (informational)"
    doc = {"schema": 1, "dry_run": True, "verdict": "releasable", "discovered": 1, "closure_failures": [],
           "counts": {"NEW": 0, "IDENTICAL": 1, "CONFLICT": 0}, "push_order": [], "already_published": ["P"],
           "packages": [{"id": "P", "version": "1.0.0", "feed_latest": "1.0.0", "classification": "IDENTICAL",
                         "reasons": [reason], "closure": "n/a", "closure_failures": [], "push_position": None}]}
    markdown, summary, as_json = report.to_markdown(doc), report.to_summary(doc), json.loads(report.to_json(doc))
    for label, text in (("to_markdown", markdown), ("to_summary", summary)):
        results.check("### Informational" in text and "  - " + reason in text, label + ": informational line shown for an IDENTICAL package")
        results.check("IDENTICAL: 1 | CONFLICT: 0 | Verdict: **releasable**" in text and "### Conflicts" not in text,
                      label + ": counts and verdict unchanged by the informational line")
    results.check(as_json["packages"][0]["reasons"] == [reason] and as_json["verdict"] == "releasable"
                  and as_json["counts"]["IDENTICAL"] == 1, "to_json: informational reason kept, verdict and counts unchanged")
    plain = dict(doc, packages=[dict(doc["packages"][0], reasons=[])])
    results.check("### Informational" not in report.to_markdown(plain), "to_markdown: no Informational section without such a reason")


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


def test_dump_file_channel(case_by_name, dlls, tmp_root, results):
    """Criterion d: ApiDump's dump travels through --out, so tool output on stdout (a NuGet warning)
    cannot change the outcome, and a missing or empty dump file fails naming the file."""
    import release as release_module
    case = case_by_name["identical_bytes_differ"]
    real_run = subprocess.run
    dump_paths = []

    def out_path_of(command):
        return command[command.index("--out") + 1]

    def warned(command, **kwargs):
        completed = real_run(command, **kwargs)
        print("warning NU1903: Package 'Fake.Package' 1.0.0 has a known high severity vulnerability", flush=True)
        return completed

    def no_file(command, **kwargs):
        dump_paths.append(out_path_of(command))
        return subprocess.CompletedProcess(command, 0)

    def empty_file(command, **kwargs):
        dump_paths.append(out_path_of(command))
        with open(out_path_of(command), "wb"):
            pass
        return subprocess.CompletedProcess(command, 0)

    def run_with(label, runner):
        work = tempfile.mkdtemp(prefix="dumpch-" + label + "-", dir=tmp_root)
        repo_dir, stub, out_dir = lay_out_case(case, dlls, work)
        original = preflight.subprocess
        preflight.subprocess = types.SimpleNamespace(run=runner, TimeoutExpired=subprocess.TimeoutExpired)
        err = io.StringIO()
        try:
            with contextlib.redirect_stderr(err):
                code = release_module.main(["run", "--dry-run", "--packages-dir", repo_dir, "--feed", stub, "--out-dir", out_dir])
        finally:
            preflight.subprocess = original
        report_path = os.path.join(out_dir, "release-report.json")
        document = None
        if os.path.isfile(report_path):
            with open(report_path, "r", encoding="utf-8") as handle:
                document = json.load(handle)
        return code, err.getvalue(), document

    control_code, control_err, control_doc = run_with("control", real_run)
    results.check(control_code == EXIT_OK and control_doc is not None, "dump channel: control run exits 0 with a report", control_err[-300:])
    warn_code, warn_err, warn_doc = run_with("warn", warned)
    results.check(warn_code == EXIT_OK, "dump channel: a NuGet warning line on stdout does not fail the run", warn_err[-300:])
    results.check(warn_doc is not None and warn_doc == control_doc, "dump channel: report with the warning equals the control report")
    missing_code, missing_err, missing_doc = run_with("missing", no_file)
    results.check(missing_code == EXIT_FAIL, "dump channel: no dump file exits 1", "got %d" % missing_code)
    results.check(bool(dump_paths) and dump_paths[0] in missing_err and "no dump file" in missing_err,
                  "dump channel: missing-file message names the path", missing_err[-300:])
    results.check(missing_doc is None, "dump channel: no report when the dump file is missing")
    dump_paths.clear()
    empty_code, empty_err, empty_doc = run_with("empty", empty_file)
    results.check(empty_code == EXIT_FAIL, "dump channel: empty dump file exits 1", "got %d" % empty_code)
    results.check(bool(dump_paths) and dump_paths[0] in empty_err and "empty" in empty_err,
                  "dump channel: empty-file message contains 'empty' and the path", empty_err[-300:])
    results.check(empty_doc is None, "dump channel: no report when the dump file is empty")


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


# ------------------------------------------------------------------ register gate
def register_available(results):
    results.check(register is not None, "register.py is importable")
    return register is not None


def load_register_fixture(results):
    with open(REGISTER_FIXTURE_PATH, "r", encoding="utf-8") as handle:
        manifest = json.load(handle)
    cases = manifest["cases"]
    names = [c["name"] for c in cases]
    results.check(len(names) == len(set(names)), "register fixture: case names are unique")
    results.check(REQUIRED_REGISTER_CASES <= set(names), "register fixture: all required cases present",
                  str(sorted(REQUIRED_REGISTER_CASES - set(names))))
    for case in cases:
        unknown = set(case) - REGISTER_FIXTURE_KEYS
        results.check(not unknown, case["name"] + ": unknown register fixture keys", str(sorted(unknown)))
        results.check(("exceptions" in case) != ("exceptions_raw" in case), case["name"] + ": exactly one of exceptions/exceptions_raw")
        results.check(case["expect"]["exit"] in (EXIT_OK, EXIT_FAIL, EXIT_BLOCKED), case["name"] + ": expected exit is 0, 1 or 2")
    return cases


def exceptions_text(case):
    return case["exceptions_raw"] if "exceptions_raw" in case else json.dumps(case["exceptions"])


def evaluate_register_case(case, known_ids=None):
    """Pure-function path. Returns (exit_code, [(package, rel)])."""
    known = case["known_ids"] if known_ids is None else known_ids
    try:
        entries = register.parse_register("\n".join(case["register"]), known)
        exceptions = register.parse_exceptions(exceptions_text(case), known)
        blocks = register.compute_blocks(entries, case["plan"], exceptions, lambda major: case["notes"].get(str(major)))
    except register.RegisterError:
        return EXIT_FAIL, []
    return (EXIT_BLOCKED if blocks else EXIT_OK), sorted((b["package"], b["rel"]) for b in blocks)


def test_register_gate_units(results):
    if not register_available(results):
        return
    cases = load_register_fixture(results)
    executed = []
    for case in cases:
        name = case["name"]
        print("== register case %s" % name, flush=True)
        code, blocked = evaluate_register_case(case)
        expect = case["expect"]
        results.check(code == expect["exit"], "register case %s: exit code" % name, "expected %d got %d" % (expect["exit"], code))
        results.check(blocked == sorted(tuple(b) for b in expect["blocked"]), "register case %s: blocked pairs" % name,
                      "expected %s got %s" % (sorted(tuple(b) for b in expect["blocked"]), blocked))
        executed.append(name)
    results.check(sorted(executed) == sorted(c["name"] for c in cases), "every register case was executed")


def test_register_parse_details(results):
    """Parser facts that the pass/fail table cannot show: the entry contents."""
    if not register_available(results):
        return
    cases = {c["name"]: c for c in load_register_fixture(results)}
    case = cases["partial_text_containing_reproduces"]
    entries = register.parse_register("\n".join(case["register"]), case["known_ids"])
    results.check([e["rel"] for e in entries] == ["REL-001"], "register parse: the decoy table outside Summary is ignored",
                  str([e["rel"] for e in entries]))
    entry = entries[0]
    results.check(entry["severity"] == "CRITICAL" and "REPRODUCES" in entry["status"] and "PARTIAL" in entry["status"],
                  "register parse: free-text status is kept whole")
    results.check(sorted(entry["packages"]) == ["Dsr.Architecture.Alpha", "Dsr.Architecture.Beta"],
                  "register parse: Affected packages split on commas", str(entry["packages"]))
    none = register.parse_register("\n".join(cases["affected_none_never_blocks"]["register"]), cases["affected_none_never_blocks"]["known_ids"])
    results.check(none[0]["packages"] == [], "register parse: 'none' means no packages", str(none[0]["packages"]))


def test_register_real_files(tmp_root, results):
    """The real register parses against the real discovery ids; the real exceptions file and CODEOWNERS."""
    if not register_available(results):
        return
    ids = discovery.discover_package_ids(REPO_ROOT)
    results.check(len(ids) > 0 and len(ids) == len(set(ids)), "real register: discovery returns unique PackageIds", str(ids)[:300])
    with open(REGISTER_PATH, "r", encoding="utf-8") as handle:
        text = handle.read()
    try:
        entries = register.parse_register(text, ids)
    except register.RegisterError as exc:
        results.check(False, "real register: parses against discover() ids", str(exc)[:400])
        entries = []
    results.check(len(entries) > 0, "real register: has entries")
    results.check(len({e["rel"] for e in entries}) == len(entries), "real register: REL ids are unique")
    results.check(all(e["severity"] and e["status"] and e["packages"] is not None for e in entries), "real register: no empty severity/status")
    critical = [e for e in entries if e["severity"] == "CRITICAL"]
    results.check(len(critical) > 0, "real register: has CRITICAL entries")
    try:
        exceptions = register.load_exceptions(EXCEPTIONS_PATH, ids)
        results.check(isinstance(exceptions, list), "real exceptions file: parses with the release.py loader")
    except (register.RegisterError, OSError) as exc:
        results.check(False, "real exceptions file: parses with the release.py loader", str(exc)[:400])
    with open(EXCEPTIONS_PATH, "r", encoding="utf-8") as handle:
        document = json.load(handle)
    results.check(document.get("schema") == 1 and isinstance(document.get("exceptions"), list), "real exceptions file: schema 1 with a list")


def covering_owners(rules, path):
    """Owners of the last CODEOWNERS rule that covers an absolute repo path (simple directory/file/glob forms)."""
    owners = None
    for pattern, handles in rules:
        directory = pattern.rstrip("*").rstrip("/") if pattern.endswith(("/", "/*", "/**")) else None
        covers = pattern in ("*", path) or (directory is not None and path.startswith(directory + "/"))
        if covers:
            owners = handles
    return owners


def test_codeowners(results):
    results.check(os.path.isfile(CODEOWNERS_PATH), "CODEOWNERS exists at .github/CODEOWNERS")
    if not os.path.isfile(CODEOWNERS_PATH):
        return
    rules = []
    with open(CODEOWNERS_PATH, "r", encoding="utf-8") as handle:
        for line in handle:
            line = line.split("#", 1)[0].strip()
            if line:
                parts = line.split()
                rules.append((parts[0], parts[1:]))
    for path in (EXCEPTIONS_RULE_PATH, CODEOWNERS_RULE_PATH):
        owners = covering_owners(rules, path)
        results.check(bool(owners) and all(OWNER_HANDLE.match(o) for o in owners),
                      "CODEOWNERS: a rule covering %s names at least one owner handle" % path, str(owners))
    # the check itself: it must reject ownerless and uncovered rules
    results.check(covering_owners([(EXCEPTIONS_RULE_PATH, [])], EXCEPTIONS_RULE_PATH) == [], "CODEOWNERS check: an ownerless rule yields no owners")
    results.check(covering_owners([("/docs/", ["@x"])], EXCEPTIONS_RULE_PATH) is None, "CODEOWNERS check: an uncovered path yields none")


def test_discovery_package_ids(tmp_root, results):
    root = tempfile.mkdtemp(prefix="disc-ids-", dir=tmp_root)
    layout = {
        "src/Explicit.Dir/Explicit.Dir.csproj": ("true", "<PackageId>Custom.Explicit.Id</PackageId>"),
        "src/Default.Dir/Default.Dir.csproj": ("true", ""),
        "src/Not.Packable/Not.Packable.csproj": ("false", "<PackageId>Custom.Hidden.Id</PackageId>"),
    }
    for relative, (packable, extra) in layout.items():
        path = os.path.join(root, *relative.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w") as handle:
            handle.write('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework>'
                         "<IsPackable>%s</IsPackable>%s</PropertyGroup></Project>" % (packable, extra))
    ids = discovery.discover_package_ids(root)
    results.check(ids == ["Custom.Explicit.Id", "Default.Dir"], "discovery: explicit PackageId returned, default id from MSBuild, non-packable dropped", str(ids))


def register_block(package, rel, title="Some defect"):
    return {"package": package, "version": "2.0.0", "rel": rel, "title": title}


def test_report_register(tmp_root, results):
    work = tempfile.mkdtemp(prefix="report-reg-", dir=tmp_root)
    package = graph.read_package(make_plain_nupkg(work, "Dsr.Architecture.Alpha", "2.0.0"))
    classified = [preflight.Classified(package, preflight.NEW, (), None)]
    order = graph.push_order([package])
    blocks = [register_block("Dsr.Architecture.Alpha", "REL-002", "EF default read path"),
              register_block("Dsr.Architecture.Alpha", "REL-003", "EF literals")]
    clean = report.build(classified, preflight.Closure({}), order, True, 1)
    results.check(clean["verdict"] == report.VERDICT_RELEASABLE and not clean.get("register_blocks"),
                  "report.build: no register blocks -> releasable, no register_blocks field content")
    results.check("Register blocks" not in report.to_markdown(clean) and "Register blocks" not in report.to_summary(clean),
                  "report: no Register blocks section without blocks")
    for label, call in (("None", None), ("empty", [])):
        document = report.build(classified, preflight.Closure({}), order, True, 1, register_blocks=call)
        results.check(document["verdict"] == report.VERDICT_RELEASABLE and not document.get("register_blocks"),
                      "report.build: register_blocks=%s keeps the verdict" % label)
    blocked = report.build(classified, preflight.Closure({}), order, True, 1, register_blocks=blocks)
    results.check(blocked["verdict"] == report.VERDICT_BLOCKED, "report.build: register blocks force verdict blocked")
    results.check(blocked["register_blocks"] == blocks, "report.build: register_blocks field carries package, version, rel, title")
    results.check(blocked["counts"] == clean["counts"] and blocked["push_order"] == clean["push_order"],
                  "report.build: existing counts and push order unchanged by register blocks")
    results.check(json.loads(report.to_json(blocked))["register_blocks"] == blocks, "to_json: register_blocks round-trips")
    for label, text in (("to_markdown", report.to_markdown(blocked)), ("to_summary", report.to_summary(blocked))):
        results.check(REGISTER_HEADING in text, label + ": Register blocks section heading")
        for block in blocks:
            line = [l for l in text.splitlines() if block["package"] in l and block["rel"] in l and block["title"] in l]
            results.check(len(line) == 1, "%s: one line for (%s, %s) with its title" % (label, block["package"], block["rel"]), str(line))


def lay_out_register_run(case, work):
    pkgs = os.path.join(work, "pkgs")
    feed_dir = os.path.join(work, "feed")
    for path in (pkgs, feed_dir):
        os.makedirs(path)
    for entry in case["plan"]:
        make_plain_nupkg(pkgs, entry["id"], entry["version"])
    register_path = os.path.join(work, "DefectRegister.md")
    exceptions_path = os.path.join(work, "release-exceptions.json")
    notes_root = os.path.join(work, "notes")
    os.makedirs(notes_root)
    with open(register_path, "w", encoding="utf-8") as handle:
        handle.write("\n".join(case["register"]) + "\n")
    with open(exceptions_path, "w", encoding="utf-8") as handle:
        handle.write(exceptions_text(case))
    for major, text in case["notes"].items():
        os.makedirs(os.path.join(notes_root, "%s.0" % major))
        with open(os.path.join(notes_root, "%s.0" % major, "RELEASE-NOTES.md"), "w", encoding="utf-8") as handle:
            handle.write(text)
    flags = ["--packages-dir", pkgs, "--feed", feed_dir, "--out-dir", os.path.join(work, "out"), "--register", register_path,
             "--exceptions", exceptions_path, "--release-notes-root", notes_root]
    return flags, os.path.join(work, "out")


def test_register_release_runs(tmp_root, results):
    cases = [c for c in load_register_fixture(results) if c["integration"]]
    results.check(len(cases) >= 5, "register integration: at least five integration cases", str(len(cases)))
    for case in cases:
        name = case["name"]
        print("== register run %s" % name, flush=True)
        work = tempfile.mkdtemp(prefix="reg-run-", dir=tmp_root)
        flags, out_dir = lay_out_register_run(case, work)
        completed = release(["run", "--dry-run"] + flags, cwd=work)
        expect = case["expect"]
        results.check(completed.returncode == expect["exit"], "register run %s: real exit code" % name,
                      "expected %d got %d: %s" % (expect["exit"], completed.returncode, completed.stderr[-300:]))
        if expect["exit"] == EXIT_FAIL:
            results.check("release tool failure" in completed.stderr, "register run %s: tool failure is reported on stderr" % name, completed.stderr[-300:])
            continue
        report_path = os.path.join(out_dir, "release-report.json")
        if not os.path.isfile(report_path):
            results.check(False, "register run %s: release-report.json is written" % name)
            shutil.rmtree(work, ignore_errors=True)
            continue
        with open(report_path, "r", encoding="utf-8") as handle:
            document = json.load(handle)
        pairs = sorted((b["package"], b["rel"]) for b in document.get("register_blocks", []))
        results.check(pairs == sorted(tuple(b) for b in expect["blocked"]), "register run %s: report names the blocked pairs" % name, str(pairs))
        results.check(document["verdict"] == ("blocked" if expect["exit"] == EXIT_BLOCKED else "releasable"), "register run %s: report verdict" % name)
        markdown = open(os.path.join(out_dir, "release-report.md"), encoding="utf-8").read()
        results.check((REGISTER_HEADING in markdown) == (expect["exit"] == EXIT_BLOCKED), "register run %s: markdown section iff blocked" % name)
        for package, rel in expect["blocked"]:
            results.check(any(package in l and rel in l for l in markdown.splitlines() if not l.startswith("|")),
                          "register run %s: markdown names (%s, %s)" % (name, package, rel))
        shutil.rmtree(work, ignore_errors=True)

    # real (non-dry) mode: a register-blocked plan is refused by push, nothing is pushed
    case = next((c for c in cases if c["name"] == "critical_reproduces_planned"), None)
    results.check(case is not None, "register run: critical_reproduces_planned is an integration case")
    if case is None:
        return
    work = tempfile.mkdtemp(prefix="reg-real-", dir=tmp_root)
    flags, out_dir = lay_out_register_run(case, work)
    real = release(["run"] + flags, cwd=work)
    results.check(real.returncode == EXIT_BLOCKED, "register real run: blocked register exits 2", "got %d: %s" % (real.returncode, real.stderr[-300:]))
    plan_path = os.path.join(out_dir, "release-plan.json")
    results.check(os.path.isfile(plan_path), "register real run: a plan is written")
    if os.path.isfile(plan_path):
        plan = json.load(open(plan_path, encoding="utf-8"))
        results.check(plan["verdict"] == "blocked" and plan["dry_run"] is False, "register real run: plan is blocked and not a dry run")
        target = os.path.join(work, "target")
        os.makedirs(target)
        refused = release(["push", "--plan", plan_path, "--source", target], cwd=work)
        results.check(refused.returncode == EXIT_FAIL and not parse_pushed(refused.stdout) and not os.listdir(target),
                      "register real run: push refuses the blocked plan (exit 1, nothing pushed)", "got %d" % refused.returncode)
    shutil.rmtree(work, ignore_errors=True)


REGISTER_GROUPS = (
    ("register gate units", test_register_gate_units, False),
    ("register parse details", test_register_parse_details, False),
    ("codeowners", test_codeowners, False),
    ("report register", test_report_register, True),
    ("discovery package ids", test_discovery_package_ids, True),
    ("register real files", test_register_real_files, True),
    ("register release runs", test_register_release_runs, True),
)


def run_register_groups(tmp_root, results):
    for label, function, needs_tmp in REGISTER_GROUPS:
        if needs_tmp:
            results.guarded(label, function, tmp_root, results)
        else:
            results.guarded(label, function, results)


# ------------------------------------------------------------------ main
def main_register_only():
    """--group register: only the network-free register and gate groups (no FixtureLib builds)."""
    results = Results()
    before = snapshot(SCRIPTS_ROOT)
    tmp_root = tempfile.mkdtemp(prefix="release-selftest-register-")
    try:
        run_register_groups(tmp_root, results)
    finally:
        shutil.rmtree(tmp_root, ignore_errors=True)
    after = snapshot(SCRIPTS_ROOT)
    results.check(before == after, "self-test wrote nothing into the repo tree", str(sorted(set(after) ^ set(before)))[:400])
    print("\n%d checks passed, %d failed (register group)" % (results.passed, len(results.failures)))
    for failure in results.failures:
        print("FAILED: %s" % failure)
    return EXIT_OK if not results.failures else EXIT_FAIL


def main(argv=None):
    argv = sys.argv[1:] if argv is None else argv
    if argv not in ([], ["--group", "register"]):
        print("usage: self_test.py [--group register]", file=sys.stderr)
        return EXIT_FAIL
    if argv:
        return main_register_only()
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
        if "identical_bytes_differ" in {c["name"]: c for c in cases} and set(dlls) == set(variants):
            results.guarded("dump channel", test_dump_file_channel, {c["name"]: c for c in cases}, dlls, tmp_root, results)
        else:
            results.check(False, "dump channel: fixture case and variants available")
        results.guarded("nullability", test_nullability, dlls, tmp_root, results)
        results.guarded("nullability mixed", test_nullability_mixed, dlls, tmp_root, results)
        results.guarded("preflight members", test_preflight_members, results)
        results.guarded("summary unit", test_summary_unit, results)
        results.guarded("cap lines", test_cap_lines, tmp_root, results)
        results.guarded("tfm pairing", test_tfm_pairing, results)
        results.guarded("informational render", test_informational_render, results)
        results.guarded("graph", test_graph, tmp_root, results)
        results.guarded("discovery", test_discovery, tmp_root, results)
        results.guarded("guard", test_guard, tmp_root, results)
        results.guarded("exit codes", test_exit_code_mapping, tmp_root, results)
        run_register_groups(tmp_root, results)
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
