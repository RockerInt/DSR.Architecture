# Macro Plan

## 1. Feature Decomposition
- A. Close C-1: the one-handler guarantee covers the whole container. This is the only behavioral change, and it is in code.
  - A.1 Handler registration state accumulates across all `AddDsrApplication` calls on one service collection. Today each call keeps its own state and the first entry silently wins.
  - A.2 Duplicate detection runs over the combined registry, eagerly, inside the `AddDsrApplication` call that introduces the duplicate. A second handler for a use case already mapped in an earlier call fails at that call. The message names the use case, both handler types and both registration sources (the scanned assemblies of each call), in sorted, deterministic order.
  - A.3 Missing-handler detection runs once over the combined registry, after all calls are known:
    - A.3.1 Primary check point, host start. An internal Application startup validator is registered as a hosted service, following the existing `EdaStartupValidator` pattern in Dsr.Architecture.Infrastructure.EDA. It is inserted ahead of other hosted services and registered only once, however many `AddDsrApplication` calls there are. It runs before any other hosted service and before any request. On failure it stops host start with an actionable message that names each use case without a handler and the scanned assemblies of every call.
    - A.3.2 Fallback for apps without a host. The same combined check runs once, when the internal registry is first built (first resolution of the dispatcher), before any handler can run and never per Send.
    - A.3.3 Both check points share one validation routine over the combined state, so the outcome and message are identical whichever one fires first.
    - A.3.4 A use case found in one call and its handler found in another call compose, pass host start and dispatch to that handler.
  - A.4 Single-call behavior stays as it is today for duplicates and for valid registrations. For a single-call missing handler, the throw site moves from `AddDsrApplication` to host start, or to first dispatcher resolution without a host. ADR-REL-020 records this.
  - A.5 The unreachable "handler missing at the innermost step" branch is documented as a defensive guard. It is not tested.
- B. Contract documentation for the clarified guarantee
  - B.1 ADR-REL-020 amendment, recorded as a maintainer-approved L3 amendment raised by the PR #44 review (no REL entry):
    - the guarantee covers the whole container;
    - where each check runs and why: duplicates at the introducing `AddDsrApplication` call (earliest, most precise feedback); missing handlers at host start through the startup validator (the first point where all calls are known, still before any request); first dispatcher resolution only as the no-host fallback;
    - the new Application package dependency that the hosted validator requires (see §4.3).
  - B.2 DECISIONS.md records the same amendment as maintainer-approved at Gate 1, raised by the PR #44 review, with no REL entry needed.
  - B.3 The `AddDsrApplication` XML docs say the same as B.1.
  - B.4 PERF-01: the benchmark verdict is reworded wherever it is cited (ADR, PR evidence, other citations). It becomes "threshold met in one run per side, different SDKs, same 10.0.15 runtime, allocations lower (−176 B per Send, reproduced)", with no timing percentage presented as precise.
- C. Migration and consumer documentation (DX-01, DX-02, DX-03)
  - C.1 The 2.0 release notes warn that MediatR `IPipelineBehavior<,>` implementations still compile but are no longer executed. They show the `IUseCaseBehavior<,>` equivalent and add a migration checklist item. The release notes also state where missing-handler and duplicate failures now surface (B.1).
  - C.2 The Application layer patterns doc and the outcome telemetry schema doc drop the MediatR pipeline description and name the `IUseCase*` contracts.
  - C.3 DX-03 stays in scope. The Application package README gets a section on declaring a use case and handler, dispatching, and adding a custom behavior. It covers where a behavior added before or after `AddDsrApplication` runs relative to the defaults. Its code is either compiled in CI or marked illustrative.
- D. Verification gaps (QA-01, QA-02, C-1 regressions)
  - D.1 Cross-call composition regressions:
    - duplicates across calls fail at the introducing call;
    - a missing handler fails at host start;
    - a use case and handler split across calls pass host start and dispatch;
    - without a host, a missing handler fails at first dispatcher resolution;
    - the existing single-call baseline still holds.
  - D.2 A behavior that short-circuits returns its failure through the dispatcher without constructing the handler.
  - D.3 The reachable response-type mismatch branch in the dispatcher.
- E. Backlog bookkeeping
  - E.1 Add an FS-DR-03 entry for a DSR0005-family diagnostic that flags MediatR behaviors.
  - E.2 Record every LOW review finding not closed here, with its review IDs. C-4 goes to the backlog only if the README section from C.3 does not document ordering.
  - E.3 Record ARCH-01, DATA-01, SEC-03 and QA-05 as closed by the C-1 fix.

## 2. Modules Involved
- Dsr.Architecture.Application holds the only code change:
  - internal use-case handler registration and the invoker registry, which become cumulative and validated across calls;
  - a new internal startup validator registered as a hosted service;
  - the `AddDsrApplication` XML docs and a comment on the dispatcher's defensive guard;
  - one new package dependency, Microsoft.Extensions.Hosting.Abstractions, which is the home of `IHostedService`. It is centrally pinned already, not forbidden by the dependency-graph allow-list, and adds no project reference. It conflicts with FeatureSpec acceptance criterion 1 (see §4.3).
  - The package README also gets the DX-03 section.
- Dsr.Architecture.Infrastructure.EDA is a pattern reference only. Its `EdaStartupValidator` registration pattern is followed, not referenced, and the module is not modified.
- No other `src/` project changes. Domain, Specifications, Persistence.Abstractions, the Messaging/EDA abstractions, Infrastructure and Result are untouched.

## 3. Data Flow
Composition time:
1. Each `AddDsrApplication` call scans its assemblies for use cases and handlers.
2. It merges the findings into one shared, internal registration state attached to the service collection, and records which call (which scanned-assembly set) contributed each entry.
3. If a call adds a second handler for a use case that is already mapped, that call fails with the deterministic message (A.2). Nothing is silently dropped.
4. The first call also registers the internal startup validator once, ahead of other hosted services. Later calls do not register it again.
5. The missing-handler check is not run during composition, because later calls may still supply the handler.

Host start (apps with a generic or web host):
6. The startup validator runs before every other hosted service and before the server accepts requests.
7. It runs the combined missing-handler check over the final registration state, without resolving any handler.
8. On failure it throws, so host start is aborted with a message naming each use case without a handler and the scanned assemblies of every call.
9. On success the combined state is marked validated, so the fallback in step 10 does not repeat the work.

No host (fallback):
10. On first resolution of the dispatcher, the internal registry is built once (singleton). The same combined check runs if it has not already run, before any handler can run.

Send time:
- The dispatch path is unchanged. `IUseCaseDispatcher.SendAsync` looks up the use case in the already-validated registry and runs the fixed behavior order (Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch).
- The handler is still resolved only at the innermost step (decision 13). A short-circuiting behavior returns its failure before that step, so the handler is never constructed.
- No validation work is added per Send.

Documentation flow:
- The ADR-REL-020 amendment is the source of truth, and DECISIONS.md records its approval.
- The XML docs, release notes, README and the two patterns/telemetry docs restate it. They do not extend it.

## 4. Risks
### 4.1 Architecture Risks
- No end-of-registration hook. `IServiceCollection` has no point where "all calls are known". The maintainer's choice resolves this by moving the missing-handler check to host start, with first dispatcher resolution as the no-host fallback. Today ADR-REL-020 says `AddDsrApplication` throws, so moving the throw site is an observable change, and the ADR amendment (B.1) must record it.
- Hosted-service ordering. Inserting at the front of the collection guarantees the validator runs before every hosted service registered after it, and before the web server's hosted service. It does not guarantee anything over a hosted service that is inserted at the front later, for example the EDA validator when `AddEda` runs after `AddDsrApplication`. Two framework validators running in either order is harmless, because neither depends on the other. The ADR must state the guarantee precisely as "before hosted services added normally, and before any request".
- Single registration of the validator. Repeated `AddDsrApplication` calls must not add the validator more than once, and it must not run per call.
- Two check points, one result. Host start and first resolution must run the same routine over the same final state. Otherwise an app with a host and an app without one could disagree on whether a composition is valid.
- Deferred checks must stay off the hot path and must not move handler resolution. The validator checks the registration map only. It must never resolve handlers, because decision 13 and the REL-056/REL-058 repros depend on that timing. The fallback runs once, at singleton construction, never per Send.
- Behavior with `ValidateOnBuild=true`. That option does not run hosted services or factory delegates, so building the provider alone reports no missing handler. The failure surfaces at host start, or at first dispatcher resolution without a host. Both are still before any handler runs. The ADR must state this.
- Shared state across calls. The cumulative state must be keyed to one service collection, stay internal, and never be static or process-wide. Static state would leak across containers in tests and in consumer hosts.
- Ordering of `TryAdd`. The container's handler registration, not only the registry, must keep the first-registered handler consistent with the validated map. Otherwise the dispatcher map and the handler registration could disagree.
- New package edge (revised from v1). v1 ruled out any hosting mechanism because it would add a package edge. The maintainer's feedback now requires one: Microsoft.Extensions.Hosting.Abstractions on Application. It does not break Cardinal Rule 1 or 2, because that package is not on the forbidden list and no project reference is added. It does become a transitive dependency for every consumer of the Application package, including consumers without a host. That is a change to the package's dependency set and needs to be visible in the release notes (see §4.3).

### 4.2 Testing Risks
- No quarantined repro exists for the C-1 regressions, because there is no DefectRegister entry and the maintainer has said none is needed. The cross-call duplicate and split-registration regressions must be shown failing on the unfixed code inside this FeatureSpec and declared in the Micro Plan's expected interim failures.
- The host-start checks must be verified by actually starting a real generic host composed through the real MS.DI container (`ValidateOnBuild` and `ValidateScopes` on). Building the provider alone does not run hosted services. The required checks are: a missing handler fails at host start; a split across calls passes at host start; and the no-host fallback fails at first dispatcher resolution. Direct instantiation of the validator does not count (§R.5).
- Existing single-call tests. Acceptance criterion 2(c) requires the existing single-call tests to stay unchanged and passing. A first search found no test that asserts a missing-handler throw inside `AddDsrApplication`. The Micro Plan must confirm this. If such a test exists, the moved throw site would force an assertion change, which conflicts with 2(c) and §5.5. It would then have to be escalated, not adjusted silently.
- The README code from DX-03 must compile in a required CI job or be marked illustrative. Otherwise it becomes unverified consumer documentation.
- The 126 quarantined KnownDefect tests must still fail, unchanged, with no trait added or removed. The new hosted service must not change startup for the hosts used by those repros in a way that turns them green or red. Moving handler resolution timing would do exactly that to the REL-056/REL-058 repros.
- The QA-02 reachable branch needs a type that implements `IUseCase<T>` for two response types. The same applies to the deliberately broken compositions (a missing handler, a duplicate). Those fixtures must not be picked up by other tests' assembly scans. With the new host-start check, a stray fixture would fail every host-based test that scans its assembly.
- Every new test must run in a required CI job. Tests that start a host need the hosting package only in the test project, which is not a `src/` dependency.

### 4.3 Governance Risks
- Classification (revised from v1). The maintainer has accepted the change as an L3 amendment to ADR-REL-020, approved at Gate 1, raised by the PR #44 review, with no REL entry needed.
  - §R.2 therefore does not apply. This is a contract change recorded in ADR-REL-020 and in DECISIONS.md, not a defect fix.
  - Gate 1 still closes only through the maintainer, either the literal approval phrase or the gate mechanism. This plan does not record approval itself.
  - Under DELEGATE GATE 1, `macro-approver` may not accept an ADR amendment. The FeatureSpec's own constraint says escalation stops the run.
- Conflict with FeatureSpec acceptance criterion 1, unresolved and raised for the maintainer at Gate 1.
  - Criterion 1 says the combined validation "adds no package or project reference to Application".
  - The maintainer's feedback requires a hosted-service validator, and `IHostedService` lives only in Microsoft.Extensions.Hosting.Abstractions, which Application does not reference today. No project reference is added, but a package reference is.
  - The plan follows the maintainer's feedback and does not silently reinterpret criterion 1.
  - At Gate 1 the maintainer has to pick one:
    - (a) amend criterion 1 to allow this single package reference. The ADR-REL-020 amendment and the release notes would record it as a new dependency of the Application package.
    - (b) keep criterion 1 as written. The plan then falls back to the no-new-dependency form of Option A described in §6, where missing handlers are checked only at first dispatcher resolution.
- Embedded Architecture section. The `## Architecture` section below still says, for C.1 and in Layer Boundaries, that the fix must use only DI primitives Application already references. The feedback did not target that section, so it is left verbatim, as the agent rules require. It is now inconsistent with this plan under choice (a). If the maintainer picks (a), the pipeline architect's section needs a refresh. That decision belongs to the maintainer and the orchestrator.
- C.1. There is no new project edge, the FS-ARCH-C-01 dated exception is not extended, and the new package is not on the forbidden list. The open exposure is criterion 1, not Cardinal Rule 1.
- C.3. No public type or member changes, because the validator is internal. Startup semantics do change, and ADR-REL-020 records them:
  - later duplicates now throw;
  - split registrations now succeed;
  - missing-handler failures move from `AddDsrApplication` to host start, or to first resolution without a host;
  - the package gains a dependency.
- §R.1. The 2.0 surface is unreleased, and the change goes from wrong to correct against ADR-REL-020's stated promise. Any CLAUDE.md edits the amendment needs land in the same PR. None are expected; the Rule 1 allow-list text covers project references, not this package.
- C.2, C.4, C.5: none. No provider is involved, no persistence abstraction is touched, and no `[Obsolete]` is added. The 1.x MediatR handling is covered by release notes plus a backlog entry, under the §R.1 transition from 1.x to 2.0.
- §R.3: none. No package or capability is removed.

## 5. Strategic Options
- Option A (revised per maintainer feedback): eager duplicates, missing handlers at host start, no-host fallback.
  - How it works:
    - Duplicates fail inside the `AddDsrApplication` call that introduces them, against the cumulative state.
    - Missing handlers are checked once, over the combined registry, by an internal hosted-service startup validator inserted ahead of other hosted services. This follows the `EdaStartupValidator` pattern, and the message names the use case and the scanned assemblies.
    - First dispatcher resolution runs the same check only as the fallback for apps without a host.
  - Trade-offs:
    - Duplicates keep today's throw site and give the earliest, most precise message.
    - Missing handlers surface at boot, before any request, in every hosted app, instead of on first use.
    - It costs one new package dependency on Application (in conflict with criterion 1, see §4.3), one more internal type and a second check point that must agree with the first. Building the provider alone still reports no missing handler.
  - The v1 form of this option, with no hosted service and the missing-handler check at first dispatcher resolution only, is kept as the fallback in §6. It is not removed: it is the only form that satisfies criterion 1 as written.
- Option B, everything deferred. Duplicate and missing-handler validation both run once, at registry materialization.
  - Trade-offs: one validation point and simpler state handling.
  - But duplicates also move away from `AddDsrApplication`, so more observable behavior changes and the earliest feedback is lost.
- Option C, re-validate on every call. Each call re-checks the combined state, and missing-handler failures are suppressed until a later point.
  - It still needs a final deferred check, because the last call is never known. It adds complexity on top of A and gains nothing.
- Option D, make it an L1 defect fix. C-1 would first be registered as a REL entry in DefectRegister, with a quarantined `KnownDefect` repro.
  - Rejected by the maintainer in the v1 feedback: the change is accepted as an L3 ADR-REL-020 amendment with no REL entry needed.
  - It is kept here for traceability only.

## 6. Recommended Path
- Primary: Option A as revised.
  - Duplicates fail eagerly inside `AddDsrApplication` against the cumulative per-collection state. The message is deterministic and names the use case, both handlers and both scanned-assembly sets.
  - Missing handlers are checked at host start by an internal startup validator registered once as a hosted service, ahead of other hosted services, following the `EdaStartupValidator` pattern. Its actionable message names the use case and the scanned assemblies.
  - First dispatcher resolution runs the same routine only as the no-host fallback.
  - Neither check resolves handlers or runs per Send.
  - ADR-REL-020 is amended to say:
    - the guarantee covers the whole container;
    - where each check runs and why;
    - the precise ordering guarantee of the validator;
    - the new package dependency.
  - DECISIONS.md records the amendment as maintainer-approved at Gate 1, raised by the PR #44 review, with no REL entry. The `AddDsrApplication` XML docs match.
  - The documentation (DX-01, DX-02, DX-03, PERF-01), verification (QA-01, QA-02) and backlog work follow as independent phases after the composition fix. DX-03 stays in scope.
  - Precondition: the maintainer resolves the criterion 1 conflict at Gate 1 by amending criterion 1 to allow the Microsoft.Extensions.Hosting.Abstractions package reference on Application (choice (a) in §4.3).
- Fallback 1: if the maintainer keeps criterion 1 unamended, use the v1 form of Option A.
  - Duplicates stay eager.
  - Missing handlers are checked only once, at first dispatcher resolution, with no hosted service and no new dependency.
  - ADR-REL-020 records that single deferred point.
- Fallback 2: Option B. Use it if a correct per-collection cumulative state for eager duplicate detection cannot be achieved without public surface or a new dependency. Both checks would then run at registry materialization, with the host-start check of the primary path added on top if criterion 1 is amended.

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

## Revision Log
- R1 — Per maintainer feedback on v1: Option A revised so duplicates still fail inside the introducing AddDsrApplication call, missing handlers are checked at host start by an internal startup validator (EdaStartupValidator pattern), and first dispatcher resolution is kept only as the no-host fallback. Also: ADR-REL-020 gains where-and-why per check, and the change is recorded in ADR-REL-020 and DECISIONS.md as a maintainer-approved L3 amendment from the PR #44 review with no REL entry. Option D is marked rejected by the maintainer (kept for traceability). The v1 form of Option A moves to Fallback 1, not removed. DX-03 stays in scope. Tests now cover host start and the no-host fallback. Explicitly flags the unresolved conflict between the hosted validator's new Microsoft.Extensions.Hosting.Abstractions package reference on Application and FeatureSpec acceptance criterion 1 ("adds no package or project reference to Application") for the maintainer at Gate 1. The embedded Architecture section is left verbatim because the feedback did not target it; its C.1/Layer Boundaries wording on DI-only primitives is now inconsistent with the primary path and is flagged in §4.3.
