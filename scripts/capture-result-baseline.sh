#!/usr/bin/env bash
# -----------------------------------------------------------------------------
# capture-result-baseline.sh — RESULT-2026-Q2 Phase 1 one-shot helper.
#
# Regenerates ApiCompat/Dsr.Architecture.Result.baseline.txt after V2 types
# have landed in the Dsr.Architecture.Result assembly. Runs locally (or in
# a tagged GitHub Actions job invoked manually); NOT wired to PR/CI because
# baseline captures are a deliberate, signed-off operation (CODE AUDITOR
# approves; ARCHITECT tags the PR).
#
# Pre-conditions:
#   - dotnet 10 SDK on PATH
#   - Microsoft.DotNet.ApiCompat.Tool installed globally (installed by
#     this script if missing)
#   - Working tree on the intended base branch (usually main)
#
# Post-conditions:
#   - ApiCompat/Dsr.Architecture.Result.baseline.txt regenerated
#   - Caller inspects `git diff`, commits, opens a PR titled
#     "RESULT-2026-Q2: refresh Dsr.Architecture.Result surface baseline"
#
# Usage:
#   ./scripts/capture-result-baseline.sh
# -----------------------------------------------------------------------------
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$REPO_ROOT"

RESULT_PROJECT="src/Dsr.Architecture.Result/Dsr.Architecture.Result.csproj"
BASELINE_DIR="ApiCompat"
BASELINE_FILE="$BASELINE_DIR/Dsr.Architecture.Result.baseline.txt"
ASSEMBLY_PATH="src/Dsr.Architecture.Result/bin/Release/net10.0/Dsr.Architecture.Result.dll"

echo "==> Ensuring Microsoft.DotNet.ApiCompat.Tool is installed"
if ! dotnet tool list -g | grep -qi microsoft.dotnet.apicompat.tool; then
  dotnet tool install --global Microsoft.DotNet.ApiCompat.Tool
fi

echo "==> Restoring + building $RESULT_PROJECT (Release)"
dotnet restore "$RESULT_PROJECT"
dotnet build   "$RESULT_PROJECT" -c Release --no-restore

echo "==> Regenerating baseline at $BASELINE_FILE"
mkdir -p "$BASELINE_DIR"
dotnet apicompat generate \
  --assembly "$ASSEMBLY_PATH" \
  --output   "$BASELINE_FILE"

echo ""
echo "Baseline regenerated. Next steps:"
echo "  1. git diff $BASELINE_FILE        # inspect the delta"
echo "  2. git add  $BASELINE_FILE"
echo "  3. git commit -m \"RESULT-2026-Q2: refresh Dsr.Architecture.Result surface baseline\""
echo "  4. Open PR; CODE AUDITOR approves; ARCHITECT tags for release."
