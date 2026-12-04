# ADR-REL-020: MediatR dependency (license, version, or an internal dispatcher)

- **Status:** Accepted (2026-12-03, RockerInt, maintainer): option (c), with the amendments in "Acceptance". Drafted 2026-12-02 from deep review 2026-12 decision D4.
- **Maintainer resolution C10 (2026-12-02, `docs/Reviews/2026-12-DeepReview/DECISIONS.md` §3 item 12):** FS-DR-MEDIATR (L3, manual Gate 1) is drafted to implement this ADR's internal dispatcher, and FS-REL-02c depends on it.
- **Date:** 2026-12-02
- **Recovery program:** docs/Refactors/Reliability/
- **Defects / candidates:** review DEBT-306, GAP-408, IMP-310 (no REL entry; licensing is not a defect).
- **Affected packages:** Application (2.0.0, published line 1.0.5), Infrastructure.EDA (never published), Analyzers (DSR0005).
- **Public-API impact:** Option a/b: none (dependency only). Option c: breaking for Application (`IUseCase<T> : IRequest<T>`,
  `IIntegrationEventHandler<T> : IRequestHandler<…>`, behaviors' `IPipelineBehavior` shape).
- **ApiCompat classification:** a/b: dependency change (release-notes line). c: breaking (Application major, inside the 2.0 window).
- **Must land before 2.0:** The decision, yes. Option c is only possible before 2.0 (after it, a 3.0).

This ADR states package-file facts. It is not a legal assessment.

## Acceptance
Accepted by the maintainer on 2026-12-03, per CLAUDE.md §R.2, in the PR that applies the CLAUDE.md edit it requires (§E.4).
Maintainer's message, verbatim (the ADR-REL-020 part; the full messages are in `docs/Reviews/2026-12-DeepReview/DECISIONS.md` §7):

> ADR-REL-020: accept option (c) with these amendments in the ADR:
> - IUseCaseDispatcher is public, one interface, one SendAsync method.
> - Benchmark acceptance for FS-DR-MEDIATR: per-Send time no more than 10% above
>   MediatR 14 and allocations no higher, measured with BenchmarkDotNet.
> - 2.0 release notes get an "IRequest → IUseCase" migration section with before/after
>   code; record which MediatR version Application 1.0.5 depended on.
> - CLAUDE.md §E.4: replace `IMediator` with "any dispatcher".
> - Amend FS-REL-02c (e) to name the framework handler interface.
> - Note that accepting (c) later removes MediatR from Directory.Packages.props.
> - Draft FS-DR-MEDIATR (L3, manual Gate 1); FS-REL-02c depends on it.

The amendments are recorded in "Decision (accepted)" below. The options and the proposed decision above it are kept as history.

## Inventory: MediatR APIs used in `src/` (STATIC, grep on the working tree, 2026-12-02)

Package references:

| Project | Reference |
|---|---|
| `Dsr.Architecture.Application.csproj:48` | `MediatR` 14.0.0 |
| `Dsr.Architecture.Infrastructure.EDA.csproj:29` | `MediatR` 14.0.0 |

API uses (14 source files in 2 projects, plus one analyzer that matches the type by name):

| API | Where |
|---|---|
| `AddMediatR(cfg => …)` | `Application/DependencyInjection.cs:55` |
| `MediatRServiceConfiguration.RegisterServicesFromAssemblies` | `Application/DependencyInjection.cs:57` |
| `MediatRServiceConfiguration.AddOpenBehavior` (×8) | `Application/DependencyInjection.cs:63-70` |
| `IPipelineBehavior<TRequest,TResponse>` + `RequestHandlerDelegate<TResponse>` | `Application/Behaviors/`: `ValidationBehavior.cs:22,28`, `AuthorizationBehavior.cs:18,24`, `LoggingBehavior.cs:20,26`, `MetricsBehavior.cs:21,29`, `ExceptionHandlingBehavior.cs:22,28`, `IdempotencyBehavior.cs:27,40`, `TransactionBehavior.cs:26,32`, `DomainEventDispatchBehavior.cs:21,27` |
| `IRequest<TResponse>` (public base of the use-case contract) | `Application/UseCases/IUseCase.cs:10` (`ICommand`, `IQuery`, `IIdempotentCommand` and `MessageEnvelope<T>` derive from it) |
| `IRequestHandler<MessageEnvelope<T>, Outcome<MessageDispatchResult>>` (public) | `Application/Messaging/IIntegrationEventHandler.cs:13` |
| `IMediator` (constructor) + `IMediator.Send` | `Infrastructure.EDA/Consumers/MediatorConsumerDispatcher.cs:18,39` |
| Type name `"MediatR.IPipelineBehavior`2"` | `Analyzers/DSR0005_EventPublisherInPipelineBehaviorAnalyzer.cs:17` |

Not used anywhere in `src/` (grep): `INotification`/`INotificationHandler`, `IPublisher`/`Publish`, `ISender`, `IStreamRequest`,
`Unit`, `IRequestPreProcessor`/`PostProcessor`, exception handlers, `LicenseKey` configuration. (`IPublisherFactory` hits are a
NATS-internal type, unrelated.) The review's "narrow use" assumption (IMP-310, UNVERIFIED there) is **confirmed**: requests,
handlers, open pipeline behaviors, `Send`, assembly scanning.

## Package facts (STATIC, local NuGet cache `~/.nuget/packages/mediatr/`)
- **14.0.0:** nuspec `<requireLicenseAcceptance>true</requireLicenseAcceptance>`, `<license type="file">LICENSE.md</license>`.
  `LICENSE.md` states the Reciprocal Public License 1.5, or a commercial license agreement from Lucky Penny Software as the
  alternative. Dependencies include `Microsoft.IdentityModel.JsonWebTokens` 8.14.0 (license-key handling) and `MediatR.Contracts [2.0.1, 3.0.0)`.
- **12.2.0:** nuspec `<license type="expression">Apache-2.0</license>`; dependencies `MediatR.Contracts [2.0.1, 3.0.0)` and
  `Microsoft.Extensions.DependencyInjection.Abstractions` 8.0.0.
- `Application/README.md:48`, `Infrastructure.EDA/README.md:36` and `README.md:274` say "licensed under the MIT License". That is
  the framework's own license; nothing tells consumers that the 2.0 Application package pulls a dependency that requires license
  acceptance (AIX finding in the review). Every consumer of Application or EDA inherits the dependency transitively.

## Options
- **(a) Keep 14.x and disclose.** README, package description and release notes state the dependency's license terms and the
  license-acceptance requirement. Cost: S. Leaves every consumer with the obligation to evaluate RPL-1.5 or buy a license.
- **(b) Pin MediatR 12.x (Apache-2.0).** The APIs above exist in 12.x with the same shapes (`AddMediatR`, `RegisterServicesFromAssemblies`,
  `AddOpenBehavior`, `IPipelineBehavior`, `RequestHandlerDelegate<T>`, `IRequest`, `IRequestHandler`, `IMediator.Send`): to be
  confirmed by building against 12.2.0 (UNVERIFIED). Known 14.x-only items are unused here (license-key setup). Security-fix
  horizon for 12.x: UNVERIFIED. Cost: S, but it pins the framework to an unmaintained line and caps consumers who already use 14.x
  (NuGet resolves the higher version, so a consumer on 14.x gets 14.x anyway: the pin only helps consumers who never reference it).
- **(c) Internal dispatcher behind `IUseCase`.** Application defines `IUseCaseHandler<TUseCase,TResponse>`,
  `IUseCaseBehavior<TUseCase,TResponse>`, `IUseCaseDispatcher.SendAsync`, and registration by assembly scan (or a source generator
  later). About 200–400 lines of framework code plus tests; removes MediatR from the public surface and from consumers' graphs.
  Consumers who want MediatR keep it in their own app.

## Decision proposed
**(c) for 2.0**, because the inventory confirms the narrow use and the 2.0 window is the only one in which `IUseCase : IRequest` can
change without a 3.0. **Fallback: (a)** if (c) cannot land before the 2.0 freeze (ADR-REL-023 scope): keep 14.x and disclose it in
README, package description and release notes. (b) is not recommended: it trades a license question for a maintenance one, and does
not hold for consumers on 14.x.

## Decision (accepted, 2026-12-03)
**(c) for 2.0: an internal dispatcher behind `IUseCase`.** Implemented by FS-DR-MEDIATR (L3, manual Gate 1), on which
FS-REL-02c-APPLICATION depends.

1. **`IUseCaseDispatcher` is public:** one interface with one method, `SendAsync`
   (`Task<TResponse> SendAsync<TResponse>(IUseCase<TResponse> useCase, CancellationToken cancellationToken = default)`).
   Consumers send commands and queries through it. No `ISender`/`IPublisher` split, no second method. This settles open question 3.
   The handler and behavior interfaces keep the names in Option (c) (`IUseCaseHandler<TUseCase,TResponse>`,
   `IUseCaseBehavior<TUseCase,TResponse>`); their exact signatures and `CancellationToken` placement are fixed at FS-DR-MEDIATR's Gate 1.
2. **Benchmark acceptance for FS-DR-MEDIATR (BenchmarkDotNet, `[MemoryDiagnoser]`):** sending a command and a query through the
   default behaviors, the new dispatcher's mean time per `Send` is no more than 10% above the MediatR 14.0.0 pipeline on the parent
   commit, and its allocated bytes per `Send` are no higher. Either regression blocks the spec.
3. **Release notes:** the 2.0 release notes get an **"IRequest → IUseCase"** migration section with before/after code (handlers,
   behaviors, `IMediator.Send` → `IUseCaseDispatcher.SendAsync`, registration). **Application 1.0.5 depended on MediatR 14.0.0**
   (EXECUTED 2026-12-03: the nuget.org nuspec of `Dsr.Architecture.Application` 1.0.5 lists `<dependency id="MediatR" version="14.0.0" />`,
   and 1.0.5 is the latest published version), so 1.0.5 consumers migrate from MediatR 14 `IRequest<T>`/`IRequestHandler<,>`/`IPipelineBehavior<,>`.
4. **CLAUDE.md §E.4** names "any dispatcher" instead of `IMediator` (applied in the accepting PR).
5. **FS-REL-02c-APPLICATION criterion (e)** names the framework handler interface (`IUseCaseHandler<,>`) instead of MediatR's
   `IRequestHandler` (amended in the accepting PR; its behavior-order criterion (c) is aligned to `IUseCaseBehavior<,>` too).
6. **Central package versions:** FS-DR-MEDIATR removes the `MediatR` 14.0.0 entry from `src/Directory.Packages.props` (line 24 at
   acceptance), with the two `PackageReference`s, so no `src/` project or packed nuspec depends on MediatR.
7. **Fallback (a)** (keep 14.x and disclose it) applies only if FS-DR-MEDIATR cannot land before the 2.0 freeze (ADR-REL-023), by
   maintainer decision; FS-DR-MEDIATR is then withdrawn.

## Consequences
- (c): Application public types change (`IUseCase`, `ICommand`, `IQuery`, `IIntegrationEventHandler`, 8 behaviors); Infrastructure.EDA
  `MediatorConsumerDispatcher` becomes a dispatcher over the new interface; DSR0005 matches the new behavior interface (and keeps
  the MediatR name for consumers who still use it). ADR-REL-013's `AddApplicationPipeline` and its opt-ins keep their shape.
- Release notes: migration of handlers (`IRequestHandler` → `IUseCaseHandler`) and of `IMediator.Send` → `IUseCaseDispatcher.SendAsync`.
- Tests (§R.5): the pipeline-order test (IMP-311) and the FS-REL-02c end-to-end command test run unchanged against the new dispatcher.
- Owning work: FS-REL-02c-APPLICATION must not freeze the MediatR-shaped surface before this ADR is decided.

## Open questions
1. ~~Confirm (b)'s API parity by building `src/` against 12.2.0.~~ Moot: (b) is not chosen.
2. (c): source generator now, or reflection scan now and a generator later? Recommended: reflection scan at startup now (no new
   tooling); decided at FS-DR-MEDIATR's Gate 1.
3. ~~Should `IUseCaseDispatcher` be public?~~ Settled at acceptance: public, one interface, one `SendAsync` method (decision 1).

## Implementation (FS-DR-MEDIATR, 2026-12-04)

Added after the decision text above; the accepted decision is unchanged. FS-DR-MEDIATR (L3, manual Gate 1) implemented option (c). The maintainer's rulings at its Gate 1 (2026-12-03) are
recorded here, because decision 1 deferred the exact signatures to that gate.

### Final contract (Application, namespace `Dsr.Architecture.Application.UseCases`)

```csharp
public interface IUseCase<out TResponse> where TResponse : IResult;   // no longer derives from MediatR.IRequest<TResponse>

public interface IUseCaseHandler<TUseCase, TResponse>
    where TUseCase : IUseCase<TResponse>
    where TResponse : IResult
{
    Task<TResponse> HandleAsync(TUseCase useCase, CancellationToken cancellationToken);
}

public interface IUseCaseBehavior<TUseCase, TResponse>
    where TUseCase : IUseCase<TResponse>
    where TResponse : IResult
{
    Task<TResponse> HandleAsync(
        TUseCase useCase,
        Func<CancellationToken, Task<TResponse>> next,
        CancellationToken cancellationToken);
}

public interface IUseCaseDispatcher
{
    Task<TResponse> SendAsync<TResponse>(
        IUseCase<TResponse> useCase,
        CancellationToken cancellationToken = default)
        where TResponse : IResult;
}
```

- `IUseCaseDispatcher.SendAsync` carries `where TResponse : IResult`. The compiler requires it: `IUseCase<out TResponse>` is constrained to `IResult`, so a method that accepts `IUseCase<TResponse>` must
  carry the same constraint. This is the one difference from the signature quoted in decision 1.
- **CancellationToken rule (decision 1).** The token is the last parameter of every method. It is defaulted only on the consumer-facing `SendAsync`; the handler and behavior methods require it. A behavior receives
  the token and must pass it to `next`.
- **Continuation.** The behavior continuation is `Func<CancellationToken, Task<TResponse>>`, not a public delegate type (maintainer ruling at Gate 1): no new named type and nothing to maintain beside MediatR's `RequestHandlerDelegate<TResponse>`.
  The token is a parameter of the `Func`, so a behavior can hand `next` a linked or timeout token.
- `IIntegrationEventHandler<TMessage>` derives from `IUseCaseHandler<MessageEnvelope<TMessage>, Outcome<MessageDispatchResult>>`; `MessageEnvelope<T>` is an `IUseCase<Outcome<MessageDispatchResult>>`.

### Registration (decision on open question 2)

`AddDsrApplication(configuration, assemblies)` is rewired in place (maintainer ruling: `AddApplicationPipeline` stays with FS-REL-02c).

- **Reflection scan at startup, no source generator** (open question 2 settled as recommended). It scans the assemblies passed (default: the Application assembly) for concrete closed types, finds every `IUseCaseHandler<,>`
  implementation (including `IIntegrationEventHandler<T>` implementers) and every use-case type, and registers the handlers as transient.
- **Fail fast at startup.** *(Superseded by the 2026-12-04 amendment below: the guarantee is container-wide and the failure points differ for duplicates and missing handlers.)* A use case in the scanned assemblies with no handler, or with more than one, makes `AddDsrApplication` throw `InvalidOperationException`; the message names the use case and, for duplicates,
  the handler types sorted by full name. A message with several problems is sorted, so it is deterministic.
- **`RequiresUnreferencedCode` and `RequiresDynamicCode`** are on `AddDsrApplication` (the scan uses reflection and builds closed generic invokers). The no-assemblies startup gap stays with FS-REL-02c criterion (e).
- **Registry built at registration.** The scan builds one closed invoker per use case type and publishes them as a singleton `UseCaseInvokerRegistry`. `SendAsync` only looks the invoker up by the use case's runtime type: no reflection on the
  hot path. Repeated registration merges the registries.
- **Repeated registration is idempotent for the pipeline.** Calling `AddDsrApplication` more than once registers `IUseCaseDispatcher` once (`TryAddTransient`) and each of the 8 open behaviors once
  (`TryAddEnumerable`, pinned order). This matches MediatR 14.0.0, whose `AddMediatR` did not duplicate pipeline behaviors. Confirmed by execution (not by reading): a throwaway console project outside the repository
  referenced the Application project of parent commit ed0db43 (MediatR 14.0.0), called `AddDsrApplication` twice on one `ServiceCollection`, and counted descriptors with
  `ServiceType == typeof(MediatR.IPipelineBehavior<,>)`: 8 after one call and 8 after two calls (Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch).
  The regression facts `UseCaseDispatcherCompositionTests.Repeated_Registration_Registers_Each_Behavior_Once_In_Pinned_Order` and `Repeated_Registration_Runs_Each_Behavior_Once_Per_Dispatch` prove the same
  outcome on the new registration through the real container.
- The eight default behaviors are registered as open generic `IUseCaseBehavior<,>` transients in the pinned order (Validation, Authorization, Logging, Metrics, ExceptionHandling, Idempotency, Transaction, DomainEventDispatch). The change is
  behavior-preserving; the IMP-311 reorder stays with FS-REL-02c. `IUseCaseDispatcher` is registered as a transient over the scope's provider; `IMediator` and `ISender` are no longer in the container.

### Handler resolution timing (decision 13)

The invoker resolves the behaviors from the scope, composes the chain outermost-first, and resolves `IUseCaseHandler<,>` **only at the innermost step, after every behavior has run**. A handler is therefore constructed inside
`TransactionBehavior`'s unit of work, as MediatR did. REL-056 and REL-058 depend on this timing, and the composition test pins it. Resolving the handler up front would change what those defects observe.

### Hand-registered handlers (decision 14)

The dispatcher finds a handler only through the registry that the scan built. A handler registered by hand outside the scan (or in an assembly that was not scanned) is not dispatched: `SendAsync` throws `InvalidOperationException`
whose message names the use case's full type name and the call to use, `AddDsrApplication(configuration, assemblies)`, passing the assembly that contains the use case and its handler. The same applies to a use case whose
handler was never registered. The XML docs of `IUseCaseDispatcher.SendAsync` and the release notes state this.

### Other changes

- **`UseCaseConsumerDispatcher`.** Infrastructure.EDA's `MediatorConsumerDispatcher` is renamed `UseCaseConsumerDispatcher` and dispatches through `IUseCaseDispatcher` (decision 9; EDA was never published, so there is no 1.x consumer).
  Registering the bridge in the framework stays with FS-REL-02d.
- **DSR0005 dual match (decision 5, maintainer ruling at Gate 1).** The analyzer matches `IUseCaseBehavior<,>` and still matches `MediatR.IPipelineBehavior<,>` by metadata name for consumers who keep MediatR. Its title and message no longer name MediatR;
  ID, category and severity are unchanged.
- **Central package versions (decision 6).** The `MediatR` entry is removed from `src/Directory.Packages.props` and from the two `PackageReference`s. No project in the tree references MediatR, and no CI job restores it. The MediatR 14.0.0 benchmark
  baseline ran locally outside the repository; the release notes' "before" snippets are illustrative and not compiled.

### Evidence

- **Benchmark (decision 2): PASS (wording amended 2026-12-04, see the amendment below).** BenchmarkDotNet 0.15.8, Release defaults, `[MemoryDiagnoser]`, Apple M1 Pro, back to back, same scenario (one command and one query through the eight default behaviors, in-memory seams):
  threshold met in one run per side, different SDKs, same 10.0.15 runtime, allocations lower (−176 B per Send, reproduced). Thresholds: at most 110% of the MediatR 14.0.0 mean and no more bytes.
  Reports: `docs/Refactors/Reliability/Evidence/FS-DR-MEDIATR/benchmark-mediatr-14-baseline.md` and `benchmark-usecase-dispatcher.md`. The harness is `benchmarks/Dsr.Architecture.Benchmarks/` (framework-only, outside the solution, never packed, not in CI).
- **Package validation.** `package-validation.md` in the same folder. Application was compared with published 1.0.5 (which depended on MediatR 14.0.0): breaking deltas, expected and accepted under §R.1 through this ADR; the packed 2.0.0 nuspec has no
  MediatR dependency. Analyzers and Infrastructure.EDA were **never published on nuget.org**, so there is no baseline (the version in the EDA csproj is not a publication); the DSR0005 descriptor delta is described by hand.
- **Release notes.** `docs/Releases/2.0/RELEASE-NOTES.md`, section "IRequest → IUseCase": states that Application 1.0.5 depended on MediatR 14.0.0; the "after" snippets are compiled in the required Application test job.
- **Contract matrix.** `ContractMatrix.md` §6 gains the dispatcher-contract row.

### Resolved findings

DEBT-306 and GAP-408 (MediatR 14 license: RPL-1.5 or commercial, license acceptance required, mandatory transitive dependency) are **resolved** by this implementation: no `src/` package depends on MediatR any longer. Recorded in
`docs/Reviews/2026-12-DeepReview/DECISIONS.md` §8. IMP-310's narrow-use assumption was confirmed by the inventory above and is moot.

## Amendment (2026-12-04): container-wide one-handler guarantee (L3)

Approved by the maintainer at Gate 1 of the FS-DR-MEDIATR-FIX remediation (2026-12-04). Raised by the PR #44 review: C-1 (INFRA-01; ARCH-01, DATA-01, SEC-03, QA-05). It is an L3 contract change under CLAUDE.md §R.2
and needs no `DefectRegister.md` REL entry. No CLAUDE.md edit is required. The accepted decision above is unchanged; this amendment replaces the "Fail fast at startup" bullet of "Implementation" and the per-call reading of "Repeated registration merges the registries".

1. **The guarantee is container-wide.** Every use case has exactly one handler, counting every scanned assembly of every `AddDsrApplication` call on the same `IServiceCollection`. A use case scanned in one call and its handler scanned in another is valid. The state is
   keyed to the collection, never static.
2. **Duplicate handlers** throw `InvalidOperationException` at the `AddDsrApplication` call that introduces the second handler. The message names the use case, both handler types and the scanned assemblies of both contributing calls (ordinal-sorted, so deterministic).
3. **Missing handlers** are checked once over the cumulative state through Options startup validation (an internal options type registered once with `ValidateOnStart`). In a generic host the failure is an `OptionsValidationException` at host start,
   before any hosted service starts and before any request. Without a host, the same check runs once at the first resolution of `IUseCaseDispatcher` and throws `InvalidOperationException` with the same text. The exception type depends on which check point fires first;
   the text does not. The text names every use case without a handler and the scanned assemblies of every call.
4. **`ValidateOnBuild` alone does not run the missing-handler check.** The check runs at host start or at first dispatcher resolution, not at provider build. `AddDsrApplication` itself no longer throws for a missing handler.
5. **Ordering claim and evidence.** "Before any hosted service starts, and before any request" has no hosted-service caveat: the test `Missing_Handler_Fails_At_Host_Start_Before_Any_Hosted_Service_Starts` asserts that a hosted service inserted at index 0, an `IHostedLifecycleService` inserted first and a normally added hosted service
   are all not started. It runs against a real generic host. The duplicate, split, repeated-call and no-host paths run through the real container in `UseCaseCrossCallCompositionTests`.
6. **Defensive guard.** The innermost-step `GetRequiredService<IUseCaseHandler<,>>` in `UseCaseInvoker` is unreachable by construction once the check has passed. It is kept as a guard, documented in a code comment, and deliberately not tested. Handler resolution timing (decision 13) is unchanged.
7. **No new dependency.** Options is already referenced by Application (pinned 10.0.15); no package or project reference is added.
8. **PERF-01 rewording.** The benchmark evidence is restated as: threshold met in one run per side, different SDKs, same 10.0.15 runtime, allocations lower (−176 B per Send, reproduced). The precise timing percentages formerly quoted are removed from this ADR. The decision 2 thresholds (time at most 110%, allocations not higher) are unchanged and met.
9. **Single-call test adaptation (ruling E-1).** `Missing_Handler_Fails_At_Startup_And_Names_The_Use_Case` was introduced by commit 9277aba (this PR #44) and was never on main, so acceptance criterion 2(c) ("existing single-call tests unchanged") is not violated in spirit. Its Act moves to the new failure point
   (register, build with `ValidateOnBuild`/`ValidateScopes`, resolve `IUseCaseDispatcher`). The assertion stays identical (`InvalidOperationException`, message naming `Fx.Orphan`) and it adds the assertion that `AddDsrApplication` itself does not throw.
