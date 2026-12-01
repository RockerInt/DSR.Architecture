#!/usr/bin/env bash
# Known-defects verdict (FS-REL-01a-QUARANTINE, criterion f).
#
# Usage:
#   assert-known-defects.sh --register <DefectRegister.md>
#       --quarantined <dir> [--quarantined <dir> ...]
#       --controls <dir> [--controls <dir> ...]
#   assert-known-defects.sh --controls-gate --controls <dir> [--controls <dir> ...]
#
# --controls-gate (criterion c, controls first) checks ONLY the controls, with the same rules
# as the full verdict (one shared function): at least one result, every result Passed, every
# name in expected-controls.txt has a TRX result. It takes no --register and no --quarantined
# (passing either is a usage error, exit 2) and fails with "environment broken: quarantined
# failures are not evidence", before any quarantined repro is run.
#
# Exit codes: 0 verdict OK, 1 verdict failed, 2 usage error.
#
# TRX SHAPE (observed, xunit 2.9.3 + VSTest runner): xunit traits do NOT appear in the TRX
# (no <Properties>/<TestCategory> for [Trait]). The REL ID and the control role therefore
# come from the TRX FILE NAME and the DIRECTORY, never from the TRX content:
#   --quarantined <dir>  holds one TRX per REL ID, produced by
#                        dotnet test --filter "KnownDefect=REL-NNN" --logger "trx;LogFileName=REL-NNN.trx"
#                        File name: REL-NNN.trx or REL-NNN.<anything>.trx (several projects may
#                        write the same REL ID into different directories). Every
#                        <UnitTestResult> in it is a quarantined test.
#   --controls <dir>     holds the TRX of dotnet test --filter "Category=Contract" (any *.trx name)
#                        and expected-controls.txt, the raw output of
#                        dotnet test <project> --list-tests --filter "Category=Contract"
#                        (run with DOTNET_CLI_UI_LANGUAGE=en: the header is localized).
#                        Every <UnitTestResult> in the TRX is a control. One --controls per project.
# From each <UnitTestResult> only testName and outcome are read (XML entities decoded).
#
# EXPECTED CONTROLS (observed format, xunit 2.9.3 + VSTest 18, --list-tests honors --filter):
#   ...build output...
#   Test run for <path>.dll (.NETCoreApp,Version=v10.0)
#   VSTest version 18.0.1 (arm64)
#
#   The following Tests are available:
#       Ns.Class.Method
#       Ns.Class.Theory(c: "Qty>15")
# Every line after the header, indented, is one test name: fully qualified, with theory cases
# expanded as Method(arg: value). It equals the TRX testName once XML entities are decoded,
# so matching is exact. Any expected name without a result in the dir's TRX is a failure.
#
# The register is read from the summary table: the header row starts with "| ID |", must
# contain an "Evidence" column (values: test | non-test), and every row up to the first
# non-table line must have the header's column count.
#
# Failures (each printed as ::error:: with the offending name):
#   - a quarantined result with outcome Passed: "REL-NNN unexpectedly passes; update
#     DefectRegister.md and remove the trait in the fixing FeatureSpec"
#   - a register row with Status containing REPRODUCES and Evidence=test, and no quarantined
#     result for its ID: "REL-NNN is REPRODUCES with Evidence=test but has no quarantined test"
#   - a control result that is not Passed, a controls directory with no result at all, or a
#     missing controls directory: "environment broken: quarantined failures are not evidence"
#   - an expected control (expected-controls.txt) with no result in the controls TRX: "environment
#     broken: quarantined failures are not evidence (control '<name>' missing from the control
#     TRX in <dir>)"; expected-controls.txt missing, without the header, or listing zero tests
#     fails naming the directory.
#   - a malformed table: the message names the register line number.
set -uo pipefail

usage="usage: assert-known-defects.sh --register <file> --quarantined <dir>... --controls <dir>... | --controls-gate --controls <dir>..."
register=""
controls_gate=0
quarantined_dirs=()
control_dirs=()
while [ "$#" -gt 0 ]; do
  case "$1" in
    --register) register="${2:-}"; shift 2 || { echo "::error::$usage"; exit 2; } ;;
    --quarantined) quarantined_dirs+=("${2:-}"); shift 2 || { echo "::error::$usage"; exit 2; } ;;
    --controls-gate) controls_gate=1; shift ;;
    --controls) control_dirs+=("${2:-}"); shift 2 || { echo "::error::$usage"; exit 2; } ;;
    *) echo "::error::Unknown argument '$1'. $usage"; exit 2 ;;
  esac
done
if [ "$controls_gate" -eq 1 ]; then
  if [ -n "$register" ] || [ "${#quarantined_dirs[@]}" -gt 0 ] || [ "${#control_dirs[@]}" -eq 0 ]; then
    echo "::error::--controls-gate takes only --controls. $usage"
    exit 2
  fi
else
  if [ -z "$register" ] || [ "${#control_dirs[@]}" -eq 0 ]; then
    echo "::error::$usage"
    exit 2
  fi
  if [ ! -f "$register" ]; then
    echo "::error::Register $register not found"
    exit 2
  fi
fi

failures=0
fail() { echo "::error::$1"; failures=$((failures + 1)); }

# Prints "<outcome>\t<testName>" for every UnitTestResult of a TRX.
trx_results() {
  awk '
    /<UnitTestResult / {
      name = ""; outcome = ""
      if (match($0, /testName="[^"]*"/)) name = substr($0, RSTART + 10, RLENGTH - 11)
      if (match($0, /outcome="[^"]*"/)) outcome = substr($0, RSTART + 9, RLENGTH - 10)
      gsub(/&quot;/, "\"", name); gsub(/&apos;/, "\047", name); gsub(/&lt;/, "<", name)
      gsub(/&gt;/, ">", name); gsub(/&amp;/, "\\&", name)
      printf "%s\t%s\n", outcome, name
    }' "$1"
}

# Prints the test names listed after the "The following Tests are available:" header of a
# --list-tests output; exits 1 when the header is absent. Names are trimmed of indentation.
expected_names() {
  awk '
    /^The following Tests are available:[[:space:]]*\r?$/ { seen = 1; next }
    seen { sub(/\r$/, ""); sub(/^[[:space:]]+/, ""); if ($0 != "") print }
    END { exit seen ? 0 : 1 }' "$1"
}

# Newline-separated list of REL IDs that have at least one quarantined result (bash 3.2 safe).
quarantined_seen=""

# --- Quarantined TRX: any Passed result is an unexpected pass. -----------------------------
for dir in ${quarantined_dirs[@]+"${quarantined_dirs[@]}"}; do
  if [ ! -d "$dir" ]; then
    echo "Quarantined directory $dir not present; no quarantined results from it."
    continue
  fi
  for trx in "$dir"/REL-*.trx; do
    [ -f "$trx" ] || continue
    base="$(basename "$trx")"
    rel="$(printf '%s' "$base" | grep -oE '^REL-[0-9]+' || true)"
    if [ -z "$rel" ]; then
      fail "Quarantined TRX '$trx' does not start with REL-NNN"
      continue
    fi
    while IFS=$'\t' read -r outcome name; do
      [ -n "$outcome" ] || continue
      quarantined_seen="$quarantined_seen$rel"$'\n'
      if [ "$outcome" = "Passed" ]; then
        fail "$rel unexpectedly passes ($name); update DefectRegister.md and remove the trait in the fixing FeatureSpec"
      fi
    done < <(trx_results "$trx")
  done
done

# --- Controls: all must run and pass, and every expected control must have a result. -------
# Shared by the full verdict and --controls-gate so the two cannot drift apart.
check_controls() {
  for dir in "${control_dirs[@]}"; do
    results=0
    names_file="$(mktemp)"
    if [ -d "$dir" ]; then
      for trx in "$dir"/*.trx; do
        [ -f "$trx" ] || continue
        while IFS=$'\t' read -r outcome name; do
          [ -n "$outcome" ] || continue
          results=$((results + 1))
          printf '%s\n' "$name" >> "$names_file"
          if [ "$outcome" != "Passed" ]; then
            fail "environment broken: quarantined failures are not evidence (control '$name' outcome $outcome in $dir)"
          fi
        done < <(trx_results "$trx")
      done
    fi
    if [ "$results" -eq 0 ]; then
      fail "environment broken: quarantined failures are not evidence (control missing: no control result in $dir)"
    fi

    expected="$dir/expected-controls.txt"
    if [ ! -f "$expected" ]; then
      fail "environment broken: quarantined failures are not evidence (expected-controls.txt missing in $dir)"
    elif ! listed="$(expected_names "$expected")"; then
      fail "environment broken: quarantined failures are not evidence (expected-controls.txt in $dir has no 'The following Tests are available:' header)"
    elif [ -z "$listed" ]; then
      fail "environment broken: quarantined failures are not evidence (expected-controls.txt in $dir lists zero tests)"
    else
      while IFS= read -r expected_name; do
        if ! grep -qxF -- "$expected_name" "$names_file"; then
          fail "environment broken: quarantined failures are not evidence (control '$expected_name' missing from the control TRX in $dir)"
        fi
      done <<< "$listed"
    fi
    rm -f "$names_file"
  done
}

check_controls

if [ "$controls_gate" -eq 1 ]; then
  if [ "$failures" -gt 0 ]; then
    echo "Controls gate: FAILED ($failures finding(s))"
    exit 1
  fi
  echo "Controls gate: OK"
  exit 0
fi

# --- Register table. ------------------------------------------------------------------------
header_line=0
columns=0
evidence_col=0
status_col=0
id_col=0
lineno=0
in_table=0
while IFS= read -r line || [ -n "$line" ]; do
  lineno=$((lineno + 1))
  if [ "$in_table" -eq 0 ]; then
    case "$line" in
      "| ID |"*)
        in_table=1
        header_line=$lineno
        IFS='|' read -r -a cells <<< "$line"
        # Leading '|' yields an empty first cell and the trailing one is dropped by read.
        columns=$(( ${#cells[@]} - 1 ))
        for i in "${!cells[@]}"; do
          cell="$(printf '%s' "${cells[$i]}" | sed -E 's/^[[:space:]]+|[[:space:]]+$//g')"
          case "$cell" in
            ID) id_col=$i ;;
            Status) status_col=$i ;;
            Evidence) evidence_col=$i ;;
          esac
        done
        if [ "$evidence_col" -eq 0 ]; then
          fail "DefectRegister line $lineno: summary table has no Evidence column"
        fi
        if [ "$status_col" -eq 0 ]; then
          fail "DefectRegister line $lineno: summary table has no Status column"
        fi
        ;;
    esac
    continue
  fi
  # Inside the table: separator row, then data rows, until the first non-table line.
  case "$line" in
    "|"*) ;;
    *) in_table=2; break ;;
  esac
  if [ "$lineno" -eq $((header_line + 1)) ]; then
    continue
  fi
  # Count unescaped column separators outside backtick code spans.
  count="$(printf '%s' "$line" | awk '
    { n = 0; code = 0
      for (i = 1; i <= length($0); i++) {
        c = substr($0, i, 1)
        if (c == "`") code = !code
        else if (c == "|" && !code && substr($0, i - 1, 1) != "\\") n++
      }
      print n - 1 }')"
  if [ "$count" -ne "$columns" ]; then
    fail "DefectRegister line $lineno: expected $columns columns, found $count"
    continue
  fi
  [ "$evidence_col" -gt 0 ] && [ "$status_col" -gt 0 ] || continue
  parsed="$(printf '%s' "$line" | awk -v ic="$id_col" -v sc="$status_col" -v ec="$evidence_col" '
    { code = 0; col = 0; cell = ""
      for (i = 1; i <= length($0); i++) {
        c = substr($0, i, 1)
        if (c == "`") { code = !code; cell = cell c }
        else if (c == "|" && !code && substr($0, i - 1, 1) != "\\") { v[col] = cell; col++; cell = "" }
        else cell = cell c
      }
      gsub(/^[ \t]+|[ \t]+$/, "", v[ic]); gsub(/^[ \t]+|[ \t]+$/, "", v[sc]); gsub(/^[ \t]+|[ \t]+$/, "", v[ec])
      printf "%s\t%s\t%s\n", v[ic], v[sc], v[ec] }')"
  IFS=$'\t' read -r rel status evidence <<< "$parsed"
  case "$evidence" in
    test)
      if [[ "$status" == *REPRODUCES* ]] && ! printf '%s' "$quarantined_seen" | grep -qx "$rel"; then
        fail "$rel is REPRODUCES with Evidence=test but has no quarantined test (DefectRegister line $lineno)"
      fi
      ;;
    non-test) ;;
    *) fail "DefectRegister line $lineno: unknown Evidence value '$evidence' for $rel (expected test or non-test)" ;;
  esac
done < "$register"
if [ "$header_line" -eq 0 ]; then
  fail "DefectRegister: summary table header '| ID |' not found"
fi

if [ "$failures" -gt 0 ]; then
  echo "Known-defects verdict: FAILED ($failures finding(s))"
  exit 1
fi
echo "Known-defects verdict: OK"
