# Dsr.Architecture.Result — Ecosystem Execution Plan

**Input:** `docs/Refactors/Application/ResultPlan.md`
**Role:** Autonomous Architecture Execution Engine (multi-agent)
**Audience:** Framework Guardian, Staff+ Engineers, Release Manager
**Mode:** Phased, dual-stack-safe, production-first

This document is the *operational* counterpart to `ResultPlan.md`. The plan declares the
target architecture; this document declares **how it gets built, in what order, by which
agent, with what validation, and how to undo it.**

Every phase below is actionable for a real engineering team. No phase is a wish list.

---

## Agent Roster (Standing Assignments)

| Agent                            | Standing Ownership                                                                 |
| -------------------------------- | ---------------------------------------------------------------------------------- |
| **ARCHITECT**                    | Final arbiter; CLAUDE.md conformance; conflict resolution; T3+ approval            |
| **DOMAIN GUARDIAN**              | Domain invariants; `ValidationCollector`; `DomainException` decommission           |
| **APPLICATION ENGINEER**         | MediatR pipeline; behaviors; `IErrorPolicy` wiring                                 |
| **INFRASTRUCTURE ENGINEER**      | EF / Mongo / Dapper provider translation; conformance matrix                       |
| **DISTRIBUTED SYSTEMS ENGINEER** | Retry classifier; idempotency store; EDA consumer pipeline                         |
| **OBSERVABILITY ENGINEER**       | OTel seam; `dsr.application.outcome` metric; log schema                            |
| **API ENGINEER**                 | ProblemDetails mapping; HTTP isolation                                             |
| **MIGRATION ENGINEER**           | Dual-stack adapters; feature flags; Roslyn code-fixes; deprecation pipeline        |
| **CODE AUDITOR**                 | Banned-API, analyzer authoring, regression detection, CI gates                     |

---

## Cross-Agent Protocol

1. **ARCHITECT** signs off on every T2+ design decision before implementation starts.
2. **CODE AUDITOR** has veto on any merge that regresses an invariant; vetos are logged.
3. **Parallelism** is declared explicitly per phase. If not declared parallel, tasks run sequentially.
4. **Conflict resolution** follows `CLAUDE.md §J`: governance > api-contract > persistence > architecture > evolution.
5. **No dual-model without a migration path.** Any V1↔V2 seam must be reversible via flag.
6. **HTTP concerns do not leak.** Any `HttpStatusCode`/`ProblemDetails` reference outside the API edge is an automatic REJECT by CODE AUDITOR.

---

# PHASE 0 — Containment

## 1. Phase Objective

Stop the bleeding *without touching consumers*. Prevent new entrenchment of the deprecated
surface, eliminate the highest-blast-radius live bug (transaction commit on failed Result),
and publish the backlog so the redesign cannot be silently abandoned. No new public types.
No behavior change for consumers who do nothing.

**Duration target:** single release cycle, patch or minor.
**Success metric:** zero new consumer adoptions of the hazardous surface; `TransactionBehavior`
rollback on `IsFailure` is proven in CI; backlog has owners.

---

## 2. Agent Task Breakdown

### ARCHITECT
- **Responsibilities:** sign off on the deprecation list; approve analyzer severities; arbitrate
  on whether any currently-shipping service depends on implicit conversions (decides gate).
- **Deliverables:**
  - Signed `DEPRECATIONS.md` entry with target removal version (Phase 3 major).
  - Written authorization for `BannedApiAnalyzers.txt` contents.
- **Dependencies:** CODE AUDITOR (audit report).

### APPLICATION ENGINEER
- **Responsibilities:** diagnose and fix `TransactionBehavior` rollback semantics; audit
  `IdempotencyBehavior` envelope stability.
- **Deliverables:**
  - `TransactionBehavior`: commit iff `result.IsSuccess`; rollback on `IsFailure` **and** on
    `OperationCanceledException`; rollback on any other exception and rethrow.
  - Integration tests proving rollback on returned `Result.Invalid` and `Result.Failure`.
  - `IdempotencyBehavior` audit note: either freeze envelope schema or switch to canonical
    string key (interim).
- **Dependencies:** CODE AUDITOR for test contract; OBSERVABILITY ENGINEER for telemetry assertions.

### DOMAIN GUARDIAN
- **Responsibilities:** inventory every `throw new DomainException(...)` in Domain; grandfather
  existing ones; author analyzer to block new ones.
- **Deliverables:**
  - `Dsr.Architecture.Domain.Analyzers`: `DSR_DOM_001` (no new `DomainException` throws).
  - Grandfather list as analyzer `suppressions.xml` (explicit, not wildcard).
- **Dependencies:** CODE AUDITOR for analyzer harness.

### INFRASTRUCTURE ENGINEER
- **Responsibilities:** inventory provider exception flow; confirm no current provider swallows
  exceptions before reaching `ExceptionHandlingBehavior`; document the current mapping for
  Phase 1 reference.
- **Deliverables:** `docs/Refactors/Application/ResultProviderExceptionInventory.md`.
- **Dependencies:** none.

### DISTRIBUTED SYSTEMS ENGINEER
- **Responsibilities:** inventory retry/idempotency call sites that read `Result` internals;
  produce a list of coupling points that must change in Phase 1.
- **Deliverables:** inventory note (committed to `ARCHITECTURE_BACKLOG.md`).
- **Dependencies:** APPLICATION ENGINEER audit note.

### OBSERVABILITY ENGINEER
- **Responsibilities:** baseline current telemetry so Phase 1 regressions are visible; define
  the Phase 1 target schema now so other agents can code to it.
- **Deliverables:** `docs/Observability/OutcomeTelemetrySchema.md` (draft), metric-name
  reservation in the metrics registry.
- **Dependencies:** ARCHITECT sign-off on tag names (bounded cardinality argument).

### API ENGINEER
- **Responsibilities:** inventory consumers that already map `ResultStatus` → HTTP; mark each
  mapper for Phase 1 replacement.
- **Deliverables:** inventory note.
- **Dependencies:** none.

### MIGRATION ENGINEER
- **Responsibilities:** draft `BannedApiAnalyzers.txt` for `Dsr.Architecture.Result`; open
  `ARCHITECTURE_BACKLOG.md` entry pointing to `ResultPlan.md`.
- **Deliverables:**
  - `Dsr.Architecture.Result/BannedApis.txt` (pin current surface).
  - `ARCHITECTURE_BACKLOG.md` item `RESULT-2026-Q2` with agent owners.
- **Dependencies:** ARCHITECT sign-off.

### CODE AUDITOR
- **Responsibilities:** apply `[Obsolete(..., error: false)]` on the exact members in the plan;
  add a CI check that rejects new public additions to `Dsr.Architecture.Result`; stand up an
  ApiCompat baseline snapshot.
- **Deliverables:**
  - `[Obsolete]` annotations on: `implicit operator T?(Result<T>)`,
    `implicit operator Result<T>(T)`, `IEnumerable<string> ErrorMessages`, `ErrorList`, and
    the HTTP-flavored `ResultStatus` members.
  - `ApiCompat` baseline file `Dsr.Architecture.Result.baseline.xml`.
  - CI job `result-surface-freeze` wired to the baseline.
- **Dependencies:** ARCHITECT authorization.

---

## 3. Execution Plan (Detailed)

**Sequential where order matters; parallel branches marked [‖].**

1. **CODE AUDITOR** captures `ApiCompat` baseline of `Dsr.Architecture.Result` as it stands today. (Blocks every later step that references "current surface".)
2. **ARCHITECT** authorizes the deprecation list and banned-API list.
3. [‖] **MIGRATION ENGINEER** writes `BannedApis.txt` and opens the backlog item.
4. [‖] **CODE AUDITOR** annotates `[Obsolete]` on the exact members; wires `result-surface-freeze` CI job.
5. [‖] **APPLICATION ENGINEER** fixes `TransactionBehavior`:
   - Read the handler response.
   - If `response is IResult { IsFailure: true }` → rollback, return response (do not throw).
   - If no exception and `IsSuccess` → commit.
   - If exception → rollback, then rethrow.
   - Add integration tests with EF Testcontainers (per `CLAUDE.md §K.2.10`).
6. [‖] **APPLICATION ENGINEER** audits `IdempotencyBehavior`:
   - If it stores live `IResult` via default STJ, switch the cache key to a canonical
     hash of `(CommandType, IdempotencyKey)` and store the *serialized string* with an
     integrity checksum. Defer envelope-shape stability to Phase 1 source-gen.
7. [‖] **DOMAIN GUARDIAN** ships `DSR_DOM_001` analyzer at `info` severity (becomes
   `warning` in Phase 1, `error` at the major bump — per `CLAUDE.md §C.3`).
8. [‖] **OBSERVABILITY ENGINEER** drafts the target schema; reserves the metric name.
9. [‖] **INFRASTRUCTURE / DISTRIBUTED / API** engineers publish their inventory notes.
10. **CODE AUDITOR** runs the full suite (unit + integration + Testcontainers on all three providers) and signs off on Phase 0 exit.
11. **ARCHITECT** ratifies exit criteria.

Parallelization is maximal after step 2. The only sequential chain is 1 → 2 → {3..9} → 10 → 11.

---

## 4. Code-Level Actions

### Files to create

| File                                                                                 | Owner                 | Purpose                                                              |
| ------------------------------------------------------------------------------------ | --------------------- | -------------------------------------------------------------------- |
| `src/Dsr.Architecture.Result/BannedApis.txt`                                         | MIGRATION             | Pin current public surface                                           |
| `src/Dsr.Architecture.Domain.Analyzers/DomainExceptionAnalyzer.cs`                   | DOMAIN GUARDIAN       | `DSR_DOM_001`                                                        |
| `tests/.../TransactionBehaviorRollbackTests.cs`                                      | APPLICATION ENGINEER  | Prove rollback on `IsFailure` across EF/Mongo (Testcontainers)       |
| `tests/.../IdempotencyBehaviorEnvelopeStabilityTests.cs`                             | APPLICATION ENGINEER  | Assert replay byte-equality (interim canonical-string strategy)      |
| `docs/Refactors/Application/ResultProviderExceptionInventory.md`                     | INFRASTRUCTURE        | Current mapping table                                                |
| `docs/Observability/OutcomeTelemetrySchema.md`                                       | OBSERVABILITY         | Target schema draft                                                  |
| `DEPRECATIONS.md` entry                                                              | ARCHITECT + MIGRATION | Per `CLAUDE.md §C.5` — with exact removal version                    |
| `ARCHITECTURE_BACKLOG.md` entry `RESULT-2026-Q2`                                     | MIGRATION             | Owner/timeline/links                                                 |
| `.github/workflows/result-surface-freeze.yml` (or CI equivalent)                     | CODE AUDITOR          | ApiCompat baseline gate                                              |

### Files to update

| File                                                                     | Change                                                                 |
| ------------------------------------------------------------------------ | ---------------------------------------------------------------------- |
| `src/Dsr.Architecture.Result/Result.cs` (and siblings)                   | `[Obsolete(...)]` on implicit conversions, `ErrorMessages`, `ErrorList` |
| `src/Dsr.Architecture.Result/ResultStatus.cs`                            | `[Obsolete]` on HTTP-flavored members                                   |
| `src/Dsr.Architecture.Application/Behaviors/TransactionBehavior.cs`      | Commit-iff-`IsSuccess` semantics                                        |
| `src/Dsr.Architecture.Application/Behaviors/IdempotencyBehavior.cs`      | Canonical-string interim caching                                        |

### Key interfaces/classes — NO new public types in Phase 0.

The whole point of Phase 0 is not shipping new surface.

---

## 5. Risks & Failure Modes

| Risk                                                                              | Detection                                                      | Mitigation                                                                                   |
| --------------------------------------------------------------------------------- | -------------------------------------------------------------- | -------------------------------------------------------------------------------------------- |
| `TransactionBehavior` fix breaks services that relied on "commit-unless-throw"    | Conformance matrix on 3 providers + integration tests in CI    | Fix is a T0 bug; note it explicitly in release notes; provide migration note in CHANGELOG    |
| `[Obsolete]` flood breaks consumers with `warnings-as-errors`                     | Downstream CI red                                              | Ship as `error: false`; message links to `ResultPlan.md`; communicate before release         |
| Idempotency interim cache invalidates existing production cache                    | Cache-miss rate spike post-deploy                              | Version the cache key namespace; allow graceful coexistence for one release                   |
| `DSR_DOM_001` grandfather list is incomplete                                      | Build red in Domain projects                                   | Ship at `info` severity first; promote in Phase 1                                            |
| Hidden usage of deprecated members inside the framework itself                    | CI analyzer run on `src/**`                                    | Framework code must not trip its own bans; fix before shipping                                |

---

## 6. Validation Checkpoints

**Exit criteria (all must be true):**

1. ApiCompat baseline committed; `result-surface-freeze` CI job green.
2. `[Obsolete]` annotations present on the 11 members listed in `ResultPlan.md §5 Phase 0.2`.
3. `TransactionBehavior` integration tests green on EF Testcontainers and Mongo Testcontainers.
4. `IdempotencyBehavior` replay tests green (byte-equality on interim canonical strategy).
5. `DSR_DOM_001` analyzer live at `info` in CI.
6. `ARCHITECTURE_BACKLOG.md` entry opened with owners assigned.
7. `DEPRECATIONS.md` updated with concrete target version.
8. No new public member added to `Dsr.Architecture.Result`.
9. ARCHITECT written sign-off present in PR description.

**Tests / invariants to assert:**

- Integration: `Given handler returns Result.Failure → Transaction is rolled back, no row persisted` (EF + Mongo).
- Integration: `Given handler throws → Transaction is rolled back, exception propagated`.
- Integration: `Given idempotent command replay → second response == first response (byte-exact)`.
- Unit: `DSR_DOM_001` fires on new `throw new DomainException`; does not fire on grandfathered sites.
- CI: ApiCompat reports zero additions/removals vs. baseline.

---

## 7. Rollback Strategy

Phase 0 is additive-only in its analyzer/obsolete surface and **bug-fix** in `TransactionBehavior`.
Rollback options:

- **Analyzer/deprecations:** revert commit; no consumer state change.
- **`TransactionBehavior`:** revert commit; tests revert. Production impact: the *old* bug returns.
  Because this is a T0 data-integrity fix, do not roll back the behavior change unless a worse
  regression is proven — instead, forward-fix.
- **Idempotency interim cache:** revert commit and purge the new-namespace cache keys via ops
  runbook. Old cache namespace was never modified.

Destructive actions (cache purge, CI job disable) require ARCHITECT approval in writing.

---

# PHASE 1 — Compatibility Layer

## 1. Phase Objective

Ship the **new model (V2) alongside the old (V1)** inside the same assembly, with
bidirectional adapters and a feature flag gating pipeline adoption. No consumer is forced
to change. Greenfield services can adopt V2 exclusively. Every integration seam defined
in `ResultPlan.md §4` exists in code, tested, and documented — but disabled by default.

**Duration target:** one minor release.
**Success metric:** a greenfield service consumes V2 end-to-end with `UseV2Outcome=true`;
an existing service with `UseV2Outcome=false` is byte-identical to Phase 0.

---

## 2. Agent Task Breakdown

### ARCHITECT
- **Responsibilities:** approve V2 public shape before implementation; ratify `ErrorCategory`
  enum values; final sign-off on feature flag semantics.
- **Deliverables:** written approval of `Outcome<T>`, `Error`, `ErrorCategory`, `ErrorCode`
  catalog initial contents.

### DOMAIN GUARDIAN
- **Responsibilities:** deliver V2 `ValidationCollector` with applicative accumulation;
  confirm Domain can reference V2 types (same assembly, no new dependency).
- **Deliverables:** `ValidationCollector.V2` producing `IReadOnlyList<Error>`; `Ensure` and
  `ApplicativeValidate` extensions.
- **Dependencies:** APPLICATION ENGINEER `Error` v2 shape.

### APPLICATION ENGINEER
- **Responsibilities:** implement V2 `Outcome<T>` / `Result<T>`v2, `Error`, `ErrorCategory`,
  `ErrorCode`, the functional surface, and the V2 behavior path.
- **Deliverables:**
  - V2 types under `Dsr.Architecture.Result.V2` namespace (same assembly).
  - Adapters: `Result<T>.ToOutcome()`, `Outcome<T>.ToLegacyResult()`.
  - `ApplicationPipelineOptions.UseV2Outcome` flag (default `false`).
  - V2 variants of: `ValidationBehavior`, `TransactionBehavior`, `IdempotencyBehavior`,
    `DomainEventDispatchBehavior`, `MetricsBehavior`, `LoggingBehavior`, `ExceptionHandlingBehavior`,
    `AuthorizationBehavior`.
  - `IErrorPolicy` default implementation wired into `ExceptionHandlingBehavior`.
  - `FluentValidationAdapter` producing V2 `Error[]`.
- **Dependencies:** ARCHITECT approval; INFRASTRUCTURE mapping table; OBSERVABILITY seam.

### INFRASTRUCTURE ENGINEER
- **Responsibilities:** implement deterministic exception→`Error` mapping per `ResultPlan.md §4.2`
  for EF, Mongo, Dapper. Stand up the conformance suite that asserts `(Code, Category)` parity.
- **Deliverables:**
  - `Dsr.Architecture.Persistence.EntityFrameworkCore/Errors/EfErrorTranslator.cs`.
  - `Dsr.Architecture.Persistence.Mongo/Errors/MongoErrorTranslator.cs`.
  - `Dsr.Architecture.Persistence.Dapper/Errors/DapperErrorTranslator.cs`.
  - Conformance matrix `tests/.../Persistence.Conformance/OutcomeParityTests.cs` (per
    `CLAUDE.md §K.2.11`, Testcontainers-backed).
  - V2 repository overloads returning `ValueTask<Result<T>>` (additive; V1 signatures untouched).
- **Dependencies:** APPLICATION ENGINEER `Error` v2 shape; OBSERVABILITY naming.

### DISTRIBUTED SYSTEMS ENGINEER
- **Responsibilities:** implement `IConsumerRetryPolicy` default and wire idempotency store
  to the source-gen envelope.
- **Deliverables:**
  - `Dsr.Architecture.Infrastructure.EDA/Retry/DefaultConsumerRetryPolicy.cs` (reads
    `Error.Category`).
  - `Dsr.Architecture.Infrastructure.EDA/Idempotency/OutcomeIdempotencyStore.cs` using
    `OutcomeJsonSerializerContext`.
  - `MediatorConsumerDispatcher` adapted to consume V2 outcomes under flag.
- **Dependencies:** APPLICATION ENGINEER source-gen JSON context.

### OBSERVABILITY ENGINEER
- **Responsibilities:** ship `OutcomeTelemetry.Annotate`; register `dsr.application.outcome`
  metric; wire pipeline enrichment at exactly one seam.
- **Deliverables:**
  - `Dsr.Architecture.Observability/OutcomeTelemetry.cs`.
  - Metric registration in `Dsr.Architecture.Observability` DI module.
  - Schema doc promoted from draft to committed.
- **Dependencies:** APPLICATION ENGINEER behavior pipeline shape.

### API ENGINEER
- **Responsibilities:** ship `ProblemDetailsMapper` in a *new edge assembly* if one does not
  exist; do not touch Application or Domain.
- **Deliverables:**
  - `Dsr.Architecture.Api/ProblemDetails/OutcomeProblemDetailsMapper.cs`.
  - Minimal DI helper `AddOutcomeProblemDetails()`.
  - One extension method `Outcome<T>.ToActionResult()` in the edge assembly only.
- **Dependencies:** ARCHITECT approval; `ErrorCategory` enum stable.

### MIGRATION ENGINEER
- **Responsibilities:** adapters, flag plumbing, analyzer promotion, catalog governance.
- **Deliverables:**
  - `Result<T>.ToOutcome()` / `Outcome<T>.ToLegacyResult()` adapter suite with round-trip tests.
  - Analyzer `DSR_RES_001`: flags `new ErrorCode("dsr.*")` outside framework assembly.
  - Analyzer `DSR_RES_002`: flags `new Error(code: string)` — compile-time forbidden.
  - `BannedApis.txt` extended for V1 in new-file contexts.
- **Dependencies:** ARCHITECT approval; APPLICATION ENGINEER V2 surface.

### CODE AUDITOR
- **Responsibilities:** extend ApiCompat baseline for the new surface; author the conformance
  CI job; gate the flag flip.
- **Deliverables:**
  - Updated `ApiCompat` baseline including V2 additive surface.
  - CI job `outcome-conformance` running the persistence matrix.
  - CI job `outcome-round-trip` running serialization round-trip tests.
- **Dependencies:** all engineers' deliverables.

---

## 3. Execution Plan (Detailed)

1. **ARCHITECT** ratifies: V2 public shape, `ErrorCategory` values, `ErrorCode` catalog seed
   (`dsr.persistence.concurrency`, `dsr.persistence.unique_violation`, `dsr.persistence.transient`,
   `dsr.persistence.unknown`, `dsr.spec.translation_failed`, `dsr.validation.failed`,
   `dsr.authz.unauthorized`, `dsr.authz.forbidden`, `dsr.resource.not_found`,
   `dsr.business_rule.violated`, `dsr.integration.upstream_error`, `dsr.critical.unknown`).
2. **APPLICATION ENGINEER** lands V2 types (`Outcome<T>`, `Error`, `ErrorCategory`, `ErrorCode`,
   `IResult` v2) as `readonly record struct`/`sealed record` with source-gen JSON.
3. [‖] **MIGRATION ENGINEER** writes adapters + tests (round-trip V1→V2→V1 on representative cases).
4. [‖] **DOMAIN GUARDIAN** ships V2 `ValidationCollector` and `Applicative` helpers.
5. [‖] **INFRASTRUCTURE ENGINEER** authors the three provider translators and the conformance matrix.
6. [‖] **OBSERVABILITY ENGINEER** ships `OutcomeTelemetry.Annotate`.
7. [‖] **API ENGINEER** ships `Dsr.Architecture.Api` edge package with mapper.
8. **APPLICATION ENGINEER** rewrites every behavior with a V2 path, guarded by `UseV2Outcome`.
   V1 path unchanged. `ExceptionHandlingBehavior` calls `IErrorPolicy` for V2.
9. **DISTRIBUTED SYSTEMS ENGINEER** wires `DefaultConsumerRetryPolicy` and `OutcomeIdempotencyStore`
   under the flag.
10. **CODE AUDITOR** extends the baseline; spins up `outcome-conformance` and
    `outcome-round-trip` jobs.
11. **Integration validation:** stand up a throwaway greenfield test service in-repo under
    `samples/GreenfieldOutcomeService/` that exercises the full pipeline with `UseV2Outcome=true`,
    deleted before Phase 3.
12. **ARCHITECT** signs off Phase 1 exit.

Steps 3–7 are maximally parallel after step 2. Step 8 depends on 3–6. Step 11 depends on all.

---

## 4. Code-Level Actions

### New files (structural skeleton only)

```
src/Dsr.Architecture.Result/V2/
  Outcome.cs                     // readonly record struct Outcome<T>
  Outcome.NonGeneric.cs          // non-generic Outcome alias
  Error.cs                       // sealed record Error(ErrorCode Code, ErrorCategory Category, string Message, Exception? Cause)
  ErrorCategory.cs               // enum: Validation, BusinessRule, Conflict, NotFound, Unauthorized, Forbidden, Concurrency, Integration, Unavailable, Critical
  ErrorCode.cs                   // readonly record struct ErrorCode(string Namespace, string Key) + catalog constants
  ErrorCatalog.cs                // static class with Dsr.* codes
  OutcomeJsonSerializerContext.cs// [JsonSerializable], [JsonDerivedType(typeof(PagedOutcome<>))]
  Functional/
    OutcomeMap.cs                // Map
    OutcomeBind.cs               // Bind
    OutcomeMatch.cs              // Match (exhaustive)
    OutcomeEnsure.cs             // Ensure
    OutcomeTap.cs                // Tap / TapError
    OutcomeRecover.cs            // Recover
    OutcomeTry.cs                // Try (exception → Outcome)
    OutcomeCombine.cs            // Combine (applicative)
    TaskOutcomeExtensions.cs     // ValueTask<Outcome<T>> extensions
  Paging/
    PagedOutcome.cs              // composition: Outcome<T> + PageInfo
  Adapters/
    LegacyResultAdapter.cs       // ToOutcome / ToLegacyResult

src/Dsr.Architecture.Application/Behaviors/V2/
  ValidationBehaviorV2.cs
  AuthorizationBehaviorV2.cs
  IdempotencyBehaviorV2.cs
  TransactionBehaviorV2.cs
  DomainEventDispatchBehaviorV2.cs
  MetricsBehaviorV2.cs
  LoggingBehaviorV2.cs
  ExceptionHandlingBehaviorV2.cs
  ApplicationPipelineOptions.cs  // UseV2Outcome flag

src/Dsr.Architecture.Application/Validation/V2/
  FluentValidationAdapter.cs     // produces Error[]
  ValidationCollectorV2.cs

src/Dsr.Architecture.Application/ErrorPolicy/
  DefaultErrorPolicy.cs          // implements IErrorPolicy over V2

src/Dsr.Architecture.Persistence.EntityFrameworkCore/Errors/
  EfErrorTranslator.cs

src/Dsr.Architecture.Persistence.Mongo/Errors/
  MongoErrorTranslator.cs

src/Dsr.Architecture.Persistence.Dapper/Errors/
  DapperErrorTranslator.cs

src/Dsr.Architecture.Observability/Outcome/
  OutcomeTelemetry.cs
  OutcomeMetrics.cs              // dsr.application.outcome counter

src/Dsr.Architecture.Api/                      // new edge assembly
  Dsr.Architecture.Api.csproj
  ProblemDetails/
    OutcomeProblemDetailsMapper.cs
    OutcomeActionResultExtensions.cs
  DependencyInjection/
    AddOutcomeProblemDetails.cs

src/Dsr.Architecture.Infrastructure.EDA/V2/
  Retry/DefaultConsumerRetryPolicy.cs
  Idempotency/OutcomeIdempotencyStore.cs

src/Dsr.Architecture.*.Analyzers/
  ErrorCodeNamespaceAnalyzer.cs  // DSR_RES_001
  ErrorConstructionAnalyzer.cs   // DSR_RES_002
```

### Updated files

| File                                                                 | Change                                                                  |
| -------------------------------------------------------------------- | ----------------------------------------------------------------------- |
| `src/Dsr.Architecture.Application/Behaviors/*`                       | Register V1 or V2 behaviors based on `UseV2Outcome`                     |
| `src/Dsr.Architecture.Application/DependencyInjection/*`             | Flag-gated DI wiring                                                    |
| `src/Dsr.Architecture.Persistence.*/Repositories/*`                  | Additive V2 overloads returning `ValueTask<Result<T>>` v2               |
| `src/Dsr.Architecture.Persistence.Abstractions/IWriteRepository.cs`  | Additive V2 members; V1 unchanged                                       |
| `src/Dsr.Architecture.Observability/DependencyInjection.cs`          | Register `OutcomeTelemetry` + metric                                    |
| `BannedApis.txt`                                                     | Extend with V1 members for new-file usage                               |
| `DEPRECATIONS.md`                                                    | Update target version if slipped                                        |

### Key interfaces/classes (introduced)

- `public interface IResult` (V2) — `bool IsSuccess`, `IReadOnlyList<Error> Errors`, `CorrelationId`, `ErrorCategory? PrimaryCategory`.
- `public interface IResult<out T> : IResult` — `T? Value`.
- `public readonly record struct Outcome<T> : IResult<T>`.
- `public sealed record Error(ErrorCode Code, ErrorCategory Category, string Message, Exception? Cause = null)`.
- `public readonly record struct ErrorCode(string Namespace, string Key)`.
- `public interface IErrorPolicy` (already exists) — V2-aware methods.
- `public interface IConsumerRetryPolicy` — `RetryDecision Classify(IResult, int attempt)`.
- `public sealed class ApplicationPipelineOptions { public bool UseV2Outcome { get; init; } = false; }`.

---

## 5. Risks & Failure Modes

| Risk                                                                                             | Detection                                                   | Mitigation                                                                                 |
| ------------------------------------------------------------------------------------------------ | ----------------------------------------------------------- | ------------------------------------------------------------------------------------------ |
| Source-gen JSON context misses a polymorphic case                                                | Round-trip tests fail                                       | Make round-trip tests exhaustive over every `Error` subtype and `PagedOutcome`             |
| Flag flip accidentally happens in a downstream service                                           | CODE AUDITOR integration test scans for flag setting         | Default `false`; log a `Warning` once on startup when set to `true`                        |
| Adapter V1↔V2 loses information on HTTP-flavored `ResultStatus` values                           | Round-trip tests                                            | Define lossy mapping explicitly; document loss in adapter XML docs                         |
| Conformance matrix flakes on Mongo Testcontainers (replica set startup)                          | CI flake rate                                               | Retry Testcontainers startup via fixture; never retry the test body                        |
| `Outcome<T>` as `readonly record struct` boxes on `Task<Outcome<T>>`                             | Benchmarks show allocation regression                       | Standardize on `ValueTask<Outcome<T>>` per `ResultPlan.md §8 T2`                           |
| `PagedOutcome<T>` composition breaks covariance expectations                                     | ApiCompat + downstream build                                | Provide explicit `IPagedOutcome<out T>` interface, not inheritance                         |
| Catalog seed has semantic collisions (e.g. `concurrency` vs `conflict`)                          | CODE AUDITOR review + analyzer                              | ARCHITECT ratifies the seed; disallow consumer `dsr.*` via `DSR_RES_001`                   |
| Observability metric cardinality explodes if `code` tag is misused                               | Metric registry dashboards                                  | Catalog-closed; analyzer forbids dynamic `ErrorCode` construction in consumer assemblies   |

---

## 6. Validation Checkpoints

**Exit criteria (all must be true):**

1. `Dsr.Architecture.Result.V2` surface ratified; ApiCompat baseline updated.
2. Round-trip tests green for every catalog code and `PagedOutcome<T>`.
3. Conformance matrix (`outcome-conformance`) green on EF + Mongo + Dapper Testcontainers.
4. Greenfield sample service in `samples/GreenfieldOutcomeService/` passes end-to-end with
   `UseV2Outcome=true` and fails closed when producing unmapped categories.
5. Existing integration tests green with `UseV2Outcome=false` (default).
6. `DSR_RES_001` and `DSR_RES_002` at `warning` severity in CI.
7. `dsr.application.outcome` metric emits in the sample service with bounded tag set.
8. `ProblemDetailsMapper` reachable *only* from `Dsr.Architecture.Api`; analyzer rejects
   references from any other assembly.
9. `ARCHITECT` sign-off in release tag.

**Tests / invariants to assert:**

- `I1` — Every `Outcome<T>` instance satisfies `IsSuccess ^ IsFailure`. Property-based test.
- `I2` — `Outcome<T>` has no public setter and no mutation surface. Reflection-based test.
- `I3` — `new Error(new ErrorCode("ad-hoc", ...))` in a consumer assembly is a compile error.
- `I9` — JSON round-trip byte-equality over a canonical corpus (every catalog code, empty
  and populated `PagedOutcome`).
- Conformance (`Cardinal Rule 4`): EF/Mongo/Dapper produce identical `(Code, Category)` for
  each logical failure in the matrix.
- Pipeline: handler that returns `Result.Failure` is not committed (EF + Mongo Testcontainers).
- Pipeline: uncaught exception → `IErrorPolicy.HandleException` → `Outcome.Critical`.
- Idempotency replay byte-equality with V2 source-gen envelope.
- HTTP: `OutcomeProblemDetailsMapper` never constructed without `Dsr.Architecture.Api` reference.

---

## 7. Rollback Strategy

- **Feature flag off:** flipping `UseV2Outcome=false` restores Phase 0 behavior. All V2 code
  becomes unreachable in production. This is the primary rollback lever.
- **Revert V2 surface:** if the entire V2 design is rejected mid-phase, revert the V2 namespace
  and adapter commits. V1 is untouched.
- **Rollback conformance changes:** provider translators are additive; removing them does not
  break V1 signatures. Keep the conformance tests quarantined, not deleted.
- **Destructive action gates:** deleting `samples/GreenfieldOutcomeService/` or rewriting
  ApiCompat baselines requires ARCHITECT sign-off.

Phase 1 is fully reversible. Phase 2 begins only after one full release cycle at
`UseV2Outcome=false` in production and at least one consumer running `UseV2Outcome=true`.

---

# PHASE 2 — Incremental Refactor

## 1. Phase Objective

Migrate *internal* producers and consumers of outcome to V2, module by module, in dependency
order (per `CLAUDE.md §C`). Flip `UseV2Outcome` default to `true` at the minor bump. V1 stays
as the public-facing shim. No consumer service is forced to change; every framework module
speaks V2 internally.

**Duration target:** one to two minor releases.
**Success metric:** every in-repo module produces and consumes V2; V1 remains only as a
public-facing adapter surface.

---

## 2. Agent Task Breakdown

### ARCHITECT
- Arbitrate every ordering deviation; approve the flag flip at the minor bump.

### DOMAIN GUARDIAN
- Migrate Domain aggregates to produce V2 `Error` via `ValidationCollectorV2`.
- Promote `DSR_DOM_001` from `info` → `warning`.
- Deliver: updated aggregates, migration diff, backlog closeouts.

### APPLICATION ENGINEER
- Flip `UseV2Outcome` default to `true`.
- Delete V1 behavior variants once Phase 2.5 checkpoint is passed.
- Keep V1 surface exposed at the public boundary via adapters.
- Deliver: unified behavior pipeline; V1 behaviors marked `[Obsolete]`.

### INFRASTRUCTURE ENGINEER
- Migrate providers so V2 overloads become the *canonical* path internally.
- V1 repository signatures are implemented by delegating to V2 and adapting.
- Deliver: refactored provider internals; ApiCompat confirms V1 public surface unchanged.

### DISTRIBUTED SYSTEMS ENGINEER
- Migrate `MediatorConsumerDispatcher`, retry middleware, idempotency middleware to V2.
- Delete string-regex retry classifiers (grandfathered up to this phase).
- Deliver: unified consumer pipeline on V2.

### OBSERVABILITY ENGINEER
- Flip the pipeline enrichment seam to V2 exclusively; retire V1 enrichment paths.
- Deliver: `OutcomeTelemetry` is the only enrichment path.

### API ENGINEER
- `OutcomeProblemDetailsMapper` becomes the mandatory outbound translator in any in-repo sample.
- Deliver: V1 `Result`→HTTP paths marked `[Obsolete]` in consumer sample code.

### MIGRATION ENGINEER
- Promote `DSR_RES_001`/`DSR_RES_002` to `warning`; introduce `DSR_RES_003` (no V1
  construction in new files).
- Publish dual-stack tests proving V1/V2 observable equivalence on a baseline scenario set.
- Deliver: migration playbook `docs/Refactors/Application/ResultMigrationPlaybook.md`.

### CODE AUDITOR
- Run ApiCompat after every module migration; zero drift in V1 public surface.
- Extend `outcome-conformance` to include EDA retry/idempotency scenarios.
- Author regression suite `outcome-dual-stack-equivalence` that disappears in Phase 3.

---

## 3. Execution Plan (Detailed)

Migration order follows dependency direction (inner first):

1. **Domain** — `DOMAIN GUARDIAN` migrates aggregates and invariants to V2.
2. **Persistence.Abstractions** — `INFRASTRUCTURE ENGINEER` makes V2 overloads canonical
   internally.
3. **Persistence providers (EF, Mongo, Dapper)** — `INFRASTRUCTURE ENGINEER` migrates
   implementations, keeping V1 signatures as adapters.
4. **Specifications** — `INFRASTRUCTURE ENGINEER` routes evaluator failures through V2.
5. **Application behaviors** — `APPLICATION ENGINEER` flips `UseV2Outcome` default to `true`.
   Once production usage confirms no regression, V1 behavior classes are deleted.
6. **EDA consumer pipeline** — `DISTRIBUTED SYSTEMS ENGINEER` migrates retry classifier and
   idempotency store.
7. **API boundary (in-repo samples only)** — `API ENGINEER` ensures no sample bypasses
   `OutcomeProblemDetailsMapper`.

After each module ships:
- `CODE AUDITOR` runs ApiCompat, conformance matrix, and dual-stack equivalence suite.
- `MIGRATION ENGINEER` updates the playbook with the migration diff.
- `ARCHITECT` signs off on the per-module exit before the next module begins.

Parallelism: steps 2 and 4 can run in parallel after step 1 completes. Step 6 can run in parallel with step 5's second half (after flag flip).

---

## 4. Code-Level Actions

### Modified (per module)

| Module                                           | Change                                                                              |
| ------------------------------------------------ | ----------------------------------------------------------------------------------- |
| `Dsr.Architecture.Domain/*`                      | Invariants use `ValidationCollectorV2`; `DomainException` only for unexpected       |
| `Dsr.Architecture.Persistence.Abstractions/*`    | V2 signatures canonical; V1 as default-interface adapter where allowed              |
| `Dsr.Architecture.Persistence.EntityFrameworkCore/*` | Implementations return `Outcome<T>`; exception translation via `EfErrorTranslator` |
| `Dsr.Architecture.Persistence.Mongo/*`           | Idem                                                                                |
| `Dsr.Architecture.Persistence.Dapper/*`          | Idem                                                                                |
| `Dsr.Architecture.Domain.Specifications/*`       | Evaluator returns `Outcome<IReadOnlyList<T>>`; translation failures → `Integration` |
| `Dsr.Architecture.Application/Behaviors/*`       | V1 variants marked `[Obsolete]`, deleted once default flip holds                    |
| `Dsr.Architecture.Application/DependencyInjection/*` | Flip flag default; adjust registrations                                         |
| `Dsr.Architecture.Infrastructure.EDA/*`          | Retry + idempotency on V2                                                           |

### New

- `tests/.../DualStackEquivalenceTests.cs` — V1/V2 parity suite, deleted in Phase 3.
- `docs/Refactors/Application/ResultMigrationPlaybook.md` — consumer-facing playbook draft.
- `tests/.../OutcomeConformance.EDA.cs` — retry/idempotency conformance added to the matrix.

### Deleted (at end of Phase 2)

- V1 `ValidationBehavior`, V1 `TransactionBehavior`, V1 `IdempotencyBehavior`,
  V1 `ExceptionHandlingBehavior` — all internal, all replaced by V2.
- V1 retry classifier (string-regex based).

V1 *public* `Result<T>` type persists; only V1 *internals* are removed.

---

## 5. Risks & Failure Modes

| Risk                                                                                 | Detection                                                      | Mitigation                                                                   |
| ------------------------------------------------------------------------------------ | -------------------------------------------------------------- | ---------------------------------------------------------------------------- |
| Flag flip to `true` surfaces latent V2 bugs                                          | Dual-stack equivalence suite in CI                              | Keep flag flippable for one release; require one consumer canary            |
| Module migration breaks public surface unintentionally                                | ApiCompat after every module PR                                 | One module per PR; ApiCompat gate blocks merge                               |
| Specification evaluator refactor alters query shapes                                  | `query-shape-validator` skill + golden traces                   | Golden-trace test pinning generated SQL / Mongo BSON                         |
| EDA idempotency store key format changes break in-flight dedup windows                | Staged rollout with shadow keys                                 | Dual-write old+new key for one release; purge old after                      |
| Domain aggregates' dual-channel transition leaves half-migrated aggregates            | `DOMAIN GUARDIAN` per-aggregate checklist in backlog            | Migrate aggregate-by-aggregate, each PR closes one backlog item              |
| Consumer teams see warning noise from `DSR_RES_*` at `warning`                         | Downstream CI reports                                           | Provide playbook; pre-announce the promotion                                  |

---

## 6. Validation Checkpoints

**Exit criteria:**

1. All in-repo modules produce and consume V2 internally.
2. `UseV2Outcome` default is `true`; flag still flippable.
3. V1 internal behaviors deleted; V1 public surface intact per ApiCompat.
4. Dual-stack equivalence suite green for the baseline scenario set.
5. Conformance matrix extended to include EDA scenarios, green on all providers.
6. `DSR_DOM_001`, `DSR_RES_001`, `DSR_RES_002` at `warning`.
7. At least one downstream consumer has run on the flag for a full release cycle without regression.
8. `ResultMigrationPlaybook.md` complete with Roslyn code-fix preview.
9. `ARCHITECT` sign-off.

**Tests / invariants:**

- V1/V2 equivalence across: validation failure, business rule failure, concurrency conflict,
  transient provider error, translation failure, unauthorized, forbidden, unexpected exception.
- Cross-provider parity across EDA retry decisions for identical logical failures.
- Golden-trace SQL/BSON stability pre- and post-migration.
- Specification translation failure produces `dsr.spec.translation_failed / Integration`.
- No new `[Obsolete]` member without a target removal version (automated check).

---

## 7. Rollback Strategy

- **Per-module rollback:** revert the module migration PR; `UseV2Outcome=false` remains the
  escape hatch. Until step 5 (flag flip), every V1 path is live.
- **Post flag-flip rollback:** the flag still exists; flipping to `false` reverts behavior,
  at the cost of re-enabling old telemetry schema. Communicate to OBSERVABILITY.
- **Domain migration rollback:** aggregate migration PRs are per-aggregate and individually
  revertible.
- **Deletion of V1 internals** happens *only* after the flag flip has been stable for one full
  release cycle in production. Deletion is the last commit of Phase 2 and is itself
  revertible until Phase 3 renames land.

---

# PHASE 3 — Full Replacement

## 1. Phase Objective

Delete V1. Rename V2 to the canonical `Dsr.Architecture.Result` namespace. Ship a major
version bump with Roslyn code-fixes for consumers. This is the point of no return.

**Duration target:** single major release.
**Success metric:** zero `[Obsolete]` markers tied to the Result model; zero dual paths;
conformance suites green; code-fix migration tool published; downstream consumers signed off.

---

## 2. Agent Task Breakdown

### ARCHITECT
- Chair the downstream-consumer sign-off meeting; ratify removal of V1.
- Approve `TryCatch` disposition: delete or independent role.

### DOMAIN GUARDIAN
- Promote `DSR_DOM_001` to `error`. Delete all remaining `DomainException` exceptions that
  are not justified as "unexpected".

### APPLICATION ENGINEER
- Rename `Dsr.Architecture.Result.V2.*` → `Dsr.Architecture.Result.*`. Delete V1 types.
- Remove `ApplicationPipelineOptions.UseV2Outcome`. Pipeline is singular.
- Delete V1 adapters.

### INFRASTRUCTURE ENGINEER
- Remove V1 repository overloads; canonical V2 signatures become the only signatures.

### DISTRIBUTED SYSTEMS ENGINEER
- Remove string-regex retry classifier vestiges. Confirm EDA consumer pipeline is singular.

### OBSERVABILITY ENGINEER
- Remove V1 telemetry paths. Confirm single enrichment seam.

### API ENGINEER
- Confirm `Dsr.Architecture.Api` is the only assembly referencing HTTP types. Add an analyzer
  enforcing it.

### MIGRATION ENGINEER
- Ship the Roslyn code-fix NuGet package `Dsr.Architecture.ResultMigration.Analyzers`.
- Update `DEPRECATIONS.md` with removal record per `CLAUDE.md §C.5`.
- Evaluate `Dsr.Architecture.TryCatch`:
  - If it existed solely to bridge exceptions and results, delete it.
  - If it has earned an independent role (async-safe exception boundary, for example),
    document that role and keep it.

### CODE AUDITOR
- ApiCompat produces a major-version diff report. Publish it in the release notes.
- Final conformance run across all providers and EDA scenarios.
- Sign off that no `[Obsolete]` marker is tied to the removed V1 surface.

---

## 3. Execution Plan (Detailed)

1. **ARCHITECT** convenes the downstream sign-off meeting. Each downstream team confirms
   readiness on V2 (previously running on `UseV2Outcome=true` for at least one release).
2. **MIGRATION ENGINEER** publishes the Roslyn code-fix analyzers package with these fixers:
   - Rewrite `Result.Error(string)` → `Result.Failure(Error.From(catalogCode))` with a
     placeholder code and a warning requiring manual resolution.
   - Suggest `GetValueOrThrow()` where `result.Value` was accessed without null check.
   - Delete unused `using Dsr.Architecture.Result.V2;` after rename.
   - Emit a hard error for implicit conversion usages (now deleted).
3. [‖] **APPLICATION / INFRASTRUCTURE / DISTRIBUTED / OBSERVABILITY / API** engineers
   execute their deletions in a single coordinated PR. All deletions happen atomically; the
   repo moves from "dual model" to "single model" in one commit.
4. **MIGRATION ENGINEER** executes the namespace rename via Roslyn (`Dsr.Architecture.Result.V2`
   → `Dsr.Architecture.Result`).
5. **ARCHITECT** decides on `TryCatch`. If delete: `MIGRATION ENGINEER` runs the deletion PR.
   If keep: `MIGRATION ENGINEER` documents its independent role in its README and adds an
   `ArchUnit`-style guard that prevents it from drifting back into bridging duty.
6. **CODE AUDITOR** runs the complete suite (unit, integration, conformance, round-trip,
   EDA, specification translation). Runs ApiCompat and publishes the major-version diff.
7. **ARCHITECT** tags the major release.

Parallelism: all deletions in step 3 are one atomic commit. Steps 2 and 5 are parallelizable
ahead of step 3.

---

## 4. Code-Level Actions

### Renamed

- `Dsr.Architecture.Result.V2.*` → `Dsr.Architecture.Result.*` (whole namespace).
- Types that kept the `V2` suffix (behaviors, adapters) lose the suffix.

### Deleted

- `src/Dsr.Architecture.Result/Result.cs` (V1) and all V1 siblings.
- `src/Dsr.Architecture.Result/Adapters/LegacyResultAdapter.cs`.
- `src/Dsr.Architecture.Application/Behaviors/V2/` suffix (rename).
- `ApplicationPipelineOptions.UseV2Outcome` (both type and references).
- V1 repository overloads.
- V1 telemetry paths.
- Dual-stack equivalence test suite.
- `Dsr.Architecture.TryCatch` (conditional on ARCHITECT decision).

### Created

- `Dsr.Architecture.ResultMigration.Analyzers` (new NuGet package) with code-fix providers.
- `docs/Refactors/Application/ResultMigrationPlaybook.md` promoted to release-notes blog post.
- Analyzer `DSR_API_001`: no HTTP type reference outside `Dsr.Architecture.Api`.

### Updated

- `DEPRECATIONS.md`: removal record for every V1 member.
- `CHANGELOG.md`: major-version entry.
- `README.md`: new namespace examples (framework-author only; no consumer guide per CLAUDE.md §A).

---

## 5. Risks & Failure Modes

| Risk                                                                                         | Detection                                                  | Mitigation                                                                   |
| -------------------------------------------------------------------------------------------- | ---------------------------------------------------------- | ---------------------------------------------------------------------------- |
| Downstream consumer is not ready at cut date                                                 | Sign-off meeting records                                   | Extend Phase 2 by one release; never cut Phase 3 without unanimous sign-off  |
| Roslyn code-fix produces semantically incorrect rewrites                                     | Unit tests per fixer; dry-run on downstream repos          | Ship as `info` first; promote after one release of voluntary adoption       |
| Namespace rename breaks binary compat beyond what ApiCompat caught                           | SemVer major diff report                                   | Major bump is explicit; release notes are unambiguous                       |
| `TryCatch` deletion removes unexpected-but-relied-on behavior                                | Downstream build signals                                   | Grep downstream code before deletion; require ARCHITECT written approval    |
| Analyzer `DSR_API_001` produces noise in legacy consumer code                                | Downstream CI                                              | Ship analyzer only in the new `Dsr.Architecture.Api` package                |
| Conformance matrix drifts at the last moment due to rename                                   | Final CI run before tag                                    | Freeze code 48h before tag; only release-branch fixes allowed               |

---

## 6. Validation Checkpoints

**Exit criteria:**

1. V1 namespace and types do not exist in the repo.
2. No `[Obsolete]` marker references a V1 Result type.
3. `UseV2Outcome` flag removed from codebase and configuration schemas.
4. Roslyn code-fix package published and verified against at least one downstream consumer.
5. Conformance matrix green on all providers and all EDA scenarios.
6. Round-trip tests green on the full catalog.
7. `DSR_DOM_001` at `error`; `DSR_RES_001`, `DSR_RES_002`, `DSR_API_001` at `error` in framework
   assemblies (consumer severity stays at `warning` per `CLAUDE.md §C.3`).
8. `Dsr.Architecture.TryCatch` decision ratified and executed.
9. Major-version diff report published.
10. `ARCHITECT` tag on the release.

**Tests / invariants:**

- Compilation: `Result<T>` references resolve to the V2-shaped type in the canonical namespace.
- ApiCompat: major diff is declared and matches intent (removals + semantic changes only).
- Conformance: identical logical failures produce identical `(Code, Category)` across all
  providers and all EDA retry decisions.
- Serialization: full catalog round-trips byte-exact.
- Observability: no metric or log field references removed V1 schema.
- Analyzer: any attempt to reintroduce V1 shape (e.g., `implicit operator T(Result<T>)`) fails
  the build.

---

## 7. Rollback Strategy

Phase 3 is the point of no return. Rollback options are degraded:

- **Pre-tag rollback:** abandon the release branch; return to the last Phase 2 tag.
  Downstream consumers unaffected because the major version was not published.
- **Post-tag rollback:** a new patch is not a rollback. The only real recourse is publishing
  a new major version that re-exposes V1 as a compat shim — an expensive, explicit decision
  that requires ARCHITECT and release-manager approval.
- **Roslyn code-fix rollback:** the package is un-listable on NuGet; rename incident PR
  reverts the rename in the next minor if done before downstream adoption.
- **`TryCatch` deletion rollback:** if deletion proves premature, republish the package from
  the pre-deletion tag as a minor bump; it is not on the Result critical path.

Destructive actions required by Phase 3 (deletions, renames, package unlisting) all require
ARCHITECT written authorization and a logged rollback plan before execution.

---

# Cross-Phase Guarantees

| Invariant                                                                                | Enforced by                                               |
| ---------------------------------------------------------------------------------------- | --------------------------------------------------------- |
| No HTTP concerns leak outside `Dsr.Architecture.Api`                                     | `DSR_API_001` (Phase 3), code review (earlier)            |
| No exceptions-as-control-flow in framework seams on the happy path                       | `DSR_DOM_001` + code review + `IErrorPolicy` coverage     |
| Cross-provider parity on `(Code, Category)`                                              | `outcome-conformance` CI (from Phase 1 onward)            |
| Wire-format round-trip byte-equality                                                     | `outcome-round-trip` CI (from Phase 1 onward)             |
| Bounded metric cardinality                                                               | Closed catalog + `DSR_RES_001`                            |
| No public surface additions on `Dsr.Architecture.Result` mid-migration                   | `result-surface-freeze` CI (from Phase 0 onward)          |
| Correlation ID inherited at ingress, never fabricated                                    | Pipeline test + code review                               |
| Transaction commit iff `IsSuccess`                                                        | Integration tests on EF + Mongo Testcontainers            |
| Idempotency replay byte-exact                                                             | Dedicated replay test (from Phase 0 onward)               |

---

# Final Notes

This execution plan is opinionated and optimized for *real engineering teams under
production load*, not for theoretical perfection. The plan chooses:

- **Dual-stack with a hard sunset** over a big-bang migration.
- **One assembly, two namespaces** over package proliferation.
- **Conformance-by-test** over conformance-by-documentation.
- **Analyzers at `info` → `warning` → `error`** over immediate enforcement.
- **Feature flag as a gate** over feature flag as a configuration surface.
- **ARCHITECT sign-off per phase** over unilateral engineering decisions.

Commit to this plan or keep the current model. The hybrid is the worst outcome — the plan
eliminates the hybrid on a schedule, not on hope.
