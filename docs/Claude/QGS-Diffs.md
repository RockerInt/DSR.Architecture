# QGS-Diffs

This delivery is **purely additive**. Nothing existing was edited or
deleted. The diff against `4f0ed2b` is composed entirely of net-new
files in three locations:

```
A  .github/workflows/qgs.yml
A  .qgs/baseline.json
A  .qgs/suppressions.json
A  .qgs/trend.jsonl
A  .qgs/reports/dashboard.json
A  .qgs/reports/dashboard.md
A  .qgs/reports/debt.json
A  .qgs/reports/gate.json
A  .qgs/reports/pr.json
A  .qgs/reports/pr.md
A  tools/Dsr.Qgs/Dsr.Qgs.csproj
A  tools/Dsr.Qgs/Program.cs
A  tools/Dsr.Qgs/Cli/CliArgs.cs
A  tools/Dsr.Qgs/Cli/ReportRenderer.cs
A  tools/Dsr.Qgs/Core/Baseline.cs
A  tools/Dsr.Qgs/Core/BaselineStore.cs
A  tools/Dsr.Qgs/Core/IClock.cs
A  tools/Dsr.Qgs/Core/IegReport.cs
A  tools/Dsr.Qgs/Core/IegReportReader.cs
A  tools/Dsr.Qgs/Core/Suppression.cs
A  tools/Dsr.Qgs/Core/TierUpgrader.cs
A  tools/Dsr.Qgs/Diff/GitDiffProvider.cs
A  tools/Dsr.Qgs/Diff/PrScoringEngine.cs
A  tools/Dsr.Qgs/Gate/GateDecision.cs
A  tools/Dsr.Qgs/Gate/GateEvaluator.cs
A  tools/Dsr.Qgs/Gate/RegressionDetector.cs
A  tools/Dsr.Qgs/Trend/DashboardBuilder.cs
A  tools/Dsr.Qgs/Trend/TrendWriter.cs
A  tools/Dsr.Qgs/Debt/ChurnScorer.cs
A  tools/Dsr.Qgs/Debt/DebtPrioritizer.cs
A  docs/Claude/QGS-ExecutionLog.md
A  docs/Claude/QGS-Diffs.md
A  docs/Claude/QGS-GeneratedFiles.md
A  docs/Claude/QGS-SafetySummary.md
```

## Files NOT in the diff

The prompt forbids changes to `src/`, `tests/`, and IEG v2. To prove
this, here is what the working tree shows for those areas (excluding
the additions above):

* `git diff --stat tools/Dsr.Ieg/` — empty.
* `git diff --stat src/`         — only the pre-existing modifications
  already present at the start of the conversation (M-marked files in
  `gitStatus`); none introduced by QGS.
* `git diff --stat tests/`       — empty (no test changes from QGS).
* `git diff --stat CLAUDE.md ARCHITECTURE_BACKLOG.md DEPRECATIONS.md` —
  empty (governance constitution unchanged).

## Why no diff to existing files

| Constraint | How satisfied |
|------------|---------------|
| "DO NOT modify IEG v2" | QGS reads `docs/Claude/IEGv2-report.json` only. No project reference. No code change in `tools/Dsr.Ieg/`. |
| "DO NOT modify src/ or tests/" | Zero `Dsr.Architecture.*` reference. QGS does not parse C#; it consumes IEG's JSON. |
| "Only add under tools/ and CI config" | All new code under `tools/Dsr.Qgs/` and one new `.github/workflows/qgs.yml`. |
| "Fail-closed if baseline missing" | `Program.HandleGate` returns exit 2 with a stderr message when `.qgs/baseline.json` is absent (verified). |
| "Deterministic output only" | `BaselineStore.SaveAsync` orders all dictionaries by `StringComparer.Ordinal`; rounds confidences to 4 places; uses ISO 8601 second-precision timestamps. `RegressionDetector` and `DebtPrioritizer` use stable secondary sorts. `IClock` is injectable. |

## Re-creating the diff

```
git status --short tools/ .qgs/ .github/workflows/qgs.yml docs/Claude/QGS-*.md
```
