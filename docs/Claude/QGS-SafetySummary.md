# QGS-SafetySummary

Authority class of QGS: **ADVISORY at delivery, GATING after CI rollout
M4/M5**. QGS never edits framework code, never modifies IEG v2, and
never overrides a skill decision. It produces report artifacts and a
gate exit code. Authority order in the repo remains:

> Constitution (CLAUDE.md A-D) > Skills (J, K) > Runtime layer
> (passive) > IEG v2 (advisory) > **QGS (advisory→gating)**.

## A. Boundaries respected

| Boundary | How enforced |
|----------|--------------|
| `tools/Dsr.Qgs` has no reference to `Dsr.Architecture.*` or `tools/Dsr.Ieg`. | csproj has only one `PackageReference` (`Microsoft.Extensions.FileSystemGlobbing`). No `ProjectReference`. Verified at build (`dotnet build` succeeded with zero warnings). |
| `src/Directory.Build.props` is NOT inherited. | csproj sets `<ImportDirectoryBuildProps>false</ImportDirectoryBuildProps>` and `<DisableImplicitNuGetFallbackFolder>true</DisableImplicitNuGetFallbackFolder>`. |
| Decision paths are deterministic and side-effect free. | `RegressionDetector`, `GateEvaluator`, `PrScoringEngine`, `DebtPrioritizer` are pure functions. Only `baseline create|update`, `suppress add|remove`, the trend append in `gate`, and the dashboard write touch disk. |
| Wall-clock reads are confined to `IClock`. | `IClock` is injected through `Program.Context`. Tests can substitute `FixedClock` for byte-deterministic golden output. |
| No network calls. | Only `git` subprocess and local file I/O. |

## B. Side effects (explicit and bounded)

| Action | Files written | When |
|--------|---------------|------|
| `qgs baseline create / update` | `.qgs/baseline.json` (atomic temp+rename). | Explicit user invocation. CI: green `main` push only. |
| `qgs suppress add / remove` | `.qgs/suppressions.json`. | Explicit user invocation. |
| `qgs gate` | `.qgs/trend.jsonl` (append one line); `.qgs/reports/gate.json`. | Every gate run. JSONL is append-only — never rewritten. |
| `qgs pr` | `.qgs/reports/pr.json` and `.qgs/reports/pr.md`. | Explicit. |
| `qgs dashboard` | `.qgs/reports/dashboard.json` and `.qgs/reports/dashboard.md`. | Explicit. CI: `main` push only. |
| `qgs debt` | `.qgs/reports/debt.json`. | Explicit. |

QGS NEVER writes outside `.qgs/` and `docs/Claude/QGS-*.md`.

## C. Failure modes

| Failure | Behavior | Exit |
|---------|----------|------|
| `IEGv2-report.json` missing | `FileNotFoundException` surfaced to stderr. | 2 |
| Baseline missing on `gate` | Fail-closed: stderr message, no decision. | 2 |
| Baseline `schemaVersion != 1` | Reject with `InvalidOperationException`. | 2 |
| `git` not found / shallow clone | `GitDiffProvider` falls back to two-dot range, then empty list (PR scored against empty diff = SAFE). `ChurnScorer` returns empty dict (debt rank still works). | 0 |
| Suppression detail regex invalid | `Regex` constructor throws → caught and surfaced as exit 2 by `Program.Main`. |
| `qgs gate` outcome WARN | Exit 0 (per spec: WARN does not block). | 0 |
| `qgs gate` outcome FAIL | Exit 2. | 2 |

## D. What QGS does NOT do

* Does NOT mutate IEG v2 output. The report is opened read-only.
* Does NOT replace any existing CI gate in this PR. The new
  `qgs.yml` workflow runs alongside `architecture-gates.yml`,
  `analyzer-severity-enforcement.yml`, etc. The "old `ANY NONE ⇒ FAIL`
  gate" referenced in the prompt context is not visible in this repo
  in a form that would conflict — it is left to a follow-up PR
  (Migration M4) to remove any redundant signal.
* Does NOT auto-merge, auto-suppress, or auto-resolve. Suppressions
  are a deliberate, expiring contract.
* Does NOT mock IEG. It uses the real production report.

## E. Rollback

Single-shot:

```
git rm -r tools/Dsr.Qgs .qgs .github/workflows/qgs.yml \
          docs/Claude/QGS-ExecutionLog.md \
          docs/Claude/QGS-Diffs.md \
          docs/Claude/QGS-GeneratedFiles.md \
          docs/Claude/QGS-SafetySummary.md
```

After rollback:

* IEG v2 is byte-identical (untouched).
* `src/` and `tests/` are byte-identical (untouched).
* CI returns to its prior set of workflows.
* No persistent state remains.

## F. Suppressions: who can add and how to audit

* Suppressions live in `.qgs/suppressions.json` — git-tracked, code-reviewable.
* Every rule has `expiresAt`. A rule that has expired NEVER matches
  (verified in `SuppressionRegistry.Match`). This forces re-validation
  on a known cadence.
* `qgs suppress list` separates `[active]` from `[expired]`.
* Bootstrap rules are scoped narrowly: a permissive
  `NO_MAPPING_FOUND` regex (`MSBuild | NuGet | NU1\d{3} | MSB\d{3,4} | source file not found on disk`)
  plus two project-specific `NO_TEST_PROJECT` rules for known-debt
  providers (Dapper, Kafka). All three expire within 6 months.

## G. Cardinal-rule compliance (CLAUDE.md §C)

| Rule | Compliance |
|------|------------|
| Dependencies flow inward. | QGS lives outside the framework dependency graph. No directional violation possible. |
| Provider concepts stay in provider projects. | QGS uses no EF / Mongo / Dapper / Redis types. |
| Public API is a wire protocol. | QGS adds no public API to any framework package. |
| Cross-provider parity. | N/A — QGS is not a framework abstraction. |
| Deprecations are pipelines. | QGS does not deprecate anything. The migration plan (M0-M6) referenced in `QualityGovernanceSystemDesign.md` §G is a pipeline. |

## H. Tier-0 / Tier-1 enforcement mapping

QGS itself is **Tier 1 advisory** at delivery. It does not become
authoritative until Migration M4/M5 turns its exit code into a CI gate
that blocks merges. Until then, any QGS REJECT can be overridden by a
PR conversation — exactly the rollout posture the prompt requested.
