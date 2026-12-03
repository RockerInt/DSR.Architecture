#!/usr/bin/env bash
# Mechanical conformance checks of the release wiring (FS-RELEASE-SAFETY).
# Requires mikefarah yq v4 and git. Fails loudly (exit 1) when yq is missing.
# Every check runs; one combined report is printed; exit 1 if any check failed.
#
# This script must not contain the literals it searches for (the secret
# reference, the path-filter action names, the push command). Patterns below
# are built from fragments so the repository-wide greps stay clean.
set -uo pipefail

ROOT="$(git rev-parse --show-toplevel)"
cd "$ROOT" || exit 1

PUBLISH=".github/workflows/publish.yml"
CI=".github/workflows/ci.yml"
BACKLOG="ARCHITECTURE_BACKLOG.md"
CI_JOB_NAME="Release preflight (dry run)"

if ! command -v yq >/dev/null 2>&1; then
  echo "FATAL: yq (mikefarah v4) is required and was not found on PATH." >&2
  exit 1
fi

# Pattern fragments.
S1="secrets"; S2="NUGET"; S3="API_KEY"
SECRET_RE="${S1}\\.${S2}_${S3}"
PF1="paths"; PF2="filter"; D1="dor"; D2="ny"
FILTER_RE="${PF1}-${PF2}|${D1}${D2}"
P1="nuget"; P2="push"
PUSH_RE="${P1} ${P2}"

FAILS=0
pass() { printf 'PASS  %s\n' "$1"; }
fail() { printf 'FAIL  %s\n' "$1"; FAILS=$((FAILS + 1)); }
expect_eq() { # name actual expected
  if [ "$2" = "$3" ]; then pass "$1"; else fail "$1 (got '$2', expected '$3')"; fi
}
q() { yq "$1" "$2" 2>/dev/null; }

# --- Trigger -----------------------------------------------------------------
if [ ! -f "$PUBLISH" ]; then
  fail "$PUBLISH exists"
else
  expect_eq "triggers are exactly [push, workflow_dispatch]" \
    "$(q '.on | keys | sort | join(",")' "$PUBLISH")" "push,workflow_dispatch"
  expect_eq "on.push has only 'tags'" \
    "$(q '.on.push | keys | sort | join(",")' "$PUBLISH")" "tags"
  expect_eq "on.push.tags equals ['release/*']" \
    "$(q '.on.push.tags | join(",")' "$PUBLISH")" "release/*"
  expect_eq "dry_run input is boolean" \
    "$(q '.on.workflow_dispatch.inputs.dry_run.type' "$PUBLISH")" "boolean"
  expect_eq "dry_run input defaults to true" \
    "$(q '.on.workflow_dispatch.inputs.dry_run.default' "$PUBLISH")" "true"

  # --- Workflow hygiene ------------------------------------------------------
  expect_eq "workflow-level permissions are exactly contents: read" \
    "$(q '.permissions | keys | join(",")' "$PUBLISH")/$(q '.permissions.contents' "$PUBLISH")" \
    "contents/read"
  conc_group="$(q '.concurrency.group' "$PUBLISH")"
  if [ -n "$conc_group" ] && [ "$conc_group" != "null" ] && [[ "$conc_group" != *'${{'* ]]; then
    pass "concurrency group is fixed ($conc_group)"
  else
    fail "concurrency group is fixed (got '$conc_group')"
  fi
  expect_eq "concurrency cancel-in-progress is false" \
    "$(q '.concurrency."cancel-in-progress"' "$PUBLISH")" "false"

  # The secret appears once in publish.yml, in the push step's env only.
  secret_refs="$(grep -cE "$SECRET_RE" "$PUBLISH")"
  expect_eq "secret referenced exactly once in publish.yml" "$secret_refs" "1"
  secret_steps="$(q '.jobs[].steps[] | select(.env.NUGET_API_KEY != null) | .name' "$PUBLISH")"
  secret_step_count="$(printf '%s\n' "$secret_steps" | grep -c .)"
  expect_eq "exactly one step sets the NuGet key env" "$secret_step_count" "1"
  if printf '%s' "$(q '.jobs[].steps[] | select(.env.NUGET_API_KEY != null) | .env.NUGET_API_KEY' "$PUBLISH")" | grep -qE "$SECRET_RE"; then
    pass "the secret is referenced by that step's env"
  else
    fail "the secret is referenced by that step's env"
  fi
  push_step_run="$(q '.jobs[].steps[] | select(.env.NUGET_API_KEY != null) | .run' "$PUBLISH")"
  if printf '%s' "$push_step_run" | grep -q "release.py push"; then
    pass "the key step runs 'release.py push'"
  else
    fail "the key step runs 'release.py push'"
  fi
  push_step_if="$(q '.jobs[].steps[] | select(.env.NUGET_API_KEY != null) | .["if"]' "$PUBLISH")"
  if printf '%s' "$push_step_if" | grep -q "dry_run"; then
    pass "the key step is conditional on dry_run"
  else
    fail "the key step is conditional on dry_run (if: '$push_step_if')"
  fi
  checkout_ref="$(q '.jobs[].steps[] | select(.uses == "actions/checkout@v7") | .with."fetch-depth"' "$PUBLISH")"
  expect_eq "checkout@v7 uses fetch-depth 0" "$checkout_ref" "0"
  expect_eq "setup-dotnet@v6 uses global-json-file global.json" \
    "$(q '.jobs[].steps[] | select(.uses == "actions/setup-dotnet@v6") | .with."global-json-file"' "$PUBLISH")" "global.json"
  expect_eq "setup-dotnet@v6 sets no dotnet-version" \
    "$(q '.jobs[].steps[] | select(.uses == "actions/setup-dotnet@v6") | .with."dotnet-version"' "$PUBLISH")" "null"
  if q '.jobs[].steps[] | .run' "$PUBLISH" | grep -q "check-sdk-version.py"; then
    pass "a step runs check-sdk-version.py"
  else
    fail "a step runs check-sdk-version.py"
  fi
fi

# --- Node 24 action majors (FS-CLOSE-HYGIENE) --------------------------------
old_majors="$(git grep -nE 'actions/(checkout|setup-dotnet|upload-artifact|github-script)@' -- .github/workflows \
  | grep -vE 'actions/checkout@v7([^0-9]|$)|actions/setup-dotnet@v6([^0-9]|$)|actions/upload-artifact@v7([^0-9]|$)|actions/github-script@v9([^0-9]|$)' || true)"
if [ -z "$old_majors" ]; then
  pass "every checkout/setup-dotnet/upload-artifact/github-script use is on the new major"
else
  fail "actions not on the new major: $old_majors"
fi

# --- Release script and fixture folders are not ignored ----------------------
for probe in .github/scripts/release/probe-not-ignored.py .github/scripts/fixtures/release/probe-not-ignored.json; do
  if git check-ignore --no-index -q "$probe"; then
    fail "$probe would be git-ignored"
  else
    pass "$probe is not git-ignored"
  fi
done

# --- Bypass removed ----------------------------------------------------------
shopt -s nullglob
bypass=(.github/workflows/publish-Dsr.Architecture.*.yml)
shopt -u nullglob
if [ "${#bypass[@]}" -eq 0 ]; then
  pass "no publish-Dsr.Architecture.*.yml workflow remains"
else
  fail "bypass workflows remain: ${bypass[*]}"
fi

# --- Discovery ---------------------------------------------------------------
filter_hits="$(git grep --untracked -nE "$FILTER_RE" -- .github/ || true)"
if [ -z "$filter_hits" ]; then
  pass "no path-filter action usage under .github/"
else
  fail "path-filter action usage found: $filter_hits"
fi
if [ -f "$PUBLISH" ] && grep -qE 'Dsr\.Architecture\.[A-Za-z]|src/' "$PUBLISH"; then
  fail "publish.yml names an individual project or src path"
else
  pass "publish.yml names no individual project"
fi

# --- Push command and secret confinement -------------------------------------
bad_push=""
while IFS= read -r f; do
  [ -z "$f" ] && continue
  case "$f" in
    "$PUBLISH" | .github/scripts/release/*) ;;
    *) bad_push="$bad_push $f" ;;
  esac
done < <(git grep --untracked -lE "$PUSH_RE" -- .github/ || true)
if [ -z "$bad_push" ]; then
  pass "push command appears only in publish.yml or under .github/scripts/release/"
else
  fail "push command appears in:$bad_push"
fi
bad_secret=""
while IFS= read -r f; do
  [ -z "$f" ] && continue
  [ "$f" = "$PUBLISH" ] || bad_secret="$bad_secret $f"
done < <(git grep --untracked -lE "$SECRET_RE" -- .github/ || true)
if [ -z "$bad_secret" ]; then
  pass "only publish.yml references the NuGet secret"
else
  fail "NuGet secret referenced in:$bad_secret"
fi

# --- Pre-merge CI job --------------------------------------------------------
if [ ! -f "$CI" ]; then
  fail "$CI exists"
else
  job_yaml="$(yq ".jobs[] | select(.name == \"$CI_JOB_NAME\")" "$CI" 2>/dev/null)"
  if [ -z "$job_yaml" ]; then
    fail "ci.yml has job '$CI_JOB_NAME'"
  else
    pass "ci.yml has job '$CI_JOB_NAME'"
    if printf '%s\n' "$job_yaml" | grep -qiE "${S1}\\."; then
      fail "ci.yml release preflight job references secrets"
    else
      pass "ci.yml release preflight job references no secrets"
    fi
    expect_eq "ci.yml release preflight job permissions are contents: read" \
      "$(printf '%s\n' "$job_yaml" | yq '.permissions | keys | join(",")' 2>/dev/null)/$(printf '%s\n' "$job_yaml" | yq '.permissions.contents' 2>/dev/null)" \
      "contents/read"
  fi
fi

# --- Backlog -----------------------------------------------------------------
for id in CORRECTNESS-002 CORRECTNESS-003; do
  if [ -f "$BACKLOG" ] && grep -qE "^### ${id}:" "$BACKLOG"; then
    pass "backlog item $id exists"
  else
    fail "backlog item $id exists"
  fi
done

echo
if [ "$FAILS" -eq 0 ]; then
  echo "check-release-wiring: all checks passed"
  exit 0
fi
echo "check-release-wiring: $FAILS check(s) failed"
exit 1
