# QGS-v1.1-GeneratedFiles

Inventory of every file added or modified by the QGS v1.1 evolution. v1.1
is purely additive in functionality and **only edits files that QGS itself
owns** (under `tools/Dsr.Qgs/`, `.qgs/`, `tests/Dsr.Qgs.Tests/`,
`docs/Claude/QGS-v1.1-*.md`). Nothing under `src/`, `tools/Dsr.Ieg/`, the
existing `tests/Dsr.Architecture.*` suites, or `CLAUDE.md` was touched.

Repo HEAD: `4f0ed2b` on branch `ClaudeRefactor`.
Test result: **22 / 22 pass** (`dotnet test tests/Dsr.Qgs.Tests`).

## New source files (v1.1)

| Path | Purpose |
|------|---------|
| `tools/Dsr.Qgs/Diff/DiffSizeProvider.cs` | `git diff --numstat` wrapper. Returns lines-changed per absolute path; missing entries fall back to 1 line at the call site (multiplier = 1 → behaviour preserved). |
| `tools/Dsr.Qgs/Recommendations/RecommendationEngine.cs` | Deterministic-template recommendation engine. Maps `(tier, layer)` → `Recommendation { action, confidence, reason }`. No probabilistic logic, no LLM, no free text. |
| `tools/Dsr.Qgs/Core/BaselineMeta.cs` | Sidecar `baseline.meta.json` (lastScore, lastUpdated, commitSha, last counts) + `BaselineDriftRule` decision (refuse update on new NONE / downgrades / score regression). |

## Modified source files (v1.1)

| Path | Change |
|------|--------|
| `tools/Dsr.Qgs/Core/IegReport.cs` | Added `TierConstants.UnknownNew = "UNKNOWN_NEW"` + rank entry. No removals. |
| `tools/Dsr.Qgs/Core/Suppression.cs` | Added `SuppressionAudit`, `SuppressionAuditEntry` records and `ISuppressionRegistry.Audit(...)` method on the registry. Existing API unchanged. |
| `tools/Dsr.Qgs/Diff/PrScoringEngine.cs` | Rewrote scoring: UNKNOWN_NEW (0.5) vs UNKNOWN (0.0); `impactWeight = 0.5·layerCriticality + 0.3·centrality + 0.2·churn`; weighted score (`Σ fileScore·impactWeight / Σ impactWeight`); per-file penalty multiplied by `log2(1 + linesChanged)`; UNKNOWN ratio → warning when ≥ 30%. PrReport gained `Warnings` and FileScore gained `LinesChanged + ImpactWeight`. |
| `tools/Dsr.Qgs/Trend/TrendWriter.cs` | Now constructed with optional `IClock`; `RotateAsync` exposed on the interface; rotation runs after every append; bounded by `MaxRecords=1000` AND `MaxAgeDays=90` (whichever is more restrictive). |
| `tools/Dsr.Qgs/Cli/ReportRenderer.cs` | `PrJson` and `PrMarkdown` accept `IReadOnlyList<Recommendation>`. New `warnings`, `linesChanged`, `impactWeight`, `recommendations`, `UNKNOWN_NEW` columns. JSON `schemaVersion` bumped 1 → 2 (additive). |
| `tools/Dsr.Qgs/Program.cs` | `baseline create / update` split: `update` is gated by `BaselineDriftRule.Evaluate`; both write `baseline.meta.json`. `pr` collects `DiffSizeProvider` + `ChurnScorer` + `RecommendationEngine` and threads them into the engine and renderer. New `suppress audit` command. Help text updated. |

## New test project

| Path | Purpose |
|------|---------|
| `tests/Dsr.Qgs.Tests/Dsr.Qgs.Tests.csproj` | xUnit + FluentAssertions, references `tools/Dsr.Qgs` only (no `Dsr.Architecture.*`). |
| `tests/Dsr.Qgs.Tests/Infrastructure/TestData.cs` | Fixed-clock fixtures + small synthetic IEG report builder. K.2-compliant (no randomness, no DateTime.Now, no Thread.Sleep). |
| `tests/Dsr.Qgs.Tests/Diff/PrScoringEngineTests.cs` | 6 tests: empty diff = SAFE, UNKNOWN_NEW = 0.5 weight, UNKNOWN = 0.0 + penalty, diff-size log2 amplification, high-UNKNOWN warning, layer criticality. |
| `tests/Dsr.Qgs.Tests/Gate/RegressionDetectorTests.cs` | 3 tests: no-change null result, downgrade + new NONE detection, environmental vs genuine separation. |
| `tests/Dsr.Qgs.Tests/Core/SuppressionRegistryTests.cs` | 3 tests: expired never matches, exact-detail rule cannot accidentally hide diagnostics, audit reports hits / unused / expiring soon. |
| `tests/Dsr.Qgs.Tests/Core/BaselineDriftRuleTests.cs` | 5 tests: allow when no regression, refuse on new NONE, refuse on downgrades, refuse on score regression, allow when prior meta missing. |
| `tests/Dsr.Qgs.Tests/Recommendations/RecommendationEngineTests.cs` | 5 tests: NONE-Domain → high confidence + class-name action, HIGH → no recommendation, UNKNOWN_NEW → "Re-run IEG", failures → "create test project", determinism across invocations. |

## Updated config

| Path | Change |
|------|--------|
| `.qgs/suppressions.json` | Replaced the broad `NO_MAPPING_FOUND **/*.cs` rule with TWO narrow rules: (a) anchored exact match `^source file not found on disk$`; (b) `^(NU\d{4}|MSB\d{4})( \|:\|$)` regex for restore errors. The two `NO_TEST_PROJECT` provider rules retained verbatim. |

## Regenerated artifacts

| Path | Generator |
|------|-----------|
| `.qgs/baseline.json` | `qgs baseline create --force` (reissued under v1.1 to write the matching `baseline.meta.json`). |
| `.qgs/baseline.meta.json` | NEW — written automatically on every `create / update`. |
| `.qgs/reports/pr.json` (`schemaVersion: 2`) | `qgs pr` |
| `.qgs/reports/pr.md` | `qgs pr` (now includes UNKNOWN_NEW, %UNKNOWN, warnings, ImpactW column, recommendations table) |
| `.qgs/reports/dashboard.{json,md}` | `qgs dashboard` |
| `.qgs/reports/gate.json` | `qgs gate` |
| `.qgs/trend.jsonl` | `qgs gate` (now self-rotating) |

## Documentation — `docs/Claude/`

| Path | Purpose |
|------|---------|
| `QGS-v1.1-ExecutionLog.md` | What was executed, with raw output and the v1 → v1.1 deltas. |
| `QGS-v1.1-Diffs.md` | Full diff inventory at the file level. |
| `QGS-v1.1-GeneratedFiles.md` | This file. |
| `QGS-v1.1-SafetySummary.md` | Invariants preserved, authority chain, rollback. |

## Files NOT touched

* `tools/Dsr.Ieg/**` — IEG v2 is the contract.
* `src/**` — no production change.
* `tests/Dsr.Architecture.*/**` — no existing test changes.
* `CLAUDE.md`, `ARCHITECTURE_BACKLOG.md`, `DEPRECATIONS.md` — governance constitution intact.
* `docs/Claude/QGS-*.md` (the v1 set) — preserved as the v1 historical record; v1.1 docs are siblings.
* Existing `.github/workflows/*.yml` — `qgs.yml` from v1 unchanged in v1.1.
