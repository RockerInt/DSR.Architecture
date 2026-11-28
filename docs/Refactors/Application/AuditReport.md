# DSR.Architecture V3 — Application Layer Audit

> Validation pass conducted against the executed V3 refactor.
> Reference: `docs/Refactors/Application/ExecutionPlan3.1.md`.
> Method: `dotnet build` on all touched projects + line-level static review.
> Tone: brutally honest, no hedging.

---

## 1. EXECUTIVE SUMMARY

- **Overall score:** **3 / 10**
- **Production readiness:** **NO**
- **Headline:** The refactor does **not compile**. The core abstraction that every pipeline behavior depends on — `ResultFactory` — is wired against an `IResult` contract that does not expose the properties it tries to read, and against protected setters that C# forbids setting from outside a derived type. The plan assumed API shapes that do not exist in `Dsr.Architecture.Result`.

### Top 5 risks

| # | Risk | Dimension | Severity |
|---|------|-----------|----------|
| 1 | `ResultFactory.ForResponse<T>` cannot compile: `IResult.SuccessMessage` and `IResult.CorrelationId` do not exist; `Result<T>` setters for `ErrorMessages / Errors / SuccessMessage / CorrelationId` are `protected set` and cannot be assigned from `ResultFactory`'s outer scope. | Compilation | BLOCKER |
| 2 | `System.Diagnostics.DiagnosticSource` package pinned in Application csproj; net10.0 ships it in BCL, and `TreatWarningsAsErrors=true` promotes `NU1510` to a compilation failure before any C# code is even parsed. | Compilation | BLOCKER |
| 3 | `IdempotencyBehavior` disposes the reservation in both the `catch` and the enclosing `finally` of the same iteration → guaranteed double-dispose on every in-flight-conflict retry. Only survivable because the plan says "store contract makes it idempotent" — an unenforced rule. | Runtime correctness | HIGH |
| 4 | `TransactionBehavior.response = default!` followed by a catch that `return response;` returns `default(TResponse)` (`null` for reference types) when the handler throws `TransactionRollbackSignal` without ever having assigned `response` — plus a subtle dependence on `ExecuteInTransactionAsync` preserving the signal across the UoW boundary. | Runtime correctness | HIGH |
| 5 | Zero Roslyn enforcement. Every V3 invariant ("no direct `(TResponse)(object)` casts", "no `IEventPublisher` inside a transaction", "no `new Random()` in tests", "no `dynamic` in new code") is enforceable only by code review. | Enforcement gap | HIGH |

---

## 2. VALIDATION RESULTS BY CATEGORY

### 2.1 Compilation & Structural — **FAIL**

Build invocation:

```
dotnet build src/Dsr.Architecture.Application/Dsr.Architecture.Application.csproj
```

Error counts (unique):

| Code | Count | Meaning |
|------|------:|---------|
| NU1510 | 1 | `System.Diagnostics.DiagnosticSource` is already provided by net10.0 BCL → warning, promoted to error. |
| CS0272 | 16 | Attempt to assign to `Result<T>.ErrorMessages / Errors / SuccessMessage / CorrelationId` via object initializer from outside a derived class. Setters are `protected`, not `protected internal`. |
| CS1061 | 4 | `IResult` has no member `SuccessMessage`; `IResult` has no member `CorrelationId` — but `ResultFactory.ForResponse` reads both. |
| IL2026 | 4 | `IServiceCollection.Configure<TOptions>(IConfiguration)` is trim-unsafe — `IsTrimmable=true` + `TreatWarningsAsErrors=true` → error. |
| IL2090 | 2 | `typeof(TResponse).GetMethod(...)` in `FactoryCache<TResponse>` breaks trimming (no `DynamicallyAccessedMembers` annotation). |
| CA2263 | 2 | Non-generic `MethodInfo.CreateDelegate(Type)` used where `CreateDelegate<TDelegate>()` is available. |
| CA1848 | 26 | `ILogger.LogXxx` calls without `LoggerMessage` source generator — analyzer-promoted to error. |
| CA1873 | 12 | Potentially expensive logging arguments without `IsEnabled` guard. |
| CA1805 | 2 | `LoggingRedactionOptions.PayloadLogging = false` explicitly sets default. |
| CA1716 | 2 | `ICorrelationContextInitializer.Set(...)` conflicts with VB.NET reserved keyword. |
| CA1711 | 2 | `IIntegrationEventHandler<>` name conflicts with CA naming rule (avoid `EventHandler` suffix). |

**Real blockers (IDE cannot paper over):**

- `src/Dsr.Architecture.Application/Results/ResultFactory.cs:31-34,64-67` — CS0272 and CS1061 are genuine contract mismatches.
- `src/Dsr.Architecture.Application/Dsr.Architecture.Application.csproj` — NU1510.

**Everything else is a `TreatWarningsAsErrors=true` amplification.** With that flag, every CA/IL warning kills the build. Turning it off is not the fix — enforcing it IS the fix, but the code has to actually comply.

#### Orphaned / dead code

- `src/Dsr.Architecture.Application/Abstractions/ICurrentUserService.cs` — referenced only by itself and `README.md`. V3 removed `CurrentUserService` from DI; the interface is dead weight.
- `src/Dsr.Architecture.Application/README.md` — references deleted types (`ICacheService`, `ITimeProviderService`, `ICurrentUserService`, V2 `ApplicationPipelineOptions`) and must be rewritten.

---

### 2.2 Architectural Invariants — **WARNING**

Evaluated against CLAUDE.md §E–§F and V3 blueprint rules.

| Invariant | Result | Evidence |
|-----------|--------|----------|
| Single pipeline | PASS | `DependencyInjection.AddDsrApplication` registers exactly one ordered sequence of `IPipelineBehavior<,>`. |
| No `dynamic` | PASS | `UseCases/IUseCase.cs` correctly strips the V2 `dynamic? Request` property. Grep of `src/Dsr.Architecture.Application/**/*.cs` finds no `dynamic`. |
| No abstract base classes in Application | PASS | No `abstract class` in Application; interfaces + sealed records + sealed classes only. |
| No transport leakage | PASS | No `HttpStatusCode`, no `HttpContext`, no Kafka type reference anywhere in Application. `System.Net` import in V2 `Policies/DefaultErrorPolicy.cs` was removed. |
| CQRS separation | PASS | `IQuery<>` does not participate in `IdempotencyBehavior<,>` / `TransactionBehavior<,>` / `DomainEventDispatchBehavior<,>` constraints — enforced by generics. |
| Idempotency only on commands | PASS | `IdempotencyBehavior<TRequest, TResponse> where TRequest : ICommand<TResponse>, IIdempotentCommand`. |
| Transaction only on commands | PASS | `TransactionBehavior<TRequest, TResponse> where TRequest : ICommand<TResponse>`. |
| Domain events → outbox only | PASS (at the contract) | `DomainEventDispatchBehavior` calls `IDomainEventDispatcher.DispatchAsync` — which by contract only writes to `IOutboxWriter`. **Not statically enforced**; see §2.9. |
| Public setters on domain state | PASS | No public setters introduced in this refactor. |

---

### 2.3 Pipeline Integrity — **PASS (with caveats)**

`DependencyInjection.cs` line 55-63 registers behaviors in exactly the order:

1. Validation
2. Authorization
3. Logging
4. Metrics
5. ExceptionHandling
6. Idempotency
7. Transaction
8. DomainEventDispatch

The fitness test (`BehaviorOrderingFitnessTests.Pipeline_Registers_Behaviors_In_Constitutional_Order`) asserts `openBehaviors.Should().Equal(new[] { ... })` on the same 8 types. **This guarantees order but only when the DI path runs.** Caveats:

- The test asserts `d.ImplementationType`. If a future developer registers a behavior via an open factory / `IPipelineBehavior` factory delegate, `ImplementationType` is null and `Select(d => d.ImplementationType!)` null-deref'es. Assertion silently "passes" only because it never gets that far — the `!` is a lie.
- The test does **not** assert that `IdempotencyBehavior` / `TransactionBehavior` / `DomainEventDispatchBehavior` refuse to bind to queries. That constraint is enforced by generics, but nothing catches the day a maintainer relaxes `where TRequest : ICommand<TResponse>` to `IUseCase<TResponse>` for "consistency".
- `AddOpenBehavior` order determines execution order in MediatR 14 only because MediatR iterates the registration list in insertion order. If MediatR ever switches to hash-based ordering (unlikely, but not a guarantee the framework publishes), the fitness test still passes while runtime order silently flips.

---

### 2.4 Runtime Safety — **FAIL (multiple)**

#### 2.4.1 Idempotency

`src/Dsr.Architecture.Application/Behaviors/IdempotencyBehavior.cs` lines 62–91:

```csharp
catch (ConcurrencyConflictException) when (attempt < MaxAttempts)
{
    if (reservation is not null)
        await reservation.DisposeAsync().ConfigureAwait(false);
    // ... backoff, then `continue;`
}
finally
{
    if (reservation is not null)
    {
        await reservation.DisposeAsync().ConfigureAwait(false);
    }
}
```

**Bug:** on every in-flight contention retry, `reservation.DisposeAsync()` runs once in the catch, then again in the finally (the reference is never null'd between them). Blueprint §2.C hand-waves this with *"DisposeAsync on a completed reservation is a no-op by store contract"*. That contract is not declared on `IIdempotencyReservation`, not enforced by an analyzer, not tested. A default `IAsyncDisposable` implementation that throws `ObjectDisposedException` on second dispose is legal BCL behavior — and the first third-party store implementer who does it takes down every retry path.

**Severity:** HIGH.

**Second bug:** on the successful owner path (`return response;` inside the `try`), the `finally` fires **after** `CompleteAsync` has committed. The reservation is disposed post-commit. If a store uses `DisposeAsync` as its "finalize" hook (release row-level lock, release pooled connection), the pattern works. If a store treats `DisposeAsync` as "cancel this reservation", the just-committed row is rolled back. Again — undocumented, unenforced.

#### 2.4.2 Transactions

`src/Dsr.Architecture.Application/Behaviors/TransactionBehavior.cs`:

```csharp
TResponse response = default!;
try
{
    await unitOfWork.ExecuteInTransactionAsync(async innerCt =>
    {
        response = await next(innerCt).ConfigureAwait(false);
        if (!response.IsSuccess)
            throw new TransactionRollbackSignal();
    }, cancellationToken);
    return response;
}
catch (TransactionRollbackSignal)
{
    domainEventCollector.Clear();
    return response;   // <-- `response` is guaranteed set here, BUT…
}
```

**Bug 1 — silent null return:** `response = default!` yields `null` for reference-type responses. If the handler throws *anything* before assigning `response`, `ConcurrencyConflictException` and the generic `catch (Exception)` rebuild via `ResultFactory.Failure` (fine), but `TransactionRollbackSignal` is only thrown *after* `response` is assigned — the plan author relies on control flow that a reviewer must re-derive every time. One refactor that moves the throw earlier, and the pipeline starts returning `null` into MediatR, which crashes the caller.

**Bug 2 — signal must survive UoW:** `ExecuteInTransactionAsync` takes a `Func<CancellationToken, Task>`. A reasonable UoW implementation wraps that in its own try/catch, rolls back the DB transaction, and rethrows. But `ITransactionalUnitOfWork` contract does not mandate "rethrow preserves original exception type". If an implementer wraps into `UnitOfWorkException` or an `AggregateException` (happens when EF Core's SaveChanges is nested with interceptors), `catch (TransactionRollbackSignal)` doesn't fire — `catch (Exception)` does — and `DefaultErrorPolicy` classifies it as `Critical` instead of a rollback. Silent behavior change with no telemetry.

**Severity:** HIGH.

#### 2.4.3 Domain events

`DomainEventDispatchBehavior` calls `dispatcher.DispatchAsync(collector.Pending, ...)`. The contract for `IDomainEventDispatcher` is "outbox-only", but the **interface has a single `Task DispatchAsync(...)` method with no constraint** — an implementer can freely call Kafka / HTTP / Redis inside it. Nothing in the Application project stops it. Critical fix #1 exists on paper; the enforcement is zero.

**Severity:** HIGH (the whole refactor is motivated by this fix).

#### 2.4.4 Kafka / Messaging

`MediatorConsumerDispatcher.DispatchAsync<TMessage>` correctly wraps into `MessageEnvelope<TMessage>` and calls `mediator.Send`. Good.

But: `IIntegrationEventHandler<TMessage>` is an **interface**, not a sealed contract. A handler can choose to implement `IRequestHandler<MessageEnvelope<TMessage>, Result<MessageDispatchResult>>` *directly* (skipping `IIntegrationEventHandler<>`). Or worse — an `IPipelineBehavior<MessageEnvelope<X>, Result<MessageDispatchResult>>` can be registered that calls `IEventPublisher.PublishAsync` mid-pipeline, inside the transaction. `DependencyInjection.cs` doesn't guard against any of this.

**Severity:** MEDIUM.

---

### 2.5 Cross-Module Integration — **PASS with one note**

| Module | Direction | Status |
|--------|-----------|--------|
| Domain | `Application -> Domain` via `DomainException`, `IDomainEvent` | Clean. |
| Persistence.Abstractions | `Application -> Persistence.Abstractions` via `ITransactionalUnitOfWork`, `ConcurrencyConflictException` | Clean. |
| Infrastructure.EDA.Abstractions | `Application -> EDA.Abstractions` via `IIntegrationEvent`, `EnvelopeHeaders` | Clean. |
| Infrastructure.EDA | `Infrastructure.EDA -> Application` (for `MediatorConsumerDispatcher`) | **Backward coupling introduced by STEP 14** — `Infrastructure.EDA.csproj` now references `Dsr.Architecture.Application`. Dependency direction is still "toward the core" (EDA is infrastructure, Application is inner), so Clean Architecture still holds. But it's worth documenting that the EDA project now has a hard compile-time dependency on Application's `Messaging` surface; moving those types later is a break. |
| Result | `Application -> Result` via `IResult`, `Result`, `Result<T>`, `ResultStatus`, `Error`, `ErrorList` | Clean at the surface, **broken at the call site** — §2.1 CS0272/CS1061. |

---

### 2.6 Observability — **WARNING**

- **ActivitySource:** one source (`ApplicationTelemetry.SourceName = "Dsr.Architecture.Application"`), disposed at host shutdown. ✅
- **Activity start:** `LoggingBehavior` opens a span per request. `MetricsBehavior` does not nest its own span (correct).
- **Metrics coverage:**
  - `UseCaseExecutions` — tagged by `name` + `status`. ✅
  - `UseCaseDurationMs` — tagged by `name` (not `status`). Acceptable; histograms with high-cardinality tags are expensive.
  - `IdempotencyReplays` / `IdempotencyContention` — ✅.
  - `DomainEventsDispatched` — ✅.
  - **Missing:** no counter for `TransactionRollback`, no counter for pipeline-handled exceptions, no histogram for outbox write size. These will be needed the first time an SRE tries to debug a production idempotency storm.
- **Logging redaction:** `LoggingRedactionOptions.PayloadLogging = false` by default (§2.7). `NoOpRequestSanitizer` returns `payload?.GetType().Name` — genuinely safe.
- **Correlation propagation:** `MediatorConsumerDispatcher.DispatchAsync` calls `ICorrelationContextInitializer.Set(context.CorrelationId)`. But **nothing in the Application pipeline re-reads** `ICorrelationContext.CorrelationId` — not in logs, not in activity tags, not in metrics. The write side is wired; the read side is invisible. Effectively, correlation disappears once it crosses into the handler. **Severity:** MEDIUM.

---

### 2.7 Security & Compliance — **PASS**

- `LoggingBehavior` emits `"Handling {Request} payload={Payload}"` where `payload` is `sanitizer.Redact(request)` only when `PayloadLogging = true`. Default is `false` — so by default we log `typeof(TRequest).Name` as payload. ✅
- `NoOpRequestSanitizer` returns `payload?.GetType().Name` — even if a consumer flips `PayloadLogging = true` without providing an `IRequestSanitizer`, no raw payload is logged.
- `ExceptionHandlingBehavior` logs via `logger.LogError(ex, "...")` — **`ex` may contain PII in its message/stacktrace.** Example: `DomainException("Invalid SSN 123-45-6789")` ends up in logs verbatim. No scrubber. **Severity:** MEDIUM. Not a blocker but a compliance conversation for any team touching regulated data.
- No connection strings, credentials, or bearer tokens in log templates. ✅

---

### 2.8 Performance Risks — **WARNING**

- **`ResultFactory.FactoryCache<TResponse>`** builds a `Func<Result, TResponse>` once per closed generic and caches it in a static field. Cost is `typeof(TResponse).GetMethod(...)` + `CreateDelegate` — paid exactly once per distinct response type per process lifetime. Acceptable. **But** it breaks AOT / trimming (IL2090 above). Even with the analyzer disabled, a trimmed binary silently produces `InvalidOperationException` at first pipeline hop.
- **`IdempotencyBehavior`**: `for (var attempt = 1; attempt <= MaxAttempts; attempt++)` allocates a new `IIdempotencyReservation` on every retry. At 4 attempts × ~100 req/s sustained contention that's 400 extra allocations/sec per hot key. Marginal.
- **`ValidationBehavior`**: `validators as IValidator<TRequest>[] ?? [.. validators]`. When DI enumerates as `List<IValidator<TRequest>>` (MediatR default), `as` returns `null` and `[..validators]` allocates a fresh array **every constructor call**. MediatR 14 constructs pipeline behaviors per-request; per-request array allocation is measurable. Convert to `ToArray()` at startup via a pre-warmed factory, or accept `IValidator<TRequest>[]` directly.
- **`LoggingBehavior`**: `object? payload = _redaction.PayloadLogging ? sanitizer.Redact(request) : requestName;` on every call, including when `LogInformation` is disabled. `CA1873` already flagged. Cost is a virtual call + allocation per request.
- **`MetricsBehavior`**: `response.Status.ToString()` allocates a new string per request (no enum-to-string cache). On high-traffic services this is the kind of thing Visual Studio's allocation profiler lights up.
- **`TransactionBehavior`**: `TransactionRollbackSignal : Exception` — throwing and catching inside the hot path is ~10µs overhead each. For every failed-result command, you pay that. Acceptable for failure paths; worth noting.

---

### 2.9 Enforcement Gap Analysis — **FAIL**

The following V3 invariants exist **only as prose**. A developer, in good faith, can violate any of them and pass review:

| # | Invariant | Violation example | Proposed enforcement |
|---|-----------|-------------------|----------------------|
| E1 | "Only `ResultFactory.ForResponse<TResponse>` may widen an `IResult` to `TResponse`." | `return (TResponse)(object)Result.Result.Error("oops");` inside a behavior. | Roslyn analyzer `DSR0003`: flag any cast to a generic type parameter `T where T : IResult` outside `ResultFactory`. Reference: `IOperation` pattern visitor for `IConversionOperation`. |
| E2 | "`IEventPublisher` is never invoked inside a behavior or inside `IDomainEventDispatcher`." | An impl of `IDomainEventDispatcher` in a consumer calls `eventPublisher.PublishAsync(...)`. | Roslyn analyzer `DSR0005`: symbol-flow analysis — if a type implements `IDomainEventDispatcher` or extends `IPipelineBehavior<,>` and transitively references `IEventPublisher`, report error. Same pattern applies to `IOutboxWriter` being called from non-dispatcher code. |
| E3 | "Idempotency runs only for `IIdempotentCommand`." | A future refactor widens `IdempotencyBehavior<TRequest,TResponse>`'s `where` clause to `ICommand<TResponse>` alone. | Fitness test that inspects `typeof(IdempotencyBehavior<,>).GetGenericArguments()[0].GetGenericParameterConstraints()` and asserts the interface list contains both `ICommand<>` and `IIdempotentCommand`. |
| E4 | "Pipeline order is Validation → … → DomainEventDispatch." | Re-ordering `AddOpenBehavior` calls in `DependencyInjection.cs`. | **Already covered** by `BehaviorOrderingFitnessTests`. ✅ |
| E5 | "`new Random()` is forbidden in tests." | `var r = new Random();` in `CreateOrderValidator` fuzz test. | Roslyn analyzer `DSR0011`: flag `new Random()` with no seed argument in any file matching `**/tests/**/*.cs`. |
| E6 | "No `Newtonsoft.Json`." | Consumer adds `using Newtonsoft.Json;` in a command. | Roslyn analyzer `DSR0012`: forbid `using Newtonsoft.Json` anywhere in the framework. (CI: `grep -rn "Newtonsoft" src/`.) |
| E7 | "No public setter on domain state." | `public class Order { public string Status { get; set; } }` added later. | Roslyn analyzer `DSR0014`: if a type is inside `*.Domain` namespace, flag any public setter. |
| E8 | "Dead code (e.g. `ICurrentUserService`) is not allowed to rot for multiple releases." | `ICurrentUserService.cs` currently orphaned — no consumer, no producer. | CI job that enumerates types with zero references across the solution and fails the PR. `roslynator` supports this. |
| E9 | "Handlers for `MessageEnvelope<X>` implement `IIntegrationEventHandler<X>`, never raw `IRequestHandler`." | `public class Foo : IRequestHandler<MessageEnvelope<OrderPlaced>, Result<MessageDispatchResult>> { ... }` | Roslyn analyzer `DSR0016`: flag `IRequestHandler<MessageEnvelope<T>, ...>` that does not additionally inherit `IIntegrationEventHandler<T>`. |
| E10 | "`IDomainEventDispatcher` writes only to `IOutboxWriter`." | A custom impl calls `Kafka.ProduceAsync`. | Roslyn analyzer `DSR0017`: symbol-flow from `IDomainEventDispatcher.DispatchAsync` must not transitively touch anything outside `IOutboxWriter`. Practically: flag any type implementing `IDomainEventDispatcher` whose method bodies reference types not in `Persistence.Abstractions` / `Domain`. |
| E11 | "`ResultFactory` reflection path must be AOT-safe." | Current `FactoryCache<TResponse>.BuildFactory()` violates `IL2090`. | Annotate with `[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)]` or switch to a source generator. |

---

## 3. CRITICAL ISSUES (BLOCKERS)

These MUST be fixed before any deployment, test run, or CI pipeline will pass.

### B-1 — `ResultFactory` does not compile

**Files:** `src/Dsr.Architecture.Application/Results/ResultFactory.cs` lines 29-35, 62-68.

**Cause 1 (CS1061):** Reads `source.SuccessMessage` and `source.CorrelationId` from a parameter of type `IResult`. These members are declared on `Result<T>` but NOT on the `IResult` interface (`src/Dsr.Architecture.Result/IResult.cs`), which only exposes `Status`, `ErrorMessages`, `Errors`, `Location`, `ValueType`, `IsSuccess`, `GetValue()`.

**Cause 2 (CS0272):** Object initializer `new CarrierResult(status) { ErrorMessages = …, Errors = …, SuccessMessage = …, CorrelationId = … }` is invoked from `ResultFactory`'s outer scope, which is not a class derived from `Result<T>`. All four setters are `protected set` on `Result<T>` — legal only from within a derived type's own method body.

**Minimum fix:**

- Extend `IResult` with `string SuccessMessage { get; }` and `string CorrelationId { get; }` (public-surface change — T3 per CLAUDE.md, requires ack). OR
- Add `internal` setters / an internal "copy-from-IResult" ctor / an internal `CopyAudit(IResult)` method on `Result<T>` and let `CarrierResult` populate via that path.

Either path is additive. The current code is non-additive + non-compiling — worst of both worlds.

### B-2 — `System.Diagnostics.DiagnosticSource` package kills restore

**File:** `src/Dsr.Architecture.Application/Dsr.Architecture.Application.csproj`.

On net10.0, `System.Diagnostics.DiagnosticSource` is already part of the shared framework. NuGet emits `NU1510`. With `TreatWarningsAsErrors=true` (line 7 of the csproj), restore fails, and so no other project that transitively references Application can build.

**Minimum fix:** remove that single `<PackageReference Include="System.Diagnostics.DiagnosticSource" … />` line.

### B-3 — Analyzer-as-error storm

**Files:** every `.cs` touched in STEPs 2–17.

46 CA/IL warnings promoted to errors by `TreatWarningsAsErrors=true`. These are legitimate warnings — `CA1848` (LoggerMessage), `CA1873` (defer expensive arg eval), `IL2026` / `IL2090` (trim-unsafe), `CA2263` (generic overloads), `CA1711` / `CA1716` (naming), `CA1805` (redundant init). Two paths:

- Option A (preferred): fix the code. `LoggerMessage` source-gen for all `LogXxx`; annotate or replace the `ResultFactory` reflection; rename `IIntegrationEventHandler<>` to `IIntegrationEventConsumer<>`; drop `= false` initializer on `PayloadLogging`.
- Option B (short-term): set `<NoWarn>` for specific codes in the csproj. **Do not** disable `TreatWarningsAsErrors` globally — that erases the whole contract.

---

## 4. HIGH-RISK ISSUES (not blockers, dangerous at scale)

### H-1 — `IdempotencyBehavior` double-dispose

See §2.4.1. `reservation.DisposeAsync()` runs twice per in-flight-contention retry. Works by convention, not by contract.

**Fix:** null the local after dispose: `await reservation.DisposeAsync(); reservation = null;` in the catch, before `continue`. Guarantees the finally becomes a no-op. This also lets `IIdempotencyReservation` drop the "dispose must be idempotent" hidden rule.

### H-2 — `TransactionBehavior.response = default!` returns null to MediatR

See §2.4.2. Any future exception path that bypasses the `response = await next(...)` assignment before `TransactionRollbackSignal` is thrown will return `null`.

**Fix:** restructure so `TransactionRollbackSignal` carries the response value, or convert to a Result-based fast-path without throwing.

### H-3 — `IDomainEventDispatcher` "outbox-only" is unenforceable at contract level

See §2.4.3. Motivating fix of the entire refactor, unenforced.

**Fix:** Roslyn analyzer `DSR0017` (see E10) + contract-level test `IDomainEventDispatcher_impls_reference_only_Outbox_types` that uses reflection to walk the closed type graph of each registered `IDomainEventDispatcher` and asserts membership rules.

### H-4 — Correlation read side is wired to nothing

See §2.6. `ICorrelationContext.CorrelationId` is set by `MediatorConsumerDispatcher` but not consumed anywhere in the framework. First time an SRE tries to trace a cross-service request, the chain breaks at the Application boundary.

**Fix:** inject `ICorrelationContext` into `LoggingBehavior` (already partly there via `IRequestSanitizer` — same DI scope), set `activity?.SetTag("correlation.id", ctx.CorrelationId)` and include `{CorrelationId}` in every `LogInformation` template.

### H-5 — `ValidationBehavior` per-request array allocation

See §2.8. `[.. validators]` allocates every construction because MediatR 14 constructs pipeline behaviors per-request.

**Fix:** register a factory that pre-materializes `IValidator<TRequest>[]` as a singleton and injects the array directly.

### H-6 — `ExceptionHandlingBehavior` logs `ex` with potential PII

See §2.7. `logger.LogError(ex, ...)` attaches full exception details including message + stacktrace. A `DomainException` constructed from user input leaks that input to logs.

**Fix:** either route the exception message through `IRequestSanitizer.Redact` before logging, or ban constructing `DomainException` from raw user input (enforced via analyzer).

---

## 5. ENFORCEMENT PLAN

### 5.1 Roslyn analyzers to create

| ID | Rule | Severity | Source |
|----|------|----------|--------|
| DSR0003 | No `(TResponse)(object)` or equivalent casts outside `ResultFactory`. | Error | §2.9 E1 |
| DSR0005 | `IEventPublisher` usage forbidden inside `IPipelineBehavior<,>` implementers and `IDomainEventDispatcher` implementers. | Error | §2.9 E2 |
| DSR0007 | `IDomainEventDispatcher` implementations must reference only `IOutboxWriter` + `Domain` + BCL. | Error | §2.9 E10 |
| DSR0011 | `new Random()` without seed in `**/tests/**`. | Error | §2.9 E5 |
| DSR0012 | `using Newtonsoft.Json` banned framework-wide. | Error | §2.9 E6 |
| DSR0014 | No public setter on types in `*.Domain` namespace. | Error | §2.9 E7 |
| DSR0016 | `IRequestHandler<MessageEnvelope<T>, Result<MessageDispatchResult>>` must also implement `IIntegrationEventHandler<T>`. | Warning | §2.9 E9 |

Implementation note: all analyzers should live in a dedicated `Dsr.Architecture.Analyzers` project, packaged via `PackageReference`/`Analyzer`. Reference the Roslyn SDK `Microsoft.CodeAnalysis.CSharp` 4.x.

### 5.2 Tests to add

1. `Tests/Pipeline/BehaviorConstraintFitnessTests.cs` — asserts the `where` clauses on every behavior's `TRequest` parameter (reflection against `GetGenericParameterConstraints`).
2. `Tests/Runtime/IdempotencyDoubleDisposeTests.cs` — substitute an `IIdempotencyReservation` that counts DisposeAsync invocations, assert `== 1` on in-flight-conflict retry.
3. `Tests/Runtime/TransactionRollbackTests.cs` — handler throws `TransactionRollbackSignal`-like scenarios before/after assignment; assert `response` is never `default(TResponse)` when returned.
4. `Tests/Runtime/OutboxOnlyDispatcherTests.cs` — register a `IDomainEventDispatcher` that calls `IEventPublisher.PublishAsync` inside a transaction; assert that the analyzer catches it at build time (or at minimum, that a runtime guard throws).
5. `Tests/Runtime/CorrelationPropagationTests.cs` — end-to-end test: set `ICorrelationContextInitializer.Set("abc")`, send a command, assert the log output contains `abc`.
6. `Tests/Security/LogsDoNotLeakPayloadsByDefaultTests.cs` — assert `PayloadLogging = false` causes only `typeof(TRequest).Name` to be logged, even if the request has `[Sensitive]` attributes.

### 5.3 CI checks to enforce

- `dotnet build --no-incremental --warnaserror` gate. No `TreatWarningsAsErrors=false` carve-outs.
- `dotnet list package --deprecated --vulnerable --include-transitive` — fail on any match.
- `dotnet format --verify-no-changes` — nothing lands with formatting drift.
- `grep -rn "dynamic" src/` with an allowlist — any new match fails the PR.
- Package-reference audit: disallow adding `Newtonsoft.Json`, `Moq` (if mandated by CLAUDE.md), `System.Diagnostics.DiagnosticSource` (redundant on net10.0+), etc.
- Solution-level reference: `dotnet sln src/Dsr.Architecture.sln list` must include every `.csproj` in `src/` and `tests/`. The current state is missing `Dsr.Architecture.Application.Tests.csproj` — see §2.1.
- Analyzer gate: `Dsr.Architecture.Analyzers` must be referenced by every project whose output is a public package.

---

## 6. FINAL VERDICT

**REJECTED.**

The V3 Application refactor has the right architectural bones — single pipeline, ordered behaviors, typed CQRS gates, outbox-only contract, atomic idempotency contract, transport-free error taxonomy — but the **implementation does not build**. `ResultFactory`, the single allocation-disciplined converter that every behavior depends on, references `IResult` members that do not exist and assigns to protected setters from outside their access scope. A maintainer handed this branch cannot run `dotnet build` to verify their own changes.

Beyond compilation, the enforcement surface is thin: the five hard-won V3 invariants (outbox-only dispatch, widening-cast discipline, idempotency/transaction/dispatch gating on `ICommand`, pipeline order, no event-publisher in transaction) are enforced by zero analyzers, one partial fitness test, and a lot of prose. The first maintainer who reads less carefully than the plan's author erases the property we spent this whole refactor paying for.

### Conditions for re-review

1. All B-1, B-2, B-3 blockers resolved. `dotnet build Dsr.Architecture.sln` returns exit 0 with `TreatWarningsAsErrors=true` intact, and every project in the solution is listed in `Dsr.Architecture.sln`.
2. At minimum analyzers `DSR0003`, `DSR0005`, `DSR0007` shipped as a project reference, with tests demonstrating they reject the exact violation example listed in §2.9.
3. Idempotency double-dispose (H-1) fixed OR `IIdempotencyReservation` contract amended with an explicit "dispose is idempotent" guarantee encoded as an invariant test.
4. Transaction `default!` null-return risk (H-2) eliminated.
5. Correlation propagation (H-4) wired through `LoggingBehavior` at minimum.

Until those five conditions are met, this refactor is a liability to ship, not an improvement over V2.

---

*Audit conducted against repository state immediately after `ExecutionPlan3.1.md` completion. Build evidence captured in `tool-results/bk2iovdzi.txt`. No code was modified by this audit except a transient `<PackageReference>` toggle required to surface secondary errors behind the blocking NU1510; the csproj was restored to its as-executed state before this report was written.*
