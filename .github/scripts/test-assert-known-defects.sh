#!/usr/bin/env bash
# Tests for assert-known-defects.sh (FS-REL-01a-QUARANTINE, criterion f2).
#
# Deterministic, offline, no Docker: every case writes synthetic TRX and register files into a
# fresh temp directory (removed on exit) and asserts the exit code and message of the script.
# TRX files are synthetic but follow the observed shape: only <UnitTestResult testName outcome>
# matters; the REL ID comes from the file name, controls from the directory.
# bash 3.2 (macOS) and Linux compatible.
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
script="$here/assert-known-defects.sh"
if [ ! -f "$script" ]; then
  echo "test-assert-known-defects: $script not found" >&2
  exit 2
fi

work="$(mktemp -d "${TMPDIR:-/tmp}/assert-known-defects-test.XXXXXX")"
trap 'rm -rf "$work"' EXIT

total=0
failed=0
output=""
status=0

# new_case <name>: fresh case dir with empty quarantined/ and controls/ directories.
new_case() {
  case_dir="$work/$1"
  rm -rf "$case_dir"
  mkdir -p "$case_dir/quarantined" "$case_dir/controls"
}

# write_trx <file> <outcome> <testName>
write_trx() {
  {
    echo '<?xml version="1.0" encoding="UTF-8"?>'
    echo '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
    echo '  <Results>'
    echo "    <UnitTestResult executionId=\"1\" testName=\"$3\" outcome=\"$2\" duration=\"00:00:01\" />"
    echo '  </Results>'
    echo '</TestRun>'
  } > "$1"
}

# write_register <file>: reads the register body from stdin, after a two line preamble, so the
# table header is on line 3.
write_register() {
  {
    echo '# Defect Register'
    echo ''
    cat
  } > "$1"
}

good_register() {
  write_register "$1" <<'EOF'
| ID | Status | Evidence |
|----|--------|----------|
| REL-001 | REPRODUCES (EXECUTED) | test |
| REL-002 | REPRODUCES (EXECUTED) | test |
| REL-003 | REPRODUCES (static) | non-test |
| REL-004 | does not reproduce | test |

Text after the table.
EOF
}

# run_assert <case_dir> [register]: runs the script; sets $status and $output.
run_assert() {
  local reg="${2:-$1/register.md}"
  output="$("$script" --register "$reg" --quarantined "$1/quarantined" --controls "$1/controls" 2>&1)"
  status=$?
}

# expect <case name> <expected exit> [substring ...]
expect() {
  local name="$1" want="$2"
  shift 2
  total=$((total + 1))
  local ok=1
  if [ "$status" -ne "$want" ]; then
    ok=0
    echo "FAIL  $name: expected exit $want, got $status"
  fi
  local needle
  for needle in "$@"; do
    if ! printf '%s\n' "$output" | grep -qF -- "$needle"; then
      ok=0
      echo "FAIL  $name: output lacks '$needle'"
    fi
  done
  if [ "$ok" -eq 1 ]; then
    echo "PASS  $name"
  else
    failed=$((failed + 1))
    printf '%s\n' "$output" | sed 's/^/        | /'
  fi
}

# write_expected <dir> <name>...: expected-controls.txt in the observed --list-tests format
# (build noise and VSTest preamble, the English header, then one 4-space-indented name per line).
write_expected() {
  local dir="$1"
  shift
  {
    echo '  Determining projects to restore...'
    echo '  Ns.Tests -> /work/bin/Release/net10.0/Ns.Tests.dll'
    echo 'Test run for /work/bin/Release/net10.0/Ns.Tests.dll (.NETCoreApp,Version=v10.0)'
    echo 'VSTest version 18.0.1 (arm64)'
    echo ''
    echo 'The following Tests are available:'
    local n
    for n in "$@"; do
      printf '    %s\n' "$n"
    done
  } > "$dir/expected-controls.txt"
}

# Baseline: both quarantined fail, the control passes, the register is consistent.
baseline() {
  new_case "$1"
  write_trx "$case_dir/quarantined/REL-001.trx" Failed "Ns.Repro.Rel001"
  write_trx "$case_dir/quarantined/REL-002.Dapper.trx" Failed "Ns.Repro.Rel002"
  write_trx "$case_dir/controls/contract.trx" Passed "Ns.Control.Healthy"
  write_expected "$case_dir/controls" "Ns.Control.Healthy"
  good_register "$case_dir/register.md"
}

# 1. All quarantined fail and controls pass -> exit 0.
baseline c01
run_assert "$case_dir"
expect "all quarantined fail, controls pass -> exit 0" 0 "Known-defects verdict: OK"

# 2. One quarantined test passes -> names the REL ID.
baseline c02
write_trx "$case_dir/quarantined/REL-002.Dapper.trx" Passed "Ns.Repro.Rel002"
run_assert "$case_dir"
expect "quarantined test passes -> non-zero naming REL-002" 1 \
  "REL-002 unexpectedly passes" "update DefectRegister.md" "Known-defects verdict: FAILED"

# 3. REPRODUCES with Evidence=test and no quarantined test -> names the REL ID.
baseline c03
rm -f "$case_dir/quarantined/REL-002.Dapper.trx"
run_assert "$case_dir"
expect "REPRODUCES + Evidence=test without a test -> non-zero naming REL-002" 1 \
  "REL-002 is REPRODUCES with Evidence=test but has no quarantined test"

# 3b. Evidence=test that is not REPRODUCES and Evidence=non-test need no quarantined test.
baseline c03b
run_assert "$case_dir"
expect "non-REPRODUCES test entry and non-test entry need no quarantined test" 0 \
  "Known-defects verdict: OK"

# 4. A control failed.
baseline c04
write_trx "$case_dir/controls/contract.trx" Failed "Ns.Control.Healthy"
run_assert "$case_dir"
expect "control failed -> environment broken naming the control" 1 \
  "environment broken: quarantined failures are not evidence" "Ns.Control.Healthy" "Failed"

# 5. A control was skipped.
baseline c05
write_trx "$case_dir/controls/contract.trx" NotExecuted "Ns.Control.Healthy"
run_assert "$case_dir"
expect "control skipped -> environment broken naming the control" 1 \
  "environment broken: quarantined failures are not evidence" "Ns.Control.Healthy" "NotExecuted"

# 6. A control is missing: the controls directory holds no result.
baseline c06
rm -f "$case_dir/controls/contract.trx"
run_assert "$case_dir"
expect "control missing (empty controls dir) -> environment broken naming what is missing" 1 \
  "environment broken: quarantined failures are not evidence" "control missing" "$case_dir/controls"

# 6b. The controls directory does not exist at all.
baseline c06b
rm -rf "$case_dir/controls"
run_assert "$case_dir"
expect "control missing (no controls dir) -> environment broken naming what is missing" 1 \
  "environment broken: quarantined failures are not evidence" "control missing" "$case_dir/controls"

# 6c. One control passes but another project's controls dir is empty.
baseline c06c
mkdir -p "$case_dir/controls2"
output="$("$script" --register "$case_dir/register.md" --quarantined "$case_dir/quarantined" \
  --controls "$case_dir/controls" --controls "$case_dir/controls2" 2>&1)"
status=$?
expect "second controls dir without results -> environment broken naming that dir" 1 \
  "environment broken: quarantined failures are not evidence" "control missing" "$case_dir/controls2"

# 6d. One named control is missing from the TRX while the others passed.
baseline c06d
{
  echo '<?xml version="1.0" encoding="UTF-8"?>'
  echo '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>'
  echo '    <UnitTestResult executionId="1" testName="Ns.Control.Healthy" outcome="Passed" />'
  echo '    <UnitTestResult executionId="2" testName="Ns.Control.Other" outcome="Passed" />'
  echo '  </Results></TestRun>'
} > "$case_dir/controls/contract.trx"
write_expected "$case_dir/controls" "Ns.Control.Healthy" "Ns.Control.Other" "Ns.Control.Vanished"
run_assert "$case_dir"
expect "one named control missing while others passed -> environment broken naming it" 1 \
  "environment broken: quarantined failures are not evidence" "Ns.Control.Vanished" "$case_dir/controls"
if printf '%s\n' "$output" | grep -qF "Ns.Control.Other' missing"; then
  total=$((total + 1)); failed=$((failed + 1)); echo "FAIL  c06d: a passed control was reported missing"
fi

# 6e. expected-controls.txt is missing.
baseline c06e
rm -f "$case_dir/controls/expected-controls.txt"
run_assert "$case_dir"
expect "expected-controls.txt missing -> names the dir" 1 \
  "environment broken: quarantined failures are not evidence" "expected-controls.txt missing in $case_dir/controls"

# 6f. expected-controls.txt has the header but zero tests.
baseline c06f
write_expected "$case_dir/controls"
run_assert "$case_dir"
expect "expected-controls.txt with zero tests -> names the dir" 1 \
  "environment broken: quarantined failures are not evidence" "in $case_dir/controls lists zero tests"

# 6g. expected-controls.txt without the header (e.g. localized or build failure output).
baseline c06g
printf '%s\n' 'Test run for x.dll' 'Die folgenden Tests sind verfuegbar:' '    Ns.Control.Healthy' \
  > "$case_dir/controls/expected-controls.txt"
run_assert "$case_dir"
expect "expected-controls.txt without header -> names the dir" 1 \
  "environment broken: quarantined failures are not evidence" "in $case_dir/controls has no 'The following Tests are available:' header"

# 6h. XML-escaped theory testName matches its unescaped list line (positive).
baseline c06h
write_trx "$case_dir/controls/contract.trx" Passed 'Ns.Control.Theory(c: &quot;Qty&gt;15 &amp;&amp; Id&lt;3&quot;, d: &apos;x&apos;)'
write_expected "$case_dir/controls" 'Ns.Control.Theory(c: "Qty>15 && Id<3", d: '"'x'"')'
run_assert "$case_dir"
expect "XML-escaped theory name matches its unescaped list line -> exit 0" 0 "Known-defects verdict: OK"

# 7. Register without an Evidence column -> names the header line.
baseline c07
write_register "$case_dir/register.md" <<'EOF'
| ID | Status |
|----|--------|
| REL-001 | REPRODUCES (EXECUTED) |
EOF
run_assert "$case_dir"
expect "missing Evidence column -> non-zero naming line 3" 1 \
  "DefectRegister line 3: summary table has no Evidence column"

# 8. Unknown Evidence value -> names the row line.
baseline c08
write_register "$case_dir/register.md" <<'EOF'
| ID | Status | Evidence |
|----|--------|----------|
| REL-001 | REPRODUCES (EXECUTED) | test |
| REL-002 | REPRODUCES (EXECUTED) | maybe |
EOF
run_assert "$case_dir"
expect "unknown Evidence value -> non-zero naming line 6" 1 \
  "DefectRegister line 6: unknown Evidence value 'maybe'"

# 9. Wrong column count -> names the row line.
baseline c09
write_register "$case_dir/register.md" <<'EOF'
| ID | Status | Evidence |
|----|--------|----------|
| REL-001 | REPRODUCES (EXECUTED) | test |
| REL-002 | REPRODUCES (EXECUTED) | test | extra |
EOF
run_assert "$case_dir"
expect "wrong column count -> non-zero naming line 6" 1 \
  "DefectRegister line 6: expected 3 columns, found 4"

# 9b. Too few columns.
baseline c09b
write_register "$case_dir/register.md" <<'EOF'
| ID | Status | Evidence |
|----|--------|----------|
| REL-001 | REPRODUCES (EXECUTED) | test |
| REL-002 | REPRODUCES (EXECUTED) |
EOF
run_assert "$case_dir"
expect "too few columns -> non-zero naming line 6" 1 \
  "DefectRegister line 6: expected 3 columns, found 2"

# 9c. Extra columns in a different order, including "Affected packages": columns are found by
# header name (exit 0), and the column-count check stays active against the wider header.
baseline c09c
write_register "$case_dir/register.md" <<'EOF'
| ID | Affected packages | Severity | Component | Status | Notes | Evidence |
|----|-------------------|----------|-----------|--------|-------|----------|
| REL-001 | Dsr.Architecture.A, Dsr.Architecture.B | CRITICAL | A | REPRODUCES (EXECUTED) | n | test |
| REL-002 | none | HIGH | B | REPRODUCES (EXECUTED) | n | test |
| REL-003 | Dsr.Architecture.C | LOW | C | REPRODUCES (static) | n | non-test |
| REL-004 | Dsr.Architecture.D | LOW | D | does not reproduce | n | test |
EOF
run_assert "$case_dir"
expect "Affected packages and extra columns in another order parse by header name -> exit 0" 0 \
  "Known-defects verdict: OK"

baseline c09d
write_register "$case_dir/register.md" <<'EOF'
| ID | Affected packages | Severity | Component | Status | Notes | Evidence |
|----|-------------------|----------|-----------|--------|-------|----------|
| REL-001 | Dsr.Architecture.A | CRITICAL | A | REPRODUCES (EXECUTED) | n | test |
| REL-002 | Dsr.Architecture.B | HIGH | B | REPRODUCES (EXECUTED) | test |
EOF
run_assert "$case_dir"
expect "wide header keeps the column-count check active -> non-zero naming line 6" 1 \
  "DefectRegister line 6: expected 7 columns, found 6"

# 10. No summary table at all.
baseline c10
write_register "$case_dir/register.md" <<'EOF'
No table here.
EOF
run_assert "$case_dir"
expect "no summary table -> non-zero" 1 "summary table header '| ID |' not found"

# 11. Usage errors.
baseline c11
output="$("$script" 2>&1)"
status=$?
expect "no arguments -> usage exit 2" 2 "usage:"
output="$("$script" --bogus 2>&1)"
status=$?
expect "unknown argument -> usage exit 2" 2 "Unknown argument '--bogus'"
output="$("$script" --register "$case_dir/register.md" 2>&1)"
status=$?
expect "no --controls -> usage exit 2" 2 "usage:"

# 12. --controls-gate (criterion c): controls only, no register, no quarantined.
run_gate() {
  output="$("$script" --controls-gate "$@" 2>&1)"
  status=$?
}

baseline g01
run_gate --controls "$case_dir/controls"
expect "gate: all controls pass -> exit 0" 0 "Controls gate: OK"

baseline g02
write_trx "$case_dir/controls/contract.trx" Failed "Ns.Control.Healthy"
run_gate --controls "$case_dir/controls"
expect "gate: a control fails -> environment broken naming the control" 1 \
  "environment broken: quarantined failures are not evidence" "Ns.Control.Healthy" "Failed" "Controls gate: FAILED"

baseline g03
write_trx "$case_dir/controls/contract.trx" Passed "Ns.Control.Other"
write_expected "$case_dir/controls" "Ns.Control.Other" "Ns.Control.Vanished"
run_gate --controls "$case_dir/controls"
expect "gate: an expected control missing from the TRX -> environment broken naming it" 1 \
  "environment broken: quarantined failures are not evidence" "Ns.Control.Vanished" "$case_dir/controls"

baseline g04
rm -f "$case_dir/controls/contract.trx"
run_gate --controls "$case_dir/controls"
expect "gate: controls dir without results -> environment broken" 1 \
  "environment broken: quarantined failures are not evidence" "control missing" "$case_dir/controls"

baseline g05
rm -f "$case_dir/controls/expected-controls.txt"
run_gate --controls "$case_dir/controls"
expect "gate: expected-controls.txt missing -> environment broken" 1 \
  "environment broken: quarantined failures are not evidence" "expected-controls.txt missing in $case_dir/controls"

baseline g06
mkdir -p "$case_dir/controls2"
run_gate --controls "$case_dir/controls" --controls "$case_dir/controls2"
expect "gate: second controls dir without results -> environment broken naming it" 1 \
  "environment broken: quarantined failures are not evidence" "$case_dir/controls2"

# Gate ignores quarantined failures: only controls decide.
baseline g07
run_gate --controls "$case_dir/controls"
expect "gate: does not read quarantined results (exit 0 with failing quarantined TRX present)" 0 "Controls gate: OK"

# Misuse of the gate mode is a usage error (exit 2).
baseline g08
run_gate --register "$case_dir/register.md" --controls "$case_dir/controls"
expect "gate: combined with --register -> usage exit 2" 2 "--controls-gate takes only --controls"
run_gate --quarantined "$case_dir/quarantined" --controls "$case_dir/controls"
expect "gate: combined with --quarantined -> usage exit 2" 2 "--controls-gate takes only --controls"
run_gate
expect "gate: without --controls -> usage exit 2" 2 "--controls-gate takes only --controls"

# 13. Static ordering: in known-defects.yml the --controls-gate call precedes the
# KnownDefect=$rel invocation (controls first). Read-only check of the repo workflow text.
workflow="$here/../workflows/known-defects.yml"
total=$((total + 1))
if [ ! -f "$workflow" ]; then
  failed=$((failed + 1)); echo "FAIL  ordering: $workflow not found"
else
  gate_line="$(grep -nF -- '--controls-gate' "$workflow" | grep -v '^[0-9]*:[[:space:]]*#' | head -n 1 | cut -d: -f1)"
  rel_line="$(grep -nF -- '--filter "KnownDefect=$rel"' "$workflow" | head -n 1 | cut -d: -f1)"
  if [ -z "$gate_line" ] || [ -z "$rel_line" ]; then
    failed=$((failed + 1)); echo "FAIL  ordering: gate line '${gate_line}' or repro line '${rel_line}' not found in known-defects.yml"
  elif [ "$gate_line" -lt "$rel_line" ]; then
    echo "PASS  ordering: --controls-gate (line $gate_line) precedes KnownDefect=\$rel (line $rel_line)"
  else
    failed=$((failed + 1)); echo "FAIL  ordering: --controls-gate (line $gate_line) does not precede KnownDefect=\$rel (line $rel_line)"
  fi
fi

echo "test-assert-known-defects: $((total - failed))/$total passed"
if [ "$failed" -gt 0 ]; then
  exit 1
fi
exit 0
