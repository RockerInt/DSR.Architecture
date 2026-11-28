#!/usr/bin/env bash
# Fails when a dotnet test run discovered and executed zero tests.
# Usage: assert-tests-ran.sh <path-to.trx>
# dotnet test exits 0 when a filter or an empty project matches nothing, so a gate
# that relies on it can pass vacuously (FS-CONF-D).
set -euo pipefail
trx="${1:?usage: assert-tests-ran.sh <path-to.trx>}"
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
