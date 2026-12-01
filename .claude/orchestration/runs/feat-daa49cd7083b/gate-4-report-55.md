## Skill Decisions
| skill_name | decision | rule_cited |
|------------|----------|------------|
| abstraction-designer | APPROVE | §E.2 / §H: no new `src/` abstraction. The two new types, `RecordingPublisherState` and `CountingSourceState<T>`, are internal test-harness types. |
| abstraction-leakage-detector | APPROVE | C.2 (Tier 0): no abstraction package is edited. Provider types appear only in test projects. |
| agent-experience-designer | APPROVE | Not activated: there is no consumer-facing surface. |
| api-currency-verifier | APPROVE | No deprecated pattern is introduced. |
| api-design-standards | APPROVE | §F.7 / §E.1: no public framework member is added or changed. In `OutboxInboxReproTests.BuildHost` the private `bool recordingPublisher` parameter is replaced by `RecordingPublisherState? publisher`, a small improvement. |
| breaking-change-pipeline | APPROVE | C.3 (Tier 0): `public_surface_delta` is still "none". `git diff origin/main -- src/` shows only `src/Dsr.Architecture.sln`, with 45 lines of membership. No PublicAPI file changed. |
| cache-correctness | APPROVE | No production cache code changes. The test-side `CountingSourceState<T>` keeps the decorator's wrapped descriptor (a scoped `IReadRepository<Guid,T>`) unchanged. |
| cognitive-load-budget | PROPOSE | Tier 2 / K.4. Harness types are still duplicated between the Eda and Kafka projects (carried over). |
| compiled-query-stability | APPROVE | Tier 0: not touched. |
| concurrency-safety | APPROVE | §F.2 / §G: no framework code changed. Test code has no sync-over-async. Shared counters keep `Interlocked` updates on instance fields (`ref state.ListCalls`). |
| dependency-direction-enforcer | APPROVE | C.1 (Tier 0): no ProjectReference changed between v4 and v5. Every reference points from tests to `src/`, and there is no test-to-test reference. |
| event-contract-stability | APPROVE | No event contract change. The test-only `OrderPlaced` became internal, and the REL-025/027–031 attribution is unchanged (tester re-run). |
| expression-translation-safety | APPROVE | Tier 0: not touched. REL-003/004/015 stay quarantined. |
| failure-mode-validator | APPROVE (+PROPOSE) | The assert and guard scripts are unchanged since audit-2. Carried-over PROPOSE: harden `check-test-filters.py` against OR-combined filters. |
| feature-flag-lifecycle | APPROVE | No flag is added. |
| hot-path-optimizer | APPROVE | Not activated. |
| observability-standards | APPROVE | Not activated. |
| over-engineering-guard | APPROVE | §E.2: the two state types are the minimal FF-T07-compliant fix. A state object is needed because `CountingSource<T>` is scoped, so per-instance counters would lose counts. |
| provider-convergence | APPROVE | C.4 (Tier 0): no abstraction method is added. |
| query-shape-validator | APPROVE | Not activated. |
| system-simplifier | APPROVE (+PROPOSE) | Positive §H: v5 removes three mutable static sites (the `RecordingPublisher` and `CountingSource<T>` statics) and the static `Clear()`/dequeue resets. PROPOSE (carried over): fold the harness copies into the FS-REL-01b fixtures. |
| test-contract-enforcer | APPROVE | See the evidence below this table. |
| testing-ai-safety | APPROVE | Not activated. |
| testing-cache | APPROVE | REL-019..024 stay quarantined. REL-023 and REL-024 pass the same state object to both providers, so the old shared-source semantics are kept. `CachingContractControlTests` uses its own private `Build` and does not reference `CountingSource`. |
| testing-concurrency | APPROVE | K.2.6 / FF-T07 hold on all four projects. Instance state replaces the flagged statics, and no static auto-property or `{ get; set; }` evades the rule (grep for `static … { get` is empty). The remaining statics are `static readonly`: `Probe.Handled`/`FailFirst` (Eda and Kafka), `RecordingInboxStore.Processed`, `CanaryFlags`, `Strict` and `PollInterval`. The maintainer accepted these in remediation-3, and only quarantined tests reach them. |
| testing-eda | APPROVE | K.2.15/K.2.14 unchanged. Both REL-027 hosts share one `RecordingPublisherState`, which keeps the two-dispatcher observation. |
| testing-governance | APPROVE | See the evidence below this table. |
| testing-harness | APPROVE | FF-T01 holds: every type under `Infrastructure/` is internal except the `IAsyncLifetime` fixtures, which are exempt. Public members on internal harness classes have internal effective accessibility, and no public test member exposes an internal type. The K.5.4 rows are unchanged. |
| testing-observability | PROPOSE | K.3.4 span assertions belong to the FS-REL-01b contract suites. Non-blocking. |
| testing-persistence | APPROVE | Each test still gets its own database. Changing visibility to internal did not change any EF, Dapper or Mongo outcome; REL-012/013/014/018 attributions are byte-identical (tester). |

**test-contract-enforcer evidence**
- §R.5: no assertion was weakened. I compared the v4 and v5 diffs: no `.Should()` expected value, matcher or reason changed in any of the 17 changed files.
- Only receivers changed: `RecordingPublisher.Published` became `state.Published`, and `CountingSource<Item>.ListCalls` became `items.ListCalls`.
- REL-021 differs only in the caller-expression text that FluentAssertions prints. The expected value (1), the reason and the observed value (50) are the same.
- No DbContext mocks (§F.9). Composition still goes through the real MS.DI container.

**testing-governance evidence**
- The Dapper `_Contract` siblings remain verbatim copies of their quarantined counterparts. I diffed the bodies of `Dapper_Criteria_ReturnCorrectRows` and `Dapper_UniqueViolation_TranslatesToUniqueViolation` against their `_Contract` siblings; only the comment lines differ, including the identical `Enum.Parse` mapping line.
- Traits and method names are unchanged.
- Theory data partitions are unchanged: 8 quarantined and 8 Contract criteria cases, with the same per-dialect sets.
- No document or workflow cites case display names (grep of `docs/Refactors/Reliability` and `.github` is empty). The known-defects expected-controls list is read dynamically, and the tester's simulation gave OK.

## Conflicts
- **Conflict 1:** testing-concurrency (K.2.6, enforced mechanically by FF-T07) vs the remediation-3 acceptance of quarantined-only static state. Winner: the fitness rule, tests/CLAUDE.md K.2.6, which is Tier 0 testing enforcement (priority order: 3 Consistency).
  - The maintainer's standing constraint "do not touch the fitness rules" holds. `git diff origin/main -- tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests` is empty.
  - The three flagged static fields became real per-test instance state, so no acceptance is needed for them. ResidualRisks §5.2 marks them FIXED.
  - The acceptance still covers the remaining `static readonly` state (Probe, RecordingInboxStore), which FF-T07 does not flag.
- **Conflict 2:** testing-harness (FF-T01, no public test-infrastructure types) vs the xUnit requirement for public Theory and MemberData signatures (CS0051/CS0053, xUnit1016). Winner: FF-T01, satisfied by mapping primitive strings to the enum inside each test (priority order: 1 Correctness, then 3 Consistency).
  - No type moved out of `Infrastructure/` (TESTING-GOVERNANCE-003 is respected; the file set is unchanged).
  - Only Theory display names changed.
- **Carried over from audit-2:**
  - test-contract-enforcer / §R.5 (`ValidateOnBuild`) vs criterion a2. Winner: criterion a2 as approved at Gate 1 (priority order: 1).
  - testing-governance "traits unchanged" vs the maintainer-authorized Dapper `_Contract` siblings. Winner: the maintainer decision (§I.5).

## Tier Mapping
- T0:
  - Cardinal Rules C.1–C.5 all pass.
  - `src/` changes only in the `.sln` membership, with no PublicAPI change.
  - The fitness rules (FF-T01, FF-T07) are untouched and now pass: 32/32 FitnessFunction tests and 108/108 tests across the EF.Tests project (tester).
  - K.2.6 is satisfied by real instance state, not by evasion.
  - No assertion expected value or matcher changed (§R.5).
- T1:
  - **Micro Plan v5 conformance:** the 55 files in `D/stage3-v5.diff` equal the 55 `MicroPlan.Files` rows and the working tree exactly (set comparison).
  - **Delta from v4 to v5:** exactly 17 files changed: the 16 step-4 rows plus `ResidualRisks.md` (step 5). Every other file's diff is byte-identical to v4, so everything approved in audit-2 still holds.
  - **No unapproved surface:** the two new types are internal.
  - **Required counts:** Persistence.Conformance 17, Conformance.Eda 2, Kafka 1, Caching Conformance 1, Caching Unit 109.
  - **Quarantined re-run:** 90 cases, all failing, with identical per-REL counts and attribution (the only text difference is the REL-021 caller expression).
  - **Criterion h:**
    - Main baseline (run 46557144602): Unit 383, Integration 473.
    - Expected PR: Unit 383 (+0), Integration 494 (+21). v5 adds or removes no test cases, so the expectation is unchanged.
    - The PR's CI TRX totals remain the authoritative check.
- T2:
  - Tester IEG Tier Mapping: every file is NONE→NONE, with no degradation.
  - FLAG: `RecordingPublisherState` and `CountingSourceState<T>` expose public mutable instance fields on internal types. These are instance fields, so FF-T07 does not apply. Consider read-only accessors in the FS-REL-01b fixtures.
  - FLAG (docs): one ResidualRisks §5.2 row has nested backticks (`` `EdaHarness.cs:41-42 (`static readonly`)` ``), which break the inline code formatting. Cosmetic only.
  - PROPOSE (carried over from audit-2): wording of the §5.2 isolation-names row; a FakeTimeProvider for the non-asserted `CreateDate` values; harden `check-test-filters.py`; consolidate the harness copies; K.3.4 span assertions in FS-REL-01b.

## Final Decision
APPROVE

## Required Actions
None
