# Macro Plan

## 1. Feature Decomposition
- A. Close C-1: the one-handler guarantee covers the whole container (code, the only behavioral change)
  - A.1 Handler registration state accumulates across all `AddDsrApplication` calls on one service collection. Today each call keeps its own state and the first entry silently wins.
  - A.2 Duplicate detection runs over the combined registry. A second handler for a use case already mapped in an earlier call fails at startup. The message names the use case, both handler types and both registration sources (the scanned assemblies of each call), in sorted, deterministic order.
  - A.3 Missing-handler detection runs over the combined registry, so a use case found in one call and its handler found in another call compose and dispatch correctly.
  - A.4 Single-call behavior stays as it is today.
  - A.5 The unreachable "handler missing at the innermost step" branch is documented as a defensive guard. It is not tested.
- B. Contract documentation for the clarified guarantee
  - B.1 ADR-REL-020 amendment: the guarantee is container-wide, plus where and when each check runs (duplicates and missing handlers).
  - B.2 The `AddDsrApplication` XML docs say the same thing.
  - B.3 PERF-01: the benchmark verdict is reworded wherever it is cited (ADR, PR evidence, other citations). It becomes "threshold met in one run per side, different SDKs, same 10.0.15 runtime, allocations lower (−176 B per Send, reproduced)", with no timing percentage presented as precise.
- C. Migration and consumer documentation (DX-01, DX-02, DX-03)
  - C.1 The 2.0 release notes warn that MediatR `IPipelineBehavior<,>` implementations still compile but are no longer executed. They show the `IUseCaseBehavior<,>` equivalent and add a migration checklist item.
  - C.2 The Application layer patterns doc and the outcome telemetry schema doc drop the MediatR pipeline description and name the `IUseCase*` contracts.
  - C.3 The Application package README gets a section on declaring a use case and handler, dispatching, and adding a custom behavior. It covers where a behavior added before or after `AddDsrApplication` runs relative to the defaults, and its code is either CI-compiled or marked illustrative.
- D. Verification gaps (QA-01, QA-02, C-1 regressions)
  - D.1 Cross-call composition regressions for duplicates and for a split use case and handler, plus the existing single-call baseline.
  - D.2 A behavior that short-circuits returns its failure through the dispatcher without constructing the handler.
  - D.3 The reachable response-type mismatch branch in the dispatcher.
- E. Backlog bookkeeping
  - E.1 Add an FS-DR-03 entry for a DSR0005-family diagnostic that flags MediatR behaviors.
  - E.2 Record every LOW review finding not closed here, with its review IDs. C-4 goes to the backlog only if the README section from C.3 does not document ordering.
  - E.3 Record ARCH-01, DATA-01, SEC-03 and QA-05 as closed by the C-1 fix.

## 2. Modules Involved
- Dsr.Architecture.Application — it holds the only code change. That is internal use-case handler registration and the invoker registry, which become cumulative and validated across calls, plus the `AddDsrApplication` XML docs and a comment on the dispatcher's defensive guard. Its package README also gets the DX-03 section. No other `src/` project changes. Domain, Specifications, Persistence.Abstractions, Messaging/EDA abstractions, Infrastructure and Result are all untouched.

## 3. Data Flow
Composition time:
1. Each `AddDsrApplication` call scans its assemblies for use cases and handlers.
2. It merges the findings into one shared, internal registration state attached to the service collection, together with which call (which scanned-assembly set) contributed each entry.
3. When a call adds a second handler for a use case that is already mapped, composition fails with the deterministic message (A.2). Nothing is silently dropped.
4. Missing-handler validation needs every call to be known, so it runs once over the final combined state. Where that happens is the key strategic decision (see §5 and §6), and ADR-REL-020 records it.

Send time:
- The dispatch path is unchanged. `IUseCaseDispatcher.SendAsync` looks up the use case in the already-validated registry and runs the fixed behavior order (Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch).
- The handler is still resolved only at the innermost step (decision 13). A short-circuiting behavior returns its failure before that step, so the handler is never constructed.
- No validation work is added per Send.

Documentation flow:
- The ADR amendment is the source of truth.
- The XML docs, release notes, README and the two patterns/telemetry docs restate it. They do not extend it.

## 4. Risks
### 4.1 Architecture Risks
- No end-of-registration hook. `IServiceCollection` has no point where "all calls are known", so missing-handler validation cannot stay entirely inside the call that triggers it. Every option moves that failure somewhere else: to a later `AddDsrApplication` call, to container build, or to first resolution of the registry or dispatcher. Today ADR-REL-020 says `AddDsrApplication` throws, so this is an observable change in the throw site and needs an ADR amendment.
- Deferring the check must not reach the hot path or handler resolution. If validation is deferred to registry or dispatcher materialization, it must run once (singleton construction), never per Send. It must not resolve handlers earlier, because decision 13 and the REL-056/REL-058 repros depend on that timing.
- Behavior with `ValidateOnBuild=true`. That option does not run factory delegates. If missing-handler validation lives in a singleton factory, a missing handler fails only on the first resolution of the dispatcher. That is still before any handler runs, which meets the criterion, but it is not at `BuildServiceProvider`. The ADR must state this precisely.
- Shared state across calls. The cumulative state must be keyed to one service collection, stay internal, and never become static or process-wide. Static state would leak across containers in tests and in consumer hosts.
- Ordering of `TryAdd`. The handler service registration, not only the registry, must keep the first-registered handler consistent with the validated map. Otherwise the dispatcher map and the container's handler registration could disagree.
- No new dependencies. Application may use only the DI abstractions it already references. Any temptation to use a hosting or startup-filter mechanism would add a package edge that is not on the allow-list.

### 4.2 Testing Risks
- The C-1 regressions must be shown failing on the unfixed code. With no DefectRegister entry, there is no quarantined repro to point to. The failing-first evidence has to be produced inside this FeatureSpec and declared in the Micro Plan's expected interim failures.
- Verification must go through the real MS.DI container (`ValidateOnBuild` and `ValidateScopes` on). If missing-handler validation is deferred, the test has to trigger the point where it runs, not just container build.
- The README code from DX-03 must compile in a required CI job or be marked illustrative. If neither, it becomes unverified consumer documentation.
- The 126 quarantined KnownDefect tests must still fail, unchanged, with no trait added or removed. Moving handler resolution timing would silently turn REL-056/REL-058 repros green or red.
- The QA-02 reachable branch needs a type that implements `IUseCase<T>` for two response types. That fixture must not be picked up by other tests' assembly scans and turn them red.
- Every new test must run in a required CI job.

### 4.3 Governance Risks
- C.3 (AT_RISK, agrees with the Pipeline Architect). The public members do not change, but the observable startup semantics of `AddDsrApplication` do: later duplicates now throw, split registrations now succeed, and the throw site for missing handlers may move. Under §B.3 that is an L3 semantic change unless §R.2 applies.
- §R.2 cannot classify this as an L1 defect fix. There is no REL-NNN entry with status REPRODUCES and no `KnownDefect` repro, and the FeatureSpec says so explicitly. The change therefore falls under an amendment to ADR-REL-020.
- Gate 1 delegation (§R.2, Gate 1 under DELEGATE GATE 1). The FeatureSpec amends and implements a recovery ADR, which `macro-approver` may not accept. Gate 1 is expected to escalate to the maintainer. The FeatureSpec's own constraint says "escalation stops the run". This plan does not contradict the Architect's review. It only flags that the delegation probably cannot complete.
- §R.1. The 2.0 surface is unreleased and the change goes from wrong to correct against ADR-REL-020's stated promise. That supports the change on the merits, but it does not remove the requirement for an ADR. The ADR amendment must land in the same PR as any CLAUDE.md edits it requires (none expected).
- C.1. Exposure only if the deferral mechanism pulls in a package outside the Application allow-list, or extends the FS-ARCH-C-01 dated exception. Both are prohibited.
- C.2, C.4, C.5: None. No provider is involved, no persistence abstraction is touched, and no `[Obsolete]` is added. The 1.x MediatR handling is release notes plus backlog, under the §R.1 1.x to 2.0 transition.
- §R.3: None. No package or capability is removed.

## 5. Strategic Options
- Option A, split timing. Duplicates fail eagerly at the call that introduces them, inside `AddDsrApplication`. Missing handlers are checked once over the combined registry when the internal registry singleton is first built (first resolution of the dispatcher).
  - Trade-offs: duplicates keep today's throw site and give the earliest, most precise message. Missing handlers stay off the Send path and are checked before any handler runs.
  - The cost is that a missing handler is no longer reported at `AddDsrApplication` or at `BuildServiceProvider` with `ValidateOnBuild`. The ADR must document the new throw point.
- Option B, everything deferred. Both duplicate and missing-handler validation run once, at registry materialization.
  - Trade-offs: one validation point and simpler state handling.
  - But duplicates also move away from `AddDsrApplication`, so more of the observable behavior changes and the earliest feedback is lost.
- Option C, re-validate on every call. Each call re-checks the combined state, and missing-handler failures are suppressed until a later point.
  - Trade-offs: this keeps more work inside `AddDsrApplication`. But it still needs a final deferred check, because the last call is never known. It only adds complexity on top of A and gains nothing.
- Option D, make it an L1 defect fix. Register C-1 as a REL entry in DefectRegister, with a quarantined `KnownDefect` repro, before fixing it.
  - Trade-offs: this could make the change an L1 defect fix that `macro-approver` may approve.
  - But it adds a register entry and a quarantine step for an unreleased surface. The maintainer has already chosen the ADR-amendment route, and the change still touches ADR-REL-020's wording on where validation runs.

## 6. Recommended Path
- Primary: Option A.
  - Duplicates fail eagerly inside `AddDsrApplication` against the cumulative per-collection state. The message is deterministic and names the use case, both handlers and both scanned-assembly sets.
  - Missing-handler validation runs once over the combined registry when the internal registry is built, before any handler can run, never per Send, and with no change to handler resolution timing.
  - ADR-REL-020 is amended to say the guarantee is container-wide and to state both validation points. The `AddDsrApplication` XML docs match it.
  - The documentation (DX-01/02/03, PERF-01), verification (QA-01/02) and backlog work follow as independent conceptual phases after the composition fix.
  - Gate 1 should be escalated to the maintainer because of the ADR amendment.
- Fallback: Option B, if a correct per-collection cumulative state for eager duplicate detection cannot be achieved without public surface or a new dependency. Both checks would then run at registry materialization, and ADR-REL-020 would record the single deferred validation point.

## Architecture

### 1. Domain Impact
- Aggregates / value objects / domain events (Dsr.Architecture.Domain): none — the spec touches nothing in Domain or Specifications.
- Application composition state (internal `UseCaseHandlerRegistration`, internal `UseCaseInvokerRegistry`, `AddDsrApplication` XML docs): the only code impact. The handler map and use-case set must become cumulative across calls, and validation must run over the combined set. Today each call validates in isolation (UseCaseHandlerRegistration.cs lines 26-49), the registry merge uses `TryAdd` so the first entry silently wins (lines 89-99), and `TryAddTransient` keeps the first handler (line 54).
- Public use-case contracts (`IUseCase<T>`, `IUseCaseHandler<,>`, `IUseCaseBehavior<,>`, `IUseCaseDispatcher`): no type or member change, but the observable startup behavior of `AddDsrApplication` changes: split use case/handler stops failing (wrong → correct against the ADR), and a later-call duplicate goes from silently ignored to failing at startup.

### 2. Layer Boundaries
- Layers touched: Application only (code), plus docs (ADR-REL-020, 2.0 release notes, Application README, docs/Application-Layer-Patterns.md, docs/Observability/OutcomeTelemetrySchema.md, ARCHITECTURE_BACKLOG.md); tests in the Application test / composition test projects through the real MS.DI container.
- Direction of flow: no new edge. Application stays within its fixed allow-list in `.github/scripts/dependency-graph/allowed-edges.json` (Domain, Observability, Persistence.Abstractions, Result, plus the dated exception FS-ARCH-C-01 to Infrastructure.EDA.Abstractions, expires 2027-02-28); the fix must use only `Microsoft.Extensions.DependencyInjection(.Abstractions)` primitives Application already references and must not extend the FS-ARCH-C-01 exception. Domain, Specifications, Persistence.Abstractions, Infrastructure untouched.

### 3. Leakage Risks
- Composition-timing leakage: the spec allows missing-handler validation to run "once all calls are known". `IServiceCollection` has no end-of-registration hook, so any deferral moves the failure from inside `AddDsrApplication` to container build or first resolution, changing where `InvalidOperationException` is thrown, which ADR-REL-020 currently fixes as "makes `AddDsrApplication` throw". That is a semantic change (§B.3) that must be recorded in ADR-REL-020, must not land on the `SendAsync` hot path, and must not move handler resolution ahead of the innermost step (decision 13; REL-056/REL-058 depend on that timing).
- Exception message content: naming both handler types and both scanned-assembly sets keeps the type `InvalidOperationException` and must stay deterministic (sorted, ADR-REL-020 lines 177-178); no new exception type (that would be a contract change).
- Internal-type exposure: the combined registry/validation state must stay `internal`; making `UseCaseInvokerRegistry` or registration state public to support cross-call validation would break `public_surface_delta: none` and the PublicAPI files (RS0016/RS0017).
- Provider types: none — EF Core / Mongo / Dapper / Redis not involved; `providers` is empty.

### 4. Cardinal Rule Review
- C.1: PASS — confined to Application; no project or package reference added outside the allowed-edges.json allow-list.
- C.2: PASS — no provider (EF Core, MongoDB, Dapper, Redis) type involved; changes are Application composition plus docs.
- C.3: AT_RISK — no public member changes, but startup-failure semantics change (later duplicates now throw, split registrations now succeed, validation may move out of `AddDsrApplication`); with no DefectRegister REL entry, §R.2 cannot classify it as an L1 defect fix, so it is an ADR-REL-020 amendment that macro-approver may not accept under DELEGATE GATE 1 (Gate 1 may need to escalate to the maintainer).
- C.4: PASS — no persistence abstraction touched; spec has no provider dimension.
- C.5: PASS — no `[Obsolete]` introduced; 1.x MediatR `IPipelineBehavior` handling stays a release-notes warning plus a backlog diagnostic (FS-DR-03) under the §R.1 1.x→2.0 transition.

### 5. Known-Debt Interaction
- Y — "Verified reliability defects: `docs/Refactors/Reliability/DefectRegister.md`": the fix must keep every quarantined KnownDefect repro failing unchanged (126 tests) and add or remove no trait; REL-056/REL-058 depend on handler resolution timing (ADR-REL-020 decision 13), which the combined validation must not move. C-1 itself has no REL entry, which is the reason the §R.2 classification is AT_RISK in C.3.
