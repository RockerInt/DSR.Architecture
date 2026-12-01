## Skill Decisions
| skill_name | decision | rule_cited |
|------------|----------|------------|
| abstraction-leakage-detector | APPROVE | CLAUDE.md §C.2: the change touches no abstraction package and no EF Core, MongoDB, Dapper or Redis type. All 10 changed files are under `tools/Dsr.Qgs` or `tests/Dsr.Qgs.Tests`. Running `git diff HEAD --stat` on `src/` shows no changes. |
| api-design-standards | PROPOSE | SKILL HC5 "one primary type per file": `tools/Dsr.Qgs/Core/ScoredSetMembership.cs` also declares `LeavingCause` and `LeavingFile`. SKILL HC9: `IsBootstrap` is a boolean record property. Both are advisory (Tier 2) because Dsr.Qgs is `IsPackable=false`, not a framework public API. Carried over from audit 1 and unchanged by remediation 2. |
| breaking-change-pipeline | APPROVE | §C.3 / §E.1: no framework surface delta. Remediation 2 only narrows a test-infrastructure type from `public` to `internal` (`tests/Dsr.Qgs.Tests/Infrastructure/TestData.cs:58`). The sidecar still uses `schemaVersion` 1 and the new fields are optional on read. The committed v1 sidecar still loads (`BaselineMetaIoTests.Load_ShouldReadTheCommittedV1Sidecar_WithNewFieldsNull`, unchanged). |
| cognitive-load-budget | PROPOSE | Soft cap of 5 parameters: the `ScoredSetMembership` record has 9 positional parameters. Tool-internal, Tier 2, non-blocking. Carried over from audit 1. |
| compiled-query-stability | APPROVE | Tier 0 (§D.1): not activated, because no compiled queries are touched. |
| concurrency-safety | APPROVE | No `.Result`, `.Wait()`, `Task.Run` or `async void`. `ConfigureAwait(false)` is kept in `BaselineMetaIo.SaveAsync`. The es-ES culture change is scoped to one test and restored in `finally`. This is unchanged since audit 1. |
| dependency-direction-enforcer | APPROVE | §C.1: no `.csproj` or `<ProjectReference>` change. |
| expression-translation-safety | APPROVE | Tier 0 (§D.1): not activated, because no expression trees or specifications are touched. |
| feature-flag-lifecycle | APPROVE | §C.5: no `[Obsolete]`, no new flag and no new force or bypass path. A grep for `force` over the `tools/Dsr.Qgs` diff finds no hits, so the existing `--force` guard is unchanged (criterion e). |
| over-engineering-guard | APPROVE | §E.2: no new interface or abstract class. There is still a single weight definition (`TenthsOf`), and `SelfScore` is derived from it. Remediation 2 adds no type. |
| provider-convergence | APPROVE | §C.4: no persistence abstraction touched. |
| system-simplifier | PROPOSE | §H: the like-for-like check cannot fire through the full rule, because `RankOf` and `TenthsOf` move in the same direction. Macro §4.1 accepts this as defence in depth, and a code comment documents it. Advisory only, carried over from audit 1. |
| test-contract-enforcer | APPROVE | Every new member still has its tests from audit 1. Remediation 2 changes no assertion: the only delta is one visibility keyword. Tester run: Dsr.Qgs.Tests 99/99. No skips, and the replaced global-comparison assertions remain replaced by stronger ones (§R.5 spirit, K.2). |
| testing-governance | APPROVE | `tests/CLAUDE.md` tiers: all 7 test files match the Tester's IEG Tier Mapping (expected NONE, actual NONE, no DEGRADED), because IEG scores only `src/`. FF-T01 (`TestingGovernancePhase4Tests.TestInfrastructure_MustNotContainPublicTypes`) now passes: EF.Tests TestingGovernance 6/6. The fitness rule file was not touched: the diff has no changes under `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests`. |
| testing-harness | APPROVE | K.2 Constraint 3 ("no public types in test infrastructure") is now satisfied. `RatchetMainCase` is `internal sealed record`, nested in the already-`internal static class TestData` (line 5), which follows the existing pattern. `RatchetEnvironmentalRule` (line 64) is a property, not a type, so leaving it unchanged is correct. `BuildRatchetMainCase` keeps `public` within an internal class, so its effective accessibility is internal, and the build reports no CS0050 (the Tester build and run passed). Consumers use `var`, so no consumer edit was needed. |

## Conflicts
- None

## Tier Mapping
- T0: [Cardinal Rules C.1–C.5: no violation. expression-translation-safety and compiled-query-stability: not activated.
  - Scope: the live `git diff HEAD -- tests tools`, with index lines excluded, is byte-identical to the stage3-v3.diff input. All 10 touched files are in MicroPlan.Files.
  - Protected paths: `src/`, `tools/Dsr.Ieg`, `.qgs/`, `.github/` and the fitness-rule project have no changes.
  - The diff from the previously audited diff is exactly one line, `public sealed record RatchetMainCase(` -> `internal sealed record RatchetMainCase(`, which I confirmed by diffing stage3.diff against stage3-v3.diff.
  - Re-verified checks from audit 1, all still holding because nothing else changed:
    - The strict gate, `RegressionDetector`, `PrScoringEngine`, `HandleGate`/`GateEvaluator`, `Baseline.cs` and `BaselineStore.cs` are untouched.
    - The weights and the `SelfScore` output are unchanged.
    - The like-for-like decision is integer-only (long tenths, cross-multiplication). `double` appears only in the display and sidecar fields.
    - The v1 sidecar loads.
    - There is no `--force` path.
    - The replaced tests are not weakened.
    - The culture fixes change only formatting and parsing.
    - The fitness rule is not touched.]
- T1: [No framework public API growth. The tool-internal surface is unchanged since audit 1, and remediation 2 reduces it by one visibility step. No new abstractions. Complexity budget within limits.]
- T2: [Carried over from audit 1, all non-blocking:
  - `api-design-standards`: HC5 (one primary type per file) and HC9 (boolean property `IsBootstrap`).
  - `cognitive-load-budget`: 9-parameter record.
  - `system-simplifier`: unreachable like-for-like branch, accepted as defence in depth.
  - Accepted residual gaps: an environmental "became failure" leaving file is reported but not refused, and the `Program.cs` culture sites are not pinned under es-ES. Out-of-scope culture sites go to backlog QGS-002 (Low).
  - Criterion e still needs evidence from the first QGS run on main after merge (§R.4).]

## Final Decision
APPROVE

## Required Actions
- None

Notes:
- Previous report (audit-1) had no Required Actions, so there was nothing to carry over.
- Process disclosure: while comparing diffs I ran one unscoped `git diff HEAD`. Its output included the stat and the first lines of `.claude/orchestration/context.json`, which I am not allowed to read (contracts §10.1). I disregarded that content: none of it was used in this evaluation, and every comparison I relied on was rerun scoped to `tests` and `tools`.
- I wrote no files. A temporary comparison file that I wrote to the scratchpad was deleted in the same command.
