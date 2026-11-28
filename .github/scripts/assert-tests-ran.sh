#!/usr/bin/env bash
# Fails when a dotnet test run discovered and executed zero tests.
# Usage: assert-tests-ran.sh <path-to.trx> [--fail-on-skipped]
# --fail-on-skipped (opt-in) also fails when the <Counters> notExecuted count is above 0
# (VSTest counts skipped xunit tests there) or the attribute is missing.
# dotnet test exits 0 when a filter or an empty project matches nothing, so a gate
# that relies on it can pass vacuously (FS-CONF-D).
set -euo pipefail
usage="usage: assert-tests-ran.sh <path-to.trx> [--fail-on-skipped]"
trx="${1:?$usage}"
fail_on_skipped=0
if [ "$#" -gt 2 ]; then
  echo "::error::Unexpected argument '$3'. $usage"
  exit 2
fi
if [ "$#" -eq 2 ]; then
  if [ "$2" = "--fail-on-skipped" ]; then
    fail_on_skipped=1
  else
    echo "::error::Unknown argument '$2'. $usage"
    exit 2
  fi
fi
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
