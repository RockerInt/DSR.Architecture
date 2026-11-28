# QGS-GeneratedFiles

Inventory of every file written by this delivery. Nothing under `src/`,
`tests/`, or `tools/Dsr.Ieg/` was touched. IEG v2 is unmodified.

Repo HEAD at delivery: `4f0ed2b` on branch `ClaudeRefactor`.
Total new C# LOC under `tools/Dsr.Qgs/`: ~2,400.

## Source — `tools/Dsr.Qgs/`

| Path | Purpose |
|------|---------|
| `Dsr.Qgs.csproj` | net10.0 console exe; non-packable; isolated from `src/Directory.Build.props`. Single dep: `Microsoft.Extensions.FileSystemGlobbing` (used for suppression path globs). |
| `Program.cs` | Hand-rolled command dispatcher. Verbs: `baseline`, `pr`, `gate`, `dashboard`, `debt`, `suppress`. Returns `0` (PASS/WARN) or `2` (FAIL/config-error). |
| `Cli/CliArgs.cs` | Minimal `--key value` / `--flag` parser. Avoids the `System.CommandLine` 2.0.0-beta API drift; functionally equivalent for the CLI surface in scope. |
| `Cli/ReportRenderer.cs` | Deterministic JSON (camelCase) + Markdown rendering for PR + Gate output. |
| `Core/IClock.cs` | `IClock` abstraction → `SystemClock` (prod) and `FixedClock` (deterministic tests). No wall-clock reads inside decision paths. |
| `Core/IegReport.cs` | DTOs mirroring `IEGv2-report.json`: `IegReport`, `IegFile`, `IegFailure`, `IegDiagnostics` + `TierConstants` rank table. |
| `Core/IegReportReader.cs` | Forward-compatible `JsonDocument` reader (camelCase, missing-field tolerant). Maps the actual report shape (`details[]`, `failures[]`, `diagnostics{}`). |
| `Core/Baseline.cs` | `Baseline` record + `IegCounts` tally helper. |
| `Core/BaselineStore.cs` | Atomic write (temp + replace), schemaVersion=1, deterministic ordering of every collection. Rejects unknown schema versions. |
| `Core/Suppression.cs` | `Suppression` record + `SuppressionRegistry` (kind + glob + regex + expiry) + `SuppressionIo` (load/save). Glob via `Microsoft.Extensions.FileSystemGlobbing`. |
| `Core/TierUpgrader.cs` | LOW → MEDIUM heuristic per design F.4 (≥2 of: namespace match, DI registration, direct test file, ≥2 mapped tests). Pure function. |
| `Diff/GitDiffProvider.cs` | Subprocess wrapper around `git diff --name-only` and `git rev-parse HEAD`. Three-dot then two-dot fallback (handles shallow clones). |
| `Diff/PrScoringEngine.cs` | Weighted per-file scoring (HIGH=1.0…NONE=0.0, UNKNOWN=0.0). Penalties: new NONE (0.5), new genuine failure on file (0.5). Risk: SAFE ≥75, WARN ≥45, BLOCK <45. |
| `Gate/GateDecision.cs` | `GateMode {Strict, NonStrict}`, `GateOutcome {Pass, Warn, Fail}`, `RegressionReport`, `TierDowngrade`, `ExitCodeMapper` (PASS/WARN→0, FAIL→2). |
| `Gate/RegressionDetector.cs` | Deterministic baseline vs current diff: new NONE, tier downgrades, new genuine failures, new environmental failures. Ordinal compare on every key. |
| `Gate/GateEvaluator.cs` | Strict/Non-strict rule application per design F.3. Emits ordered reasons. |
| `Trend/TrendWriter.cs` | Append-only JSONL writer / reader. One record per gate run. |
| `Trend/DashboardBuilder.cs` | Builds `dashboard.json` + `dashboard.md`. Tier histogram + per-project rollup + trend snapshot + hotspots. |
| `Debt/DebtPrioritizer.cs` | Composite score 0.45·tierW + 0.25·criticality + 0.20·centrality + 0.10·churn. Stable tiebreaker on source path → deterministic. |
| `Debt/ChurnScorer.cs` | 90-day commit churn from `git log`, normalized to 0..1. Returns empty dict when git unavailable (offline-safe). |

## CI — `.github/workflows/`

| Path | Purpose |
|------|---------|
| `qgs.yml` | Builds Qgs, runs IEG v2, computes mode (`push@main` → strict, else non-strict), runs `pr` (PR only) and `gate`, builds dashboard on main, refreshes baseline on green main, uploads `qgs-reports` artifact, comments `pr.md` on the PR. |

## Persistent state — `.qgs/` (git-tracked)

| Path | Purpose | Generator |
|------|---------|-----------|
| `.qgs/baseline.json` | 13 HIGH / 54 MEDIUM / 90 LOW / 117 NONE; 49 genuine + 42 suppressed failures captured at SHA `4f0ed2b`. | `qgs baseline create` |
| `.qgs/suppressions.json` | 3 seed rules (NO_MAPPING_FOUND env flake, Dapper provider, Kafka provider). All carry expiry → forced re-validation. | hand-authored bootstrap |
| `.qgs/trend.jsonl` | Append-only one-line-per-run JSON record. | `qgs gate` (every run) |

## Generated reports — `.qgs/reports/`

| Path | Purpose |
|------|---------|
| `pr.json` / `pr.md` | PR scorecard (score / risk / per-file / regressions). Markdown is the PR comment body. |
| `gate.json` | Machine-readable gate decision + counts + regressions. |
| `dashboard.json` / `dashboard.md` | Tier distribution, per-project rollup, trend snapshot, hotspots top-50. |
| `debt.json` | Top-N debt ranking (one entry per file). |

## Documentation — `docs/Claude/`

| Path | Purpose |
|------|---------|
| `QGS-ExecutionLog.md` | What was executed, in what order, with raw output excerpts. |
| `QGS-Diffs.md` | Diff coverage of changed files (none under `src/` or `tests/`). |
| `QGS-GeneratedFiles.md` | This file. |
| `QGS-SafetySummary.md` | Boundaries respected, side effects bounded, rollback procedure. |

## Files NOT touched

* `tools/Dsr.Ieg/**` — IEG v2 is the contract, not a target.
* `src/**` — no production code change.
* `tests/**` — no test code change.
* `CLAUDE.md`, `ARCHITECTURE_BACKLOG.md`, `DEPRECATIONS.md` — governance constitution untouched.
* Existing `.github/workflows/*.yml` — only an additive `qgs.yml` was added.
