# Macro Plan

## 1. Feature Decomposition
- **A. Use-case contracts (the new public surface).** This replaces the MediatR types that the Application contract exposes today.
  - `IUseCase<out TResponse>` (with `TResponse : IResult`) becomes a framework-owned marker with no base interface. The `out` variance and the `IResult` constraint stay. `ICommand<out T>`, `IQuery<out T>` and `IIdempotentCommand` keep their shape and only lose the MediatR ancestry they inherit.
  - **`IUseCaseHandler<TUseCase, TResponse>`** (new). The type parameters are invariant, with `TUseCase : IUseCase<TResponse>` and `TResponse : IResult`. It has one method, `HandleAsync`, which takes the use case and a `CancellationToken` and returns a `Task<TResponse>`. CancellationToken rule: last parameter, required, no default value.
  - **`IUseCaseBehavior<TUseCase, TResponse>`** (new). It has the same constraints and invariance as the handler. It has one method, `HandleAsync`, which takes the use case, the continuation (`next`) and a `CancellationToken` (last, required) and returns a `Task<TResponse>`. The continuation is a plain `Func<CancellationToken, Task<TResponse>>` (maintainer ruling: no new public delegate type, which means one fewer public type). Behaviors therefore pass a (possibly linked) token down the chain. This keeps the MediatR 13+ shape, so migration stays mechanical.
  - **`IUseCaseDispatcher`** (new). It has exactly one method, `SendAsync<TResponse>`, which takes an `IUseCase<TResponse>` and a `CancellationToken` that defaults to `default` (ADR-REL-020 decision 1). Only the dispatcher's token has a default, because consumers call the dispatcher, while framework code implements handlers and behaviors.
  - The return type is `Task`, not `ValueTask`, on all three interfaces. That matches the dispatcher signature fixed by the ADR, and it avoids ValueTask misuse in consumer behaviors.
  - None of these signatures expose `IServiceProvider` or any other container type.
  - The final handler, behavior and dispatcher signatures and the CancellationToken rule are recorded in ADR-REL-020.
- **B. Public types that change or disappear.**
  - These stop being MediatR types: `IUseCase` (the `IRequest<T>` base is removed), `IIntegrationEventHandler<TMessage>` (base changes from `IRequestHandler<,>` to `IUseCaseHandler<MessageEnvelope<TMessage>, Outcome<MessageDispatchResult>>`) and `MessageEnvelope<TMessage>` (inherited ancestry, plus its doc comment).
  - All 8 behaviors (Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch) now implement `IUseCaseBehavior<,>`. Their public `Handle(…, RequestHandlerDelegate, …)` becomes `HandleAsync(…, Func<CancellationToken, Task<TResponse>>, …)`.
  - Infrastructure.EDA's consumer bridge takes `IUseCaseDispatcher` instead of `IMediator`. It is renamed **`UseCaseConsumerDispatcher`** (name approved by the maintainer): 2.0 is the only break window, the type is unregistered and has no tests, and a "Mediator" name would be a stale claim. The rename is recorded in ADR-REL-020.
  - `IMediator`, `ISender`, `IRequest<T>`, `IRequestHandler<,>`, `IPipelineBehavior<,>` and `RequestHandlerDelegate<T>` disappear from the transitive surface of Application and Infrastructure.EDA, together with MediatR's container registrations.
  - Doc comments and runtime messages that name MediatR are rewritten in Application, plus one doc-only edit in Observability.
- **C. Dispatcher runtime.**
  - A scope-bound internal dispatcher implementation resolves the registered behaviors from the current scope, in registration order.
  - **Handler resolution timing** (maintainer ruling, recorded in ADR-REL-020): the handler is resolved from the current scope only after the behaviors have run, at the innermost step of the chain. It is therefore created inside TransactionBehavior's unit of work, as MediatR does today. REL-056 and REL-058 depend on this timing.
  - Reflection runs only at registration. The closed invoker for each use-case type is built inside the annotated registration path and kept in a per-type registry, and `SendAsync` only looks it up. The hot path has no reflection, and `ConfigureAwait(false)` is used throughout.
  - Lifetimes match today's MediatR registration (handlers, behaviors and dispatcher are transient), so moving off MediatR does not silently change lifetimes.
- **D. Registration (replaces AddMediatR).**
  - The existing `AddDsrApplication` entry point is rewired in place (maintainer ruling). `AddApplicationPipeline` is owned by FS-REL-02c and is not introduced here. A reflection-based startup scan of the assemblies passed in registers every closed handler type and builds the per-type invoker registry. A use-case type found in the scanned assemblies with zero handlers or with two or more handlers fails at startup, and the message names the use case and the handler types involved.
  - The registration entry point carries `RequiresUnreferencedCode`/`RequiresDynamicCode` for its reflection scan (approved by the maintainer).
  - The 8 behaviors are registered as open generics in one fixed sequence, and that sequence is the pinned order (see E).
  - A use-case type that is not in the invoker registry fails on `SendAsync` with a clear message that names the type and the registration call to use. This covers a use case defined outside the scanned assemblies and a handler registered by hand outside the assembly scan (maintainer ruling, recorded in ADR-REL-020 and in the release notes). This is the dispatcher's inherent missing-handler failure. It does not address the no-assemblies startup gap, which stays with FS-REL-02c criterion (e).
  - Source generation stays out of scope (ADR open question 2: reflection scan now).
- **E. Behavior order pinning.** The current order is pinned, outermost first: Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch. Two mechanisms pin it:
  - the existing ordering fitness check, ported from MediatR registration descriptors to the framework behavior interface;
  - a new behavioral observation of the order through the real container.
  - The IMP-311 reorder stays with FS-REL-02c criterion (c) (maintainer ruling). This spec is behavior-preserving, so any repro change can be attributed.
- **F. Infrastructure.EDA bridge.** The bridge dispatches through `IUseCaseDispatcher`. It gets a behavioral check that uses a dispatcher and handlers composed by the real container. Registering the bridge in the framework, and the composition test for that registration, stay in FS-REL-02d.
- **G. Analyzers.**
  - DSR0005 matches two behavior interfaces by metadata name: the framework one and `MediatR.IPipelineBehavior`2` (maintainer ruling; kept for consumers who still use MediatR, per the ADR's Consequences). Its descriptor text becomes dispatcher-neutral.
  - Its verification moves from same-assembly stubs to metadata references, the pattern the REL-066 repro already uses.
  - DSR0007's "MediatR" assembly allow-list entry is kept unchanged.
- **H. Dependency removal.**
  - The MediatR entry is removed from the `src/` central package versions, along with the two package references in Application and Infrastructure.EDA. No `using MediatR` remains in `src/` or in the Greenfield sample, and the packed nuspecs are free of MediatR.
  - Final state after merge: no project or package anywhere in the repository references MediatR or MediatR.Contracts, and no CI job restores MediatR.
  - What remains are string literals in the Analyzers (the DSR0005 metadata name and the DSR0007 allow-list prefix) and prose in the docs (the release notes, ADR and benchmark report). None of these is a package or project reference.
- **I. Evidence and documentation.**
  - **Benchmark.**
    - A BenchmarkDotNet comparison with `[MemoryDiagnoser]` sends a command and a query through the default behaviors, comparing the new dispatcher against the MediatR 14.0.0 pipeline on the parent commit. Thresholds: mean time per Send at most 10% above the baseline, and allocated bytes per Send no higher. Either regression blocks.
    - The MediatR comparison runs locally, outside the repository, and no project that references MediatR is committed.
    - Both reports (the MediatR baseline and the new dispatcher) are committed as PR evidence.
    - The PR also commits a framework-only benchmark project (no MediatR), outside `src/` and outside the solution, as the seed for FS-DR-13.
  - **Surface delta.** Package-validation (ApiCompat) deltas are recorded against the published nuget.org packages for Application 1.0.5 and Analyzers only. Infrastructure.EDA was never published on nuget.org (the version in its project file is not a publication), and the delta record states this instead of running a validation for it.
  - **Release notes.** The 2.0 release notes get an "IRequest → IUseCase" section with before/after code. It states that Application 1.0.5 depended on MediatR 14.0.0, and it covers handlers, behaviors, `IMediator.Send` → `IUseCaseDispatcher.SendAsync`, registration, and the removal of `IMediator` from the container. It also states that a handler registered by hand outside the assembly scan is not dispatched and fails with a clear message naming the type and the registration call to use. The "after" snippets compile in a required CI job. The "before" snippets are marked illustrative and are not compiled.
  - **ADR-REL-020** records:
    - the final signatures and the CancellationToken rule;
    - the `UseCaseConsumerDispatcher` rename;
    - the handler resolution timing: the handler is resolved after the behaviors, inside TransactionBehavior's unit of work, as MediatR does, and REL-056/058 depend on it;
    - the clear failure for a handler registered by hand outside the scan;
    - the DSR0005 dual-matching ruling;
    - the surface-delta summary;
    - DEBT-306/GAP-408 as resolved.
  - **Other docs.**
    - The deep-review decisions log records DEBT-306/GAP-408 as resolved.
    - The ContractMatrix gets a dispatcher-contract row.
    - The README license statements drop the MediatR disclosure.
    - The FS-REL-01c-QUARANTINE-REVIEW FeatureSpec status moves from DRAFT to DONE (PR #39, e039416) in this PR.
    - The FS-DR-MEDIATR FeatureSpec edits are part of this PR: its summary moves from "DRAFT … not initialized" to the approved plan and the Gate 1 rulings, and criteria 4, 5, 6, 7 and 9 and §5.6 are reworded to the maintainer's rulings.
- **J. Greenfield sample migration (mechanical, behavior-preserving).**
  - The samples/GreenfieldOutcomeService project is in the solution, and its tests run in the required CI step "Run Greenfield sample Tests". It uses MediatR, so without this migration the CI-form solution build cannot go green and MediatR would remain in the tree.
  - Changes:
    - its query handler moves from `IRequestHandler` to `IUseCaseHandler` (`Handle` → `HandleAsync`);
    - its host startup replaces `IMediator.Send` with `IUseCaseDispatcher.SendAsync`;
    - its README replaces "V2 MediatR pipeline" with neutral wording.
  - The sample's test project is unchanged, and its required CI step must keep passing.
  - The sample's other outdated V2 content is not fixed here. That belongs to FS-DR-02 (AIX-612).
- **Conceptual phasing:**
  1. Capture the baselines: run the MediatR benchmark locally on the parent commit, outside the repository, and record the current known-defects job state (every quarantined repro fails).
  2. Contracts, dispatcher and registration.
  3. Behaviors.
  4. Messaging and the EDA bridge.
  5. Analyzers.
  6. Migrate the test harnesses (including the quarantined ones) and the Greenfield sample.
  7. Remove the package.
  8. Evidence and docs: the framework-only benchmark project and both reports, package validation, release notes, ADR, decisions log, ContractMatrix, READMEs, the FS-REL-01c status and the FS-DR-MEDIATR FeatureSpec edits.

## 2. Modules Involved
- **Dsr.Architecture.Application**: owns the new contracts, the dispatcher, registration (the rewired `AddDsrApplication`), the 8 behaviors, the messaging contracts and the doc/message cleanup. Most of the breaking surface is here.
- **Dsr.Architecture.Infrastructure.EDA**: the consumer bridge moves from `IMediator` to `IUseCaseDispatcher` and is renamed `UseCaseConsumerDispatcher`, and its MediatR package reference is removed.
- **Dsr.Architecture.Analyzers**: DSR0005 gets dual metadata-name matching and neutral descriptor text. DSR0007's allow-list is reviewed and kept. The package still has no project references.
- **Dsr.Architecture.Observability**: one doc-comment correction (it names MediatR). No surface change.
- **`src/` build configuration (central package versions)**: the MediatR entry is removed.
- **samples/GreenfieldOutcomeService** (in the solution, tested in a required CI step): a mechanical, behavior-preserving migration of its query handler, its host startup and its README wording (see J). Its test project is unchanged. Its other outdated V2 content stays with FS-DR-02 (AIX-612).
- **Outside `src/`**:
  - a framework-only benchmark project (no MediatR, not packed, not in the solution), the seed for FS-DR-13;
  - the existing snippet-compile mechanism, extended to the release notes' "after" snippets in a required CI job;
  - documentation: ADR-REL-020, the deep-review decisions log, the ContractMatrix, the release notes, the READMEs, the FS-REL-01c-QUARANTINE-REVIEW FeatureSpec status, and the FS-DR-MEDIATR FeatureSpec (summary, criteria 4, 5, 6, 7 and 9, and §5.6).
- **Not touched**: Dsr.Architecture.Infrastructure.EDA.Abstractions, Domain, Domain.Specifications, Persistence.Abstractions, Result, and all persistence providers.

## 3. Data Flow
1. A consumer (or the EDA consumer bridge) calls `IUseCaseDispatcher.SendAsync` with a command or query and a token.
2. The dispatcher reads the runtime use-case type and looks up its closed invoker in the per-type registry built by `AddDsrApplication` inside the annotated registration path. `SendAsync` does no reflection. A type with no registry entry (a use case defined outside the scanned assemblies, or a handler registered by hand outside the scan) fails with a clear message naming the type and the registration call to use.
3. The invoker resolves the ordered sequence of `IUseCaseBehavior<TUseCase, TResponse>` from the current scope.
4. It composes the chain outermost first, in registration order: Validation → Authorization → Logging → Metrics → ExceptionHandling → Idempotency → Transaction → DomainEventDispatch → handler. The single `IUseCaseHandler<TUseCase, TResponse>` is resolved from the current scope only at the innermost step, after every behavior has run. It is therefore created inside TransactionBehavior's unit of work, as MediatR does today, and REL-056 and REL-058 depend on this.
5. Each behavior receives the use case, the continuation (a `Func<CancellationToken, Task<TResponse>>`) and the token, and may short-circuit with an `IResult` failure.
6. The handler's `TResponse` (always an `IResult`) unwinds back through the behaviors, which apply their existing semantics unchanged: exception mapping, transaction commit/rollback, outbox dispatch, metrics.
7. The response returns to the caller.
8. At startup, `AddDsrApplication` scans the supplied assemblies, registers handlers, builds the invoker registry and fails fast on missing or duplicate handlers, then registers the behaviors in the pinned order. If no assemblies are passed, today's fallback is unchanged; that gap belongs to FS-REL-02c criterion (e).
9. For messaging, a broker message is wrapped in `MessageEnvelope<T>` (an idempotent command) and sent through the same dispatcher to the `IIntegrationEventHandler<T>`, which is now an `IUseCaseHandler`. Its `Outcome<MessageDispatchResult>` returns to the EDA bridge.
10. Exception propagation, response construction and the handler resolution timing must be preserved exactly as they are today. The spec is behavior-preserving, and any difference is an unregistered behavior change (see 4.2). The one approved exception is the clear failure for handlers registered by hand outside the scan (see 4.1).

## 4. Risks
### 4.1 Architecture Risks
- **Ordering cycle with FS-REL-02c (resolved by the maintainer's ruling).** Criterion 4 now names the existing `AddDsrApplication`, which is rewired in place. `AddApplicationPipeline` stays with FS-REL-02c, so ADR-REL-013's ownership is not pre-empted. Residual risk: FS-REL-02c must build `AddApplicationPipeline` over the internals introduced here without re-registering behaviors. That is its own scope and is only noted here.
- **Default-assembly fallback.** `AddDsrApplication` falls back to the Application assembly when no assemblies are passed. That assembly holds no closed handlers, so the startup check finds nothing to fail on. Per the maintainer, this startup gap stays with FS-REL-02c criterion (e) and is not duplicated here. Today's fallback is kept unchanged. The only related behavior here is the dispatcher's missing-handler failure on `SendAsync`, which any dispatcher needs anyway.
- **Trimming/AOT.**
  - The risk: Application is IsTrimmable with warnings as errors, and only IL2026 is suppressed. A reflection scan and closing generic types at run time will raise IL2xxx/IL3050.
  - Mitigation (approved by the maintainer): `RequiresUnreferencedCode`/`RequiresDynamicCode` on the registration entry point, with the per-type invoker registry built inside the annotated path. There are no blanket suppressions.
  - Consumers who trim or use AOT see a warning on the registration entry point.
- **Handlers registered by hand (approved by the maintainer).** The invoker registry is built only from the assembly scan. A handler registered directly in the container outside the scan is therefore not dispatched, although MediatR would have resolved it. Mitigation: `SendAsync` fails with a clear message that names the type and the registration call to use. The behavior is recorded in ADR-REL-020 and in the release notes' "IRequest → IUseCase" section.
- **Handler resolution timing.** If the handler were resolved before the behaviors ran, it would be created outside TransactionBehavior's unit of work, and the semantics REL-056/058 exercise would change. The maintainer's ruling keeps MediatR's timing (resolve after the behaviors) and records it in ADR-REL-020.
- **Allocation threshold.** MediatR's per-Send allocations are the ceiling. A naive closure chain with one delegate per behavior per Send may exceed it. The plain `Func` continuation does not change this risk: per-Send closure allocation is the same as with a named delegate. Mitigation: cache the closed invoker per request type and design the chain composition to keep allocations low. The benchmark is a blocking gate, and fallback (a) of ADR-REL-020 stays available if the threshold cannot be met before the 2.0 freeze.
- **Container leak into the contract.** No dispatcher, handler or behavior signature may expose `IServiceProvider`.
- **Later churn on the messaging types.** `IIntegrationEventHandler` and `MessageEnvelope` sit on the dated FS-ARCH-C-01 edge exception (expires 2027-02-28), and FS-ARCH-C C-01 will touch them again. This spec changes their base types only and does not extend the exception.
- **Variance and constraints.** `IUseCase`'s `out` variance and `IResult` constraint are part of the surface and are kept. Making the handler or behavior variant would make duplicate-handler detection ambiguous, so both are invariant.

### 4.2 Testing Risks
- **Quarantined repros could flip to passing.** These repros run on MediatR-typed harnesses: REL-054, 056, 058, 059, 060, 061, 062, 063, 064, plus the shared Application pipeline harnesses in the persistence and EDA conformance suites. The known-defects job requires each of them to keep failing. A dispatcher that differs in exception propagation (REL-061), exception mapping (REL-064), in-flight idempotency (REL-063) or handler resolution timing (REL-056/058) could make a repro pass. That would be an unregistered behavior change, not a §R.2 defect fix. Because the spec is behavior-preserving (current order pinned, no IMP-311 reorder, MediatR's handler resolution timing kept), any repro change can be attributed to the dispatcher swap alone. Mitigation:
  - Migrate the harnesses mechanically: type swap only, assertions untouched.
  - Harnesses that register their handlers must do so through the assembly scan, so they do not hit the hand-registration failure. That is a change to how they are set up, not to their assertions.
  - Run the known-defects job before and after.
  - If any repro flips, implementation stops and escalates. The repro is not adjusted.
- **EDA bridge verification.** There are no existing bridge tests. Criterion 5 now requires a behavioral check with a dispatcher and handlers composed by the real container, and leaves the bridge's framework registration and its composition test to FS-REL-02d. The check must not register the bridge in a way that pre-empts FS-REL-02d.
- **DSR0005 masking.** Tests against same-assembly stubs hide metadata-reference resolution failures, as the REL-066 masking shows. The DSR0005 verification moves to metadata references and covers both matched interfaces. The REL-066 repro and its KnownDefect trait are not touched.
- **Ported fitness check.** The ordering fitness check reads registration descriptors of the MediatR open behavior type. It must be ported to the framework interface without weakening what it pins.
- **Non-quarantined suites that change.** Application sample handlers, the runtime behavior and rollback suites, the pipeline fitness suites, the correlation suite, the Analyzers harness and DSR0005 suite, and the EDA idempotency suite all migrate with their assertions preserved (§R.5).
- **Greenfield sample.** The sample's test project is not changed, and the required CI step "Run Greenfield sample Tests" must keep passing against the migrated sample. If that step fails, the sample migration was not behavior-preserving. The sample is fixed and its tests are not adjusted.
- **Real infrastructure required.** All composition checks use the real Microsoft.Extensions.DependencyInjection container with ValidateOnBuild and ValidateScopes. Provider-backed repros need Docker (Testcontainers).
- **Benchmark baseline cannot be reproduced from the tree.** The MediatR comparison runs locally, outside the repository, and is not committed, so after merge the baseline exists only as a committed report. Mitigation: each report records the machine and runtime, the BenchmarkDotNet version, the parent commit SHA and the scenario. The committed framework-only project runs the same command/query scenario, so the new-dispatcher side can be reproduced, and it seeds FS-DR-13.
- **Release-notes snippets.** Only the "after" snippets are compiled, in a required CI job. The "before" snippets are marked illustrative, so drift in them is not caught mechanically. The maintainer accepts this so that CI never restores MediatR.

### 4.3 Governance Risks
- **C.3 AT_RISK** (I agree with the architect).
  - This is a breaking change to published Application 1.0.5 and to Infrastructure.EDA. It is covered under §R.1 by the accepted ADR-REL-020 plus the release-notes section. The hand-registered-handler failure is a semantic change for consumers, and it is covered the same way (ADR-REL-020 and the release notes).
  - Application, EDA and Analyzers have no PublicAPI files and no ApiCompat step in CI.
  - Mitigation: one package-validation run against published Application 1.0.5 and Analyzers. Infrastructure.EDA was never published on nuget.org, which is recorded instead of a validation run, so its delta is described in ADR-REL-020 and the release notes only.
- **C.1, C.2, C.4: PASS, unchanged.** No new project edge, no provider types, no persistence-abstraction members. Removing MediatR shrinks the external dependency graph.
- **C.5: PASS.** No `[Obsolete]` shims and no MediatR-compatibility adapter. If one were ever proposed, it would need a removal version and a DEPRECATIONS.md entry.
- **§R.2.** This is a contract change at L3, and Gate 1 is manual because the spec implements a recovery ADR. It must not be presented as a defect fix.
- **§R.4.** The FS-REL-01c-QUARANTINE-REVIEW dependency is satisfied: it landed as PR #39 (e039416). Its stale DRAFT status is corrected to DONE as part of this PR's documentation scope.
- **§R.5.** No assertion is weakened, and every new check runs in a required CI job. The benchmark is evidence attached to the PR, not a test, so it is exempt from the required-job rule. The release notes' "after" snippets compile in a required CI job, and the "before" snippets are illustrative and not compiled.
- **Greenfield sample scope (§A).** The sample is compiled and tested in a required CI job, so it is within the D5 consumer-documentation carve-out. The change is limited to the mechanical MediatR migration. Refreshing the sample's other V2 content is FS-DR-02 (AIX-612) scope and is not pulled forward.
- **MediatR in the tree and in CI (resolved by the maintainer's ruling).** The Architecture section flagged a benchmark baseline project and a "before"-snippet project that would reference MediatR outside `src/` and bring an RPL-1.5 package into the CI restore. Neither is created, and the Greenfield sample is migrated off MediatR. After merge, no project or package in the repository references MediatR, and no CI job restores it. Only string literals in the Analyzers and prose in the docs name it.
- **Stale CLAUDE.md §J debt entry.** "Directory.Packages.props missing" is stale. Editing CLAUDE.md is outside this spec, so this is only flagged for the backlog.
- **Criterion conflicts in the FeatureSpec (resolved).** The maintainer approved rewording criteria 4, 5, 6, 7 and 9 and §5.6 to the Gate 1 rulings. The FS-DR-MEDIATR FeatureSpec carries these edits, plus a summary updated from "DRAFT … not initialized" to the approved plan, and the edits are part of this PR:
  - criterion 4 names `AddDsrApplication`;
  - criterion 5 limits verification to a behavioral check and leaves registration to FS-REL-02d;
  - criterion 6 states the settled ruling: DSR0005 matches the framework behavior interface and `MediatR.IPipelineBehavior`2`, with dispatcher-neutral descriptor text and metadata-reference verification, recorded in ADR-REL-020;
  - criterion 7 pins the current order;
  - criterion 9 limits package validation to Application 1.0.5 and Analyzers, records EDA as never published, compiles only the "after" snippets, and records signatures in ADR-REL-020;
  - §5.6 records DEBT-306/GAP-408 as resolved in ADR-REL-020 and the decisions log.

## 5. Strategic Options
- **Option 1: rewire `AddDsrApplication`, pin the current order, reflection scan with honest trim annotations** (recommended; it matches the maintainer's rulings). Trade-offs: no ordering cycle with FS-REL-02c, no behavior change beyond the contract swap (and the approved hand-registration failure), and the quarantined repros are protected and any change in them can be attributed. Costs: consumers who trim or use AOT see a warning on the registration entry point, and handlers registered by hand outside the scan are not dispatched. The criteria wording has already been amended.
- **Option 2: introduce `AddApplicationPipeline` here and pin IMP-311** (rejected by the maintainer). Trade-offs: it would have matched the original criteria 4 and 7 literally. Costs:
  - it pulls ADR-REL-013 and FS-REL-02c scope forward;
  - it adds a second observable behavior change (the reorder and the CAND-109 release note) on top of the dispatcher swap;
  - it raises the risk of flipping REL-061/064 repros;
  - it blurs attribution if the benchmark or a repro regresses.
- **Option 3: source-generated registration instead of a reflection scan.** Trade-offs: trim/AOT-clean and no startup reflection. Costs: new tooling, explicitly out of scope, and against ADR open question 2's recommendation. It is kept as a later additive step.
- **Option 4: ADR-REL-020 fallback (a), keep MediatR 14.x and disclose it.** This applies only if the benchmark threshold or the repro invariants cannot be met before the 2.0 freeze, by maintainer decision. This spec is then withdrawn.

## 6. Recommended Path
- **Primary:** Option 1. Each decision below records the maintainer's ruling from the Gate 1 feedback (R1, R2). The alternatives not selected are kept, with the reason.
  1. **Entry point.**
     - Ruling: this spec rewires `AddDsrApplication` (an assembly scan replaces AddMediatR, and the 8 open behaviors are registered in the pinned order). FS-REL-02c owns `AddApplicationPipeline` and later introduces it over the same internals.
     - Not selected: creating `AddApplicationPipeline` here (the maintainer assigned it to FS-REL-02c).
  2. **Behavior order.**
     - Ruling: pin the current order (Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch). The IMP-311 reorder stays with FS-REL-02c criterion (c), with its release note. The spec is behavior-preserving, so any repro change can be attributed.
     - Not selected: pinning IMP-311 here (it would break the behavior-preserving rule).
  3. **Signatures** (recorded in ADR-REL-020):
     - Ruling:
       - Handler and behavior `HandleAsync` return `Task<TResponse>`.
       - `CancellationToken` is last and required on handlers and behaviors, and defaults only on `SendAsync`.
       - The behavior continuation is `Func<CancellationToken, Task<TResponse>>`; there is no new public delegate type.
       - Type parameters are invariant, with `IUseCase`/`IResult` constraints.
     - Not selected: the named public delegate `UseCaseHandlerDelegate<TResponse>` (one more public type than needed).
  4. **Trimming/AOT.**
     - Ruling: the reflection scan lives only in registration. The registration entry point carries `RequiresUnreferencedCode`/`RequiresDynamicCode` annotations that flow to consumers, and the per-type invoker registry is built inside the annotated path. There are no blanket project-level suppressions, and IsTrimmable stays true.
     - Not selected: targeted suppressions at the closing sites. The source generator (Option 3) stays a possible later additive step.
  5. **EDA bridge.**
     - Ruling: migrate it and rename it to `UseCaseConsumerDispatcher`. It is verified behaviorally with a dispatcher and handlers composed by the real container. Registering the bridge in the framework, and the composition test for that registration, stay in FS-REL-02d.
     - Not selected: keeping the current type name.
  6. **Surface delta.**
     - Ruling: package validation (ApiCompat) runs against published Application 1.0.5 and Analyzers (whose surface is diagnostic IDs and descriptors). The report is attached to the PR and summarized in ADR-REL-020. Infrastructure.EDA was never published on nuget.org, and the version in its project file is not a publication. This is recorded instead of a validation run, and its delta is described in ADR-REL-020 and the release notes. Adopting PublicAPI files for these packages is proposed in the backlog, not done here.
     - Not selected: comparing EDA against the parent commit, or a surface-delta table maintained only by hand for all packages.
  7. **Benchmark location.**
     - Ruling:
       - The MediatR 14 comparison runs locally, outside the repository, on the same machine and with the same scenario, against the parent commit.
       - No project that references MediatR is committed.
       - Both reports (the MediatR baseline and the new dispatcher) are committed as PR evidence.
       - A framework-only BenchmarkDotNet project (no MediatR) is committed outside `src/` and outside the solution, not packed and not in a required CI job, as the seed for FS-DR-13.
       - After merge, nothing in the tree references MediatR.
     - Not selected: a MediatR-shaped baseline committed in the tree, and a baseline project referencing published Application 1.0.5 (both keep MediatR in the repository).
  8. **Release-notes snippets.**
     - Ruling: the "after" snippets compile in a required CI job, which extends the existing README snippet-compile pattern to the 2.0 release notes. The "before" snippets are marked illustrative and are not compiled. CI never restores MediatR.
     - Not selected: compiling the "before" snippets against published Application 1.0.5 (that would restore MediatR in CI).
  9. **Analyzers.**
     - Ruling: DSR0005 matches both behavior interfaces by metadata name, with neutral descriptor text and metadata-reference verification. The ruling is recorded in ADR-REL-020, and criterion 6 is reworded to it. DSR0007 keeps its "MediatR" allow-list entry, because consumers may still dispatch domain events through MediatR. The REL-066 repro is not touched.
     - Not selected: dropping the MediatR name from DSR0005.
  10. **§5.6 DEBT-306/GAP-408.**
      - Ruling: add a dispatcher-contract row to ContractMatrix, and record DEBT-306/GAP-408 as resolved in ADR-REL-020 and in the deep-review decisions log. No backlog entries are created just to close them.
      - Not selected: a resolved entry in ARCHITECTURE_BACKLOG.md.
  11. **Dependency FS-REL-01c-QUARANTINE-REVIEW.**
      - Ruling: satisfied. It landed as PR #39 (e039416). This PR's documentation scope includes updating its FeatureSpec status from DRAFT to DONE. No Gate 1 confirmation remains open.
  12. **Greenfield sample.**
      - Ruling: the sample is migrated mechanically, behavior preserved, in this PR:
        - the query handler moves to `IUseCaseHandler`/`HandleAsync`;
        - the host startup moves to `IUseCaseDispatcher.SendAsync`;
        - the README gets neutral wording instead of "V2 MediatR pipeline".
      - Its test project is unchanged, and its required CI step must keep passing. Its other outdated V2 content stays with FS-DR-02 (AIX-612).
      - Not selected: leaving the sample on MediatR (the CI-form solution build could not go green, and MediatR would remain in the tree), and refreshing its V2 content here (FS-DR-02 scope).
  13. **Handler resolution timing.**
      - Ruling: the dispatcher resolves the handler only after the behaviors have run, inside TransactionBehavior's unit of work, as MediatR does. REL-056 and REL-058 depend on it, and ADR-REL-020 records it.
      - Not selected: resolving the handler up front together with the behaviors (it would change the timing those repros exercise).
  14. **Handlers registered by hand.**
      - Ruling: a handler registered by hand outside the assembly scan fails on `SendAsync` with a clear message naming the type and the registration call to use. ADR-REL-020 records it, and the release notes' "IRequest → IUseCase" section states it.
      - Not selected: falling back to reflection on `SendAsync` for types not in the registry (that would put reflection outside the annotated path and on the hot path).
  15. **FS-DR-MEDIATR FeatureSpec housekeeping.**
      - Ruling: this PR includes the FeatureSpec edits: the summary is updated from "DRAFT … not initialized" to the approved plan and the Gate 1 rulings, and criteria 4, 5, 6, 7 and 9 and §5.6 are reworded to the rulings. The plan's original architecture analysis is left as is.
- **Fallback:** if the benchmark threshold (time or allocations) or the repro invariants cannot be met before the 2.0 freeze, ADR-REL-020 fallback (a) applies by maintainer decision: keep MediatR 14.x, disclose it in the README, package description and release notes, and withdraw this spec.

## Architecture
## Architecture

### 1. Domain Impact
- AggregateRoot / Domain package — no impact. No Domain or Domain.Specifications file references MediatR. CLAUDE.md §E.4 already says "any dispatcher" (ADR-REL-020 decision 4 has been applied).
- Analyzers DSR0005 / DSR0007 (src/Dsr.Architecture.Analyzers) — DSR0005 finds the behavior interface by the metadata-name string "MediatR.IPipelineBehavior`2" (DSR0005_EventPublisherInPipelineBehaviorAnalyzer.cs:17). It returns early when that type is missing from the compilation, so once Application stops referencing MediatR, DSR0005 is silently inert unless it also matches the framework behavior interface. The ADR inventory does not list two other items: DSR0007 allows the assembly prefix "MediatR" (DSR0007_DomainEventDispatcherBoundaryAnalyzer.cs:15,40), and the DSR0005 descriptor text says "MediatR pipeline" (DiagnosticDescriptors.cs:22). Analyzers has no project references (allowed-edges.json), so matching by name needs no new edge. The DSR0005 tests compile against a same-assembly `namespace MediatR` stub (tests/Dsr.Architecture.Analyzers.Tests/AnalyzerTestHarness.cs:98-105; DSR0005Tests.cs:15,43). REL-066's quarantined repro (DSR0007MetadataReferenceReproTests.cs:18, KnownDefect REL-066) already uses the metadata-reference pattern that criterion 6 requires.
- Application behaviors (8 public sealed classes: Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch) — each implements IPipelineBehavior<TRequest,TResponse> and has a public Handle(…, RequestHandlerDelegate<TResponse>, CancellationToken). Every public signature changes, a breaking change. Doc comments that name MediatR also change: PipelineInstanceCache.cs:10, TransactionBehavior.cs:18, and the runtime message in Results/OutcomeResponseFactory.cs:67. ValidatorCache<T>, AuthorizerCache<T> and MetricsSinkCache are public but do not depend on MediatR.
- Application registration (DependencyInjection.AddDsrApplication, DependencyInjection.cs:21-76) — today's entry point is AddDsrApplication, which runs AddMediatR, RegisterServicesFromAssemblies and 8 AddOpenBehavior calls (lines 55-70). It defaults to the Application assembly when no assemblies are passed (lines 51-53). That fallback conflicts with criterion 4's "no handler fails at startup", because that assembly contains no handlers. Criterion 4 names AddApplicationPipeline(configuration, assemblies), but no such member exists in src/. It is introduced by FS-REL-02c-APPLICATION, which depends on this spec, so the two specs form an ordering cycle. The Macro Plan must choose whether this spec rewires AddDsrApplication or creates AddApplicationPipeline early.
- Application behavior order — current order, outermost first: Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch. It is pinned by registration descriptors of typeof(IPipelineBehavior<,>) (tests/Dsr.Architecture.Application.Tests/Pipeline/BehaviorOrderingFitnessTests.cs:20-37). IMP-311 (03-Debt-and-Architecture.md:297) specifies a different order: ExceptionHandling, Logging, Metrics, Authorization, Validation, Idempotency, Transaction, DomainEventDispatch. Criterion 7 ("matches IMP-311") contradicts out_of_scope ("Behavior order changes beyond pinning") and FS-REL-02c criterion (c), which owns the reorder and its release-note behavior change (CAND-109). The maintainer must decide at Gate 1 which order this spec pins.
- Application use-case contracts (IUseCase<out TResponse> : IRequest<TResponse> where TResponse : IResult, UseCases/IUseCase.cs:10; ICommand<out T> and IQuery<out T> : IUseCase<T>; IIdempotentCommand, which has no base) — removing the IRequest<T> base is a breaking change for every consumer use case. Variance (`out`) and the IResult constraint are part of the surface and must stay unless Gate 1 decides otherwise. New public types: IUseCaseHandler<TUseCase,TResponse>, IUseCaseBehavior<TUseCase,TResponse>, and IUseCaseDispatcher with Task<TResponse> SendAsync<TResponse>(IUseCase<TResponse>, CancellationToken = default), as in ADR-REL-020 decision 1. The ADR leaves the exact handler and behavior signatures and the CancellationToken placement open, to be fixed at this Gate 1.
- Build and packaging — src/Directory.Packages.props:24 holds the only MediatR PackageVersion entry. PackageReferences: Dsr.Architecture.Application.csproj:48 and Dsr.Architecture.Infrastructure.EDA.csproj:29. Application has IsTrimmable=true and TreatWarningsAsErrors=true, and only IL2026 is suppressed (csproj:9,19). Reflection-based assembly scanning and closing generic types will trigger IL2xxx/IL3050 trim/AOT warnings, which are build errors here. No PublicAPI.*.txt exists for Application, Infrastructure.EDA or Analyzers (only Result has them), and no ApiCompat step exists under .github/. Criterion 9 ("PublicAPI/ApiCompat deltas are recorded") therefore has no mechanism today.
- Dependency FS-REL-01c-QUARANTINE-REVIEW — delivered, as far as the repo shows. DefectRegister.md:10 and :147 say FS-REL-01c imported REL-047, 049, 053…067 and 069…072 as quarantined tests (Evidence=test). tests/Dsr.Architecture.Conformance.Core.Tests exists. KnownDefect traits are present for REL-054/056/058/059/060/061/062/063/064/066/072. Not verified: the merge commit or PR number (no citation found in the files read). The FS-REL-01c-QUARANTINE-REVIEW.json summary still reads "DRAFT … not initialized", which is a stale claim (§R.4).
- Evidence infrastructure (benchmarks and release-notes snippets) — the repo has no benchmark project (no *Benchmark*.csproj, no benchmarks/). IMP-313 (03-Debt-and-Architecture.md:301) proposes an unpacked benchmarks/ project. src/Directory.Packages.props only governs src/, so a benchmark project outside src/ would carry its own BenchmarkDotNet and MediatR 14.0.0 versions. That project would also be the one place in the repo that still references MediatR, as the baseline that "on the parent commit" requires. The only snippet-compile mechanism (tests/Dsr.Architecture.Persistence.Conformance.Tests/ReadmeSnippets/*) covers four persistence READMEs and not docs/Releases/2.0/RELEASE-NOTES.md. The "before" snippets (MediatR IRequest, IRequestHandler, IPipelineBehavior, IMediator.Send) only compile in a test project that references MediatR 14 (RPL-1.5 or commercial license). RELEASE-NOTES.md has an Application section (line 83) with no MediatR or IRequest content yet.
- Infrastructure.EDA consumer bridge (MediatorConsumerDispatcher, Consumers/MediatorConsumerDispatcher.cs:17-39) — a public sealed class that takes IMediator in its constructor and calls IMediator.Send. No src/ code registers it, and no tests reference it (grep found only its declaration). Criterion 5 ("the EDA consumer tests pass through the real container") has no existing tests to keep passing. EDA registration belongs to FS-REL-02d, so a composition test here would either register the bridge by hand (forbidden for framework types by FS-REL-02c's composition-test rule) or pull FS-REL-02d scope forward. The csproj declares Version 1.0.5, while ADR-REL-020 says "Infrastructure.EDA (never published)". The published state and the ApiCompat baseline are unverified.
- Messaging contracts (IIntegrationEventHandler<TMessage> : IRequestHandler<MessageEnvelope<TMessage>, Outcome<MessageDispatchResult>>, Messaging/IIntegrationEventHandler.cs:12-14; MessageEnvelope<TMessage> : ICommand<Outcome<MessageDispatchResult>>, IIdempotentCommand, MessageEnvelope.cs:14-19) — the base interface changes to IUseCaseHandler<,>, a breaking change. The MessageEnvelope doc comment names IMediator.Send. Both types sit on the dated Application→Infrastructure.EDA.Abstractions exception FS-ARCH-C-01 (expires 2027-02-28). FS-ARCH-C C-01 will touch them again when EDA.Abstractions is renamed to Messaging.Abstractions.
- Observability OutcomeMetrics — the doc comment at Outcome/OutcomeMetrics.cs:9 says "MediatR". Fixing it is a doc-only edit in a leaf package outside the spec's three named packages.
- Tests affected (non-quarantined) — Application.Tests: Samples/CreateOrderHandler.cs, GetOrderByIdHandler.cs, OrderPlacedHandler.cs; Runtime/IdempotencyBehaviorEnvelopeStabilityTests.cs, IdempotencyDoubleDisposeTests.cs, TransactionBehaviorRollbackTests.cs, TransactionRollbackTests.cs; Pipeline/BehaviorConstraintFitnessTests.cs, BehaviorOrderingFitnessTests.cs, OutboxOnlyDispatcherFitnessTests.cs; Runtime/CorrelationPropagationTests.cs (AddDsrApplication). Analyzers.Tests: AnalyzerTestHarness.cs, DSR0005Tests.cs. Eda.Tests: Idempotency/IdempotencyBehaviorTests.cs.
- Tests affected (quarantined KnownDefect repros and their shared harnesses) — Conformance.Eda.Tests: Idempotency/InFlightIdempotencyReproTests.cs (REL-063) and Infrastructure/ApplicationPipelineSeams.cs (IRequestHandler). Persistence.Conformance.Tests: EntityFramework/EfPostgresUnitOfWorkReproTests.cs (REL-056 ×2, REL-058; IRequestHandler, and a comment on the timing of MediatR handler resolution at :23). Persistence.Conformance.Tests: Infrastructure/ApplicationPipelineHarness.cs (9 IRequestHandler handlers), which is shared by Application/IdempotencyReproTests.cs (REL-054 ×2, REL-059), Application/PipelineBehaviorReproTests.cs (REL-061, REL-062 ×4, REL-064 ×2), Application/ProblemDetailsLeakReproTests.cs (REL-060) and Composition/ApplicationPipelineCompositionReproTests.cs. known-defects.yml requires every quarantined test to keep failing. A dispatcher swap that changes exception propagation or response construction (REL-061: a failed PagedOutcome throws out of Send; REL-064: TransactionBehavior maps exceptions to Critical; REL-063) could flip a repro to passing. That would be an unregistered behavior change, not a §R.2 defect fix.

### 2. Layer Boundaries
- Layers touched: Application, Infrastructure (Infrastructure.EDA). Outside the layer chain: Analyzers (tooling package with no project references), build configuration (src/Directory.Packages.props), Observability (doc comment only, optional), and docs (ADR-REL-020, RELEASE-NOTES.md, ContractMatrix.md).
- Direction of flow: the dispatcher, handler and behavior contracts live in Application and depend only on Domain, Result, Observability, Persistence.Abstractions and the existing FS-ARCH-C-01 exception edge to Infrastructure.EDA.Abstractions, plus the Microsoft.Extensions.DependencyInjection.Abstractions package already referenced. Infrastructure.EDA → Application is an allowed edge (allowed-edges.json:43-48) and is the only consumer that crosses layers. Analyzers match the new interface by metadata name with no reference. No new project edge is required, and removing MediatR shrinks the external dependency graph of Application and Infrastructure.EDA.

### 3. Leakage Risks
- Container types in the public contract: if IUseCaseDispatcher, IUseCaseHandler or IUseCaseBehavior signatures expose IServiceProvider or other Microsoft.Extensions.DependencyInjection types, the container leaks into the use-case contract (not a C.2 provider type, but an abstraction leak).
- MediatR names stay in shipped code as strings: DSR0005 (if dual matching is kept per criterion 6) and DSR0007's allowed prefix "MediatR". These are string literals, not package references, so they do not re-introduce the dependency, but they keep MediatR names in a shipped package.
- MediatR remains in the repository outside src/: a benchmark baseline project and a release-notes "before" snippet compile project would reference MediatR 14.0.0. That satisfies criterion 1 ("no project in src/") but puts an RPL-1.5 package into CI restore. The location and packing (non-packed) must be explicit.
- Today's public surface leaks MediatR through IUseCase : IRequest<T>, IIntegrationEventHandler : IRequestHandler<,>, the 8 behaviors' Handle(…, RequestHandlerDelegate<T>, …) and MediatorConsumerDispatcher's IMediator constructor parameter. The spec removes all of these. Any remaining `using MediatR`, doc or message reference (OutcomeResponseFactory.cs:67, MessageEnvelope.cs:9, TransactionBehavior.cs:18, PipelineInstanceCache.cs:10) would leave stale claims.

### 4. Cardinal Rule Review
- C.1: PASS — no new project edge (Application keeps only allowed edges plus the dated FS-ARCH-C-01 exception, which this spec does not extend; Infrastructure.EDA → Application is allowed; Analyzers stay reference-free).
- C.2: PASS — no EF Core, MongoDB, Dapper or Redis type enters an abstraction package; the change removes a third-party (non-provider) type from the Application contract.
- C.3: AT_RISK — breaking changes to Application (published 1.0.5, which depended on MediatR 14.0.0) and to Infrastructure.EDA public types; §R.1 covers them with accepted ADR-REL-020 plus release notes, but no PublicAPI files or ApiCompat step exist for Application, EDA or Analyzers to classify the delta mechanically.
- C.4: PASS — providers [] and no persistence-abstraction member changes; TransactionBehavior's provider interaction is unchanged in scope (the EF repros REL-056/058 are touched only as harness migrations).
- C.5: PASS — the 1.x→2.0 transition needs no [Obsolete] phase under §R.1; nothing in the spec introduces an [Obsolete] shim; if one is added (e.g. a MediatR-compatible adapter), it needs a removal version and a DEPRECATIONS.md entry.

### 5. Known-Debt Interaction
- Y — "No centralized package versioning (Directory.Packages.props missing)": this debt entry is stale. src/Directory.Packages.props exists (FS-DR-04) and holds the MediatR 14.0.0 entry (line 24) that this spec removes. The props file governs src/ only, so a benchmark or snippet project outside src/ is unmanaged.
- Y — "Verified reliability defects: docs/Refactors/Reliability/DefectRegister.md": quarantined repros REL-054, 056, 058, 059, 060, 061, 062, 063 and 064 run on MediatR-typed harnesses and must keep failing after migration. REL-066 (DSR0007, the metadata-reference masking cause) is adjacent to the DSR0005 test rework and to DSR0007's "MediatR" allow-list entry.
- N — "Domain.Specifications -> EF Core", "Utilities -> MongoDB.Bson", "MongoDB SaveChangesAsync semantic mismatch", "Three coexisting analytics APIs", "IReadRepository at 8 methods", "Mandatory AggregateRoot<TId> inheritance", "Dapper provider at alpha quality": not touched.
- Note for §5.6: DEBT-306 and GAP-408 appear only in docs/Reviews/2026-12-DeepReview/* and in ADR-REL-020. They are not in ARCHITECTURE_BACKLOG.md, and ContractMatrix.md has no MediatR row, so criterion §5.6 ("backlog (DEBT-306/GAP-408 references) are updated") points at entries that do not exist yet.

## Revision Log
- R1 — Applied the maintainer's Gate 1 feedback (items 1-7 and the risk notes): AddDsrApplication is rewired here and AddApplicationPipeline is left to FS-REL-02c; the current behavior order is pinned and the spec is stated as behavior-preserving; the behavior continuation is Func<CancellationToken, Task<TResponse>> instead of the UseCaseHandlerDelegate public type, with signatures and the token rule recorded in ADR-REL-020; UseCaseConsumerDispatcher and dual DSR0005 matching are fixed; the MediatR benchmark runs locally outside the repo, both reports and a framework-only benchmark project (outside src/ and the solution, seed for FS-DR-13) are committed, "before" snippets are illustrative and only "after" snippets compile in a required job, and the final state (no MediatR reference in the tree, no MediatR restore in CI) is stated explicitly; package validation is limited to Application 1.0.5 and Analyzers, with EDA recorded as never published; RequiresUnreferencedCode/RequiresDynamicCode on the entry point is approved and the no-assemblies startup gap is left to FS-REL-02c (e) without duplicating it; the FS-REL-01c DRAFT→DONE update (PR #39, e039416) is added to this PR's documentation scope; each Gate 1 "Primary/Fallback" pair in section 6 is replaced by the maintainer's ruling, with the alternatives not selected kept and the reason given; Option 2 is marked rejected by the maintainer; the §4.3 "Criterion conflicts" item is marked resolved because the maintainer approved rewording criteria 4, 5, 7, 9 and §5.6 and the FeatureSpec was amended and re-initialized; the §R.4 dependency open point and Decision 11's confirmation request are dropped because the maintainer confirmed FS-REL-01c landed as PR #39. The embedded Architecture section is unchanged.
- R2 — Applied the maintainer's second round of Gate 1 feedback (items 1-3). Item 1: samples/GreenfieldOutcomeService is added as a mechanical, behavior-preserving migration (new decomposition item J, a §2 module entry, phasing step 6, a §4.2 testing risk, a §4.3 scope note and Decision 12). The changes are the handler move to IUseCaseHandler/HandleAsync, the host startup move to IUseCaseDispatcher.SendAsync and neutral README wording. The sample's test project is unchanged, its required CI step must keep passing, and its other V2 content is left to FS-DR-02 (AIX-612). Item 2: two approved rulings are recorded in ADR-REL-020 (1.C, 1.D, 1.I, Data Flow steps 2-4, 8 and 10, §4.1, §4.2, §4.3, Option 1, Decisions 13 and 14). First, the handler is resolved only after the behaviors have run, inside TransactionBehavior's unit of work, as MediatR does, and REL-056/058 depend on it. Second, a handler registered by hand outside the scan fails with a clear message naming the type and the registration call to use, and the release notes' "IRequest → IUseCase" section states it. To match these rulings, the "invoker built on first use" wording in 1.C and Data Flow step 2 is corrected to the registration-time registry that §4.1 and Decision 4 already describe. Item 3: the FS-DR-MEDIATR FeatureSpec edits (summary, criteria 4, 5, 6, 7 and 9, and §5.6) are added to this PR's documentation scope (1.I, §2, phasing step 8, §4.3, Decisions 9 and 15). The §4.3 residual note that criterion 6 still read "if the ADR keeps that" is removed because criterion 6 now states the settled ruling. No risk or option was removed. The embedded Architecture section is unchanged, as the maintainer instructed.
