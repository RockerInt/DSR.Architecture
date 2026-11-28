# QGS-v1.1-Diffs

QGS v1.1 evolves QGS v1 in place. Every change is **additive within
files QGS already owns**, plus three new source files, the new test
project, refined suppression seed, and four new docs. The boundaries
declared in the prompt — `tools/Dsr.Ieg`, `src/`, the existing
`tests/Dsr.Architecture.*` projects, and `CLAUDE.md` — are unmodified.

## A. Files NEW in v1.1

```
A  tools/Dsr.Qgs/Diff/DiffSizeProvider.cs
A  tools/Dsr.Qgs/Recommendations/RecommendationEngine.cs
A  tools/Dsr.Qgs/Core/BaselineMeta.cs

A  tests/Dsr.Qgs.Tests/Dsr.Qgs.Tests.csproj
A  tests/Dsr.Qgs.Tests/Infrastructure/TestData.cs
A  tests/Dsr.Qgs.Tests/Diff/PrScoringEngineTests.cs
A  tests/Dsr.Qgs.Tests/Gate/RegressionDetectorTests.cs
A  tests/Dsr.Qgs.Tests/Core/SuppressionRegistryTests.cs
A  tests/Dsr.Qgs.Tests/Core/BaselineDriftRuleTests.cs
A  tests/Dsr.Qgs.Tests/Recommendations/RecommendationEngineTests.cs

A  .qgs/baseline.meta.json

A  docs/Claude/QGS-v1.1-ExecutionLog.md
A  docs/Claude/QGS-v1.1-Diffs.md
A  docs/Claude/QGS-v1.1-GeneratedFiles.md
A  docs/Claude/QGS-v1.1-SafetySummary.md
```

## B. Files MODIFIED in v1.1

```
M  tools/Dsr.Qgs/Core/IegReport.cs              (+TierConstants.UnknownNew)
M  tools/Dsr.Qgs/Core/Suppression.cs            (+SuppressionAudit, +Audit method)
M  tools/Dsr.Qgs/Diff/PrScoringEngine.cs        (UNKNOWN_NEW, impactWeight, log2 diff-size, warnings)
M  tools/Dsr.Qgs/Trend/TrendWriter.cs           (+RotateAsync, IClock injection)
M  tools/Dsr.Qgs/Cli/ReportRenderer.cs          (+recommendations, +UNKNOWN_NEW column, schemaVersion 2)
M  tools/Dsr.Qgs/Program.cs                     (anti-drift gate, suppress audit, recommendations wiring)

M  .qgs/suppressions.json                       (split broad rule → 2 narrow rules)

R  .qgs/baseline.json                           (regenerated under v1.1)
R  .qgs/reports/pr.json                         (schemaVersion 2)
R  .qgs/reports/pr.md
R  .qgs/reports/dashboard.{json,md}
R  .qgs/reports/gate.json
```

## C. Files NOT touched (boundary proof)

| Boundary | Verification |
|----------|--------------|
| `tools/Dsr.Ieg/**` | `git diff --stat tools/Dsr.Ieg/` is empty. |
| `src/**` | Only the M-marked files already present in `gitStatus` at session start; no new touches from v1.1. |
| `tests/Dsr.Architecture.*/**` | None modified. The new `tests/Dsr.Qgs.Tests/` is a fresh sibling project; the prompt explicitly authorized it. |
| `CLAUDE.md` | Unchanged. |
| `.github/workflows/qgs.yml` | The v1 workflow remains valid for v1.1 (CLI surface is backward compatible — `pr`, `gate`, `dashboard`, `baseline create` all work identically). |
| Docs `docs/Claude/QGS-*.md` (v1) | Preserved as the v1 historical record; v1.1 docs are siblings, never overwrite. |

## D. CLI compatibility

| v1 invocation | v1.1 behavior |
|---------------|---------------|
| `qgs baseline create [--force]` | Identical. Now also writes `baseline.meta.json`. |
| `qgs baseline update` | NEW gate: anti-drift refusal → exit 2. Pass `--force` to override (auditable in git). |
| `qgs baseline diff [--json]` | Identical. |
| `qgs baseline show` | Now prints `meta:` line if `baseline.meta.json` exists; gracefully reports `<not present — pre-v1.1 baseline>` otherwise. |
| `qgs pr [--base/--diff …]` | Identical CLI; output gains warnings + UNKNOWN_NEW + recommendations + per-file diff size & impact weight. JSON schemaVersion 1 → 2 (additive only). |
| `qgs gate --mode …` | Identical. |
| `qgs dashboard` | Identical. |
| `qgs debt top --n N` | Identical. |
| `qgs suppress add/list/remove` | Identical. |
| **NEW** `qgs suppress audit` | Per-rule hits, unused rules, 30-day expiring. |

No breaking change to the CLI surface: every invocation that worked in
v1 still works in v1.1, and produces a JSON output that older readers
can parse (additive fields only). The exit-code contract is unchanged.

## E. Re-creating the v1.1 diff

```
git status --short tools/Dsr.Qgs tests/Dsr.Qgs.Tests .qgs docs/Claude/QGS-v1.1-*.md
```
