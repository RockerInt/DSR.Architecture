#!/usr/bin/env bash
# Tests for assert-tests-ran.sh (FS-TESTING-GOVERNANCE-005, criterion c).
#
# Deterministic, offline, no Docker: cases use the committed TRX fixtures plus synthetic TRX
# files written into a fresh temp directory (removed on exit). Asserts exit codes (0 ok,
# 1 guard failed, 2 usage) and, where useful, a message fragment. Also statically checks that
# the 'Unit Tests' fitness-function step in ci.yml is wired to the floor.
# bash 3.2 (macOS) and Linux compatible.
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
script="$here/assert-tests-ran.sh"
fixtures="$here/fixtures/assert-tests-ran"
ci="$here/../workflows/ci.yml"
three="$fixtures/three-passed.trx.xml"
skipped="$fixtures/one-skipped.trx.xml"
for f in "$script" "$three" "$skipped" "$ci"; do
  if [ ! -f "$f" ]; then
    echo "test-assert-tests-ran: $f not found" >&2
    exit 2
  fi
done

work="$(mktemp -d "${TMPDIR:-/tmp}/assert-tests-ran-test.XXXXXX")"
trap 'rm -rf "$work"' EXIT

total=0
failed=0
output=""
status=0

# run <args...>: runs the script, captures output and exit code.
run() {
  output="$("$script" "$@" 2>&1)"
  status=$?
}

# check <name> <expected exit> [<message fragment>]
check() {
  total=$((total + 1))
  local ok=1
  [ "$status" -eq "$2" ] || ok=0
  if [ -n "${3:-}" ] && ! printf '%s' "$output" | grep -qF -- "$3"; then ok=0; fi
  if [ "$ok" -eq 1 ]; then
    echo "PASS: $1"
  else
    failed=$((failed + 1))
    echo "FAIL: $1 (exit $status, expected $2, fragment '${3:-}')"
    printf '%s\n' "$output" | sed 's/^/    /'
  fi
}

# --- floor behavior over the committed fixtures (three-passed: total 3, executed 3)
run "$three" --min 4;  check "below floor -> 1" 1 "below the floor"
run "$three" --min 3;  check "equal to floor -> 0" 0 "Executed total: 3; floor: 3; PASS"
run "$three" --min 2;  check "above floor -> 0" 0 "Executed total: 3; floor: 2; PASS"
run "$three" --min 0;  check "floor zero -> 0" 0

# --- --min usage errors
run "$three" --min abc; check "--min abc -> 2" 2 "not a non-negative integer"
run "$three" --min;     check "--min without value -> 2" 2 "requires a value"
run "$three" --min -1;  check "--min -1 -> 2" 2 "not a non-negative integer"
run "$three" --bogus;   check "unknown flag -> 2" 2 "Unknown argument"
run --min 3;            check "no file given -> 2" 2 "No test results file"

# --- several files are added together; executed (not total) is counted
run "$three" "$skipped" --min 4; check "two files, executed sum 4, --min 4 -> 0" 0 "Executed total: 4; floor: 4; PASS"
run "$three" "$skipped" --min 5; check "two files, executed sum 4, --min 5 -> 1 (total 5 not counted)" 1 "Executed total: 4; floor: 5; FAIL"
run "$skipped" --min 2;          check "skipped test does not count toward the floor -> 1" 1 "Executed total: 1; floor: 2; FAIL"

# --- fail closed
no_executed="$work/no-executed.trx.xml"
cat > "$no_executed" <<'XML'
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <ResultSummary outcome="Completed">
    <Counters total="3" passed="3" failed="0" notExecuted="0" />
  </ResultSummary>
</TestRun>
XML
run "$no_executed" --min 1; check "no executed attribute with --min -> 1" 1 "executed attribute not found"
run "$no_executed";         check "no executed attribute without --min -> 0" 0
run "$work/missing.trx";    check "missing file -> 1" 1 "not found"
zero="$work/zero.trx.xml"
echo '<TestRun><ResultSummary><Counters total="0" executed="0" notExecuted="0" /></ResultSummary></TestRun>' > "$zero"
run "$zero" --min 0; check "zero tests -> 1 even with --min 0" 1 "No tests were discovered"

# --- legacy single-file forms stay unchanged
run "$skipped";                    check "legacy: one-skipped without flags -> 0" 0 "Executed 2 test(s)"
run "$skipped" --fail-on-skipped;  check "legacy: one-skipped with --fail-on-skipped -> 1" 1 "skipped"
run "$three" --fail-on-skipped;    check "legacy: three-passed with --fail-on-skipped -> 0" 0

# --- GITHUB_STEP_SUMMARY is appended to when set
summary="$work/summary.md"
: > "$summary"
output="$(GITHUB_STEP_SUMMARY="$summary" "$script" "$three" --min 3 2>&1)"; status=$?
check "summary run -> 0" 0
total=$((total + 1))
if grep -qF "Executed total: 3; floor: 3; PASS" "$summary"; then
  echo "PASS: step summary receives the report"
else
  failed=$((failed + 1)); echo "FAIL: step summary receives the report"
fi

# --- static wiring of the 'Unit Tests' fitness-function step in ci.yml
wiring() {
  total=$((total + 1))
  if grep -qF -- "$2" "$ci"; then
    echo "PASS: ci.yml wiring: $1"
  else
    failed=$((failed + 1)); echo "FAIL: ci.yml wiring: $1 (missing '$2')"
  fi
}
wiring "calls assert-tests-ran.sh" "assert-tests-ran.sh"
wiring "passes --min" '--min "$('
wiring "reads the floor file" ".github/scripts/fitness-function-floor.txt"
wiring "uses the fitness-function filter" 'Category=FitnessFunction&KnownDefect!~REL-'

echo "test-assert-tests-ran: $((total - failed))/$total passed"
[ "$failed" -eq 0 ]
