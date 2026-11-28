# `Dsr.Architecture.Application` — Deep Architectural Review

> **Scope:** `src/Dsr.Architecture.Application` (v1.0.6, net10.0).
> **Reviewer role:** Principal Architect on duty (per `CLAUDE.md`).
> **Decision tier:** Findings span T1 (internal refactor) through T4 (cardinal-rule
> violation). Highest-severity issues listed first.
> **Style:** Brutally honest, concrete, and enterprise-grade. No generics, no filler.

---

## 1. Executive Summary

### Overall Quality Score: **4.5 / 10**

This is a *structurally plausible* Application layer — it has the right folders
(`UseCases/`, `Behaviors/`, `Abstractions/`, `Policies/`, `Settings/`) and the
right ceremony (MediatR pipeline, FluentValidation, Unit of Work integration).
But beneath the surface it contains **cardinal-rule violations**, multiple
unsafe runtime casts, a broken idempotency contract, and significant gaps for
the upcoming EDA/Kafka integration. It is below the bar for a shared framework
consumed by multiple production systems.

### Top 5 Strengths

1. **Clean project dependencies.** Only references `Domain`,
   `Persistence.Abstractions`, `FluentValidation`, `MediatR`, and
   `Logging.Abstractions`. No EF, Mongo, or Dapper leakage. Section C Rule 2
   holds.
2. **Explicit CQRS markers** via `ICommand<T>` / `IQuery<T>` / `IIdempotentCommand`.
   The segregation enables selective pipeline behaviors (transaction only on
   commands).
3. **Pipeline is configurable** through `ApplicationPipelineOptions`. Consumers
   can opt-out of individual cross-cutting concerns without forking.
4. **Centralized `IErrorPolicy`** isolates the error-to-HTTP mapping into a
   single, replaceable seam (`services.TryAddSingleton<IErrorPolicy, DefaultErrorPolicy>()`).
5. **Uses `ConfigureAwait(false)`** consistently in behaviors. Section G
   observed.

### Top 5 Critical Issues

1. **🔴 CARDINAL RULE VIOLATION (Section F #1): `dynamic` is in the public API.**
   `IUseCase<TResponse>.Request` and `UseCase<TResponse>.Request` expose
   `dynamic? Request`. This is *forbidden* by `CLAUDE.md` §F.1 and is also a
   generic-safety disaster: it defeats type-checking, breaks AOT, breaks
   Native AOT readiness, and produces runtime-binder dependencies. **T4.**
2. **🔴 Unsafe `(TResponse)(object)result` casts propagate through the entire pipeline.**
   `ValidationBehavior`, `AuthorizationBehavior`, `ExceptionHandlingBehavior`,
   `IdempotencyBehavior`, `TransactionBehavior` all do
   `return (TResponse)(object)Result.Result.Invalid(...)` or
   `(TResponse)existing`. For any `TResponse = Result<T>`, this is an
   `InvalidCastException` waiting to happen at runtime. The pattern escapes
   static type checking entirely.
3. **🔴 `IdempotencyBehavior` does NOT provide idempotency.** It reads then
   writes (check-then-act, classic TOCTOU). Two concurrent duplicate commands
   with the same key both find `existing == null`, both execute the handler,
   both persist side-effects, then race to `SaveAsync`. In addition, store
   writes occur *after* `TransactionBehavior` commits, so a persisted command
   with a lost idempotency record will run twice on retry. Silent at-least-twice
   execution for operations the consumer believes are exactly-once.
4. **🔴 No EDA integration surface exists.** The Application layer has no
   `IDomainEventDispatcher`, no outbox integration, no mechanism to publish
   domain events raised by aggregates after a successful command. The
   `Dsr.Architecture.Infrastructure.EDA.Abstractions` project exists as a
   sibling but is invisible to Application. The upcoming Kafka/EDA work has
   no seam to plug into.
5. **🔴 `TransactionBehavior` is not transactional.** It calls
   `SaveChangesAsync` only. It never begins a transaction, never distinguishes
   inner/outer scopes, never enlists idempotency store writes, and never
   rolls back on domain events failing to dispatch. On MongoDB (no implicit
   cross-collection atomicity) this is particularly unsafe and is exactly
   the known debt item "MongoDB SaveChangesAsync semantic mismatch"
   (Section J Known Debt).

---

## 2. Architectural Findings

### 2.1 Structure

| Folder              | Purpose                            | Assessment                                                |
|---------------------|------------------------------------|-----------------------------------------------------------|
| `UseCases/`         | CQRS markers + abstract base class | ✅ Separation OK. ❌ Abstract base classes in public surface (E.2 violation). |
| `Behaviors/`        | MediatR pipeline behaviors         | ✅ Each behavior single-responsibility. ❌ Duplicated timing logic across Logging + Metrics. ❌ Extension class (`FluentValidationResultExtension.cs`) misfiled here — belongs in an `Extensions/` or `Validation/` folder, and its file name is singular while the class is plural (`FluentValidationResultExtensions`). |
| `Abstractions/`     | Host-supplied contracts            | ⚠️ Mixed responsibilities — user context, time, metrics, authorizer, cache, idempotency, correlation. Some should live in dedicated sub-namespaces or per-concern abstraction packages. |
| `Policies/`         | Error policy implementation        | ⚠️ Single implementation. Folder is overkill for one type. Would be fine as `ErrorHandling/` alongside the abstraction. |
| `Settings/`         | Pipeline toggle options            | ✅ POCO options class. |
| `DependencyInjection.cs` (root) | Composition root extension | ✅ Standard. ⚠️ No `AddMediatRFromAssemblies(...)` overload for consumer assemblies — consumers can only register handlers via their own MediatR calls (see §5). |

**Naming convention compliance** (Section G): mostly good. Interface prefixing
`I` is consistent. Async suffix is consistent. `FluentValidationResultExtension`
(singular) is an inconsistency.

**Namespace style:** `FluentValidationResultExtensions.cs` uses the *block*
namespace form; every other file uses file-scoped. Section G breach.

### 2.2 DDD Compliance

| Expectation                                      | Status | Notes |
|--------------------------------------------------|--------|-------|
| No business logic in Application layer           | ⚠️ N/A | The layer is thin (only cross-cutting behaviors); no handlers live here. But the *framework* must not encourage logic-in-handler patterns — the `UseCase<TRequest, TResponse>` base class invites consumers to put logic in use cases rather than domain services. |
| Aggregates are persistence unit                  | ✅     | `TransactionBehavior` only talks to `IUnitOfWork`. |
| No domain leakage                                 | ⚠️     | `IErrorPolicy.HandleDomainException(DomainException)` depends on `Dsr.Architecture.Domain.Exceptions.DomainException` — appropriate. `FluentValidationResultExtensions` depends on FluentValidation types in Application — appropriate. No Domain leakage *out* of the layer. |
| Domain event publication after commit             | 🔴     | **Missing.** No dispatcher, no outbox binding, no hook. Aggregates raising events have nowhere to land. |
| `ValidationCollector` / `Validator.Against` usage | N/A    | Validation here is *request* validation (FluentValidation), which is Application-appropriate and orthogonal to domain invariant validation (Section E.4). |

### 2.3 CQRS Implementation

- `ICommand` and `IQuery` are present as **marker interfaces**, both
  extending `IUseCase<TResponse>`. Correct CQRS segregation at the type level.
- `TransactionBehavior` is constrained to `TRequest : ICommand<TResponse>` —
  queries will not commit a UoW. ✅
- `IdempotencyBehavior` is constrained to `TRequest : ICommand<TResponse>,
  IIdempotentCommand` — queries cannot declare idempotency (correct; queries
  are idempotent by nature). ✅
- **Missing:** No `IQuery` enforcement that the handler does not mutate. The
  framework cannot statically prevent a query handler from calling
  `SaveChangesAsync` directly. That is a Section E.5 enforcement gap (delegated
  to the `persistence/*` + `governance/*` skills, not Application's job, but
  the *naming* should still make the intent un-missable — e.g. `IReadOnlyQuery`).
- **Missing:** no `INotification`/domain-event seam. Domain events raised
  during a command are silently dropped unless the consumer wires something
  themselves.

### 2.4 Layer Boundaries

- ✅ No EF / Mongo / Dapper / Redis types present.
- ✅ `Domain` + `Persistence.Abstractions` + `Result` are the only internal
  deps.
- ❌ **Transport concern leakage:** `IErrorPolicy.ErrorPolicyDecision`
  carries `int HttpStatusCode`. HTTP is a transport concept belonging to the
  API/host layer. The Application layer should expose a semantic result
  category (`ErrorCategory.NotFound`, `ErrorCategory.Transient`, etc.) and
  let the host map to HTTP/gRPC/AMQP status codes. This is a classic
  anti-pattern: the Application layer now dictates HTTP semantics to every
  consumer, including message-based consumers (EDA workers) that have no
  HTTP notion.
- ❌ **Duplication of `TimeProvider`:** `ITimeProviderService` re-invents
  `System.TimeProvider` (BCL, shipped in .NET 8+). Since the target is
  net10.0, prefer BCL `TimeProvider` directly. Custom abstractions increase
  surface area for no benefit (§H removal bias violated at design time).

### 2.5 Integration

- **Domain:** Only through `DomainException` in `IErrorPolicy`. Weak
  coupling. ✅
- **Persistence.Abstractions:** Only through `IUnitOfWork`. ✅ But see
  §4 for atomicity limitations.
- **EDA:** 🔴 **No integration.** See §5.
- **Caching:** `ICacheService` is declared but not consumed anywhere inside
  Application. It exists for consumers. Why is it in the framework's
  Application layer rather than in `Infrastructure.Caching`'s abstractions?
  Duplicates/overlaps with the caching project's own abstractions — smells
  like dead or misplaced code.

---

## 3. Code-Level Issues

Each item lists file, symbol, and reason.

### 3.1 🔴 `dynamic` in public API — **T4 / Cardinal Rule**

- **Files:** `UseCases/IUseCase.cs:16`, `UseCases/UseCase.cs:19`,
  `UseCases/UseCase.cs:42`, `UseCases/Command.cs:38`, `UseCases/Query.cs:38`.
- **Symbol:** `dynamic? Request { get; set; }`.
- **Why problematic:**
  - Violates `CLAUDE.md` §F.1: "No `dynamic` in new signatures."
  - Requires `Microsoft.CSharp` reference for binders at runtime; silently
    breaks AOT/Native-AOT/trimming scenarios.
  - Defeats compile-time type checking of use case payloads.
  - Creates a "two `Request` properties" diamond (base `dynamic`, derived
    `TRequest`) that relies on `new` shadowing and a narrowing cast
    `(TRequest?)base.Request`. Cast will throw at runtime if someone sets
    `base.Request = notATRequest`.
  - The claimed rationale ("runtime flexibility") is **unjustified**:
    `IUseCase<TRequest, TResponse>` already carries the typed `Request`.
    The non-generic `IUseCase<TResponse>` base does not need a `Request`
    member at all.

### 3.2 🔴 Unsafe pipeline casts

- **Files:**
  - `Behaviors/ValidationBehavior.cs:60` — `(TResponse)(object)Result.Result.Invalid(errors)`.
  - `Behaviors/AuthorizationBehavior.cs:48` — `(TResponse)(object)result`.
  - `Behaviors/ExceptionHandlingBehavior.cs:71,94` — `(TResponse)(object)decision.Result`.
  - `Behaviors/IdempotencyBehavior.cs:54` — `(TResponse)existing`.
  - `Behaviors/TransactionBehavior.cs:45` — `(TResponse)(object)Result.Result.CriticalError(...)`.
- **Why problematic:** `TResponse` may be `Result<Customer>`. Returning
  `Result.Result` (non-generic) boxed and cast to `Result<Customer>` is an
  `InvalidCastException`. The pipeline appears to work in tests only because
  those tests likely use `Result` (non-generic) responses. The first
  `Result<T>` use case that hits a validation error will throw *a
  different exception* than validation intended.
- **Correct pattern:** The `IResult` hierarchy needs a covariant return
  contract or a factory method on `Result<T>.FromFailure(IResult)` so
  `TResponse` can be constructed safely. Alternatively, constrain
  behaviors to `where TResponse : Result.Result` if the framework truly
  never uses `Result<T>` — but then **the framework does not support
  queries returning typed data**, which is a much larger design failure.

### 3.3 🔴 Idempotency TOCTOU + ordering bugs

- **File:** `Behaviors/IdempotencyBehavior.cs`.
- **Bug 1 — race:** `GetAsync` → if null → `next()` → `SaveAsync`. Two
  concurrent duplicates both see null, both run the handler, both persist.
  No atomic reserve-slot primitive (e.g. `TryReserveAsync(key)` returning
  `false` on duplicate, or `SaveAsync` with `ifNotExists` semantics).
- **Bug 2 — ordering:** `IdempotencyBehavior` sits *outside*
  `TransactionBehavior` (see DI order: Idempotency → Transaction → Handler).
  So the sequence is:
  1. IdempotencyBehavior reads.
  2. TransactionBehavior → Handler → SaveChangesAsync (commits).
  3. IdempotencyBehavior saves idempotency record **in a separate
     transaction**.
  If step 3 crashes, step 2 is committed but no idempotency record exists.
  Retry → handler runs again → double-persist.
- **Bug 3 — cast:** `(TResponse)existing` where `existing` is `IResult`.
  Same problem as §3.2.
- **Bug 4 — silent failure:** `SaveAsync` failure is logged as Error but
  does not propagate. Caller believes the command is idempotent; subsequent
  replays will re-execute.
- **Bug 5 — no TTL / expiration in contract.** `IIdempotencyStore.SaveAsync`
  takes no TTL parameter. Every idempotency record lives forever unless
  the implementation has an implicit policy. Not declared in the contract.

### 3.4 🔴 `TransactionBehavior` is not transactional

- **File:** `Behaviors/TransactionBehavior.cs`.
- **Bug 1:** Relies solely on `SaveChangesAsync` atomicity. For EF Core
  single-`DbContext` operations this is implicit-transactional. For MongoDB,
  `SaveChangesAsync` is not guaranteed to be cross-collection atomic and
  depends on whether the provider uses multi-document transactions (requires
  replica set). This is the exact debt item listed in Section J's "MongoDB
  `SaveChangesAsync` semantic mismatch."
- **Bug 2:** Does not rollback on failure — exception is caught and
  translated to `CriticalError`, but `DbContext` state is **not discarded**.
  A subsequent use case on the same scoped context will attempt to
  re-commit the same tracked changes.
- **Bug 3:** Does not coordinate outbox writes. Domain events produced in
  the same transaction as the aggregate change must be committed atomically
  with the aggregate. There is no seam to attach that.
- **Bug 4:** Collapses typed persistence exceptions (e.g.,
  `DbUpdateConcurrencyException`) into a single-message `CriticalError`.
  Optimistic-concurrency is indistinguishable from out-of-memory.

### 3.5 ⚠️ `LoggingBehavior` logs full payloads — PII risk

- **File:** `Behaviors/LoggingBehavior.cs:39-40, 50, 56`.
- `_logger.LogInformation("Handling {RequestName} {@Request}", ...)` and
  `{@Response}` serialize the entire request/response. At a *framework*
  level, this is unsafe by default: consumers of this library may have
  PII (PAN, PII, secrets, tokens) flow through commands. A framework that
  logs full requests by default externalizes a compliance problem to every
  downstream team.
- Should support a redaction contract (`[Sensitive]` attribute, or an
  `IRequestSanitizer` seam) and default to *no* payload logging.

### 3.6 ⚠️ `ExceptionHandlingBehavior` swallows `OperationCanceledException`

- **File:** `Behaviors/ExceptionHandlingBehavior.cs:73`.
- The catch-all `catch (Exception ex)` wraps `OperationCanceledException`.
  `DefaultErrorPolicy.HandleException` does classify it as transient — but
  the behavior still logs it and converts it to a `ServiceUnavailable`
  result. In canonical .NET patterns, `OperationCanceledException` where
  `ct.IsCancellationRequested` should propagate (it's cooperative
  cancellation, not a failure). Silently eating it hides client disconnects
  and shifts behavior in a surprising direction.

### 3.7 ⚠️ `IErrorPolicy` carries HTTP status

- **File:** `Abstractions/IErrorPolicy.cs:49-54`.
- As noted in §2.4, this is transport leakage. Additionally, the pipeline
  *itself* never uses `HttpStatusCode` — only the host/API does. The
  Application layer carries the weight of an HTTP concept it does not
  consume.

### 3.8 ⚠️ `IUseCase<TResponse>.Request` setter on interface

- **File:** `UseCases/IUseCase.cs:16`.
- Combined with `dynamic` this means use-case instances are mutable and
  can be mutated after construction by the MediatR pipeline. Behaviors do
  not in practice, but the surface *allows* it. Mutable request objects
  are a subtle anti-pattern in CQRS — the command should be immutable once
  dispatched.

### 3.9 ⚠️ `ICorrelationContext.CorrelationId` has a setter

- **File:** `Abstractions/ICorrelationContext.cs:13`.
- The *consumer* should not be able to mutate the correlation ID mid-request.
  Setter belongs on a concrete implementation or a dedicated
  `ICorrelationContextInitializer` used once by middleware. Leaving a
  setter on the read-side interface invites mutation bugs and breaks
  distributed-trace correlation.

### 3.10 ⚠️ Duplication and dead code

- **`ITimeProviderService`** duplicates `System.TimeProvider` (BCL). Remove.
- **`ICacheService`** is declared but never used inside Application. Why
  is it here? Overlaps with `Infrastructure.Caching`. Candidate for
  removal or move.
- **`Command<TRequest, TResponse>` / `Query<TRequest, TResponse>`
  redundantly override `Request`** that is already defined on
  `UseCase<TRequest, TResponse>`. Dead code.
- **`Command<TResponse>` / `Query<TResponse>`** add nothing over
  `UseCase<TResponse>` + `ICommand<TResponse>` / `IQuery<TResponse>` markers.
  Three abstract base classes where zero are needed (E.2 violation — "No
  abstract base classes in abstraction packages").

### 3.11 ⚠️ Non-structured logging in `ValidationBehavior`

- **File:** `Behaviors/ValidationBehavior.cs:59`.
- `_logger.LogError($"Validation for {typeof(TRequest).Name} with errors: ...")`
  uses string interpolation. Non-structured, unsearchable in log aggregators,
  and bypasses the log message template cache. Every other behavior uses
  structured logging — this one is inconsistent.

### 3.12 ⚠️ `MetricsBehavior` + `LoggingBehavior` duplicate timing

- Each behavior creates its own `Stopwatch`. For every command, two
  stopwatches run. A single `Activity` (OpenTelemetry) or a shared
  pipeline-level stopwatch would be cheaper and tie all observability
  signals to one span. Should be one `ActivitySource` at the Application
  level.

### 3.13 ⚠️ `IUnitOfWork : IDisposable`

- **File:** `Dsr.Architecture.Persistence.Abstractions/IUnitOfWork.cs:11`.
- (Out of scope for Application, but directly consumed by
  `TransactionBehavior`.) Scoped lifetime services should not typically
  implement `IDisposable` — the DI container does that. `Dispose` on
  `IUnitOfWork` invites consumers to `using` it and inadvertently break
  the per-request scope. Replace with `IAsyncDisposable` on the
  implementation only, or remove.

---

## 4. Performance Risks

1. **`ValidationBehavior` creates a `ValidationContext<TRequest>` and a
   `Task.WhenAll` even when zero validators apply.** Cheap, but cumulative
   across a high-RPS pipeline. The `Any()` guard at line 44 handles this
   correctly — but then `ToList()` on the authorizers/metrics enumerables
   (in `AuthorizationBehavior.cs:22` and `MetricsBehavior.cs:23`) is
   executed *per behavior construction*. Since MediatR resolves pipeline
   behaviors per request (scoped), this allocates a `List<>` per request
   per behavior. Should be cached via factory or closed-over enumerable
   snapshot per DI registration.
2. **Full object graph serialization in `LoggingBehavior`** with `@` destructuring
   is expensive under load and with large DTOs. Measure.
3. **Double stopwatching** in `LoggingBehavior` + `MetricsBehavior`.
4. **No compiled-query integration.** The Application layer does not expose a
   `ICompiledQuery` or equivalent seam. Consumer handlers calling
   `IReadRepository.QueryAsync(spec)` will always go through LINQ translation.
   Section §C Rule 4 parity and Section E.6 specification-pattern infrastructure
   exists in `Domain.Specifications`, but Application offers no support to
   cache compiled specs. *Advisory only* — this is an Application-layer
   opportunity, not a defect.
5. **`IEnumerable<IValidator<TRequest>>` consumed twice in ValidationBehavior**
   — `Any()` then `Select(...).ToArray` via `Task.WhenAll`. If the DI
   container returns a lazy enumerable, the second enumeration re-resolves.
   In practice MS.DI returns arrays, so this is a latent issue; switch to
   `_validators.Length == 0` after snapshotting.
6. **Boxing in `(TResponse)(object)...`** allocates on every validation/auth/
   error path.

---

## 5. Integration Gaps

### 5.1 With `Domain`

- ✅ Only `DomainException` is referenced.
- 🔴 **No domain-event dispatch.** Any aggregate that raises events
  (`AggregateRoot<TId>` — known debt item, mandatory base per Section J) has
  no framework-managed path for those events to reach subscribers or an
  outbox. This is the single biggest gap.
- ⚠️ No domain-service resolution helper. Use cases needing a domain service
  must inject it directly — fine, but no pattern is documented, so consumers
  will invent three.

### 5.2 With `Persistence.Abstractions`

- ✅ Uses `IUnitOfWork`.
- 🔴 `IUnitOfWork` has no `BeginTransactionAsync` / `CommitAsync` /
  `RollbackAsync`. `TransactionBehavior` cannot implement true ACID semantics.
  Needs `ITransactionalUnitOfWork` (file already exists in
  `Persistence.Abstractions` — but is *not* used by `TransactionBehavior`).
  **Why is the abstraction available but not consumed?**
- ⚠️ No repository-level hooks. Application layer cannot participate in a
  repository's post-commit callback chain.

### 5.3 With future EDA / Kafka

- 🔴 **No `IDomainEventDispatcher`.**
- 🔴 **No outbox integration.** The project
  `Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework` exists, but
  there is no Application-level contract it binds to.
- 🔴 **No `IIntegrationEvent` or publish seam.** Commands that should emit
  integration events (e.g., `OrderPlaced`) have no framework-blessed path.
- 🔴 **No inbox/message-consumer use case pattern.** The Application layer
  assumes synchronous request/response via MediatR. For inbound Kafka
  messages, consumers will need to hand-wire a parallel pipeline — or, worse,
  bypass the Application layer entirely (losing validation, authorization,
  logging, metrics).
- 🔴 **`ExceptionHandlingBehavior` → HTTP coupling** makes it unreusable in
  consumer workers. A Kafka consumer that "handles the same command"
  shouldn't care about HTTP 500.
- 🔴 **`IdempotencyBehavior` semantics are wrong for EDA.** Kafka guarantees
  at-least-once delivery, so idempotency is a *requirement*, not an opt-in.
  The current store abstraction is also too weak (no TTL, no atomic reserve,
  no partition-awareness).

---

## 6. Upgrade Opportunities

### 6.A High Impact / Low Effort

| # | Change | Effort | Impact |
|---|--------|--------|--------|
| A1 | **Remove `dynamic`** from `IUseCase<TResponse>.Request` and `UseCase<TResponse>.Request`. Drop the non-generic `Request` entirely; keep only `IUseCase<TRequest, TResponse>.Request : TRequest?`. | S | Eliminates cardinal-rule violation; restores static typing; removes Microsoft.CSharp transitive dep. |
| A2 | **Delete `Command<T>` / `Query<T>` / `UseCase<T>` abstract bases.** Keep only the marker interfaces (`ICommand`, `IQuery`). Consumers construct records. | S | Removes E.2 violation (abstract bases in abstraction); removes three abstract types from surface. |
| A3 | **Remove `ITimeProviderService`.** Use BCL `TimeProvider`. | S | -1 abstraction; zero loss. |
| A4 | **Replace `_validators.Any()` + string-interpolated log** with `if (_validators is ICollection { Count: 0 })` and structured log template. | S | Small perf win; consistency. |
| A5 | **Fix `FluentValidationResultExtensions.cs`:** rename file, file-scoped namespace. | S | Section G consistency. |
| A6 | **Move HTTP mapping out of `IErrorPolicy`.** Introduce `ErrorCategory` enum (Semantic: `NotFound`, `Invalid`, `Conflict`, `Unauthorized`, `Forbidden`, `Transient`, `Critical`). Let host translate to HTTP. | S-M | Removes transport leak; unblocks EDA reuse of the same policy. |
| A7 | **Don't swallow `OperationCanceledException`** in `ExceptionHandlingBehavior`. Rethrow when `ct.IsCancellationRequested`. | S | Restores canonical cancellation semantics. |

### 6.B High Impact / High Effort

| # | Change | Effort | Impact |
|---|--------|--------|--------|
| B1 | **Introduce `IDomainEventDispatcher`** + wire into `TransactionBehavior` after `SaveChangesAsync`. Semantics: raise in-process `INotification`s OR route to outbox, depending on `IEventChannel` policy. | M | Unblocks EDA integration; completes DDD story. |
| B2 | **Migrate `TransactionBehavior` to `ITransactionalUnitOfWork`** with explicit `BeginTransactionAsync` / `CommitAsync` / `RollbackAsync`. Enlist outbox writes within the same txn. | M | Fixes the "not-transactional" bug; enables outbox pattern. |
| B3 | **Redesign `IIdempotencyStore`** to support atomic reserve: `Task<IdempotencyReservation> TryBeginAsync(key, ct)` returning `{Owned: true}` or existing `IResult`. Store TTL in the contract. | M | Fixes TOCTOU; makes idempotency actually idempotent. |
| B4 | **Safe result construction:** introduce `IResultFactory<TResponse>` or `Result.ForResponse<TResponse>(IResult)` static. Remove every `(TResponse)(object)` cast in the pipeline. | M | Eliminates latent `InvalidCastException` for `Result<T>` consumers. |
| B5 | **Add a Kafka-consumer use case pattern:** `IMessageHandler<TMessage>` that reuses the same pipeline (Validation → Authorization → Logging → Metrics → Exception → Idempotency → Transaction → Handler), with transport-agnostic error classification. | L | Single cross-cutting pipeline for API + worker. |
| B6 | **Sanitization seam for logging:** `IRequestSanitizer` + `[Sensitive]` attribute. Default `LoggingBehavior` to log type names + correlation IDs only; payload logging opt-in. | M | Compliance posture improves across every consumer app. |

### 6.C Strategic / Long-term

1. **Eliminate all abstract classes from `UseCases/`.** Markers only.
   Consumers write records. The framework stops dictating object hierarchy.
2. **Replace MediatR** (paid-license, behavioral-coupled) with an internal
   `IDispatcher` using source-generated delegates. MediatR's v14 is the
   last fully-free version; v15 has licensing changes. The framework is
   already locked to MediatR 14.0.0 (`csproj`), which suggests awareness
   of the issue but no plan. Long-term this is a strategic liability.
3. **Generic specification-backed query pipeline:** adopt a
   `IQueryHandler<TSpec, TResponse>` convention where the handler is
   generated from a specification, removing the need for hand-written
   query handlers for simple read paths.
4. **OpenTelemetry-native observability:** replace ad-hoc `Stopwatch` +
   `ILogger` with an `ActivitySource("Dsr.Architecture.Application")`
   started once per request; emit metrics via `Meter`.
5. **Remove `ICacheService` from Application** (move to
   `Infrastructure.Caching.Abstractions`). Application should not declare
   a caching contract unless Application itself consumes it.
6. **Cancellation token is implicit** on requests — consider a
   `ICancellableRequest` or carry the token through the request record so
   downstream behaviors don't all plumb it independently.

---

## 7. Refactoring Plan (Phased)

Each phase is a single PR, green build at the end, with clearly scoped
decision tiers.

### Phase 0 — Baseline, ApiCompat lock (T1)
- Establish `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt` for
  `Dsr.Architecture.Application`.
- Run `Microsoft.DotNet.ApiCompat` in CI. All subsequent phases gated on
  ApiCompat verdicts.

### Phase 1 — Hygiene + forbidden pattern removal (T1 mostly, T4 for `dynamic`)
- **A1:** Remove `dynamic` from `IUseCase<TResponse>`. Deprecate
  `UseCase<TResponse>` / `Command<TResponse>` / `Query<TResponse>` via
  `[Obsolete("V15: use marker interfaces", error: false)]` with removal
  version and `DEPRECATIONS.md` entry (Section C Rule 5).
- **A3:** Deprecate `ITimeProviderService`; add `TimeProvider`-based
  overloads. Plan removal.
- **A4 / A5:** Style fixes.
- **A7:** Fix `OperationCanceledException` propagation.
- Result: Cardinal-rule violation resolved. One minor bump.

### Phase 2 — Safe result construction (T2 → T3)
- **B4:** Introduce `Result.ForResponse<TResponse>(IResult)` factory.
- Replace every `(TResponse)(object)...` cast in the five behaviors.
- Add unit tests with `TResponse = Result<Customer>` proving success and
  failure paths don't throw `InvalidCastException`.
- Result: Entire pipeline is now `Result<T>`-safe.

### Phase 3 — Transport decoupling (T3)
- **A6:** Introduce `ErrorCategory`. Move HTTP mapping to a new
  `Dsr.Architecture.Api.ErrorHandling` or extension method in the host
  sample. `ErrorPolicyDecision.HttpStatusCode` obsoleted, then removed in
  a major bump.
- Result: EDA and worker consumers can reuse `IErrorPolicy` without
  carrying HTTP around.

### Phase 4 — Transactional correctness (T3)
- **B2:** `TransactionBehavior` switches to `ITransactionalUnitOfWork`
  (already exists). Explicit `Begin/Commit/Rollback`.
- Add MongoDB replica-set conformance tests (per §K.6, `testing/persistence`).
- Result: Closes "MongoDB SaveChangesAsync semantic mismatch" debt item.

### Phase 5 — Domain event dispatch (T3)
- **B1:** `IDomainEventDispatcher` abstraction in Application. Call after
  `CommitAsync` within the same transaction boundary (for outbox) or
  post-commit (for in-process only).
- Bind to `Infrastructure.EDA.Outbox.EntityFramework`.
- Result: Aggregates that raise events now reach subscribers. EDA path
  opens.

### Phase 6 — Idempotency redesign (T3)
- **B3:** New `IIdempotencyStore.TryBeginAsync(key, ct)` contract. Old
  `GetAsync`/`SaveAsync` obsoleted.
- TTL in contract.
- Replace `IdempotencyBehavior` to use `TryBegin` → handler → `Complete`.
- Ensure idempotency record write is enlisted in the same transaction as
  the aggregate write (Phase 4 dependency).
- Result: At-least-once becomes exactly-once for idempotent commands.

### Phase 7 — Unified EDA pipeline (T2 → T3)
- **B5:** `IMessageHandler<TMessage>` with a mirrored behavior pipeline for
  Kafka consumers. Or: extend MediatR `IRequest` to cover both. Decision
  depends on `Infrastructure.EDA.Abstractions` design.
- Result: API + worker share cross-cutting concerns.

### Phase 8 — Observability consolidation (T2)
- Single `ActivitySource` + `Meter`. Remove per-behavior `Stopwatch`.
- `IRequestSanitizer` for log redaction.
- Result: OTel-native; compliance-safe default logging.

### Phase 9 — Abstract base removal (T3, major bump)
- **A2:** Remove `Command<>` / `Query<>` / `UseCase<>` abstract bases.
  Breaking change, removal only at major-version boundary per Section E.3.
- Consumers migrate to records implementing `ICommand<>` / `IQuery<>`.

### Phase 10 — Cleanup (T1)
- Remove `ICacheService` from Application (moved or deleted).
- Remove `ITimeProviderService` (post-deprecation window).

---

## 8. Target Architecture (L2)

```
Dsr.Architecture.Application/
├── Abstractions/
│   ├── ICurrentUserService.cs           # Host-supplied user context
│   ├── ICorrelationContext.cs           # Read-only; setter moves to initializer
│   ├── IUseCaseAuthorizer.cs            # Per-request auth policy
│   ├── IUseCaseMetrics.cs               # OTel Meter wrapper
│   ├── IIdempotencyStore.cs             # TryBeginAsync semantics, TTL
│   ├── IDomainEventDispatcher.cs        # NEW — outbox/in-process bridge
│   ├── IRequestSanitizer.cs             # NEW — PII/secret redaction
│   └── IErrorPolicy.cs                  # Transport-free; ErrorCategory only
├── ErrorHandling/
│   ├── ErrorCategory.cs                 # Semantic only — no HTTP
│   ├── DefaultErrorPolicy.cs
│   └── ErrorPolicyDecision.cs
├── Behaviors/
│   ├── ValidationBehavior.cs
│   ├── AuthorizationBehavior.cs
│   ├── LoggingBehavior.cs               # Uses IRequestSanitizer
│   ├── MetricsBehavior.cs               # Uses shared ActivitySource
│   ├── ExceptionHandlingBehavior.cs     # Rethrows OCE
│   ├── IdempotencyBehavior.cs           # TryBegin semantics
│   ├── TransactionBehavior.cs           # ITransactionalUnitOfWork; dispatches events
│   └── DomainEventDispatchBehavior.cs   # NEW — separated concern
├── UseCases/
│   ├── IUseCase.cs                      # <TRequest, TResponse> only; no dynamic
│   ├── ICommand.cs
│   ├── IQuery.cs
│   └── IIdempotentCommand.cs
├── Messaging/                            # NEW — EDA integration
│   ├── IMessageHandler.cs
│   ├── IIntegrationEvent.cs
│   └── IInboxStore.cs
├── Validation/
│   └── FluentValidationResultExtensions.cs
├── Settings/
│   └── ApplicationPipelineOptions.cs
├── Telemetry/
│   └── ApplicationTelemetry.cs          # Single ActivitySource + Meter
└── DependencyInjection.cs
```

### Key patterns

1. **Markers, not bases.** All use cases are records implementing marker
   interfaces. Zero abstract classes in the public surface.
2. **Strictly typed results.** `TResponse : IResult` with
   `Result.ForResponse<T>` factory; no `(TResponse)(object)` casts.
3. **Transport-free error policy.** `ErrorCategory` enum is the lingua
   franca; API host maps to HTTP, worker host maps to DLQ/retry.
4. **Atomic idempotency** via `TryBeginAsync` returning a reservation.
5. **Transactional outbox.** `TransactionBehavior` + `DomainEventDispatchBehavior`
   cooperate via `ITransactionalUnitOfWork`.
6. **Sanitized observability.** `IRequestSanitizer` + OTel `ActivitySource`.

### Interaction flow (command with events, happy path)

```
Request → [Validation] → [Authorization] → [Logging begins span]
        → [Metrics timer] → [ExceptionHandling] → [Idempotency TryBegin]
        → [Transaction Begin] → Handler executes
        → aggregate.Raise(DomainEvent) → UoW.RegisterEvent(evt)
        → [Transaction Commit + outbox write atomic]
        → [DomainEventDispatch — in-process or async]
        → [Idempotency Complete]
        → [Logging span ends; Metrics records]
        → Response
```

### Interaction flow (Kafka consumer, same handler)

```
Kafka message → Deserialize → IMessageHandler<TMessage>
              → same pipeline (Validation → ... → Handler)
              → commit offset only after idempotency Complete
```

---

## 9. Red Flags (Critical)

1. 🔴 **`dynamic` in the public API** — cardinal-rule violation. Blocks
   AOT / trimming. Framework cannot claim modern .NET 10 readiness.
2. 🔴 **`(TResponse)(object)` casts** — latent `InvalidCastException` for
   every consumer using `Result<T>`. Will surface in production the first
   time a typed query has a validation or exception failure.
3. 🔴 **Broken idempotency** — TOCTOU race + separate-transaction save +
   no TTL. Consumers believe commands are exactly-once; they are not.
   This is a *trust break* with downstream teams.
4. 🔴 **Non-transactional `TransactionBehavior`** — relies on
   `SaveChangesAsync` only. Multi-provider parity (Section C Rule 4) is
   violated for MongoDB in practice. Does not enlist outbox writes.
5. 🔴 **No EDA seam** — the single most strategic blocker for the Kafka
   initiative. No dispatcher, no integration-event path, no consumer
   pipeline. The EDA project is already growing in a sibling directory;
   Application must define the contract or EDA will invent a parallel one.
6. 🔴 **HTTP coupling in `IErrorPolicy`** — breaks Application reuse in
   workers, grpc services, and Kafka consumers. Every future non-HTTP
   host must reimplement.
7. 🔴 **Full payload logging by default** — compliance (PCI/PII/GDPR)
   externalized to every consumer. At framework level this is a landmine.
8. 🟠 **Three unnecessary abstract base classes** (`UseCase<>`, `Command<>`,
   `Query<>`) violate §E.2 and entrench mandatory inheritance — same
   anti-pattern as the `AggregateRoot<TId>` adoption blocker in Section J.
9. 🟠 **`ITimeProviderService` duplicates BCL `TimeProvider`** — §H
   removal bias ignored.
10. 🟠 **`ICacheService` is unused** in Application but still exposed —
    dead contract pollutes the surface.
11. 🟠 **`ExceptionHandlingBehavior` swallows `OperationCanceledException`** —
    non-canonical cancellation semantics.
12. 🟠 **`LoggingBehavior` + `MetricsBehavior` double-time every request** —
    trivial but indicative of missing observability discipline.

---

## Appendix A — Change-Tier Summary

| Finding                                               | Tier | Enforcing Skill                                      |
|-------------------------------------------------------|------|------------------------------------------------------|
| `dynamic` on `IUseCase`                                | T4   | `governance/abstraction-leakage-detector`, §F.1      |
| Unsafe `(TResponse)(object)` casts                     | T3   | `governance/test-contract-enforcer`                  |
| HTTP coupling in `IErrorPolicy`                        | T3   | `governance/abstraction-leakage-detector`            |
| Idempotency TOCTOU + ordering                          | T3   | `distributed-systems/failure-mode-validator`         |
| `TransactionBehavior` non-transactional                | T3   | `persistence/provider-convergence`                   |
| Missing domain-event dispatcher                        | T3   | `distributed-systems/event-contract-stability`       |
| Abstract base classes in abstractions                  | T3   | `governance/over-engineering-guard`                  |
| Full-payload logging default                           | T2   | `observability/observability-standards`              |
| `OperationCanceledException` swallowing                | T2   | `governance/concurrency-safety`                      |
| `ITimeProviderService` duplicates BCL                  | T2   | `architecture/system-simplifier`                     |
| `ICacheService` unused in Application                  | T2   | `architecture/system-simplifier`                     |
| Non-structured log in `ValidationBehavior`             | T1   | `observability/observability-standards`              |
| Namespace-style inconsistency                          | T0   | Section G                                            |
| Filename singular/class plural mismatch                | T0   | Section G                                            |

---

## Appendix B — Final Decision (per §J Conflict Resolution)

`Evaluate(Dsr.Architecture.Application @ v1.0.6) → REJECT`

- **Blocking skills:** `governance/abstraction-leakage-detector` (§F.1
  dynamic), `governance/over-engineering-guard` (§E.2 abstract bases),
  `distributed-systems/failure-mode-validator` (idempotency TOCTOU),
  `persistence/provider-convergence` (transactional parity),
  `distributed-systems/event-contract-stability` (missing dispatcher).
- **Winning rule:** Section C Cardinal Rule #1 + §F.1 + §F.2 semantics
  (absolute veto by governance tier).
- **Justification:** Correctness of the abstraction contract (§D priority 1)
  and backward compatibility of the public surface (§D priority 2) both
  require removing `dynamic` *and* fixing the `(TResponse)(object)` cast
  pattern before this layer can be consumed safely by multiple downstream
  systems. All other findings are conditional-approve behind those two.

**Path to APPROVE:** Execute Phases 1–6 of §7. Post-Phase-6 the layer
reaches minimum-viable-for-EDA quality. Phases 7–10 are strategic.

---

*End of review.*
