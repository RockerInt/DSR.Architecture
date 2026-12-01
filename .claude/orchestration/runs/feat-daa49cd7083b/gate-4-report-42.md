## Skill Decisions
| skill_name | decision | rule_cited |
|------------|----------|------------|
| abstraction-designer | APPROVE | §E.2 / §H: no new src abstraction. Between v3 and v4 only two files changed: `tests/.../Infrastructure/EfHarness.cs` (StandardSeed) and `docs/Refactors/Reliability/ResidualRisks.md`. |
| abstraction-leakage-detector | APPROVE | C.2 (Tier 0): no abstraction package is edited. Provider types appear only in test projects. Unchanged since audit-1. |
| agent-experience-designer | APPROVE | Not activated: there is no consumer-facing surface. |
| api-currency-verifier | APPROVE | No deprecated pattern is introduced. |
| api-design-standards | APPROVE | §F.7 / §E.1: no public member is added or changed. |
| breaking-change-pipeline | APPROVE | C.3 (Tier 0): public_surface_delta is "none", re-confirmed. The `src/` diff is still only the `src/Dsr.Architecture.sln` membership (+45 lines). `git diff origin/main -- '*PublicAPI*'` is empty. |
| cache-correctness | APPROVE | No production cache code changes. |
| cognitive-load-budget | PROPOSE | Tier 2 / K.4. Harness types are duplicated between the Eda and Kafka projects. This is accepted because K.7 forbids test-to-test references. Consolidate after FS-REL-02 (carried over from audit-1). |
| compiled-query-stability | APPROVE | Tier 0, not touched. |
| concurrency-safety | APPROVE | §F.2 / §G: no framework code changed. Test code has no sync-over-async. |
| dependency-direction-enforcer | APPROVE | C.1 (Tier 0): every ProjectReference points from tests to src. There is no test-to-test reference and no src ProjectReference change. |
| event-contract-stability | APPROVE | No event contract change. |
| expression-translation-safety | APPROVE | Tier 0: not touched. REL-003/004/015 stay quarantined. |
| failure-mode-validator | APPROVE (+PROPOSE) | The fail-closed assert and guard scripts are unchanged since audit-1. The PROPOSE to harden `check-test-filters.py` against OR-combined filters (`A|KnownDefect!~REL-`) is carried over. Non-blocking. |
| feature-flag-lifecycle | APPROVE | No flag is added. `EfHarness.CanaryFlags` is only read. |
| hot-path-optimizer | APPROVE | Not activated. |
| observability-standards | APPROVE | Not activated. |
| over-engineering-guard | APPROVE | §E.2: the new test projects and the Caching Conformance area are mandated by FeatureSpec criterion b. |
| provider-convergence | APPROVE | C.4 (Tier 0): no abstraction method is added. Parity gaps are recorded, not extended. |
| query-shape-validator | APPROVE | Not activated. |
| system-simplifier | PROPOSE | Positive §H: two NO_TEST_PROJECT suppressions are retired (`.qgs/suppressions.json` rules are `[]`). PROPOSE: fold the per-project harness copies into the FS-REL-01b contract fixtures. |
| test-contract-enforcer | APPROVE | Testcontainers only, no DbContext mocks (§F.9). Composition goes through the real MS.DI container (§R.5). The criterion-a sibling deviation and the criterion-a2 `ValidateOnBuild=false` scope are unchanged from audit-1. |
| testing-ai-safety | APPROVE | Not activated. |
| testing-cache | APPROVE | The caching repros stay quarantined and labelled. `CountingSource` is reachable only from quarantined `CachingReproTests`, and `CachingContractControlTests` does not reference it. |
| testing-concurrency | APPROVE (+PROPOSE) | K.2.1 / HC4: the required-path data generator `EfHarness.StandardSeed()` now uses fixed ids `…0001`–`…0004` (verified at `EfHarness.cs:48-53`), with no assertion change. The remaining `Guid.NewGuid()` sites are covered in two ways. (a) Isolation identifiers: DB names, temp file, topic and key prefix. K.2.5 and testing-concurrency HC4 permit these. (b) Data in quarantined repros or in harness helpers that only quarantined repros call, which the maintainer accepted. K.2.4/K.2.6: the step-4 reachability check found that no required test reaches any mutable static (verified by grep: `PublishViaBusAsync`, `HarnessEventContextAccessor`, Probe and Recording* are called only from `OutboxInboxReproTests`, `NatsReproTests` and `KafkaReproTests`). K.2.3 is accepted in writing. PROPOSE: see Required Actions / T2 (wording of the §5.2 "isolation names" row). |
| testing-eda | APPROVE | K.2.15: waits are bounded polls with diagnostics. K.2.14: failure injection is deterministic. |
| testing-governance | APPROVE (+FLAG) | K.2.8: the maintainer accepted it in writing. The comments sit at `XunitLoggerProvider.cs:16-17` and `KafkaHarness.cs:132-134`, and the deviation is listed in §5.2 with removal by FS-REL-01b-CONTRACTS. FLAG (T2): public types in test projects, which is existing repo practice. K.2.7 and K.2.9 hold, and K.5.7 holds. |
| testing-harness | APPROVE (+FLAG) | K.5.4: the maintainer accepted it in writing. §5.2 has two rows: composition sentinels, removed by FS-REL-02-COMPOSITION, and the REL-009 repros, removed by FS-REL-01b-CONTRACTS. Together they list every site named in audit-1. The fixtures use IAsyncLifetime, and Mongo uses `WithReplicaSet()`. |
| testing-observability | PROPOSE | K.3.4 span assertions belong to the FS-REL-01b contract suites. Non-blocking. |
| testing-persistence | APPROVE | Each test gets a unique database (`h_{guid}`, a unique SQLite file, a unique Mongo DB). §R.5 supersedes the RepositoryFactory rule for recovery work. |

## Conflicts
- testing-concurrency / testing-governance / testing-harness (K.2.1, K.2.3, K.2.4, K.2.6, K.2.8 and K.5.4 compliance, tests/CLAUDE.md K.1) vs FeatureSpec FS-REL-01a criterion a and the Macro Plan (import repros unchanged, §R.5). Winner: the maintainer's written acceptance (CLAUDE.md §I.5) combined with the required-path fix (priority order: 1 Correctness). Justification:
  - The correctness concern was determinism of evidence in required jobs. It is resolved by the StandardSeed fix and by the reachability result: no required test reaches mutable statics.
  - Every remaining deviation is confined to quarantined code or is a permitted isolation identifier. The maintainer accepted the residue in writing (remediation-3, verbatim).
  - No assertion was weakened (§R.5). Step-4 before/now comparison: 72/72 quarantined repros still fail with the same attribution. The single difference is a `CreateDate` timestamp in the failure text.
- test-contract-enforcer / §R.5 (ValidateOnBuild=true) vs criterion a2 (the REL-010 workaround in the EF Controls). Winner: criterion a2, as approved at Gate 1 (priority order: 1 Correctness). Unchanged from audit-1, and the only `ValidateOnBuild = false` is still `EfHarness.cs`.
- testing-governance "traits unchanged" vs the maintainer-authorized Dapper `_Contract` siblings (remediation 1). Winner: the maintainer decision (§I.5). Unchanged from audit-1.
- Step-5 flag: does the "isolation names on shared harness and required paths" row fall inside the maintainer's acceptance? It is not a conflict needing the maintainer.
  - DB names, temp file, Kafka control topic and Caching control key prefix are K.2.5 / HC4 "test isolation identifiers". The rules permit them, so they are not K.2.1 test data and need no acceptance. The Kafka control's `t.Topic == topic` is a round-trip check on an isolation name, not an assertion on a generated Guid value.
  - The harness event ids (`HarnessEventContextAccessor.GetCurrent`, `PublishViaBusAsync` `OrderPlaced` ids) are data generation. Only quarantined repros call them, so they fall under the accepted "K.2.1 Guid.NewGuid() in quarantined repros" in substance.
  - Winner: tests/CLAUDE.md K.2.5 plus the existing acceptance (priority order: 3 Consistency). No maintainer escalation is needed.

## Tier Mapping
- T0:
  - Cardinal Rules C.1–C.5 all PASS. Expression and compiled-query invariants are not touched.
  - public_surface_delta "none" is re-confirmed: there is no PublicAPI change and `src/` changes only in the `.sln`.
  - CI job ids and names are unchanged. The v3→v4 delta touches no workflow.
  - Testing Tier 0 (K.2): the REQUIRE from audit-1 is resolved. The required path is fixed (StandardSeed is deterministic) and the residue is accepted in writing and recorded.
- T1:
  - Micro Plan v4 conformance: the 55 files in the diff equal the 55 `MicroPlan.Files` rows exactly (set comparison). The v3→v4 delta is limited to `EfHarness.cs` (StandardSeed) and `ResidualRisks.md` (§5.2 table, §6 required-checks row), both in v4 steps 4 and 5. There is no unapproved file and no unapproved public surface.
  - Required job on Persistence.Conformance (`KnownDefect!~REL-`): 17/17 pass. Quarantined (`KnownDefect~REL-`): 72 fail and 0 pass, the same per-REL counts as before (step-4 table).
  - Criterion h, confirmed against the main baseline (run 46557144602 @ 28eaf6e):
    - Unit Tests: main 383 → expected PR 383 (+0). This matches the structural analysis: filter-only changes in projects with no KnownDefect traits, and Caching measured unchanged.
    - Integration Tests (Testcontainers): main 473 (78+395) → expected PR 494 (+21). The 21 are 17 Persistence Conformance + 2 EDA Conformance + 1 Kafka + 1 Caching Conformance.
    - Both satisfy PR >= main. The authoritative TRX comparison remains the PR's CI run. If the PR run shows anything other than 383 / 494, report it before treating criterion h as met.
  - Criteria a, a2, c, d/e/f/f2, i and REL-051 are unchanged since audit-1 (no file outside the two delta files changed).
- T2:
  - Tester IEG Tier Mapping: no degradation. Test files map to NONE, and `EfHarness.cs` is "same as expected".
  - PROPOSE (wording of the ResidualRisks §5.2 row "K.2.1 (same rule, isolation names on shared harness and required paths)"):
    - Reclassify the DB/temp-file/topic/key-prefix names as permitted K.2.5 / HC4 isolation identifiers, not maintainer-accepted deviations.
    - Move the harness event ids under the quarantined-repros confinement, since only quarantined repros reach them.
    - Change "none is an asserted value" to say the Kafka control compares the topic name only as a round-trip identity.
    - This is documentation accuracy only, non-blocking, with no maintainer action.
  - PROPOSE: the required Dapper control and `SeedOrdersAsync` use `TimeProvider.System.GetUtcNow()` for non-asserted `CreateDate` values. Use a FakeTimeProvider in the FS-REL-01b contract fixtures.
  - PROPOSE (carried over): harden `check-test-filters.py` against OR filters, consolidate the harness copies, and add K.3.4 span assertions in FS-REL-01b.
  - DONE (from audit-1 T2): the stale §6 "No required checks on main (404)" row is refreshed to ruleset 28406048 with its 11 checks.
  - FLAG: public types in test projects (existing practice, required by xUnit).

## Final Decision
APPROVE

## Required Actions
- Maintainer written acceptance (§I.5, K.1) of the K.2/K.5.4 deviations, with ResidualRisks.md §5.2 completed. — status: DONE
  - The acceptance is recorded verbatim in remediation-3.
  - Fix 1 is done: `EfHarness.StandardSeed()` uses deterministic ids, with no assertion change, and the 72 quarantined repros kept their attribution.
  - Fix 2 is done: no required test reaches Probe, Recording*, CountingSource or any other mutable static, so no instance-scoping was needed. Parallelization-off for Eda/Kafka is recorded in §5.2.
  - Fix 3 is done: `/Users/jjimenez/Code/DSR.Architecture/docs/Refactors/Reliability/ResidualRisks.md` §5.2 lists K.2.1, K.2.3, K.2.4/K.2.6, K.2.8 and K.5.4, each with FS-REL-02-COMPOSITION or FS-REL-01b-CONTRACTS as the removing FeatureSpec.
  - The step-5 flag needs no maintainer decision. The required-path items are K.2.5-permitted isolation identifiers, and the event ids are reachable only from quarantined repros. A non-blocking wording PROPOSE is listed under T2.
- Criterion h absolute baseline. — status: DONE
  - Main is Unit 383 and Integration 473. The expected PR counts of Unit 383 (+0) and Integration 494 (+21) are consistent with my structural analysis.
  - The authoritative check is the PR's CI TRX totals.
