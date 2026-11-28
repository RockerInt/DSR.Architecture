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

---

## Future-Regret Flags

*(None yet — populated by `architecture/future-proofing` as T2+ changes are evaluated)*

---

## Completed Items

*(Move items here when resolved, with the PR/version that closed them)*
