#!/usr/bin/env bash
# Fails when a dotnet test run discovered and executed zero tests.
# Usage: assert-tests-ran.sh <path-to.trx> [<path-to.trx>...] [--fail-on-skipped] [--min <N>]
# --fail-on-skipped (opt-in) also fails when the <Counters> notExecuted count is above 0
# (VSTest counts skipped xunit tests there) or the attribute is missing.
# --min <N> (opt-in) adds up the <Counters executed="..."> values of all files and fails when
# the sum is below N (a floor, FS-TESTING-GOVERNANCE-005). Skipped tests are not counted.
# A file without the executed attribute fails closed. N must be a non-negative integer.
# dotnet test exits 0 when a filter or an empty project matches nothing, so a gate
# that relies on it can pass vacuously (FS-CONF-D).
# Exit codes: 0 ok, 1 guard failed, 2 usage error.
set -euo pipefail
usage="usage: assert-tests-ran.sh <path-to.trx> [<path-to.trx>...] [--fail-on-skipped] [--min <N>]"
: "${1:?$usage}"
fail_on_skipped=0
min=""
files=()
while [ "$#" -gt 0 ]; do
  case "$1" in
    --fail-on-skipped)
      fail_on_skipped=1
      shift
      ;;
    --min)
      if [ "$#" -lt 2 ]; then
        echo "::error::--min requires a value. $usage"
        exit 2
      fi
      if ! [[ "$2" =~ ^[0-9]+$ ]]; then
        echo "::error::--min value '$2' is not a non-negative integer. $usage"
        exit 2
      fi
      min="$2"
      shift 2
      ;;
    -*)
      echo "::error::Unknown argument '$1'. $usage"
      exit 2
      ;;
    *)
      files+=("$1")
      shift
      ;;
  esac
done
if [ "${#files[@]}" -eq 0 ]; then
  echo "::error::No test results file given. $usage"
  exit 2
fi

sum_executed=0
summary_lines=""
for trx in "${files[@]}"; do
  if [ ! -f "$trx" ]; then
    echo "::error::Test results file $trx not found"
    exit 1
  fi
  total=$(grep -oE '<Counters [^>]*total="[0-9]+"' "$trx" | grep -oE 'total="[0-9]+"' | grep -oE '[0-9]+' | head -1)
  if [ -z "$total" ] || [ "$total" -eq 0 ]; then
    echo "::error::No tests were discovered or executed ($trx)"
    exit 1
  fi
  echo "Executed $total test(s) ($trx)"
  if [ "$fail_on_skipped" -eq 1 ]; then
    skipped=$(grep -oE '<Counters [^>]*notExecuted="[0-9]+"' "$trx" | grep -oE 'notExecuted="[0-9]+"' | grep -oE '[0-9]+' | head -1 || true)
    if [ -z "$skipped" ]; then
      echo "::error::Counters notExecuted attribute not found, cannot verify skipped count ($trx)"
      exit 1
    fi
    if [ "$skipped" -gt 0 ]; then
      echo "::error::$skipped test(s) were skipped (notExecuted) but skips are not allowed ($trx)"
      exit 1
    fi
  fi
  if [ -n "$min" ]; then
    executed=$(grep -oE '<Counters [^>]*executed="[0-9]+"' "$trx" | grep -oE ' executed="[0-9]+"' | grep -oE '[0-9]+' | head -1 || true)
    if [ -z "$executed" ]; then
      echo "::error::Counters executed attribute not found, cannot verify the floor ($trx)"
      exit 1
    fi
    echo "Counted $executed executed test(s) toward the floor ($trx)"
    summary_lines="${summary_lines}- ${trx}: ${executed}"$'\n'
    sum_executed=$((sum_executed + executed))
  fi
done

if [ -n "$min" ]; then
  if [ "$sum_executed" -ge "$min" ]; then
    verdict="PASS"
  else
    verdict="FAIL"
  fi
  report="Executed total: ${sum_executed}; floor: ${min}; ${verdict}"
  echo "$report"
  if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    {
      echo "### Test count floor"
      printf '%s' "$summary_lines"
      echo "- **${report}**"
    } >> "$GITHUB_STEP_SUMMARY"
  fi
  if [ "$verdict" = "FAIL" ]; then
    echo "::error::Executed test count $sum_executed is below the floor $min"
    exit 1
  fi
fi
