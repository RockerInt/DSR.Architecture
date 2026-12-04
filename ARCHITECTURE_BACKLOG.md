# Architecture Backlog

Persistent record of architecture improvements identified by the
`architecture/*` skills. Updated automatically by `system-simplifier`
and `unification-engine`. Reviewed at every session start.

Each entry has: ID, category, priority, complexity ledger projection,
target version, and status.

---

## Tracked Initiatives

### RESULT-2026-Q2: Result → Outcome evolution
- **Priority:** Critical (data-integrity + architectural leakage)
- **Category:** Surface evolution (V1 → V2)
- **Owners by agent (per `docs/Refactors/Application/ResultExecutionPlan.md`):**
  - ARCHITECT — @jonathan-jimenez
  - APPLICATION ENGINEER — TBD
  - DOMAIN GUARDIAN — TBD
  - INFRASTRUCTURE ENGINEER — TBD
  - DISTRIBUTED SYSTEMS ENGINEER — TBD
  - OBSERVABILITY ENGINEER — TBD
  - API ENGINEER — TBD
  - MIGRATION ENGINEER — TBD
  - CODE AUDITOR — TBD
- **Plan:** `docs/Refactors/Application/ResultPlan.md`
- **Execution plan:** `docs/Refactors/Application/ResultExecutionPlan.md`
- **Phase 0 (containment) deliverables:**
  - `[Obsolete(error:false)]` on 8 core members (implicit operators, `ErrorMessages`, `ErrorList`, HTTP-flavored `ResultStatus` values).
  - `src/Dsr.Architecture.Result/BannedApis.txt` + `Microsoft.CodeAnalysis.BannedApiAnalyzers` wired into the Result project.
  - `DSR_DOM_001` analyzer shipped at `info` severity (`src/Dsr.Architecture.Analyzers/DSR_DOM_001_DomainExceptionAnalyzer.cs`).
  - `TransactionBehavior` rollback integration tests (`tests/Dsr.Architecture.Application.Tests/Runtime/TransactionBehaviorRollbackTests.cs`).
  - `IdempotencyBehavior` replay byte-equality tests (`tests/Dsr.Architecture.Application.Tests/Runtime/IdempotencyBehaviorEnvelopeStabilityTests.cs`).
  - `.github/workflows/result-surface-freeze.yml` ApiCompat baseline gate.
  - Execution log: `docs/Refactors/Application/ResultExecutionLog.md`.
- **Phase 0 exit date target:** next patch/minor release.
- **Target removal:** V15 (end of Phase 3).
- **Status:** Phase 0 complete (minus baseline capture + ARCHITECT tag); Phase 1 **foundation shipped** 2026-04-20.
- **Phase 1 foundation shipped (plan §Phase 1.3 steps 1–4, 6):**
  - `docs/Refactors/Application/ResultPhase1Ratification.md` (V2 shape, `ErrorCategory`, `ErrorCode` catalog seed).
  - V2 core under `src/Dsr.Architecture.Result/V2/`: `ErrorCategory`, `ErrorCode`, `ErrorCatalog`, `Error`, `IResult`, `Outcome<T>`, `Outcome`, `PagedOutcome<T>`, `OutcomeJsonSerializerContext`, `Functional/OutcomeExtensions`, `Adapters/LegacyResultAdapter`, `ValidationCollectorV2`.
  - `ApplicationPipelineOptions.UseV2Outcome` flag (default `false`).
  - Analyzers `DSR_RES_001` (reserved `dsr.*` namespace) and `DSR_RES_002` (string code construction) at `warning`.
  - Invariant tests `tests/Dsr.Architecture.Application.Tests/Runtime/OutcomeV2InvariantsTests.cs` (I1, I2, I9 across all 12 catalog codes). **Not written** (found in PR #5: the outcome-round-trip filter matched zero tests, and the job was removed); tracked in `docs/Claude/featurespecs/FS-CONF-D.json`.
- **Phase 1 handoff (plan §Phase 1.3 steps 7–10) — NOT SHIPPED in this batch:**
  - ~~INFRASTRUCTURE ENGINEER — EF/Mongo/Dapper translators + conformance matrix.~~ **Shipped 2026-04-20** (unit-level). Testcontainers-backed integration variants tracked in the respective provider test projects.
  - ~~APPLICATION ENGINEER — eight V2 behaviors + flag-gated DI.~~ **Shipped 2026-04-20.** `UseV2Outcome=false` keeps V1 pipeline byte-identical; `true` registers V2 chain in V1-parallel order. `dsr.application.outcome` counter emitted by `MetricsBehaviorV2`. V2 command hierarchy is additive (`ICommandV2`/`IQueryV2`/`IUseCaseV2` under `Dsr.Architecture.Application.Abstractions.V2`).
  - ~~API ENGINEER — new `Dsr.Architecture.Api` edge assembly + `OutcomeProblemDetailsMapper` + MVC/Minimal-API adapters.~~ **Shipped 2026-04-20.** HTTP policy centralised in `OutcomeHttpStatusMap`; all 10 `ErrorCategory` rows covered by matrix tests. `Dsr.Architecture.Api` is the ONLY framework assembly referencing `Microsoft.AspNetCore.App` (isolation by construction; `DSR_API_001` ships Phase 3).
  - ~~DISTRIBUTED SYSTEMS ENGINEER — `IConsumerRetryPolicy` + `DefaultConsumerRetryPolicy` + `OutcomeIdempotencyStore`.~~ **Shipped 2026-04-20.** Retry policy encodes the ratified category→decision table from `ResultPhase1Ratification.md §2`; exponential backoff (200 ms × 2ⁿ⁻¹, cap 30 s, `MaxAttempts=5`). `OutcomeIdempotencyStore` reference impl keeps `IResult` by reference in memory; public `Serialize` probe is the load-bearing source-gen wire-format contract for production stores. **Consumer-dispatcher V2 adaptation still deferred** (folds into the greenfield-sample batch).
  - ~~OBSERVABILITY ENGINEER — `OutcomeTelemetry.Annotate` + `dsr.application.outcome` metric registration.~~ **Shipped 2026-04-20.** New `Dsr.Architecture.Observability` NuGet owns the single V2 outcome seam (`Meter("Dsr.Architecture.Observability", "1.0.0")` + `OutcomeTelemetry` activity-tag writer). `dsr.application.outcome` counter consolidated there (removed the Phase-A.2 placeholder from `ApplicationTelemetry`). `OutcomeTelemetrySchema.md` promoted from draft → ratified.
  - ~~CODE AUDITOR — `outcome-conformance` + `outcome-round-trip` CI jobs.~~ **Shipped 2026-04-20.** Two workflow files split into per-truth-table jobs (provider parity / EDA retry / API edge / JSON I9 / idempotency serialize / Observability seam). One-shot `scripts/capture-result-baseline.sh` regenerates the ApiCompat baseline; deliberately NOT wired to CI — baseline refresh is a signed-off operation per plan §Phase 1.6 exit §1.
  - ~~MIGRATION ENGINEER — greenfield sample + EDA V2 consumer dispatcher.~~ **Shipped 2026-04-20.** `samples/GreenfieldOutcomeService/` (minimal-API) flips `UseV2Outcome=true`; `GreenfieldEndToEndTests` asserts success / NotFound catalog / exception-translated Critical paths via `WebApplicationFactory`. `MediatorConsumerDispatcherV2` + `MessageEnvelopeV2` close the deferred EDA V2 consumer wiring. Sample lifecycle: kept until Phase 2 default-flag flip, deleted in Phase 3.
- **Phase 1 is code-complete 2026-04-20.** Remaining before Phase 2 gate opens: the declared surface lives in `src/Dsr.Architecture.Result/PublicAPI.*.txt` (PublicApiAnalyzers, RS0016/RS0017 as errors; replaced the ApiCompat text baseline and `scripts/capture-result-baseline.sh`, 2026-11-28) → ARCHITECT tags release (moving Unshipped → Shipped) → one full release cycle in production at `UseV2Outcome=false` with at least one consumer running `UseV2Outcome=true` (plan §Phase 1.7). Phase 2 soak gate **cannot be closed inside this session**.
  - APPLICATION ENGINEER — eight V2 behaviors + flag-gated DI.
  - DISTRIBUTED SYSTEMS ENGINEER — `DefaultConsumerRetryPolicy`, `OutcomeIdempotencyStore`.
  - OBSERVABILITY ENGINEER — `OutcomeTelemetry.Annotate`, metric registration.
  - API ENGINEER — new `Dsr.Architecture.Api` edge assembly with ProblemDetails mapper.
  - CODE AUDITOR — `outcome-conformance` and `outcome-round-trip` CI jobs.
  - MIGRATION ENGINEER — `samples/GreenfieldOutcomeService/`.

---

## Simplification Items

### SIMPLIFICATION-001: Consolidate Analytics APIs
- **Priority:** High
- **Category:** Redundancy elimination
- **Current state:** Three coexisting analytics APIs:
  `IAnalyticsSpecification` (legacy, reflection-based),
  `IAggregationSpecification<TId, TAggregate, TResult>` (typed, modern),
  `IGroupedAnalyticsSpecification` (typed, modern)
- **Proposal:** Keep `IAggregationSpecification` and `IGroupedAnalyticsSpecification`.
  Remove `IAnalyticsSpecification` and all supporting types.
- **Complexity ledger:** -1 interface hierarchy, -12 supporting types,
  -1 reflection-based dispatcher, ~400 LOC removed
- **Target:** `IAnalyticsSpecification` obsolete(error:true) next minor;
  removed in v2.0
- **Status:** Pending

### SIMPLIFICATION-002: High-performance logging (CA1848 / CA1873)
- **Priority:** Low (Tier 2 advisory, CLAUDE.md §D.1)
- **Category:** Hot-path performance
- **Finding:** ~270 log call sites in Caching, EF, Mongo, Dapper, EDA, Kafka and NATS use
  `ILogger.LogX(...)` extension methods instead of `LoggerMessage` delegates (CA1848) or
  evaluate arguments without an `IsEnabled` guard (CA1873). Kept visible as warnings via
  `WarningsNotAsErrors` in `src/Directory.Build.props` (PR #5).
- **Next step:** `hot-path-optimizer` picks the hot paths with BenchmarkDotNet evidence and
  converts those to `[LoggerMessage]` source generation; the rest stay advisory.
- **Status:** Open

### SIMPLIFICATION-003: CompiledQueryRewriter is a dead-code candidate
- **Priority:** Low
- **Category:** Removal
- **Finding:** `CompiledQueries/CompiledQueryRewriter.cs` is `internal` and has no callers in
  `src/`; only the fitness tests (`ArchitecturalFitnessTests`, `ReflectionEliminationFitnessTests`)
  name it, and it is exempted from FF-002 and FF-020. Its `DbContext.Set` lookup is not cached,
  contrary to the FF-020 exemption comment.
- **Next step:** confirm no reflection or `InternalsVisibleTo` consumer, delete the file, and
  drop the FF-002 / FF-020 exemptions.
- **Status:** Open

### SIMPLIFICATION-004: Secondary order key on ISpecification (ThenBy)
- **Priority:** Medium
- **Category:** Abstraction contract (L3, Cardinal Rule 4)
- **Finding:** `ISpecification<TId, TAggregate>` exposes a single order key
  (`OrderByExpression` / `OrderByDescendingExpression`), so the order of rows that tie on
  that key is undefined, and stable paging over non-unique keys is impossible for consumers.
  The EF spec fuzzer worked around this by drawing unique Price/Stock seed values (PR #5).
- **Next step:** design a secondary key (`ThenBy`/`ThenByDescending`) through
  `breaking-change-pipeline`; it is an additive public interface change (L3) and must land
  in EF, Mongo and Dapper in the same PR (Cardinal Rule 4), with round-trip tests.
- **Status:** Open

### SIMPLIFICATION-005: One Testcontainers broker per NATS integration test
- **Priority:** Low
- **Category:** Test cost / simplification
- **Finding:** Every NATS broker test starts its own container: 8 in `NatsProviderEndToEndTests`
  (one per `[SkippableFact]`, through `NatsBrokerTestBase`) plus 6 in
  `NatsConnectionManagerIntegrationTests` (one per `[SkippableFact]`, a non-JetStream container
  with different options), 14 containers per run. The Connection suite is a candidate to share
  the same base only if its options can be unified.
- **Next step:** consider a per-class broker fixture with per-test stream and consumer names.
  Adopt it only if the shared container holds read-only infrastructure (K.2.3) and every test
  keeps unique stream and consumer names so no test depends on another's state (K.2.4).
- **Note (FS-NATS-CI-PULL):** the CI image pre-pull removes the concurrent-pull race but not
  the per-test container cost, so this item stays open.
- **Status:** Open

---

## Testing Items

### TESTING-COVERAGE-001: Decide the coverage policy for the persistence layer
- **Priority:** Medium
- **Category:** Test governance
- **Finding:** `.github/workflows/architecture-gates.yml` had a "≥85% line coverage" gate on
  the EF persistence tests that never ran (no `coverlet.collector` in the test project, and
  the job failed earlier on restore). First measured in PR #5: 9.1% line, 8.3% branch over
  all instrumented assemblies; 14.5% line for `Dsr.Architecture.Infrastructure.Persistence.EntityFramework`.
  CLAUDE.md "Precedence over global rules" says test requirements are the IEG tiers in
  `tests/CLAUDE.md`, not a fixed coverage percentage, so the step is now report-only.
- **Next step:** decide whether coverage stays informational, becomes a per-assembly ratchet
  (no decrease from the measured baseline), or is folded into the IEG/QGS scoring; then
  either delete the report step or wire the chosen gate.
- **Status:** Open

### TESTING-ENV-001: Docker availability for local NATS integration runs
- **Priority:** Medium
- **Category:** Test governance
- **Finding:** The NATS integration tests (`NatsConnectionManagerIntegrationTests`,
  `NatsProviderEndToEndTests`) need a Docker daemon for Testcontainers. Locally, when Docker
  is unavailable, they skip with a reason that carries this id. In CI (`CI` set) they never
  skip: a missing Docker or a failed container start fails the run. The "Run NATS Tests" step
  in `.github/workflows/ci.yml` calls `assert-tests-ran.sh --fail-on-skipped` on
  `test-results/nats.trx`, so any skipped NATS test fails CI.
- **Next step:** none required. Keep the local skip path until a Docker-free broker double
  exists; if it does, remove the local skip and close this item.
- **Status:** Open

### TESTING-OBSERVABILITY-001: OpenTelemetry span assertions in broker-crossing NATS tests
- **Priority:** Medium
- **Category:** Test governance (K.3.4)
- **Finding:** The broker-crossing NATS integration tests do not assert on emitted OpenTelemetry
  spans (K.3.4: I/O-crossing tests assert on spans). This is outside the FS-NATS-CLOSE scope.
  `NatsInfrastructureDiscoverer` emits no Activity, so spans can only be asserted on the publish,
  subscribe and settlement paths. This item makes no claim of end-to-end consume-loop coverage
  (see `UNIFICATION-003`).
- **Next step:** add an `ActivityListener` assertion to the publish, subscribe and settlement
  tests, or record a K.3.4 exemption for them.
- **Status:** Open

### TESTING-DETERMINISM-001: Wall-clock usages and untested production backoff schedules
- **Priority:** Medium
- **Category:** Test governance (K.2.2, K.2.14)
- **Finding:** FS-RETRY-DETERMINISM removed the wall-clock assertions from `ResilienceScenarioTests`
  and `RetryChainTests`. These usages were left out of scope:
  - `tests/Dsr.Architecture.Infrastructure.Caching.Tests/Distributed/DistributedIntegrationTests.cs:51`
    (`Timestamp_IsRecent`; needs a clock seam in the `InvalidationMessage` factories in `src/`).
  - `DateTime.UtcNow` in `tests/Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests`:
    `Outbox/OutboxLifecycleTests.cs:32,93,117`, `Integration/DataConsistencyTests.cs:36`,
    `Queries/FilterTranslationTests.cs:185`, `EdgeCases/EdgeCaseTests.cs:109,153`,
    `Infrastructure/TestEntities.cs:18,29`.
  - Fire-and-forget `Task.Run` producers in
    `tests/Dsr.Architecture.Eda.Tests/EventualConsistency/ConvergenceTests.cs:24,149`.

  The production retry/backoff policies have no deterministic schedule test:
  - Caching `src/Dsr.Architecture.Infrastructure.Caching/Resilience/RetryPolicy.cs`
    (`CalculateDelay`, line 48); `Caching.Tests` `Resilience/ResilienceTests.cs` asserts attempt counts only.
  - Mongo `src/Dsr.Architecture.Infrastructure.Persistence.Mongo/Resilience/MongoResiliencePolicy.cs`
    (`CreateRetryPolicy`, line 27); `Mongo.Tests` `Resilience/ResiliencePolicyTests.cs` asserts attempt counts only.
  - Kafka consumer `RetryBackoff` wait in
    `src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/Consumers/KafkaConsumerHost.cs:356` (untested).

  The EDA `DefaultConsumerRetryPolicy` is already covered by
  `DefaultConsumerRetryPolicyTests.Backoff_Is_Exponential_And_Capped`.
- **Next step:** add a clock or delay seam to the items above and assert the exact schedule and
  timestamps; add deterministic schedule tests for the three production policies.
- **Status:** Open

### TESTING-GOVERNANCE-001: FF-T09 and FF-T10 are report-only and enforce nothing
- **Priority:** High
- **Category:** Test governance (K.2.2)
- **Finding:** `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/TestingGovernanceFitnessTests.cs:23`
  sets `ReportOnly = true`, so FF-T09 and FF-T10 only print findings. `Thread.Sleep` and
  `DateTime.Now` in tests never fail a build, which is how the wall-clock assertions in
  `ResilienceScenarioTests` reached `main`.
- **Next step:** fix or baseline the existing findings, then set `ReportOnly = false`.
- **Status:** Open

### TESTING-GOVERNANCE-002: Swallowing catch blocks in FailureInjectorTests
- **Priority:** Medium
- **Category:** Test governance (K.2.8)
- **Finding:** `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FailureInjection/FailureInjectionTests.cs`
  has two empty `catch { }` blocks in `FailureInjectorTests`, at lines 119 and 122. They swallow any
  exception, so the tests cannot tell an injected failure from an unrelated one. The FS-RETRY-DETERMINISM
  criterion 10 closure scan covers only `FailureInjector.cs`, so it does not see them.
- **Next step:** assert the expected exception type (for example `Assert.ThrowsAsync`) instead of swallowing.
- **Status:** Open

### TESTING-BUILD-001: EF.Tests does not build in CI strict form
- **Priority:** Medium
- **Category:** Test governance / build
- **Finding:** `dotnet build tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests -c Release --no-restore -p:TreatWarningsAsErrors=true`
  fails:
  - CS0618 (obsolete `IAnalyticsSpecification`, removal V15; see SIMPLIFICATION-001) at
    `Infrastructure/TestEntities.cs:133,149,155,161,166`.
  - CS0162 (unreachable code) at `FitnessFunctions/TestingGovernanceFitnessTests.cs:206`, the `Assert.Fail`
    in the `else` branch of the const `ReportOnly = true` check (line 23; see TESTING-GOVERNANCE-001).

  CI does not catch this because the project is not in `src/Dsr.Architecture.sln`.
- **Next step:** resolve the two warnings (migrate off `IAnalyticsSpecification` with SIMPLIFICATION-001;
  fix or suppress the unreachable branch with TESTING-GOVERNANCE-001), and add the project to the CI strict build.
- **Note:** FS-QGS-A put CS0618 and CS0162 into `<WarningsNotAsErrors>` in the EF.Tests csproj, so the strict
  build passes while both stay visible as warnings. The demotion also covers any future CS0618 in that project.
  Removing that entry is part of this item's next step.
- **Note:** once these warnings are fixed, add the EntityFramework tests project to
  `src/Dsr.Architecture.sln`. No `ctx.py` change is needed for that: Gate 5 discovers out-of-solution test projects
  and runs solution tests, so the project stays covered either way (PIPELINE-001, PR #21).
- **Status:** Open

### TESTING-DEPS-001: Testcontainers 4.14 migration (builder constructors and removed APIs)
- **Priority:** Medium
- **Category:** Test dependencies / build
- **Finding:** FS-QGS-A resolved the SSH.NET advisories (GHSA-mggc-4xg6-vcxf, GHSA-q939-rpr3-3284) with an exact
  direct test-only `SSH.NET` 2026.0.0 reference in the NATS, Mongo and EF test projects, because raising
  Testcontainers to 4.14 breaks the test code in five places:
  - Obsolete parameterless `NatsBuilder()` (CS0618) at
    `tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/Connection/NatsConnectionManagerIntegrationTests.cs:30`
    and `tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/Infrastructure/NatsBrokerTestBase.cs:42`.
  - Obsolete parameterless `MsSqlBuilder()` (CS0618) at
    `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/Infrastructure/SqlServerTestFixture.cs:24`;
    the fix is the builder constructor that takes the image.
  - Removed `IDockerEndpointAuthenticationConfiguration.GetDockerClientConfiguration` (CS1061) at
    `tests/Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests/Infrastructure/NatsTestEnvironment.cs:67`.
  - Removed `IWaitForContainerOS.UntilPortIsAvailable` (CS1061) at
    `tests/Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/Infrastructure/MongoTestFixture.cs:44`.
- **Next step:** migrate those call sites, raise every Testcontainers package in each test project to one 4.14.x
  version, then remove the direct SSH.NET 2026.0.0 references added by FS-QGS-A.
- **Status:** Open

### TESTING-DEPS-002: Unify Npgsql across Dapper and EF PostgreSQL
- **Priority:** High
- **Category:** Test dependencies / provider packages
- **Finding:** `src/Dsr.Architecture.Infrastructure.Persistence.Dapper` pins Npgsql 9.0.0, while
  `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.0 (EF PostgreSQL) brings Npgsql 10. One test project cannot run
  both providers on PostgreSQL. FS-REL-01a-QUARANTINE therefore puts the 2 EF-PostgreSQL translation repros
  (REL-008/009) in `Conformance.Eda.Tests` instead of `Persistence.Conformance.Tests` (its `constraints.npgsql`).
- **Next step:** a src change in its own FeatureSpec that unifies the Npgsql version (package-version change in
  a provider; ApiCompat and release notes as required). Once unified, the 2 EF-PostgreSQL repros move back to
  `Persistence.Conformance.Tests`, keeping their traits. Prerequisite of FS-REL-01b-CONTRACTS.
- **Update (FS-DR-04, 2026-12-03):** maintainer ruling R-DEP-3 (`docs/Reviews/2026-12-DeepReview/DECISIONS.md` §6) raises
  Dapper's declared Npgsql to 10.0.0 in FS-DR-04, so both providers are on Npgsql 10. What remains is moving the 2
  EF-PostgreSQL repros (REL-008/009) back to `Persistence.Conformance.Tests`.
- **Status:** Open

### TESTING-DEPS-003: Extend Central Package Management to tests/
- **Priority:** Medium
- **Category:** Test dependencies / build
- **Finding:** FS-DR-04 (run feat-773c58f6a946) scopes Central Package Management to `src/` (`src/Directory.Packages.props`,
  Macro Plan option S1). Test projects keep their own `Version` attributes, so a test-only pin can drift from the
  version `src/` declares. Step 2 of that run hit this: raising the central floors made `Application.Tests`
  (FluentValidation 12.1.1, M.E.Logging.Abstractions 10.0.3) and `Persistence.Mongo.Tests` (M.E.Options 10.0.3) fail
  restore with NU1605. FS-DR-04 removes or raises those pins by hand; nothing stops new ones.
- **Next step:** a FeatureSpec that brings `tests/` (including the out-of-solution EF.Tests and Persistence.Conformance.Tests)
  under one central manifest, with dated `VersionOverride`s for the deliberate test pins (Testcontainers 4.0.0 vs 4.4.0,
  SSH.NET 2026.0.0, Pkcs 9.0.21; see TESTING-DEPS-001), and extends the FS-DR-04 `cpm` guard to `tests/`.
  Not in FS-DR-04: its Macro Plan scopes CPM to `src/`.
- **Status:** Open

### TESTING-DEPS-004: ProviderDependencyFidelityTests assumes every declared package is listed in deps.json
- **Priority:** High (must be resolved before any SDK upgrade)
- **Category:** Test dependencies / toolchain
- **Finding:** `ProviderDependencyFidelityTests` (FS-DR-04; EF.Tests, Mongo.Tests, Persistence.Conformance.Tests) compares each
  provider's declared package versions with the `package` libraries in the test host's `deps.json`. Under SDK package
  pruning, packages supplied by a shared framework may be omitted from `deps.json`. Persistence.Conformance.Tests runs on
  `Microsoft.NETCore.App` + `Microsoft.AspNetCore.App` (via `Dsr.Architecture.Api`'s FrameworkReference); EF.Tests and
  Mongo.Tests run on `Microsoft.NETCore.App` only.
- **Evidence (initial hypothesis, superseded by the step 0 result below):**
  - PR #42 CI run 47172992160 (SDK 11.0.100 selected on the runner; no `global.json`): the Conformance copy failed for all
    three providers with `Microsoft.Extensions.Hosting.Abstractions` (EF, Mongo) and
    `Microsoft.Extensions.DependencyInjection.Abstractions` (Dapper) `declared 10.0.15, loaded <not loaded>`. The Mongo.Tests
    copy passed in the same job.
  - Locally on SDK 10.0.103 (2026-12-03, throwaway worktree): pruning is already on by default for net10.0
    (`RestoreEnablePackagePruning=true`). Building Persistence.Conformance.Tests with pruning default, forced on and forced off
    gives the same `deps.json` (83 package libraries), with both packages at 10.0.15. The SDK 10.0.103 pruning data
    (`Microsoft.AspNetCore.App.Ref/10.0.3/data/PackageOverrides.txt`) lists them at 10.0.0, so 10.0.15 is above it and not
    pruned. Whether SDK 11.0.100's net10.0 pruning data covers 10.0.15 was not verified (SDK 11 not installed, by maintainer
    decision).
- **Step 0 result (2026-12-03, SDKs 10.0.103 / 10.0.404 / 11.0.100, throwaway worktree, Persistence.Conformance.Tests):**
  - SDK 11.0.100 and SDK 10.0.404 produce the same `deps.json` (74 package libraries); SDK 10.0.103 produces 83. The nine
    missing on 10.0.404/11.0.100 are Microsoft.Extensions.{Configuration.Abstractions, DependencyInjection,
    DependencyInjection.Abstractions, Diagnostics.Abstractions, FileProviders.Abstractions, Hosting.Abstractions,
    Logging.Abstractions, Options, Primitives}/10.0.15 — all supplied by `Microsoft.AspNetCore.App`.
  - **Not package pruning:** on 10.0.404 with `RestoreEnablePackagePruning=false`, `project.assets.json` still contains
    the packages (restore keeps them), yet `deps.json` still omits them (74). The cause is build-time conflict resolution
    between the package and the shared framework: SDK 10.0.404 and 11.0.100 resolve `Microsoft.AspNetCore.App` 10.0.15
    (equal to the packages, so the framework copy wins and the package is dropped from `deps.json`); SDK 10.0.103 uses
    targeting pack 10.0.3 (lower, so the package wins and stays).
  - `dotnet test --filter ProviderDependencyFidelityTests` on SDK 10.0.404 fails all three providers exactly as in PR #42 CI
    run 47172992160. Any pin to 10.0.404 or SDK 11 makes this test fail until it is fixed.
- **Confirmed cause (maintainer, 2026-12-03):** build-time conflict resolution against `Microsoft.AspNetCore.App` 10.0.15,
  not package pruning (evidence: `RestoreEnablePackagePruning=false` keeps the packages in `project.assets.json` while
  `deps.json` still omits them).
- **Next step (fix):** for an assembly resolved from a shared framework, assert loaded version >= declared and framework origin;
  keep the exact match otherwise; add failing cases (a lower version, a package-resolved mismatch).
  Toolchain pinned by FS-DR-04-FIX2 (`global.json`, SDK 10.0.103) meanwhile.
- **Resolution (FS-DR-04-FIX3, PR #42, 2026-12-03):** the fidelity rule in all three `DeclaredProviderDependencies.cs` copies is
  framework-aware: an assembly is framework-resolved only if its loaded location (TPA, checked against `Assembly.Location`)
  is inside a shared framework directory detected from the runtime (`APP_CONTEXT_DEPS_FILES`, cross-checked with CoreLib);
  then loaded informational version >= declared. Otherwise the deps.json package version must equal the declared one exactly;
  not loaded fails. Rule tests with must-fail cases (lower framework version, differing package version, not loaded, sibling
  path prefix) run in the required jobs. The three fidelity tests pass on SDK 10.0.404 and 10.0.103. Observed: on 10.0.103 the
  Conformance host also loads the four declared Microsoft.Extensions.* assemblies from `Microsoft.AspNetCore.App` 10.0.15
  (runtime conflict resolution), so the old deps.json-based check passed there without checking what was loaded.
- **Status:** Closed (FS-DR-04-FIX3)

### TESTING-HARNESS-003: Three copies of DeclaredProviderDependencies.cs
- **Priority:** Low
- **Category:** Test harness
- **Finding:** FS-DR-04 added `Infrastructure/DeclaredProviderDependencies.cs` to EF.Tests, Mongo.Tests and
  Persistence.Conformance.Tests (identical logic, duplicated per tests/CLAUDE.md K.7); FS-DR-04-FIX3 changes all three
  (framework-aware fidelity rule, TESTING-DEPS-004). Three copies must now be kept in step by hand.
- **Next step:** consolidate into one shared test helper (e.g. a linked source file or a small test-support project). Not in
  FS-DR-04-FIX3 (maintainer, 2026-12-03).
- **Status:** Open

### TESTING-GOVERNANCE-003: FF-T01 scans by folder path, not by type role
- **Priority:** Low
- **Category:** Test governance (K.2.3)
- **Finding:** FF-T01 (`tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/TestingGovernancePhase4Tests.cs:55`)
  only scans files under `Infrastructure/` folders (line 75). A public helper type moved out of such a folder
  escapes the rule. PR #19 moved `ConsoleCaptureCollection` from `tests/Dsr.Qgs.Tests/Infrastructure/` to
  `tests/Dsr.Qgs.Tests/Cli/` for that reason: xUnit 2.9.2 reads `[CollectionDefinition]` only from public
  (exported) types, so the rule's own remedy (`internal`) would have silently dropped `DisableParallelization`.
- **Next step:** consider an explicit `[CollectionDefinition]` exemption, like the existing `IAsyncLifetime` one
  (line 71), and decide whether the rule should detect helper types by role rather than by folder.
- **Update (FS-REL-01c-QUARANTINE-REVIEW, 2026-12-02):** the `[CollectionDefinition]` exemption now exists (a public type
  whose preceding non-blank line starts with `[CollectionDefinition`), added for
  `tests/Dsr.Architecture.Conformance.Core.Tests/Infrastructure/ConsoleCaptureCollection.cs`. The by-role question stays open.
- **Status:** Open

### TESTING-GOVERNANCE-004: FF-T07 flags `using static` directives as static mutable fields
- **Priority:** Medium
- **Category:** Test governance (K.2.6)
- **Finding:** FF-T07 ("No static mutable fields in test classes",
  `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/TestingGovernancePhase4Tests.cs`)
  matches any line containing `static` without `readonly`/`const`, so a `using static <Type>;` directive is reported as a
  violation. Found in FS-REL-01c-QUARANTINE-REVIEW (2026-12-02): four `using static ...ApplicationPipelineHarness;`
  directives were flagged. That PR replaced them with qualified calls and did not change FF-T07 (maintainer decision).
- **Next step:** fix the pattern so `using static` directives are not matched, and add a self-test with a `using static`
  line that must not be flagged (plus one real static mutable field that must still be flagged).
- **Status:** Done (PR #40). FF-T07's line heuristic is extracted into
  `IsStaticMutableFieldLine`, excludes `using static` and `global using static` directives, and has three self-test
  cases (two directives not flagged, one static mutable field flagged).

### TESTING-GOVERNANCE-005: Every fitness function runs in a required CI job
- **Priority:** High
- **Category:** Test governance / CI
- **Finding:** corrected 2026-12-02 against measured facts (section R.4). The first version of this entry said the EF
  fitness functions run only by hand. That was wrong: `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests`
  is outside `src/Dsr.Architecture.sln`, but the required 'Unit Tests' job already restores it and runs the whole project
  ("Run EF Tests (Unit + FitnessFunction)"), and `architecture-gates.yml` runs it again. The Application and NATS fitness
  functions also run in required jobs. The real gaps were that no document listed every fitness function and where it runs,
  and nothing failed when the number of executed fitness functions fell (a deleted, renamed or filtered-out test passed
  unnoticed). In FS-REL-01c-QUARANTINE-REVIEW (2026-12-02), five public test-infrastructure types and four FF-T07 hits
  reached the end of implementation unnoticed because the step testers had not run the fitness functions. Related root
  cause: `docs/Refactors/Reliability/RootCauses.md` H4.
- **Resolution:** `docs/Claude/FitnessFunctionInventory.md` lists all 113 fitness-function tests and the script checks with
  their job, step and required status. `.github/scripts/fitness-function-floor.txt` holds the floor. The required 'Unit Tests'
  job runs `Category=FitnessFunction&KnownDefect!~REL-` on the three projects and fails below the floor
  (`.github/scripts/assert-tests-ran.sh --min`), and the required 'Governance docs check' job runs
  `.github/scripts/check-fitness-floor.py` so the floor cannot drop without a matching inventory change. The 11 required
  check names are unchanged.
- **Related process note (maintainer, 2026-12-02; no `.claude/` change yet):** in the governed pipeline, step testers should
  run the fitness functions whenever a step adds or changes test files, not only at Gate 5.
- **Status:** Done (PR #40)

### TESTING-GOVERNANCE-006: The fitness-function floor check skips when the base branch cannot be resolved
- **Priority:** High (land before FS-REL-RELEASE-GATE merges; maintainer, 2026-12-02)
- **Category:** Test governance / CI
- **Finding:** Gate 4 audit of FS-TESTING-GOVERNANCE-005 (PR #40, failure-mode-validator PROPOSE).
  `.github/scripts/check-fitness-floor.py` `read_base` returns None on any `git show` failure, so a base ref that cannot
  be resolved is treated like a base without the floor file: the non-decreasing check prints a skip and exits 0 (fail open).
  On pull requests the preceding `git fetch` limits the exposure, but the script itself does not distinguish the two cases.
- **Next step:** fail closed. Verify the base ref first (e.g. `git rev-parse --verify <ref>^{commit}`) and exit non-zero
  when it does not resolve. Skipping stays allowed only when the ref resolves and the floor file is absent there (bootstrap).
  Add self-test cases for both: unresolvable ref fails, resolvable ref without the floor file skips.
- **Status:** Done (FS-REL-RELEASE-GATE, PR pending). `check-fitness-floor.py` now fails closed on an unresolvable base ref
  and on an invalid base floor; skipping remains only when the ref resolves and the floor file is absent there. Fixture
  cases: `.github/scripts/fixtures/fitness-floor/cases.json`.

### TESTING-GOVERNANCE-007: Fitness functions run twice in the 'Unit Tests' job
- **Priority:** Low (CI time only)
- **Category:** CI efficiency
- **Finding:** Gate 4 audit of FS-TESTING-GOVERNANCE-005 (PR #40, system-simplifier PROPOSE). The EF and Application
  fitness functions run in the full-project steps of 'Unit Tests' and again in the "Fitness function count guard (floor)"
  step, and a third time in the non-required 'Architectural Fitness Functions' job. Accepted in that run's Macro Plan
  (Option A) for simplicity; the cost is CI time, not correctness.
- **Next step:** optionally count from the TRX files of the existing full-run steps instead of re-running. Trade-off: the
  guard then depends on those steps' filters staying a superset of `Category=FitnessFunction&KnownDefect!~REL-`.
- **Status:** Open

### TESTING-GOVERNANCE-008: FF-T07's `using static` exclusion is anchored at the start of the line only
- **Priority:** Low
- **Category:** Test governance (K.2.6)
- **Finding:** Gate 4 audit of FS-TESTING-GOVERNANCE-005 (PR #40, advisory). `IsStaticMutableFieldLine` in
  `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/TestingGovernancePhase4Tests.cs`
  excludes a trimmed line matching `^(global\s+)?using\s+static\s+[^;]+;`. A contrived line that puts a static mutable field
  after a `using static` directive on the same line (`using static X; static int _y;`) would be excluded. No such line
  exists in the repository.
- **Next step:** exclude only lines that consist entirely of the directive (anchor the pattern at the end as well), and add
  a self-test case for the combined line.
- **Status:** Open

### TESTING-HARNESS-001: Dsr.Qgs Program writes straight to Console
- **Priority:** Low
- **Category:** Test harness
- **Finding:** `tools/Dsr.Qgs/Program.cs` writes to `Console.Out` / `Console.Error` directly, so
  `tests/Dsr.Qgs.Tests/Cli/BaselineUpdateCommandTests.cs` redirects the process-wide console and needs the
  non-parallel `ConsoleCaptureCollection` (`tests/Dsr.Qgs.Tests/Cli/ConsoleCaptureCollection.cs`).
- **Next step:** make Program take `TextWriter` for stdout and stderr, then delete `ConsoleCaptureCollection`
  and the `[Collection]` attribute on its consumers.
- **Status:** Open

### TESTING-DETERMINISM-002: Existing FF-T10 violations (wall-clock time in test code)
- **Priority:** Medium
- **Category:** Test governance (K.2.2)
- **Finding:** FF-T10 reports 13 violations but does not fail the job (`ReportOnly = true`, see
  TESTING-GOVERNANCE-001). As reported by Architecture Gates run 46466379665 (2026-11-30), paths under `tests/`:
  - `Dsr.Architecture.Eda.Tests/OutcomeIdempotencyStoreTests.cs:62`
  - `Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/EdgeCases/EdgeCaseTests.cs:109,153`
  - `Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/Queries/FilterTranslationTests.cs:185`
  - `Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/Infrastructure/TestEntities.cs:18,29`
  - `Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/Infrastructure/MongoTestFixture.cs:121`
  - `Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/Outbox/OutboxLifecycleTests.cs:32,93,117`
  - `Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests/Integration/DataConsistencyTests.cs:36,174`
    (line 174 is an assertion message string, a likely false positive of the scan)
  - `Dsr.Architecture.Infrastructure.Caching.Tests/Distributed/DistributedIntegrationTests.cs:51`

  TESTING-DETERMINISM-001 already covers 10 of these; the new ones are `OutcomeIdempotencyStoreTests.cs:62`,
  `MongoTestFixture.cs:121` and `DataConsistencyTests.cs:174`.
- **Next step:** fix them with TESTING-DETERMINISM-001 (inject `TimeProvider`, `FakeTimeProvider` in tests), or
  baseline them, so that TESTING-GOVERNANCE-001 can set `ReportOnly = false`.
- **Status:** Open

### TESTING-HARNESS-002: Duplicated Eda/Kafka harness copies
- **Priority:** Medium
- **Category:** Test harness
- **Finding:** FS-REL-01a-QUARANTINE left two copies of the same harness code:
  `tests/Dsr.Architecture.Conformance.Eda.Tests/Infrastructure/EdaHarness.cs` and
  `tests/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests/Infrastructure/KafkaHarness.cs` both define
  `HarnessEventContextAccessor` (REL-036 workaround), `Probe` and the logger sink, and `EdaContainers.cs` /
  `KafkaContainers.cs` both define a PostgreSQL fixture with `NewDatabase`. Test projects may not reference each
  other (tests/CLAUDE.md K.7), so the copies drift independently. Raised by the FS-REL-01a Gate 4 auditor.
- **Next step:** consolidate them in FS-REL-01b-CONTRACTS, where the per-provider contract fixtures replace the
  harness copies (ResidualRisks.md §5.2 already names FS-REL-01b-CONTRACTS as the remover).
- **Status:** Open

### GOVDOCS-005: ResidualRisks.md §5.2 table formatting
- **Priority:** Low
- **Category:** Governance docs (cosmetic)
- **Finding:** in `docs/Refactors/Reliability/ResidualRisks.md` §5.2, the "K.2.4/K.2.6 static `Probe.Handled`,
  `Probe.FailFirst` (Eda)" row nests code spans (`` `EdaHarness.cs:41-42 (`static readonly`)` ``), which renders
  broken, and its site column uses a different style from the other rows (path plus line numbers inside one span).
  Raised by the FS-REL-01a Gate 4 auditor.
- **Next step:** L0 edit: split the span and align the row with the others. No content change.
- **Status:** Open

### TESTING-CI-001: Remove the redundant 'Pre-pull NATS test image' step
- **Priority:** Low
- **Category:** CI (test environment)
- **Finding:** since FS-REL-01a-CI-FIX, the 'Pre-pull Testcontainers images' step in 'Integration Tests (Testcontainers)'
  (`.github/scripts/container-images.py --pull`) already pulls `nats:2.9.25` (resolved from `NatsTestImage.Reference`). The older
  'Pre-pull NATS test image' step in `.github/workflows/ci.yml` pulls it again. Raised by the FS-REL-01a-CI-FIX Gate 4 auditor
  (system-simplifier); proven unnecessary by PR #29 run 46593729319, where the new step pulled all 9 images first.
- **Next step:** delete the old step. Its semver-form check of the NATS reference is the only thing lost; keep it if wanted by
  moving it into `container-images.py` validation for that reference. Step-only change, no job rename.
- **Status:** Open

### TESTING-CI-002: Pre-pull the Testcontainers Ryuk image
- **Priority:** Medium
- **Category:** CI (test environment)
- **Finding:** Testcontainers starts its resource reaper (Ryuk, `testcontainers/ryuk`) before the first container. Its image is
  not referenced by any fixture, so `container-images.py` neither pulls it nor guards it, and a registry hiccup on that pull fails
  the first Docker-dependent step for an environment reason. Raised by the FS-REL-01a-CI-FIX Gate 4 auditor (failure-mode-validator).
- **Next step:** read the Ryuk image reference that the pinned Testcontainers version (4.4.0 / 4.0.0) uses and add it to the
  pre-pull list (a declared extra in `container-images.py`, covered by its self-test), in both the Integration job and
  known-defects.yml.
- **Status:** Open

### TESTING-CI-003: Secondary "has no quarantined test" message after a controls-gate failure
- **Priority:** Low
- **Category:** CI (known-defects diagnostics)
- **Finding:** when a project's controls gate fails in `.github/workflows/known-defects.yml`, its repros are skipped, and the later
  'Assert known-defects verdict' step can also report "REPRODUCES … has no quarantined test" for that project's REL entries. The
  job still fails correctly with "environment broken: quarantined failures are not evidence", but the secondary message points the
  reader at the register instead of the environment. Raised by the FS-REL-01a-CI-FIX Gate 4 auditor.
- **Next step:** have the verdict suppress the missing-test finding for projects whose controls gate failed (e.g. a marker file
  written by the loop), with a matching case in `test-assert-known-defects.sh`.
- **Status:** Open

### TESTING-CI-004: Testcontainers start-up failures in the Persistence Conformance suite
- **Priority:** Low (conditional)
- **Category:** CI (test environment)
- **Finding:** during FS-REL-01c-QUARANTINE-REVIEW step 2 (2026-12-02, local run, no image pre-pull), 1 of 4 runs of the
  Persistence.Conformance required suite had 5 failures in a Testcontainers wait strategy while a container started; the other
  3 runs were 149/149. The failing test names were not captured. Not fixed in that run (maintainer decision).
  Second occurrence, same day (step 2 re-run, local): 1 of 3 runs had 5 failures, all
  `MongoReproTests.Mongo_Criteria_ReturnCorrectRows` cases, each with `Docker.DotNet.DockerApiException` (Conflict:
  "container … is not running"); the other 2 runs were 150/150. Both occurrences were the first run after a rebuild. The
  captured case is the Mongo container, not PostgreSQL or SQL Server.
- **Maintainer instruction:** if the failures appear in CI, pre-pull the PostgreSQL and SQL Server images in the Integration
  job, as FS-NATS-CI-PULL did for NATS.
- **Already in place (verified 2026-12-02):** the 'Pre-pull Testcontainers images' step of 'Integration Tests (Testcontainers)'
  (`.github/scripts/container-images.py --pull`, since FS-REL-01a-CI-FIX) already pulls `postgres:16.4-alpine`, both
  `mcr.microsoft.com/mssql/server` references and `mongo:7.0.14` before any test runs. If the failures still appear in CI, the cause is container
  readiness, not the pull: capture the failing test names and the wait-strategy timeout first, then decide.
- **Status:** Open (watch CI)

### BUILD-DEPS-002: Toolchain vulnerability audit (SDK-bundled packages)
- **Priority:** High
- **Category:** Build / supply chain
- **Finding:** FS-QGS-A's package audit (NuGet audit on restore, NU1902/NU1903) covers PackageReferences of the solution and
  test projects. Packages the SDK brings implicitly are not covered as a toolchain decision: SDK 10.0.103 makes the
  file-based release tool `.github/scripts/release/ApiDump.cs` restore `Microsoft.DotNet.ILCompiler` 10.0.3, which has a
  high-severity advisory (GHSA-p3jp-9v83-76w9). It surfaced only as an NU1903 line that broke the release preflight's stdout
  parsing (PR #42 CI run 47184904883), not through any audit. FS-DR-04-FIX3 moves the pin to SDK 10.0.404 (ILCompiler 10.0.15,
  no NU190x on a fresh restore).
- **Next step:** a CI check that audits the pinned SDK's implicit packages (ILCompiler, targeting/runtime packs, file-based
  tool restores) on every `global.json` change and on a schedule, failing on NU1902/NU1903 or known advisories.
- **Status:** Open

### PLATFORM-NET11: Evaluate .NET 11 after 2.0
- **Priority:** Medium
- **Category:** Platform (proposal only)
- **Finding:** Runners preinstall SDK 11.0.100; the repo pins SDK 10.0.404 (FS-DR-04-FIX3) and targets net10.0 (LTS).
- **Next step:** after 2.0 (or after the critical recovery work), decide via ADR, as two separate decisions:
  1. Build toolchain -> SDK 11. Prerequisite: TESTING-DEPS-004 resolved. A `global.json` change only.
  2. Target frameworks -> stay `net10.0` (LTS) or multi-target `net10.0;net11.0`. Not single-target `net11.0` unless the ADR
     shows no consumer on .NET 10 is affected.
- **Status:** Open (maintainer, 2026-12-03)

### BUILD-DEPS-001: Pin the floating `Microsoft.Extensions.DependencyInjection.Abstractions` 10.0.* references
- **Priority:** Low
- **Category:** Build (dependency hygiene; proposal only)
- **Finding:** FS-REL-02a-PERSISTENCE pinned `Persistence.Abstractions` to `Microsoft.Extensions.DependencyInjection.Abstractions` 10.0.3
  (as Application and Dapper already do). Five other `src/` projects still reference it as the floating `10.0.*`: Observability,
  Infrastructure.EDA, Infrastructure.EDA.Abstractions, Infrastructure.EDA.Providers.Kafka and Infrastructure.EDA.Providers.NATS.
  A floating version makes restores non-reproducible and lets one package family resolve a different patch than the rest.
  The packages were not touched in 02a (outside its scope).
- **Next step:** replace `10.0.*` with the exact `10.0.3` in those project files, in a spec that owns them (the EDA family belongs to
  FS-REL-02d-EDA; Observability needs its own L0/L1 change). Build with `--no-restore` per CLAUDE.md. No public-surface change.
- **Status:** Open

### TESTING-SNIPPETS-001: Compile the migration snippets inside `[Obsolete]` messages
- **Priority:** Low
- **Category:** Testing (README-snippet mechanism)
- **Finding:** the README-snippet mechanism (`tests/Dsr.Architecture.Persistence.Conformance.Tests/ReadmeSnippets/README.md`) compiles and executes
  the marked registration snippets of the package READMEs. The migration snippets inside the five EF `[Obsolete]` messages
  (`AddEfPersistence<TContext>(o => …).AddRepository<TId, TAggregate>()` and the others) are only checked word for word against the
  release notes and `DEPRECATIONS.md`; nothing compiles them, so a rename could leave a stale migration hint that still matches the docs.
  Requested by the maintainer in FS-REL-02a-PERSISTENCE.
- **Next step:** extend the README-snippet mechanism, or the step-5 reflection test (`ObsoleteMessageReleaseNotesTests.cs`), so that
  migration snippets inside `[Obsolete]` messages are compiled too (extract the code between `Use ` and `; see the 2.0 release notes`,
  compile it with the canonical sample set).
- **Status:** Open

### TESTING-OBSOLETE-001: "Removed in 3.0." in the five EF `[Obsolete]` messages
- **Priority:** Low
- **Category:** Deprecation pipeline (message completeness)
- **Finding:** the five EF `[Obsolete]` messages end with "see the 2.0 release notes." and do not state the removal version (3.0), which is recorded only in `DEPRECATIONS.md` and the release notes.
- **Next step:** append "Removed in 3.0." to the five messages, and update the copies in `docs/Releases/2.0/RELEASE-NOTES.md` and `DEPRECATIONS.md` in the same change
  (`ObsoleteMessageReleaseNotesTests` asserts they match word for word).
- **Status:** Open

### TESTING-TRAITS-001: Category traits on the new composition test classes
- **Priority:** Low
- **Category:** Testing (trait hygiene)
- **Finding:** `EfPersistenceCompositionTests`, `MongoPersistenceCompositionTests`, `DapperPersistenceCompositionTests` and `ObsoleteMessageReleaseNotesTests`
  carry no `Category` trait (`RepositoryRegistrationTests` and `ReadmeSnippetTests` have one), so trait-filtered gates (e.g. `Category=Conformance`) do not select them.
- **Next step:** add the `Category` trait to those classes, matching `RepositoryRegistrationTests`, and confirm the gate filters select them.
- **Status:** Open

---

## Unification Items

### UNIFICATION-001: MongoDB SaveChangesAsync Semantic Mismatch
- **Priority:** Critical (bug-class divergence)
- **Category:** Contract violation
- **Current state:** `SaveChangesAsync` in MongoDB provider does not
  actually commit under transactional load, unlike EF Core
- **Impact:** Data-loss risk for teams switching from EF to Mongo
- **Proposal:** Fix MongoDB UoW to match EF semantics. Requires major
  bump on `Persistence.Mongo`.
- **Target:** Next major version
- **Status:** Pending

### UNIFICATION-002: Resilience Strategy Divergence
- **Priority:** High
- **Category:** Incidental divergence
- **Current state:** EF has circuit breaker, Mongo has Polly, Dapper has nothing
- **Proposal:** Converge on `IRepositoryResiliencePolicy` abstraction.
  Each provider implements it. Conformance test suite covers all three.
- **Target:** Next minor after abstraction is designed
- **Status:** Pending

### UNIFICATION-003: Joint NATS/Kafka Task.Run runner launch
- **Priority:** Low
- **Category:** Incidental divergence
- **Current state:** Three subscription hosts launch their background loop with `Task.Run`:
  `NatsCoreSubscriptionHost.cs:102`, `JetStreamSubscriptionHost.cs:101` and
  `KafkaConsumerHost.cs:106`. Each hand-rolls its own start, cancel and drain handling.
- **Coverage gap:** The JetStream background consume loop (`RunAsync` launched at
  `JetStreamSubscriptionHost.cs:101`) is NOT covered end to end by the NATS suite. The suite
  drives settlement (ack, nak, term) through `ProcessMessageAsync` only. Nothing in the suite
  proves that the runner fetches and dispatches messages from a live consumer.
- **Proposal:** Decide on one runner launch pattern for NATS and Kafka together (a
  Task.Run-free or shared approach), then add a runner-driven integration test for the
  consume loop. Needs an L2+ decision, because it touches hosts in two providers.
- **Target:** Next minor after the pattern is decided
- **Status:** Pending

---

## Correctness Items

### CORRECTNESS-001: NatsInfrastructureDiscoverer treats any NatsJSException as "not found"
- **Priority:** Medium
- **Category:** Error handling
- **Finding:** `StreamExistsAsync` (`NatsInfrastructureDiscoverer.cs:164`, catch at line 171)
  and `ConsumerExistsAsync` (line 179, catch at line 186) catch the broad `NatsJSException`
  and return `false`. A non-"not found" JetStream failure (for example an API error or a
  permissions error) is therefore reported as a missing stream or consumer. Under Assert
  mode this gives a misleading diagnosis, and under create modes it can lead to a create
  attempt against a stream that exists.
- **Next step:** narrow the catch to the JetStream "not found" error code. This changes
  exception and return semantics, so it is an L3 decision under CLAUDE.md B and goes
  through `breaking-change-pipeline`. It is deferred and is not part of the current test
  work.
- **Status:** Open

### CORRECTNESS-002: Dsr.Architecture.EventSourcing is packable but not in the solution
- **Priority:** High
- **Category:** CI coverage / release safety
- **Finding:** `Dsr.Architecture.EventSourcing` (`src/Dsr.Architecture.EventSourcing`) is
  packable but is not listed in `src/Dsr.Architecture.sln`. CI builds and tests through
  the solution, so this package is never built or tested by CI. Source: read-only
  comparison of 2026-11-28 (main b8f9318).
- **Next step:** add the project to the solution (and its tests, if any) or remove its
  packability, before the first release. Must be resolved before the first release.
- **Update (FS-DR-04-FIX, 2026-12-03):** the consumer restore check (`.github/scripts/consumer-restore.py`, required job
  'Build (All Projects)') builds EventSourcing explicitly because it is outside the solution. It does so only through a
  dated exception in its exceptions file (tracking CORRECTNESS-002, expires 2027-02-28); after that date the check fails.
  Maintainer instruction: "If FS-DR-05 is not scheduled to merge before 2027-02-28, split 'add EventSourcing to the
  solution' into its own L1 spec ahead of the expiry; the contract fixes stay in FS-DR-05."
- **Status:** Open

### CORRECTNESS-003: Domain.Specifications package dependency on EF Core and the Provider Leakage check
- **Priority:** Medium
- **Category:** Cardinal Rule 2 / CI enforcement
- **Finding:** `Dsr.Architecture.Domain.Specifications` has a package dependency on
  `Microsoft.EntityFrameworkCore` 10.0.3 (its csproj, line 33). This may violate
  Cardinal Rule 2 (CLAUDE.md C.2). It is listed as Known Architectural Debt
  "Domain.Specifications -> EF Core" (CLAUDE.md J). The `ci.yml` "Provider Leakage
  (Cardinal Rule 2)" job does not flag it: it only greps `*.cs` files for provider
  namespaces in Domain, Application and Persistence.Abstractions (not
  Domain.Specifications), and for Domain.Specifications it only prints an INFO line for
  `.cs` references (DEBT-001, "tracked, not blocking"). It never inspects
  `<PackageReference>` entries in csproj files. Source: read-only comparison of
  2026-11-28 (main b8f9318).
- **Next step:** investigate whether the package dependency is a Cardinal Rule 2
  violation beyond the quarantined debt, and why the check misses csproj-level
  references. Record only; ci.yml and csproj files are unchanged.
- **Status:** Open

---
### FS-REL-02a-EF-PROBE: EF validation probe and AddValidationMode message
- **Priority:** Medium (must land before 2.0)
- **Category:** Correctness (EF composition, build-time validation)
- **Finding:** EF repositories are registered through a factory (REL-041), so `ValidateOnBuild` does not inspect their dependencies: a missing
  `AddCompiledQueriesPersistence()` (missing `ICompiledSpecificationExecutor`) fails when the repository is resolved, not at build time. The EF
  missing-executor test therefore accepts build-or-resolve. Separately, `AddValidationMode<TContext>()` throws `InvalidOperationException` when
  `PersistenceFeatureFlags` is absent or registered as a factory or type (it reads the instance descriptor, REL-010), and that message is misleading for those cases.
  Found at Gate 4 of FS-REL-02a-PERSISTENCE.
- **Next step:** two parts.
  - (a) One closed scoped internal validation probe per EF repository registration, whose constructor takes the repository's dependencies, so
    `ValidateOnBuild` checks them again (same pattern as the ADR-REL-013 Application probes); then tighten the EF missing-executor test to build time.
  - (b) Change the `AddValidationMode` exception message to exactly: "AddValidationMode<TContext>() requires PersistenceFeatureFlags registered as an instance before it is called; call AddCompiledQueriesPersistence() first. A factory or type registration cannot be read at registration time." with a test per case (none registered; factory registered; type registered).
  - (c) Amended 2026-12-02 (maintainer, deep review 2026-12, `docs/Reviews/2026-12-DeepReview/DECISIONS.md` task 3; GAP-413, EXECUTED):
    `AddEfPersistence(...).AddRepository<,>()` without `AddCompiledQueriesPersistence()` builds under `ValidateOnBuild` and fails on
    first resolve with `InvalidOperationException: No service for type ICompiledSpecificationExecutor` (factory lambdas at
    `EfPersistenceBuilder.cs:111,129`). Required: the omission fails at startup (build time or host start, before the first request) with
    an actionable message that names `AddCompiledQueriesPersistence()`. Either the part (a) probe does it, with the message, or the builder
    registers the default executor with `TryAdd` so the call is no longer mandatory; the spec chooses one and records it. Tests: the
    omission case (fails at startup with that message) and the positive control (`AddCompiledQueriesPersistence()` present: builds,
    resolves, starts). Evidence: `docs/Reviews/2026-12-DeepReview/annex/area-reports/R4-range.md` (GAP-413).
- **Status:** Open

## Governance Docs Items

### GOVDOCS-001: CLAUDE.md names the audit docs as a range, not a path
- **Priority:** Low
- **Category:** Governance docs consistency
- **Finding:** `CLAUDE.md` (Commands & Repository Gotchas) writes the audit docs as the
  backticked range `docs/Wiki/01-11`. No such path exists; the chapters are separate files
  under `docs/Wiki/`. The governance-docs check (`repo-paths`, FS-CLOSE-HYGIENE) reports it
  and it is listed in `.github/scripts/governance-docs-exceptions.txt`.
- **Next step:** reword the line without a backticked non-path (for example `docs/Wiki/`,
  chapters 01-11), then delete the exception line. Not changed here because FS-CLOSE-HYGIENE
  excludes CLAUDE.md.
- **Status:** Open

### GOVDOCS-002: The Governance docs check does not run on governance-doc-only PRs
- **Priority:** High
- **Category:** Governance docs consistency
- **Finding:** the `on.pull_request.paths` filter in `.github/workflows/ci.yml` leaves out
  `.claude/**`, `CLAUDE.md` and `tests/CLAUDE.md`. A pull request that changes only those
  governance documents does not start the Governance docs check, so the drift it is meant to
  catch can merge unchecked.
- **Next step:** add `.claude/**`, `CLAUDE.md` and `tests/CLAUDE.md` to the `paths` filter (and
  to the `push` filter if one exists), then confirm the check job runs on a docs-only PR.
- **Status:** Closed (FS-CI-REQUIRED, PR #16)

### GOVDOCS-003: The interim-failure rule is repeated in six governance documents
- **Priority:** Low
- **Category:** Governance docs consistency
- **Finding:** the rule for expected interim failures between pipeline steps is stated in six
  documents, which can drift apart.
- **Next step:** make `.claude/orchestration/pipeline.md` Stage 3 the single normative text and
  have the other five documents reference it instead of restating it.
- **Status:** Open

### GOVDOCS-004: The implementation row in the orchestrator SKILL.md is one very long cell
- **Priority:** Low
- **Category:** Governance docs readability
- **Finding:** the implementation row of the stage table in
  `.claude/skills/multi-agent-governed-execution/SKILL.md` is a single very long table cell,
  which is hard to read and to review.
- **Next step:** split the cell into a short row plus a list or sub-section below the table.
- **Status:** Open

---

## Release Tooling Items

### RELEASE-GATE-002: The release preflight must fail on any unknown Severity or Status value
- **Priority:** High (before any `release/*` tag; maintainer, 2026-12-02)
- **Category:** Release safety (CLAUDE.md §R.7)
- **Finding:** FS-REL-RELEASE-GATE Gate 4 audit (failure-mode-validator PROPOSE). `.github/scripts/release/register.py` blocks
  a package only when Severity is exactly `CRITICAL` and Status contains the token `REPRODUCES`. A typo or a new free-text
  value in either cell of `docs/Refactors/Reliability/DefectRegister.md` (for example `CRITCAL`, or `CRITICAL (data loss)`)
  silently does not block, so the gate fails open. All 73 current Severity cells are exact values.
- **Next step:** validate Severity against a fixed set (CRITICAL, HIGH, MEDIUM, LOW) and Status against a fixed set of
  tokens and documented combinations; any other value is a tool error (exit 1, never releasable). Add self-test cases for
  a misspelled Severity and an unknown Status token. When this merges, remove the interim manual-check sentence from
  CLAUDE.md §R.7 in the same PR.
- **Status:** Open

### RELEASE-GATE-003: One parser for the Defect Register summary table
- **Priority:** Low
- **Category:** Simplification (§H)
- **Finding:** FS-REL-RELEASE-GATE Gate 4 audit (system-simplifier PROPOSE). The summary table is read by two independent
  parsers, `.github/scripts/assert-known-defects.sh` (bash) and `.github/scripts/release/register.py` (Python). Both locate
  columns by header name and fail closed, but a format change has to be made twice.
- **Next step:** after recovery, have the known-defects assertion use the Python parser (or a shared one), keeping its
  self-test cases.
- **Status:** Open

### RELEASE-001: ApiDump does not compare nullability of base types and interface implementations
- **Priority:** Medium
- **Category:** Release preflight (public surface comparison)
- **Finding:** `.github/scripts/release/ApiDump.cs` annotates members, parameters, return types,
  fields, events and generic parameters with nullability markers, but it does not annotate the
  base type or the implemented interfaces of a type. A change such as `Base<string>` to
  `Base<string?>`, or `IFoo<string>` to `IFoo<string?>`, is therefore not reported as a
  conflict. This is a known limitation that the release plan must take into account.
- **Next step:** decide whether to add markers for base types and interface implementations
  (a dump format version bump), or to keep the limitation documented in the release plan.
- **Status:** Open

### ADR-012-REV: Revise ADR-REL-012's 1.x deprecation and version plan
- **Priority:** High
- **Category:** Release planning (recovery, ADR-REL-012)
- **Finding:** ADR-REL-012 recommends deprecating Mongo 1.0.x because of REL-001, but REL-001 and REL-007 do not
  reproduce on published Mongo 1.0.7 (EXECUTED 2026-11-30, DefectRegister; harness snapshot `b7cd399`).
  1.0.7 has no `AddUnifiedMongoPersistence`.
- **Inputs for the revision:**
  - (a) List every `Dsr.*` package ID published on nuget.org by this account against the packages present in the
    repository, flagging orphans in both directions (published but no longer in the repo, e.g.
    `Dsr.Architecture.Infrastructure.Persistence` 1.0.8; in the repo but never published).
  - (b) Mongo 1.0.7 is a different design (`MongoRepository<T>`, `MongoEntity`, `IPersistenceSettings`) that depends on
    `Dsr.Architecture.Infrastructure.Persistence` 1.0.8, not `Persistence.Abstractions`. It shares no API with the
    repository's Mongo design, so any Mongo release from the repository is 2.0.0; the csproj `<Version>` 1.1.0 is wrong.
  - (c) Any 1.0.x deprecation is worded "superseded by 2.0 (different API)" and applied at the 2.0 release, not
    "broken". EF 1.0.5 keeps its EXECUTED REL-001/002/003 evidence.
- **Next step:** amend ADR-REL-012 (stays Proposed) with the inputs above for maintainer review.
- **Status:** Open

### DEPRECATE-1X-001: Deprecate the 1.x-only packages on nuget.org
- **Priority:** Medium (before or at the 2.0 release)
- **Category:** Release planning (recovery, ADR-REL-023)
- **Source:** maintainer resolution C7, 2026-12-02 (`docs/Reviews/2026-12-DeepReview/DECISIONS.md` §3 item 8, §4).
- **Finding:** these packages do not join the 2.0 release train. They stay on 1.x and get **no new versions**:
  - `Dsr.Architecture.TryCatch` (published 1.0.0; REL-049, REL-067; same-version/different-content vs the repo, REL-043).
  - `Dsr.Architecture.Utilities` (published 1.0.5; REL-047, REL-048, REL-049; REL-043).
  - `Dsr.Architecture.Infrastructure.Provider` (published 1.0.4; the repo's 1.0.4 carries the REL-055 regression; REL-043).
  - `Dsr.Architecture.Infrastructure.Persistence` 1.0.10 (DEBT-112): live on nuget.org, no source in the repo, not deprecated.
- **Next step:** a nuget.org deprecation (with the reason and, where one exists, the replacement package) for each, applied at the
  2.0 release, with a release-notes entry. Until FS-REL-RELEASE-GATE merges, no version bump of Provider or Utilities (C1).
  Removing their source from the repo is a §R.3 question (no capability removal during recovery) and is not part of this item.
- **Status:** Open

---

## Quality Gate & Pipeline Items

### QGS-001: GlobalSuppressions.cs exclusion matches by file name only
- **Priority:** Low
- **Category:** Quality gate (QGS)
- **Finding:** `IegReportExclusions` (`tools/Dsr.Qgs/Core/IegReportReader.cs:21`) drops every IEG report entry
  whose file is named exactly `GlobalSuppressions.cs`. It assumes the file holds only assembly-level
  attributes but does not check, so any code placed in a file with that name is unscored.
- **Next step:** verify the file contains only assembly-level attributes before excluding it (and report it
  when it does not).
- **Status:** Open


### QGS-002: Culture-sensitive formatting and parsing in untouched Dsr.Qgs files
- **Priority:** Low
- **Category:** Quality gate tooling
- **Finding:** FS-QGS-RATCHET fixed the culture-sensitive sites in the files it changed (`Core/BaselineMeta.cs`, `Program.cs`) and pinned
  the drift-rule messages under es-ES (`BaselineDriftRuleCultureTests`). A grep on 2026-12-01 found these sites in files it did not change,
  all formatting or parsing without an explicit provider:
  - `tools/Dsr.Qgs/Core/BaselineStore.cs:84`: `capturedAt` `ToString("yyyy-MM-ddTHH:mm:ssZ")`
  - `tools/Dsr.Qgs/Core/Suppression.cs:198, :199`: `createdAt`/`expiresAt` `ToString("yyyy-MM-ddTHH:mm:ssZ")`
  - `tools/Dsr.Qgs/Core/IegReportReader.cs:136`: `DateTimeOffset.TryParse` of `generatedAt`
  - `tools/Dsr.Qgs/Trend/TrendWriter.cs:46`: `timestamp` `ToString(...)`
  - `tools/Dsr.Qgs/Trend/DashboardBuilder.cs:52, :56` (date `ToString`), `:76` (`:u`), `:83-:86` (`:F1` percentages), `:110` (`:yyyy-MM-dd`)
  - `tools/Dsr.Qgs/Diff/DiffSizeProvider.cs:37, :38`: `int.TryParse` of `git --numstat` columns
  - `tools/Dsr.Qgs/Diff/PrScoringEngine.cs:188`: `:P0` in a warning
  - `tools/Dsr.Qgs/Cli/ReportRenderer.cs:25` (date `ToString`), `:108` (`:F2` x3 in the PR markdown table)
  CI runs with an invariant locale, so CI output is unaffected; a developer on a non-invariant locale (e.g. es_ES) gets `,` decimals and
  locale-specific dates in reports and sidecar files, and `:` in custom date formats is the culture time separator.
- **Next step:** pass `CultureInfo.InvariantCulture` at each site (a small FeatureSpec under the same `tools/Dsr.Qgs` pipeline exception or a
  direct maintainer change), with one culture-pinned test per output file type.
- **Status:** Open

### QGS-003: A new suppression can silently remove a scored file from the ratchet
- **Priority:** Medium
- **Category:** Quality gate tooling (ratchet integrity)
- **Finding:** QGS classifies a failure as environmental only when an active suppression backs it, not by heuristic:
  `SuppressionRegistry.Classify` (`tools/Dsr.Qgs/Core/Suppression.cs:81-82`) returns `Environmental` only when `Match` finds a rule that is
  unexpired (`ExpiresAt > now`), has the same `Kind`, matches the source path and matches the detail regex (`:68-79`); everything else is
  `Genuine`. So the FS-QGS-RATCHET leaving-cause "suppressed" means "covered by an active suppression rule". The remaining escape is the
  rule itself: a PR that adds a broad suppression (`qgs suppress add`, or an edit of `.qgs/suppressions.json`) together with a change that
  makes a scored file fail removes that file from the scored set. The ratchet reports it as "leaving: … (suppressed)" and accepts it; the
  strict gate only WARNs on new environmental failures (`Gate/GateEvaluator.cs:34-35, :42-43`). Nothing reviews suppression
  changes, and CODEOWNERS cannot close this: the repository has a single maintainer, GitHub does not let an author approve their own
  PR, and agents act under the maintainer's credentials, so a CODEOWNERS entry for `.qgs/` would either block every PR or be bypassed.
- **Next step (proposal):** two parts, an L2 change to the ratchet that needs a FeatureSpec with manual Gate 1.
  - **QGS (`tools/Dsr.Qgs`):** report files that leave the scored set through a suppression created after the prior baseline's
    `capturedAt` (rules already carry `createdAt`) as a separate regression category in the `--json` output of `gate`/`pr` and
    `baseline update`, distinct from ordinary environmental failures.
  - **Pipeline (`.claude/orchestration/scripts/ctx.py`, Gate 5):** map that category to `NEEDS_REMEDIATION` unless the FeatureSpec
    declares the suppression explicitly (rule id, kind, path pattern and reason), so it is visible to the approver at Gate 1.
    Owner: the ctx.py maintainer. This proposal does not edit ctx.py.
- **Status:** Open

---

## PR #44 Review Follow-ups (FS-DR-MEDIATR)

Source: the independent multi-role review of PR #44, consolidated 2026-12-04. Review IDs are kept in each entry. Raised by the FS-DR-MEDIATR-FIX remediation (spec criterion 10).

### FS-DR-03-DSR0005: DSR0005-family diagnostic: MediatR `IPipelineBehavior<,>` is not executed by the framework dispatcher
- **Priority:** Medium (before 2.0 release; DX-01 follow-up)
- **Category:** Consumer DX / analyzers
- **Finding:** DX-01 (PR #44 review): a 1.x custom `MediatR.IPipelineBehavior<,>` still compiles when the consumer references MediatR directly, but the framework dispatcher never runs it and nothing fails. The release notes now warn and carry a checklist, but a compile-time signal is missing.
- **Next step:** FS-DR-03: add a DSR0005-family diagnostic (new ID, not a change to DSR0005's meaning) that flags any type implementing `MediatR.IPipelineBehavior<,>` as not executed by the framework dispatcher, matching by metadata name so Analyzers needs no MediatR reference.
- **Status:** Open

### PR44-ARCH-02-DX-05: Covariant `IUseCase<out T>` call shape fails at runtime; mismatch message gives no remedy (ARCH-02 / DX-05)
- **Priority:** Low (Tier 2 advisory)
- **Category:** API usability
- **Finding:** Covariant `IUseCase<out T>` permits a call shape that fails at runtime (as in MediatR). Step-3 observation: the response-type-mismatch message names the use case and the requested response type but not the registered one, and gives no remedy.
- **Next step:** Name the registered response type in the message and say which `SendAsync<TResponse>` to call; consider an analyzer for the shape.
- **Status:** Open

### PR44-C-2: `RequiresUnreferencedCode`/`RequiresDynamicCode` on `AddDsrApplication` not in the release notes (C-2: ARCH-03, INFRA-04)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Documentation / trimming
- **Finding:** Consumers who run the trim or AOT analyzers get IL2026/IL3050. The README now mentions the attributes; the release-notes registration paragraph does. FS-REL-02c's `AddApplicationPipeline` must carry the same attributes.
- **Next step:** Confirm the 2.0 release notes call out the trim/AOT impact; carry the attributes on `AddApplicationPipeline` in FS-REL-02c.
- **Status:** Open

### PR44-C-3: `ReflectionTypeLoadException` in a scanned assembly is swallowed and blamed on a missing handler (C-3: INFRA-02, SEC-02)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Failure-mode clarity
- **Finding:** A `ReflectionTypeLoadException` in a scanned assembly is swallowed, and the resulting error blames a missing handler.
- **Next step:** Include `LoaderExceptions` in the startup error text.
- **Status:** Open

### PR44-INFRA-03: `SendAsync` throws synchronously instead of returning a faulted Task (INFRA-03)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Dispatcher semantics
- **Finding:** `SendAsync` throws synchronously instead of returning a faulted Task. MediatR did the same.
- **Next step:** Decide whether to keep MediatR parity or return a faulted Task; document the choice.
- **Status:** Open

### PR44-INFRA-05: `UseCaseConsumerDispatcher` registered nowhere; log text change (INFRA-05)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Messaging / release notes
- **Finding:** `UseCaseConsumerDispatcher` is registered nowhere (owned by FS-REL-02d). Its XML doc should say "resolve per message scope". The log text changed from "Mediator dispatch threw" to "Use case dispatch threw", which could be an alert key.
- **Next step:** Update the XML doc in FS-REL-02d and add a release-notes line about the log text change.
- **Status:** Open

### PR44-SEC-01: Wiring-error exception names types and must not reach clients (SEC-01)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Security
- **Finding:** The wiring-error exception names types and must not be surfaced to clients. Not a regression (REL-060 / FS-REL-05 tracks the general leak).
- **Next step:** Covered by FS-REL-05; verify the dispatcher exceptions are in its scope.
- **Status:** Open

### PR44-DSO-01: Committed run artifacts contain local absolute paths and machine info (DSO-01)
- **Priority:** Low (Tier 2 advisory)
- **Category:** DevSecOps
- **Finding:** Committed run artifacts and evidence contain local absolute paths and machine info. No secrets. Same as earlier runs already on main.
- **Next step:** Scrub or stop committing absolute paths in evidence.
- **Status:** Open

### PR44-DSO-02: Benchmarks project is not built in CI and can rot (DSO-02)
- **Priority:** Low (Tier 2 advisory)
- **Category:** DevSecOps
- **Finding:** The benchmarks project is not built in CI and can rot.
- **Next step:** Add a build-only CI step for `benchmarks/Dsr.Architecture.Benchmarks/`.
- **Status:** Open

### PR44-DSO-03: `Microsoft.CodeAnalysis.CSharp 4.14.0` pinned in a test csproj and in CPM (DSO-03)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Dependency hygiene
- **Finding:** `Microsoft.CodeAnalysis.CSharp 4.14.0` is pinned in a test csproj and in CPM.
- **Next step:** Remove the duplicate pin.
- **Status:** Open

### PR44-QA-03: Composition host scans the whole Application.Tests assembly (QA-03)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Testing
- **Finding:** The composition host scans the whole Application.Tests assembly, so any handler-less command record in that assembly breaks unrelated tests.
- **Next step:** Scan a dedicated fixture namespace or assembly.
- **Status:** Open

### PR44-QA-04: No pre-cancelled command test through Idempotency and Transaction (QA-04)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Testing
- **Finding:** No pre-cancelled command test through Idempotency and Transaction. Only a query test exists.
- **Next step:** Add a pre-cancelled command test through the real dispatcher.
- **Status:** Open

### PR44-PERF-02: No concurrency or tail-latency benchmark scenario (PERF-02)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Performance
- **Finding:** No concurrency or tail-latency benchmark scenario.
- **Next step:** Add a concurrent-dispatch scenario to the benchmark harness.
- **Status:** Open

### PR44-PERF-03: About 9 `Step` objects and 8 delegates per Send (PERF-03)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Performance
- **Finding:** About 9 `Step` objects and 8 delegates per Send. Optional tuning.
- **Next step:** Only if a benchmark shows it matters.
- **Status:** Open

### PR44-DX-04: Startup errors say what is wrong, not what to do (DX-04)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Consumer DX
- **Finding:** Startup errors say what is wrong but not what to do: no expected interface, no "pass the assembly".
- **Next step:** Add the remedy to the duplicate and missing-handler messages.
- **Status:** Open

### PR44-DX-06: Snippet test never calls `SendAsync` on the notes' handler (DX-06)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Testing / docs
- **Finding:** The snippet test proves compile and registration but never calls `SendAsync` on the notes' handler.
- **Next step:** Dispatch the compiled release-notes handler in the snippet test.
- **Status:** Open

### PR44-DX-08: Sample README still names `IUseCaseV2`/`ValidationBehaviorV2` (DX-08)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Consumer DX
- **Finding:** The sample README still names `IUseCaseV2`/`ValidationBehaviorV2` (FS-DR-02 / AIX-612 scope). The handler parameter is named `request`.
- **Next step:** Fix in FS-DR-02.
- **Status:** Open

### PR44-DX-09: `IIdempotentCommand` has no XML doc (DX-09)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Consumer DX
- **Finding:** `IIdempotentCommand` has no XML doc. This existed before the PR.
- **Next step:** Add XML docs.
- **Status:** Open

### PR44-DX-201: Behavior ordering rule holds only for the first `AddDsrApplication` call (DX-201, round 2)
- **Priority:** Medium (before 2.0, FS-DR-02)
- **Category:** Consumer DX / docs
- **Finding:** Round-2 review of PR #44 (EXECUTED probe). The README and release-notes rule "registered before `AddDsrApplication` runs outermost" holds only before the first call on the container, because the defaults are added with `TryAddEnumerable`. A behavior registered before a later module's call runs innermost (inside the transaction), and a module extension method called twice registers it twice, so it runs twice per Send. Nothing reports either case.
- **Next step:** Before 2.0, in FS-DR-02 scope (maintainer ruling, DECISIONS.md §10): reword to "before the first `AddDsrApplication` call" and register the README snippet's behavior with `TryAddEnumerable`. Also state the host-start exception-type caveats of PR44-INFRA-201 and PR44-DX-202.
- **Status:** Open

### PR44-INFRA-201: Host start can throw `InvalidOperationException` instead of `OptionsValidationException` (INFRA-201)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Contract docs / startup
- **Finding:** When constructing a hosted service resolves `IUseCaseDispatcher` (for example a `BackgroundService` with the dispatcher in its constructor), `Host.StartAsync` builds the hosted services before running startup validators, so the no-host fallback fires first and throws `InvalidOperationException` with the same text. No hosted service starts. The ADR-REL-020 amendment, README, release notes and XML docs state `OptionsValidationException` at host start. EXECUTED probe.
- **Next step:** Document the case (noted in FS-DR-02 with PR44-DX-201) and add a test with a constructor-injected hosted service, or make the fallback throw `OptionsValidationException` (contract choice).
- **Status:** Open

### PR44-DX-202: Host start throws `AggregateException` when another startup validation also fails (DX-202)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Contract docs / startup
- **Finding:** If the application's own `ValidateOnStart` options also fail, the BCL startup validator aggregates the failures and `Host.StartAsync` throws `AggregateException`; the inner exception carries the full missing-handler text. The docs state `OptionsValidationException`. EXECUTED probe.
- **Next step:** Add "(wrapped in `AggregateException` when other startup validations also fail)" to the docs (noted in FS-DR-02 with PR44-DX-201).
- **Status:** Open

### PR44-INFRA-202: A copied `IServiceCollection` shares the handler registration state (INFRA-202)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Composition
- **Finding:** The cumulative registration state is one mutable instance held by a descriptor in the collection; copying the descriptors into a new `ServiceCollection` shares it. A later `AddDsrApplication` on the copy changes the original's state (can make the innermost-step guard reachable, or produce false cross-copy duplicates). Pre-existing in shape (the round-1 registry was also an instance in the collection).
- **Next step:** Document "one state per `IServiceCollection`; do not clone after `AddDsrApplication`", or detect the clone.
- **Status:** Open

### PR44-QA-201: Use case implementing two `IUseCase<>` gives call-split-dependent results (QA-201)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Composition / validation
- **Finding:** With one handler per response type in a single call, registration and startup pass but the second handler is unreachable (Send throws "different response type"); the same handlers split across two calls fail as duplicates. With one handler, the second response type passes startup unhandled. The check is keyed by use-case type, not (use case, response). Also raised by the Gate 4 auditor (single-call pair kept first instead of last).
- **Next step:** Reject a use-case type implementing more than one `IUseCase<>` at registration with an actionable message, and test it; or record the shape as unsupported in ADR-REL-020.
- **Status:** Open

### PR44-QA-202: E-1 test reason text names the wrong failure point (QA-202)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Testing
- **Finding:** `UseCaseHandlerRegistrationTests.Missing_Handler_Fails_At_Startup_And_Names_The_Use_Case`: the `because` text says the check runs at provider build; provider build does not run it (first dispatcher resolution does). Build and resolve share one lambda, so the test does not pin which throws (the no-host cross-call test does).
- **Next step:** Change the reason to "first dispatcher resolution"; optionally split build and resolve.
- **Status:** Open

### PR44-QA-203: No test asserts the host-start and no-host messages are identical (QA-203)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Testing
- **Finding:** Both check points call the same private message builder, so the texts agree by construction, but no test pins it (Macro Plan A.3.3).
- **Next step:** Compare both messages for the same fixture.
- **Status:** Open

### PR44-DX-203: Application-Layer-Patterns.md lists non-existent types and 4 behaviors (DX-203)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Docs
- **Finding:** Lines 35-37 list `IUseCase<TRequest,TResponse>`, `UseCase<…>` and two-argument `ICommand`/`IQuery`, which do not exist; "Current behaviors" lists 4 while the pinned order has 8. Pre-existing text on a line this PR edited.
- **Next step:** List only the existing types and the 8-behavior order.
- **Status:** Open

### PR44-DX-204: Telemetry doc names the wrong emitting behavior (DX-204)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Docs / observability
- **Finding:** `OutcomeTelemetrySchema.md` says `dsr.application.outcome` is emitted at "the outermost default behavior"; it is `MetricsBehavior` (4th), so Validation/Authorization short-circuits are not counted. The `request` tag is documented as `FullName` but the code uses `Name`.
- **Next step:** Correct the seam and tag description, or route to the observability owner if counting short-circuits is intended.
- **Status:** Open

### PR44-DX-205: Release notes say the dispatch registry is built at registration (DX-205)
- **Priority:** Low (Tier 2 advisory)
- **Category:** Docs
- **Finding:** Invokers are created at registration, but the registry singleton is built at first dispatcher resolution (where the no-host check runs). `RELEASE-NOTES.md` and the `UseCaseInvokerRegistry` summary say "at registration".
- **Next step:** Reword: "creates the invokers at registration; the registry is built on first dispatcher resolution".
- **Status:** Open

### PR44-CLOSED: Findings closed by the FS-DR-MEDIATR-FIX remediation
- **Priority:** n/a
- **Category:** Closure record
- **Finding:** C-1 (INFRA-01) and its duplicates ARCH-01, DATA-01, SEC-03 and QA-05 are closed by the C-1 fix: the one-handler guarantee is container-wide (ADR-REL-020 amendment, 2026-12-04), proven by the cross-call regressions in `UseCaseCrossCallCompositionTests`.
  C-4 (ARCH-04, DX-07, behavior ordering undocumented) is closed by the README section "Behavior order: before and after `AddDsrApplication`", verified by `Behavior_Registered_Before_AddDsrApplication_Runs_Outermost_And_After_Runs_Innermost`.
  DX-01, DX-02, DX-03, QA-01, QA-02 and PERF-01 are addressed in the same remediation (release notes, docs, README, new tests, ADR wording). QA-02 is closed per the approved plan by maintainer ruling (DECISIONS.md §10): the reachable branch is tested and the unreachable guard is documented by design.
- **Next step:** none.
- **Status:** Closed (C-4 conditional on the ordering test passing)

---

## Future-Regret Flags

*(None yet — populated by `architecture/future-proofing` as T2+ changes are evaluated)*

---

## Completed Items

*(Move items here when resolved, with the PR/version that closed them)*

### PIPELINE-QGS-002: dotnet test exited 1 with 0 failures in gate-5-run-21; cause unconfirmed
- **Priority:** Medium
- **Owner:** `ctx.py` maintainer
- **Category:** Governed pipeline (Gate 5)
- **Finding:** in run feat-6a0a712b4777 (FS-REL-RELEASE-GATE, 2026-12-02), Gate 5 run 21 halted NEEDS_REMEDIATION because
  the solution-level `dotnet test src/Dsr.Architecture.sln -c Release --no-build --filter KnownDefect!~REL- --blame-hang
  --blame-hang-timeout 10m --blame-hang-dump-type none` exited 1. All 13 test assemblies in its log reported 0 failures,
  the same 13 as the last green Gate 5 run. A search of the log for "aborted", "Test Run Aborted", "crash", "exited with
  code", "error MSB", "error NU", "Data collector" and "timeout" matched only 13 normal Blame collector lines ("all tests
  finished; no Sequence file will be generated"). A manual re-run of the same command exited 0, and the maintainer-authorized
  Gate 5 re-run (run 23) passed READY on the same code. The change contained no C# code.
- **Evidence:** `.claude/orchestration/runs/feat-6a0a712b4777/gate-5-run-21-evidence/` (`01-restore.log.txt`,
  `02-build.log.txt`, `03-test.log.txt`, `manual-rerun-03-test.log.txt`), and `gate-5-run-21/summary.md`. `qgs-gate`
  already merges stderr into the step log (`ctx.py` `stderr=subprocess.STDOUT`), so the failed run printed no error text at all.
- **Next step:** when `dotnet test` exits non-zero while every assembly reports 0 failures, have `qgs-gate` record that
  explicitly in `summary.md` and re-run that step once with detailed verbosity (`-v n` or `--diag`) so the cause is captured
  the next time it happens.
- **Status:** Open

### PIPELINE-001: Gate 5 does not run out-of-solution test projects the Micro Plan does not touch
- **Priority:** High
- **Owner:** `ctx.py` maintainer
- **Category:** Governed pipeline (Gate 5)
- **Finding:** `ctx.py qgs-gate` tests `src/Dsr.Architecture.sln` plus only the projects passed with
  `--test-project` (`.claude/orchestration/pipeline.md` Stage 4: out-of-solution projects the Micro Plan
  touches). The architecture fitness functions (FF-T01..FF-T10) live in
  `Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests`, which is outside the solution. A change
  like PR #19, which touched only `Dsr.Qgs.Tests`, would get READY from Gate 5 while CI fails FF-T01.
- **Next step:** make Gate 5 run every out-of-solution test project (or at least the `Category=FitnessFunction`
  tests) regardless of the Micro Plan.
- **Status:** Resolved (PR #21: Gate 5 discovers every git-tracked out-of-solution test project and always runs it; skips live in `GATE5_SKIP_PROJECTS` with a reason)

### DISPATCH-001: Split `UseCaseInvokerRegistry` into its own file
- **Priority:** Low (Tier 2 advisory, CLAUDE.md §D.1)
- **Category:** Code organization (api-design-standards rule 5)
- **Finding:** `src/Dsr.Architecture.Application/Dispatching/UseCaseInvoker.cs` declares three internal types:
  `UseCaseInvoker<TResponse>`, `UseCaseInvoker<TUseCase, TResponse>` and `UseCaseInvokerRegistry`
  (FS-DR-MEDIATR audit, T2).
- **Next step:** move `UseCaseInvokerRegistry` to `Dispatching/UseCaseInvokerRegistry.cs`. Internal only, no surface change.
- **Status:** Open

### DISPATCH-002: `LoggerMessage` for the CA1848 sites in `UseCaseConsumerDispatcher`
- **Priority:** Low (Tier 2 advisory)
- **Category:** Hot-path performance / observability
- **Finding:** `src/Dsr.Architecture.Infrastructure.EDA/Consumers/UseCaseConsumerDispatcher.cs` keeps the `ILogger.LogX(...)` calls
  carried over from `MediatorConsumerDispatcher` (CA1848, non-failing; FS-DR-MEDIATR audit, T2). Same class of item as SIMPLIFICATION-002.
- **Next step:** convert to `[LoggerMessage]` source generation, keeping the message templates unchanged; can be folded into SIMPLIFICATION-002.
- **Status:** Open

### TESTING-DISPATCH-001: Observe ExceptionHandlingBehavior directly in the dispatcher composition test
- **Priority:** Low (Tier 2 advisory)
- **Category:** Testing (behavior order)
- **Finding:** `tests/Dsr.Architecture.Application.Tests/Dispatching/UseCaseDispatcherCompositionTests.cs` records Validation,
  Authorization, Logging, Metrics, Idempotency, Transaction and DomainEventDispatch, but ExceptionHandling's position is only
  inferred (Metrics records a failure outcome, Logging records `end`, not `threw`). The full 8-type order is pinned by
  `BehaviorOrderingFitnessTests` through registration descriptors (FS-DR-MEDIATR audit, T2).
- **Next step:** add a direct ExceptionHandling observation (for example a recording `IErrorPolicy`) to the composition test.
- **Status:** Open
