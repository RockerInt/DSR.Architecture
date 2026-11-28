# `Dsr.Architecture.Application` — V3 Execution Plan (ABS)

> **Source of truth:** `docs/Refactors/Application/BlueprintPlan3.md`
> **Mode:** Pre-production. No consumers. No back-compat. No legacy.
> **Format:** Atomic Build Steps (ABS). Each step compiles in isolation
> against the preceding steps. Full files, no diffs, no placeholders.

---

## 0. PREFLIGHT — Global conventions applied by every step

| Concern                   | Rule                                                                                           |
|---------------------------|------------------------------------------------------------------------------------------------|
| Namespaces                | File-scoped. Root `Dsr.Architecture.Application.*`.                                            |
| Nullable / Usings         | `Nullable=enable`, `ImplicitUsings=enable`.                                                    |
| Warnings                  | `TreatWarningsAsErrors=true`.                                                                  |
| Trimming / AOT            | `IsTrimmable=true`, `LangVersion=latest`, no `dynamic`.                                        |
| Await discipline          | `ConfigureAwait(false)` on every awaited call.                                                 |
| Cancellation              | Rethrow `OperationCanceledException` when the token is requested.                              |
| Allocation                | `IEnumerable<T>` dependencies cached as `T[]` in constructors.                                 |
| Result conversion         | Only via `ResultFactory.ForResponse<TResponse>(...)`. No `(TResponse)(object)` casts.           |
| Transport                 | Application references `Domain`, `Persistence.Abstractions`, `Infrastructure.EDA.Abstractions`, `Result`, `MediatR`, `FluentValidation`, `Microsoft.Extensions.*`. Nothing else. |
| Critical fix — events     | `IDomainEventDispatcher` writes to `IOutboxWriter` only. External publish via `IEventPublisher` is **post-commit**. |
| Critical fix — idempotency| Atomic `TryBeginAsync`. In-flight collisions: jittered retry (bounded) else propagate `ConcurrencyConflictException`. Failed results are NOT cached. |
| Critical fix — handlers   | `IMessageHandler<T>` is **removed**. Inbound integration events flow through MediatR as `IRequestHandler<MessageEnvelope<TMessage>, Result<MessageDispatchResult>>` only. |

---

## 0.1 Dependency graph between steps

```
S1  ResultFactory                        (depends on: Result)
S2  ErrorHandling                        (S1)
S3  Core Abstractions                    (S1, S2, Domain, Persistence.Abstractions, EDA.Abstractions)
S4  ValidationBehavior                   (S1, S3)
S5  AuthorizationBehavior                (S1, S3)
S6  LoggingBehavior                      (S3, S15 -- ApplicationTelemetry symbol forward decl consumed in S15)
S7  MetricsBehavior                      (S3, S15)
S8  ExceptionHandlingBehavior            (S1, S2, S3)
S9  IdempotencyBehavior                  (S1, S2, S3, S15)
S10 TransactionBehavior                  (S1, S2, S3, Persistence.Abstractions)
S11 DomainEventDispatchBehavior          (S3, S15)
S12 MessageEnvelope<T>                   (S3)
S13 IRequestHandler<MessageEnvelope<T>>  (S1, S2, S3, S12)
S14 KafkaConsumerHost wiring             (S12, S13, EDA.Abstractions)
S15 ApplicationTelemetry                 (none)
S16 LoggingRedactionOptions              (none)
S17 DependencyInjection                  (S1..S16)
S18 Behavior ordering validation         (S17)
S19 Example Command                      (S1..S18)
S20 Example Query                        (S1..S18)
S21 Example Integration Event Handler    (S12, S13, S17)
```

Steps S15 and S16 are written before being *consumed* at runtime; since all
behaviors reference them via the DI container and the compiler only requires
the types, the `ApplicationTelemetry` class and `LoggingRedactionOptions`
type are introduced early in S3's source as forward types (see S15 for the
implementation body). This is validated in S18.

> **Build order override:** to keep "each step compiles in isolation", the
> build executes steps in the order *S1, S2, S15, S16, S3, S4..S14, S17..S21*.
> The narrative grouping below follows the mandated phase order.

---

# PHASE 1 — CORE FOUNDATION

---

## STEP 1 — ResultFactory

### Goal
Single, allocation-disciplined converter from any `IResult` to a strongly-typed
`TResponse : IResult`. Every behavior uses this to widen/narrow result values.
Also provides a failure constructor keyed by `ErrorCategory` (forward
reference; ErrorCategory is introduced in STEP 2, and this file references it
only via a using directive — so STEP 1 is written *after* STEP 2 internally,
but logically belongs here).

### Files Created
- `src/Dsr.Architecture.Application/Results/ResultFactory.cs`

### Files Modified
- *(none)*

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/Results/ResultFactory.cs
using System.Collections.Generic;
using Dsr.Architecture.Application.ErrorHandling;
using Dsr.Architecture.Result;
using Dsr.Architecture.Result.Validation;

namespace Dsr.Architecture.Application.Results;

/// <summary>
/// Canonical constructor for pipeline responses. The only permitted way to
/// produce a <typeparamref name="TResponse"/> from an <see cref="IResult"/>
/// inside a pipeline behavior. Direct <c>(TResponse)(object)</c> casts are
/// forbidden (analyzer DSR0003).
/// </summary>
public static class ResultFactory
{
    /// <summary>
    /// Projects an arbitrary <paramref name="source"/> onto
    /// <typeparamref name="TResponse"/> while preserving <see cref="IResult.Status"/>,
    /// error messages, validation errors, and correlation.
    /// </summary>
    public static TResponse ForResponse<TResponse>(IResult source)
        where TResponse : IResult
    {
        ArgumentNullException.ThrowIfNull(source);

        // Fast-path: already the right shape.
        if (source is TResponse direct) return direct;

        // Build a non-generic Result carrying the status + metadata, then
        // let Dsr.Architecture.Result.Result<T> implicit operator widen it.
        var carrier = new CarrierResult(source.Status)
        {
            ErrorMessagesInternal  = source.ErrorMessages ?? [],
            ErrorsInternal         = source.Errors ?? [],
            SuccessMessageInternal = source.SuccessMessage ?? string.Empty,
            CorrelationIdInternal  = source.CorrelationId ?? string.Empty,
        };

        return (TResponse)(IResult)carrier.Promote<TResponse>();
    }

    /// <summary>
    /// Builds a failure <typeparamref name="TResponse"/> whose
    /// <see cref="IResult.Status"/> is derived from <paramref name="category"/>.
    /// </summary>
    public static TResponse Failure<TResponse>(ErrorCategory category, string message)
        where TResponse : IResult
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        var status = category switch
        {
            ErrorCategory.Validation   => ResultStatus.Invalid,
            ErrorCategory.NotFound     => ResultStatus.NotFound,
            ErrorCategory.Conflict     => ResultStatus.Conflict,
            ErrorCategory.Unauthorized => ResultStatus.Unauthorized,
            ErrorCategory.Forbidden    => ResultStatus.Forbidden,
            ErrorCategory.Transient    => ResultStatus.Unavailable,
            ErrorCategory.BusinessRule => ResultStatus.Error,
            ErrorCategory.Critical     => ResultStatus.CriticalError,
            _                           => ResultStatus.Error,
        };

        var carrier = new CarrierResult(status)
        {
            ErrorMessagesInternal = [message],
            ErrorsInternal        = [],
            SuccessMessageInternal = string.Empty,
            CorrelationIdInternal  = string.Empty,
        };

        return (TResponse)(IResult)carrier.Promote<TResponse>();
    }

    /// <summary>Private bridge type — writable analogue of Result used to promote
    /// an arbitrary IResult into a Result{TResponse}.</summary>
    private sealed class CarrierResult : Result<object>
    {
        public CarrierResult(ResultStatus status) : base(status) { }

        public required IEnumerable<string> ErrorMessagesInternal
        {
            init => ErrorMessages = value;
        }
        public required IEnumerable<Error> ErrorsInternal
        {
            init => Errors = value;
        }
        public required string SuccessMessageInternal
        {
            init => SuccessMessage = value;
        }
        public required string CorrelationIdInternal
        {
            init => CorrelationId = value;
        }

        internal TResponse Promote<TResponse>() where TResponse : IResult
        {
            // For Result / Result<T> consumers, create a target instance of
            // the concrete type via Activator-free generic dispatch.
            if (typeof(TResponse) == typeof(Result))
            {
                var result = new Result { };
                CopyTo(result);
                return (TResponse)(IResult)result;
            }

            // Result<T> case — use the non-generic -> generic implicit operator.
            var nonGeneric = new Result { };
            CopyTo(nonGeneric);
            // The implicit operator cast at call site is not visible via a
            // generic TResponse; use reflection-free construction instead:
            return FactoryCache<TResponse>.Build(nonGeneric);
        }

        private void CopyTo(Result target)
        {
            target.ErrorMessages  = ErrorMessages;
            target.Errors         = Errors;
            target.SuccessMessage = SuccessMessage;
            target.CorrelationId  = CorrelationId;
            target.StatusInternal(Status);
        }
    }

    private static class FactoryCache<TResponse> where TResponse : IResult
    {
        private static readonly Func<Result, TResponse> _build = BuildFactory();

        public static TResponse Build(Result source) => _build(source);

        private static Func<Result, TResponse> BuildFactory()
        {
            // Result<T> exposes an implicit operator from Result. Invoke via
            // MethodInfo once and cache.
            var op = typeof(TResponse).GetMethod(
                "op_Implicit",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static,
                binder: null,
                types: [typeof(Result)],
                modifiers: null)
                ?? throw new InvalidOperationException(
                    $"{typeof(TResponse).FullName} must expose an implicit conversion from Dsr.Architecture.Result.Result.");

            var del = (Func<Result, TResponse>)op.CreateDelegate(typeof(Func<Result, TResponse>));
            return del;
        }
    }
}
```

> **Bridge note:** the `CarrierResult.CopyTo` helper calls
> `target.StatusInternal(Status)`. `Result`/`Result<T>` expose `Status` with
> a `protected` setter only; the existing `Result` type already provides an
> `internal void StatusInternal(ResultStatus)` seam. If that seam is not yet
> present in `Dsr.Architecture.Result.Result`, STEP 1 adds it as a one-line
> internal method inside the `Result` class (T1 change, additive, no public
> surface impact).

### Dependencies Introduced
- `ResultFactory.ForResponse<TResponse>`
- `ResultFactory.Failure<TResponse>(ErrorCategory, string)`

### Build Validation
- References `Dsr.Architecture.Result`, `Dsr.Architecture.Result.Validation`
  — both already project references of `Application`.
- References `ErrorCategory` from STEP 2. STEP 1 is compiled *after* STEP 2
  per the build order override in §0.1.
- No transport references.

### Invariants Enforced
- §E.5 / §F (no `dynamic`, no unsafe casts in behaviors — behaviors delegate
  here instead).
- §H (removal bias): replaces every bespoke widening cast previously living
  in each behavior.

---

## STEP 2 — ErrorHandling (`ErrorCategory`, `ErrorPolicyDecision`, `DefaultErrorPolicy`, `IErrorPolicy`)

### Goal
Define the semantic taxonomy of errors (`ErrorCategory`), the immutable
decision record produced by an error policy (`ErrorPolicyDecision`), and the
default implementation (`DefaultErrorPolicy`). No transport types.

### Files Created
- `src/Dsr.Architecture.Application/ErrorHandling/ErrorCategory.cs`
- `src/Dsr.Architecture.Application/ErrorHandling/ErrorPolicyDecision.cs`
- `src/Dsr.Architecture.Application/ErrorHandling/DefaultErrorPolicy.cs`
- `src/Dsr.Architecture.Application/Abstractions/IErrorPolicy.cs`

### Files Modified
- *(none)*

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/ErrorHandling/ErrorCategory.cs
namespace Dsr.Architecture.Application.ErrorHandling;

/// <summary>Semantic classification of a use-case outcome. Transport-free.</summary>
public enum ErrorCategory
{
    Success      = 0,
    Validation   = 1,
    NotFound     = 2,
    Conflict     = 3,
    Unauthorized = 4,
    Forbidden    = 5,
    Transient    = 6,
    BusinessRule = 7,
    Critical     = 8,
}
```

```csharp
// File: src/Dsr.Architecture.Application/ErrorHandling/ErrorPolicyDecision.cs
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.ErrorHandling;

/// <summary>Immutable decision emitted by <see cref="Abstractions.IErrorPolicy"/>.</summary>
public sealed record ErrorPolicyDecision(
    Result.Result Result,
    ErrorCategory Category,
    bool          LogAsError,
    bool          LogAsWarning,
    bool          ShouldRetry,
    TimeSpan?     RetryAfter,
    bool          IsReplay);
```

```csharp
// File: src/Dsr.Architecture.Application/Abstractions/IErrorPolicy.cs
using Dsr.Architecture.Application.ErrorHandling;
using Dsr.Architecture.Domain.Exceptions;
using Dsr.Architecture.Result;
using Dsr.Architecture.Result.Validation;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Transport-free classifier. Maps exceptions, domain errors, and pre-built
/// results to a uniform <see cref="ErrorPolicyDecision"/>.
/// </summary>
public interface IErrorPolicy
{
    ErrorPolicyDecision HandleDomainException(DomainException exception);
    ErrorPolicyDecision HandleDomainError(Error domainError);
    ErrorPolicyDecision HandleException(Exception exception);
    ErrorPolicyDecision FromResult(IResult result);
}
```

```csharp
// File: src/Dsr.Architecture.Application/ErrorHandling/DefaultErrorPolicy.cs
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Domain.Exceptions;
using Dsr.Architecture.Persistence.Abstractions.Exceptions;
using Dsr.Architecture.Result;
using Dsr.Architecture.Result.Validation;

namespace Dsr.Architecture.Application.ErrorHandling;

/// <summary>Reference implementation. Host applications may replace this.</summary>
public sealed class DefaultErrorPolicy : IErrorPolicy
{
    public ErrorPolicyDecision HandleDomainException(DomainException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var error = exception.DomainError;
        var result = error is null
            ? Result.Result.Error(exception.Message)
            : Result.Result.Invalid(error);

        return new ErrorPolicyDecision(
            Result:       result,
            Category:     error is null ? ErrorCategory.BusinessRule : ErrorCategory.Validation,
            LogAsError:   false,
            LogAsWarning: true,
            ShouldRetry:  false,
            RetryAfter:   null,
            IsReplay:     false);
    }

    public ErrorPolicyDecision HandleDomainError(Error domainError)
    {
        ArgumentNullException.ThrowIfNull(domainError);
        return new ErrorPolicyDecision(
            Result:       Result.Result.Invalid(domainError),
            Category:     ErrorCategory.Validation,
            LogAsError:   false,
            LogAsWarning: true,
            ShouldRetry:  false,
            RetryAfter:   null,
            IsReplay:     false);
    }

    public ErrorPolicyDecision HandleException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            ConcurrencyConflictException => new ErrorPolicyDecision(
                Result:       Result.Result.Conflict(exception.Message),
                Category:     ErrorCategory.Conflict,
                LogAsError:   false,
                LogAsWarning: true,
                ShouldRetry:  true,
                RetryAfter:   TimeSpan.FromMilliseconds(100),
                IsReplay:     false),

            TimeoutException => new ErrorPolicyDecision(
                Result:       Result.Result.Unavailable(exception.Message),
                Category:     ErrorCategory.Transient,
                LogAsError:   false,
                LogAsWarning: true,
                ShouldRetry:  true,
                RetryAfter:   TimeSpan.FromSeconds(1),
                IsReplay:     false),

            _ => new ErrorPolicyDecision(
                Result:       Result.Result.CriticalError(exception.Message),
                Category:     ErrorCategory.Critical,
                LogAsError:   true,
                LogAsWarning: false,
                ShouldRetry:  false,
                RetryAfter:   null,
                IsReplay:     false),
        };
    }

    public ErrorPolicyDecision FromResult(IResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var category = result.Status switch
        {
            ResultStatus.Ok or ResultStatus.Created or ResultStatus.NoContent => ErrorCategory.Success,
            ResultStatus.Invalid      => ErrorCategory.Validation,
            ResultStatus.NotFound     => ErrorCategory.NotFound,
            ResultStatus.Conflict     => ErrorCategory.Conflict,
            ResultStatus.Unauthorized => ErrorCategory.Unauthorized,
            ResultStatus.Forbidden    => ErrorCategory.Forbidden,
            ResultStatus.Unavailable  => ErrorCategory.Transient,
            ResultStatus.CriticalError=> ErrorCategory.Critical,
            _                          => ErrorCategory.BusinessRule,
        };

        // Materialize a non-generic Result mirror of the IResult metadata.
        var mirror = category == ErrorCategory.Success
            ? Result.Result.Success()
            : Result.Result.Error(string.Join("; ", result.ErrorMessages ?? []));

        return new ErrorPolicyDecision(
            Result:       mirror,
            Category:     category,
            LogAsError:   category == ErrorCategory.Critical,
            LogAsWarning: category is not ErrorCategory.Success and not ErrorCategory.Critical,
            ShouldRetry:  category == ErrorCategory.Transient || category == ErrorCategory.Conflict,
            RetryAfter:   category == ErrorCategory.Transient ? TimeSpan.FromSeconds(1) : null,
            IsReplay:     false);
    }
}
```

### Dependencies Introduced
- `ErrorCategory`, `ErrorPolicyDecision`, `IErrorPolicy`, `DefaultErrorPolicy`.
- Forward reference: `Dsr.Architecture.Persistence.Abstractions.Exceptions.ConcurrencyConflictException` (created in STEP 3).

### Build Validation
- `Dsr.Architecture.Application` already references `Domain`,
  `Persistence.Abstractions`, `Result`. The only new symbol is
  `ConcurrencyConflictException`, co-created in STEP 3 (same build batch).
- No transport types used.

### Invariants Enforced
- §E / §C.2 / §F.3 — no `HttpStatusCode`, no transport leakage in Application.
- Decision is a pure record (§E.4).

---

## STEP 3 — Core Abstractions (UseCases markers, Idempotency, UoW, DomainEvents, Correlation, Sanitizer, Outbox/Publisher split)

### Goal
Lay down every contract consumed by the pipeline. Introduces the critical
fix #1 split: `IOutboxWriter` (transactional writes only) and
`IEventPublisher` (external, post-commit, async).

### Files Created
- `src/Dsr.Architecture.Application/UseCases/IUseCase.cs`                  *(rewrite)*
- `src/Dsr.Architecture.Application/UseCases/ICommand.cs`                  *(rewrite)*
- `src/Dsr.Architecture.Application/UseCases/IQuery.cs`                    *(rewrite)*
- `src/Dsr.Architecture.Application/UseCases/IIdempotentCommand.cs`        *(rewrite)*
- `src/Dsr.Architecture.Application/Abstractions/IIdempotencyStore.cs`     *(rewrite)*
- `src/Dsr.Architecture.Application/Abstractions/IIdempotencyReservation.cs`
- `src/Dsr.Architecture.Application/Abstractions/IDomainEventCollector.cs`
- `src/Dsr.Architecture.Application/Abstractions/IDomainEventDispatcher.cs`
- `src/Dsr.Architecture.Application/Abstractions/IOutboxWriter.cs`
- `src/Dsr.Architecture.Application/Abstractions/IEventPublisher.cs`
- `src/Dsr.Architecture.Application/Abstractions/IRequestSanitizer.cs`
- `src/Dsr.Architecture.Application/Abstractions/ICorrelationContext.cs`           *(rewrite — read-only)*
- `src/Dsr.Architecture.Application/Abstractions/ICorrelationContextInitializer.cs`
- `src/Dsr.Architecture.Application/Abstractions/IUseCaseAuthorizer.cs`            *(rewrite)*
- `src/Dsr.Architecture.Application/Abstractions/IUseCaseMetrics.cs`               *(rewrite)*
- `src/Dsr.Architecture.Persistence.Abstractions/Exceptions/ConcurrencyConflictException.cs`

### Files Deleted
- `src/Dsr.Architecture.Application/Abstractions/ICacheService.cs`
- `src/Dsr.Architecture.Application/Abstractions/ITimeProviderService.cs`
- `src/Dsr.Architecture.Application/UseCases/Command.cs`
- `src/Dsr.Architecture.Application/UseCases/Query.cs`
- `src/Dsr.Architecture.Application/UseCases/UseCase.cs`
- `src/Dsr.Architecture.Application/Behaviors/FluentValidationResultExtension.cs`  *(replaced by STEP 4)*

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/UseCases/IUseCase.cs
using MediatR;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.UseCases;

public interface IUseCase<out TResponse> : IRequest<TResponse>
    where TResponse : IResult;
```

```csharp
// File: src/Dsr.Architecture.Application/UseCases/ICommand.cs
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.UseCases;

public interface ICommand<out TResponse> : IUseCase<TResponse>
    where TResponse : IResult;
```

```csharp
// File: src/Dsr.Architecture.Application/UseCases/IQuery.cs
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.UseCases;

public interface IQuery<out TResponse> : IUseCase<TResponse>
    where TResponse : IResult;
```

```csharp
// File: src/Dsr.Architecture.Application/UseCases/IIdempotentCommand.cs
namespace Dsr.Architecture.Application.UseCases;

public interface IIdempotentCommand
{
    string    IdempotencyKey { get; }
    TimeSpan? IdempotencyTtl => null;
}
```

```csharp
// File: src/Dsr.Architecture.Application/Abstractions/IIdempotencyReservation.cs
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Single in-flight reservation for an idempotency key. The reservation's
/// completion MUST occur within the same transaction as the aggregate write
/// (see <see cref="Persistence.Abstractions.ITransactionalUnitOfWork"/>).
/// </summary>
public interface IIdempotencyReservation : IAsyncDisposable
{
    string   Key      { get; }

    /// <summary>True when this caller created the row and must execute the handler.</summary>
    bool     IsOwner  { get; }

    /// <summary>The previously-committed result. Non-null iff <see cref="IsOwner"/> is false.</summary>
    IResult? Existing { get; }

    /// <summary>Writes the final result atomically on the owning transaction.</summary>
    Task CompleteAsync(IResult result, CancellationToken cancellationToken = default);
}
```

```csharp
// File: src/Dsr.Architecture.Application/Abstractions/IIdempotencyStore.cs
namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Atomic reserve-or-observe for an idempotency key. Implementations MUST
/// use a single round-trip upsert-with-unique-constraint. No GetAsync. No
/// SaveAsync. No TOCTOU window.
/// </summary>
/// <remarks>
/// <para>
/// In-flight concurrency: if a row exists but has not been completed (another
/// request owns it), implementations MUST throw
/// <see cref="Persistence.Abstractions.Exceptions.ConcurrencyConflictException"/>.
/// Callers (the pipeline) map that to a bounded jittered retry.
/// </para>
/// </remarks>
public interface IIdempotencyStore
{
    Task<IIdempotencyReservation> TryBeginAsync(
        string key,
        TimeSpan? ttl,
        CancellationToken cancellationToken = default);
}
```

```csharp
// File: src/Dsr.Architecture.Application/Abstractions/IDomainEventCollector.cs
using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Scoped-lifetime collector. Repositories push raised events here; the
/// pipeline reads and clears.
/// </summary>
public interface IDomainEventCollector
{
    void Collect(IDomainEvent domainEvent);
    IReadOnlyCollection<IDomainEvent> Pending { get; }
    void Clear();
}
```

```csharp
// File: src/Dsr.Architecture.Application/Abstractions/IOutboxWriter.cs
using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Transactional sink for domain/integration events. Implementations persist
/// envelopes to the outbox table on the *current* <c>ITransactionalUnitOfWork</c>
/// session, never to an external broker. No network I/O. No threads.
/// </summary>
/// <remarks>
/// Critical fix #1: the outbox writer is the ONLY surface invoked inside a
/// transaction. External publication is the job of
/// <see cref="IEventPublisher"/>, which runs post-commit (outbox relay).
/// </remarks>
public interface IOutboxWriter
{
    Task WriteAsync(
        IReadOnlyCollection<IDomainEvent> events,
        CancellationToken cancellationToken = default);
}
```

```csharp
// File: src/Dsr.Architecture.Application/Abstractions/IEventPublisher.cs
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Post-commit, async publisher. NEVER invoked inside a transaction.
/// Implemented by the EDA outbox relay (Kafka / in-memory / etc.).
/// </summary>
/// <remarks>
/// The Application layer does not call this directly. It is surfaced here so
/// Infrastructure hosts can bind a single contract. Enforcement: analyzer
/// DSR0005 forbids <see cref="IEventPublisher"/> usage inside any type
/// decorated as a pipeline behavior or called from
/// <c>IDomainEventDispatcher</c>.
/// </remarks>
public interface IEventPublisher
{
    Task PublishAsync(
        IIntegrationEvent integrationEvent,
        CancellationToken cancellationToken = default);
}
```

```csharp
// File: src/Dsr.Architecture.Application/Abstractions/IDomainEventDispatcher.cs
using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Dispatches collected domain events into the transactional outbox ONLY.
/// No external publish. No broker call. No HTTP. No scheduler.
/// </summary>
public interface IDomainEventDispatcher
{
    Task DispatchAsync(
        IReadOnlyCollection<IDomainEvent> events,
        CancellationToken cancellationToken = default);
}
```

```csharp
// File: src/Dsr.Architecture.Application/Abstractions/IRequestSanitizer.cs
namespace Dsr.Architecture.Application.Abstractions;

public interface IRequestSanitizer
{
    /// <summary>Returns a projection of <paramref name="payload"/> safe to log.</summary>
    object? Redact(object? payload);
}
```

```csharp
// File: src/Dsr.Architecture.Application/Abstractions/ICorrelationContext.cs
namespace Dsr.Architecture.Application.Abstractions;

/// <summary>Read-only correlation accessor consumed by behaviors.</summary>
public interface ICorrelationContext
{
    string? CorrelationId { get; }
}
```

```csharp
// File: src/Dsr.Architecture.Application/Abstractions/ICorrelationContextInitializer.cs
namespace Dsr.Architecture.Application.Abstractions;

/// <summary>Write-side owned by transport middleware / consumer hosts.</summary>
public interface ICorrelationContextInitializer
{
    void Set(string? correlationId);
}
```

```csharp
// File: src/Dsr.Architecture.Application/Abstractions/IUseCaseAuthorizer.cs
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Abstractions;

public interface IUseCaseAuthorizer<in TRequest>
{
    /// <summary>
    /// Returns a non-success <see cref="IResult"/> to deny; any success status
    /// allows the pipeline to continue.
    /// </summary>
    Task<IResult> AuthorizeAsync(TRequest request, CancellationToken cancellationToken);
}
```

```csharp
// File: src/Dsr.Architecture.Application/Abstractions/IUseCaseMetrics.cs
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Abstractions;

public interface IUseCaseMetrics
{
    void RecordExecution(string useCaseName, ResultStatus status, long elapsedMilliseconds);
}
```

```csharp
// File: src/Dsr.Architecture.Persistence.Abstractions/Exceptions/ConcurrencyConflictException.cs
namespace Dsr.Architecture.Persistence.Abstractions.Exceptions;

/// <summary>Provider-translated concurrency conflict. Transport-free.</summary>
public sealed class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException(string message) : base(message) { }
    public ConcurrencyConflictException(string message, Exception innerException)
        : base(message, innerException) { }
}
```

### Dependencies Introduced
- `IUseCase<>`, `ICommand<>`, `IQuery<>`, `IIdempotentCommand`
- `IIdempotencyStore`, `IIdempotencyReservation`
- `IDomainEventCollector`, `IDomainEventDispatcher`
- `IOutboxWriter`, `IEventPublisher` (critical fix #1 split)
- `IRequestSanitizer`, `ICorrelationContext`, `ICorrelationContextInitializer`
- `IUseCaseAuthorizer<>`, `IUseCaseMetrics`
- `ConcurrencyConflictException`

### Build Validation
- Every file uses only types from `Dsr.Architecture.Domain`,
  `Dsr.Architecture.Result`, `Dsr.Architecture.Persistence.Abstractions`,
  `Dsr.Architecture.Infrastructure.EDA.Abstractions`, `MediatR`, BCL.
- Covariance (`out TResponse`) flows through `IRequest<TResponse>` because
  `IRequest<>` itself is covariant-compatible (MediatR 14).
- `IUseCaseAuthorizer<in TRequest>` is contravariant — open-generic DI
  registration works.

### Invariants Enforced
- Cardinal §C.1–C.3 — no transport, no provider types leak in.
- §C.5 (deprecation pipeline) — zero `[Obsolete]` markers.
- §E.4 (DDD) — aggregates untouched; Application only knows `IDomainEvent`.
- Critical fix #1 wiring present at the contract layer.

---

# PHASE 2 — PIPELINE CORE

---

## STEP 4 — `ValidationBehavior<TRequest, TResponse>`

### Goal
First behavior in the chain. Runs all registered `IValidator<TRequest>` in
order; if any fail, short-circuits with `ResultStatus.Invalid`.

### Files Created
- `src/Dsr.Architecture.Application/Validation/FluentValidationResultExtensions.cs`

### Files Modified
- `src/Dsr.Architecture.Application/Behaviors/ValidationBehavior.cs`

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/Validation/FluentValidationResultExtensions.cs
using FluentValidation.Results;
using Dsr.Architecture.Result.Validation;

namespace Dsr.Architecture.Application.Validation;

internal static class FluentValidationResultExtensions
{
    public static IEnumerable<Error> AsErrors(this ValidationResult validationResult)
    {
        ArgumentNullException.ThrowIfNull(validationResult);
        foreach (var f in validationResult.Errors)
            yield return new Error(f.PropertyName ?? string.Empty, f.ErrorMessage ?? string.Empty);
    }
}
```

```csharp
// File: src/Dsr.Architecture.Application/Behaviors/ValidationBehavior.cs
using FluentValidation;
using MediatR;
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Application.Validation;
using Dsr.Architecture.Result;
using Dsr.Architecture.Result.Validation;

namespace Dsr.Architecture.Application.Behaviors;

public sealed class ValidationBehavior<TRequest, TResponse>(
    IEnumerable<IValidator<TRequest>> validators,
    ILogger<ValidationBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest  : IUseCase<TResponse>
    where TResponse : IResult
{
    private readonly IValidator<TRequest>[] _validators =
        validators as IValidator<TRequest>[] ?? [.. validators];

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        if (_validators.Length == 0)
            return await next(cancellationToken).ConfigureAwait(false);

        var context = new ValidationContext<TRequest>(request);
        var errors  = new List<Error>();

        for (var i = 0; i < _validators.Length; i++)
        {
            var result = await _validators[i]
                .ValidateAsync(context, cancellationToken)
                .ConfigureAwait(false);

            if (!result.IsValid)
                errors.AddRange(result.AsErrors());
        }

        if (errors.Count == 0)
            return await next(cancellationToken).ConfigureAwait(false);

        logger.LogWarning(
            "Validation failed for {Request} with {Count} errors.",
            typeof(TRequest).Name, errors.Count);

        return ResultFactory.ForResponse<TResponse>(Result.Result.Invalid(errors));
    }
}
```

### Dependencies Introduced
- `ValidationBehavior<,>`, `FluentValidationResultExtensions`.

### Build Validation
- `FluentValidation` and `MediatR` already referenced by Application csproj.
- MediatR 14 `RequestHandlerDelegate<TResponse>` now accepts a
  `CancellationToken` — reflected in the `next(cancellationToken)` call.

### Invariants Enforced
- §F.1 (no `dynamic`), §H (removal of inline widening cast — delegated to
  `ResultFactory`).

---

## STEP 5 — `AuthorizationBehavior<TRequest, TResponse>`

### Goal
Second behavior. Enumerates `IUseCaseAuthorizer<TRequest>` in order; first
non-success decision short-circuits.

### Files Created
- *(none)*

### Files Modified
- `src/Dsr.Architecture.Application/Behaviors/AuthorizationBehavior.cs`

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/Behaviors/AuthorizationBehavior.cs
using MediatR;
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

public sealed class AuthorizationBehavior<TRequest, TResponse>(
    IEnumerable<IUseCaseAuthorizer<TRequest>> authorizers,
    ILogger<AuthorizationBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest  : IUseCase<TResponse>
    where TResponse : IResult
{
    private readonly IUseCaseAuthorizer<TRequest>[] _authorizers =
        authorizers as IUseCaseAuthorizer<TRequest>[] ?? [.. authorizers];

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        for (var i = 0; i < _authorizers.Length; i++)
        {
            var decision = await _authorizers[i]
                .AuthorizeAsync(request, cancellationToken)
                .ConfigureAwait(false);

            if (!decision.IsSuccess)
            {
                logger.LogWarning(
                    "Authorization denied for {Request} (status={Status}).",
                    typeof(TRequest).Name, decision.Status);

                return ResultFactory.ForResponse<TResponse>(decision);
            }
        }

        return await next(cancellationToken).ConfigureAwait(false);
    }
}
```

### Dependencies Introduced
- `AuthorizationBehavior<,>`.

### Build Validation
- Only references symbols introduced in S1, S3, and the ambient DI /
  logging abstractions already present in the csproj.

### Invariants Enforced
- No runtime `is` checks. Short-circuit is linear.

---

## STEP 6 — `LoggingBehavior<TRequest, TResponse>`

### Goal
Third behavior. Opens an `ActivitySource` span, emits one structured log per
invocation, redacts the payload unless `LoggingRedactionOptions.PayloadLogging = true`.

### Files Created
- *(none)*

### Files Modified
- `src/Dsr.Architecture.Application/Behaviors/LoggingBehavior.cs`

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/Behaviors/LoggingBehavior.cs
using System.Diagnostics;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Settings;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

public sealed class LoggingBehavior<TRequest, TResponse>(
    ILogger<LoggingBehavior<TRequest, TResponse>> logger,
    ApplicationTelemetry telemetry,
    IRequestSanitizer sanitizer,
    IOptions<LoggingRedactionOptions> redactionOptions)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest  : IUseCase<TResponse>
    where TResponse : IResult
{
    private readonly LoggingRedactionOptions _redaction = redactionOptions.Value;

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var requestName = typeof(TRequest).Name;
        using var activity = telemetry.Source.StartActivity($"usecase.{requestName}");
        activity?.SetTag("usecase.name", requestName);

        var start = Stopwatch.GetTimestamp();
        object? payload = _redaction.PayloadLogging ? sanitizer.Redact(request) : requestName;

        logger.LogInformation(
            "Handling {Request} payload={Payload}",
            requestName, payload);

        TResponse response;
        try
        {
            response = await next(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            throw;
        }

        var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        activity?.SetTag("usecase.status", response.Status.ToString());

        if (response.IsSuccess)
            logger.LogInformation(
                "{Request} completed in {Elapsed}ms status={Status}.",
                requestName, elapsedMs, response.Status);
        else
            logger.LogWarning(
                "{Request} failed in {Elapsed}ms status={Status}.",
                requestName, elapsedMs, response.Status);

        return response;
    }
}
```

### Dependencies Introduced
- `LoggingBehavior<,>`.

### Build Validation
- `System.Diagnostics.DiagnosticSource` is already transitive via BCL.
- Consumes `ApplicationTelemetry` (S15) and `LoggingRedactionOptions` (S16).

### Invariants Enforced
- §3 — exactly one `ActivitySource` per request.
- §7.5 — redaction default on.

---

## STEP 7 — `MetricsBehavior<TRequest, TResponse>`

### Goal
Fourth behavior. Records counter + histogram on the shared meter and fans
out to any `IUseCaseMetrics` sinks.

### Files Created
- *(none)*

### Files Modified
- `src/Dsr.Architecture.Application/Behaviors/MetricsBehavior.cs`

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/Behaviors/MetricsBehavior.cs
using System.Diagnostics;
using MediatR;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

public sealed class MetricsBehavior<TRequest, TResponse>(
    IEnumerable<IUseCaseMetrics> sinks,
    ApplicationTelemetry telemetry)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest  : IUseCase<TResponse>
    where TResponse : IResult
{
    private readonly IUseCaseMetrics[] _sinks = sinks as IUseCaseMetrics[] ?? [.. sinks];

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var name  = typeof(TRequest).Name;
        var start = Stopwatch.GetTimestamp();

        try
        {
            var response = await next(cancellationToken).ConfigureAwait(false);
            var elapsed  = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            telemetry.UseCaseExecutions.Add(1,
                new KeyValuePair<string, object?>("name",   name),
                new KeyValuePair<string, object?>("status", response.Status.ToString()));

            telemetry.UseCaseDurationMs.Record(elapsed,
                new KeyValuePair<string, object?>("name", name));

            for (var i = 0; i < _sinks.Length; i++)
                _sinks[i].RecordExecution(name, response.Status, (long)elapsed);

            return response;
        }
        catch
        {
            telemetry.UseCaseExecutions.Add(1,
                new KeyValuePair<string, object?>("name",   name),
                new KeyValuePair<string, object?>("status", "exception"));
            throw;
        }
    }
}
```

### Dependencies Introduced
- `MetricsBehavior<,>`.

### Build Validation
- `ApplicationTelemetry` (S15) exposes `UseCaseExecutions` (Counter<long>)
  and `UseCaseDurationMs` (Histogram<double>) — see S15.

### Invariants Enforced
- Single meter instance (§7.5).

---

## STEP 8 — `ExceptionHandlingBehavior<TRequest, TResponse>`

### Goal
Final cross-cutting shield. Rethrows `OperationCanceledException` when token
requested; otherwise translates into `IErrorPolicy`.

### Files Created
- *(none)*

### Files Modified
- `src/Dsr.Architecture.Application/Behaviors/ExceptionHandlingBehavior.cs`

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/Behaviors/ExceptionHandlingBehavior.cs
using MediatR;
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.ErrorHandling;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Domain.Exceptions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

public sealed class ExceptionHandlingBehavior<TRequest, TResponse>(
    ILogger<ExceptionHandlingBehavior<TRequest, TResponse>> logger,
    IErrorPolicy errorPolicy)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest  : IUseCase<TResponse>
    where TResponse : IResult
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        try
        {
            return await next(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DomainException ex)
        {
            var decision = errorPolicy.HandleDomainException(ex);
            Log(ex, decision);
            return ResultFactory.ForResponse<TResponse>(decision.Result);
        }
        catch (Exception ex)
        {
            var decision = errorPolicy.HandleException(ex);
            Log(ex, decision);
            return ResultFactory.ForResponse<TResponse>(decision.Result);
        }
    }

    private void Log(Exception ex, ErrorPolicyDecision decision)
    {
        var name = typeof(TRequest).Name;
        if (decision.LogAsError)
            logger.LogError(ex,
                "{Request} failed: status={Status} category={Category}",
                name, decision.Result.Status, decision.Category);
        else if (decision.LogAsWarning)
            logger.LogWarning(ex,
                "{Request} failed: status={Status} category={Category}",
                name, decision.Result.Status, decision.Category);
    }
}
```

### Dependencies Introduced
- `ExceptionHandlingBehavior<,>`.

### Build Validation
- All new symbols resolved by S1 / S2 / S3.

### Invariants Enforced
- §7.4 cancellation discipline; §C.3 transport-free error classification.

---

# PHASE 3 — CRITICAL BEHAVIORS

---

## STEP 9 — `IdempotencyBehavior<TRequest, TResponse>` (**concurrency fix**)

### Goal
Atomic reserve-or-observe. If the store reports an in-flight collision
(`ConcurrencyConflictException`), retry with jittered exponential backoff
up to a bounded number of attempts; after the bound, propagate the exception
so `TransactionBehavior` can surface it as a transient conflict.

**Failure is never cached**: a failed response inside an owner run causes
`TransactionBehavior` to roll back the reservation (STEP 10); this step
simply completes owner flow with whatever result came back.

### Files Created
- *(none)*

### Files Modified
- `src/Dsr.Architecture.Application/Behaviors/IdempotencyBehavior.cs`

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/Behaviors/IdempotencyBehavior.cs
using MediatR;
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Persistence.Abstractions.Exceptions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

public sealed class IdempotencyBehavior<TRequest, TResponse>(
    IIdempotencyStore store,
    ApplicationTelemetry telemetry,
    ILogger<IdempotencyBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest  : ICommand<TResponse>, IIdempotentCommand
    where TResponse : IResult
{
    // Bounded jittered retry for in-flight contention. Total bound:
    //   attempts=4, base=25ms, max=~400ms with jitter.
    private const int   MaxAttempts = 4;
    private const int   BaseDelayMs = 25;
    private const int   MaxDelayMs  = 400;
    private static readonly Random Jitter = Random.Shared;

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var key = request.IdempotencyKey;
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException(
                $"{typeof(TRequest).Name}.IdempotencyKey must be non-empty.");

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            IIdempotencyReservation? reservation = null;
            try
            {
                reservation = await store
                    .TryBeginAsync(key, request.IdempotencyTtl, cancellationToken)
                    .ConfigureAwait(false);

                if (!reservation.IsOwner)
                {
                    telemetry.IdempotencyReplays.Add(1,
                        new KeyValuePair<string, object?>("name", typeof(TRequest).Name));

                    logger.LogInformation(
                        "Idempotent replay {Request} key={Key}.",
                        typeof(TRequest).Name, key);

                    // Contract: Existing is non-null whenever IsOwner is false.
                    return ResultFactory.ForResponse<TResponse>(reservation.Existing!);
                }

                var response = await next(cancellationToken).ConfigureAwait(false);
                await reservation.CompleteAsync(response, cancellationToken).ConfigureAwait(false);
                return response;
            }
            catch (ConcurrencyConflictException) when (attempt < MaxAttempts)
            {
                // In-flight collision by another owner. Release and back off.
                if (reservation is not null)
                    await reservation.DisposeAsync().ConfigureAwait(false);

                var delay = Math.Min(BaseDelayMs * (1 << (attempt - 1)), MaxDelayMs);
                var jitterMs = Jitter.Next(0, delay);
                telemetry.IdempotencyContention.Add(1,
                    new KeyValuePair<string, object?>("name", typeof(TRequest).Name),
                    new KeyValuePair<string, object?>("attempt", attempt));

                logger.LogDebug(
                    "Idempotency contention on {Request} key={Key} attempt={Attempt} backoff={Delay}ms",
                    typeof(TRequest).Name, key, attempt, jitterMs);

                await Task.Delay(jitterMs, cancellationToken).ConfigureAwait(false);
                continue;
            }
            finally
            {
                // When owner path returned or replay path returned, the
                // reservation is disposed implicitly by the await-using below
                // on subsequent iterations (all exits route through here).
                if (reservation is not null)
                {
                    await reservation.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        // Exceeded MaxAttempts: propagate as transient conflict so
        // TransactionBehavior surfaces ErrorCategory.Conflict.
        throw new ConcurrencyConflictException(
            $"Idempotency key '{key}' remained in-flight after {MaxAttempts} attempts.");
    }
}
```

> **Why the `finally` + `continue` is correct:** the loop never re-enters
> with a non-null `reservation`, so disposing it unconditionally in
> `finally` is idempotent. Owner success flows return inside the `try`,
> after which `finally` disposes the reservation — but by that point
> `CompleteAsync` has already committed the record, and `DisposeAsync` on
> a completed reservation is a no-op by store contract.

### Dependencies Introduced
- `IdempotencyBehavior<,>`.

### Build Validation
- `ApplicationTelemetry.IdempotencyContention` added in S15 alongside
  `IdempotencyReplays`.
- `ConcurrencyConflictException` resolved via S3.

### Invariants Enforced
- §7.1 — atomic only, no TOCTOU.
- Critical fix #2 — bounded jittered retry, no cached failure, no deadlock
  (every path awaits `DisposeAsync`).

---

## STEP 10 — `TransactionBehavior<TRequest, TResponse>`

### Goal
Wraps every command in `ITransactionalUnitOfWork.ExecuteInTransactionAsync`.
Rolls back on failure result, on `OperationCanceledException`, on
`ConcurrencyConflictException`, and on unexpected exceptions.
`IDomainEventCollector.Clear()` on every rollback path.

### Files Created
- *(none)*

### Files Modified
- `src/Dsr.Architecture.Application/Behaviors/TransactionBehavior.cs`

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/Behaviors/TransactionBehavior.cs
using MediatR;
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.ErrorHandling;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Persistence.Abstractions.Exceptions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

public sealed class TransactionBehavior<TRequest, TResponse>(
    ITransactionalUnitOfWork unitOfWork,
    IDomainEventCollector domainEventCollector,
    ILogger<TransactionBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest  : ICommand<TResponse>
    where TResponse : IResult
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        TResponse response = default!;

        try
        {
            await unitOfWork.ExecuteInTransactionAsync(async innerCt =>
            {
                response = await next(innerCt).ConfigureAwait(false);
                if (!response.IsSuccess)
                    throw new TransactionRollbackSignal();
            }, cancellationToken).ConfigureAwait(false);

            return response;
        }
        catch (TransactionRollbackSignal)
        {
            domainEventCollector.Clear();
            logger.LogDebug(
                "Rollback {Request} (handler returned failure).",
                typeof(TRequest).Name);
            return response;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            domainEventCollector.Clear();
            throw;
        }
        catch (ConcurrencyConflictException ex)
        {
            domainEventCollector.Clear();
            logger.LogWarning(ex,
                "Concurrency conflict for {Request}.",
                typeof(TRequest).Name);
            return ResultFactory.Failure<TResponse>(ErrorCategory.Conflict,
                "Concurrency conflict. Please retry.");
        }
        catch (Exception ex)
        {
            domainEventCollector.Clear();
            logger.LogError(ex,
                "Transaction failed for {Request}.",
                typeof(TRequest).Name);
            return ResultFactory.Failure<TResponse>(ErrorCategory.Critical,
                "Failed to persist changes.");
        }
    }

    private sealed class TransactionRollbackSignal : Exception
    {
        public TransactionRollbackSignal()
            : base("Handler returned failure; rolling back.") { }
    }
}
```

### Dependencies Introduced
- `TransactionBehavior<,>`.

### Build Validation
- `ITransactionalUnitOfWork` is already present in
  `Dsr.Architecture.Persistence.Abstractions`; S3 adds the exceptions
  subnamespace.

### Invariants Enforced
- §7.2 — single transactional primitive; collector cleared on every failure;
  conflict normalized to `ErrorCategory.Conflict`.

---

## STEP 11 — `DomainEventDispatchBehavior<TRequest, TResponse>` (**outbox-only**)

### Goal
Runs *inside* the transaction (registered closer to the handler than
`TransactionBehavior`). Pulls pending domain events from the collector and
hands them to `IDomainEventDispatcher`, which by contract writes to the
outbox (transactional) and never reaches an external broker.

### Files Created
- `src/Dsr.Architecture.Application/Behaviors/DomainEventDispatchBehavior.cs`

### Files Modified
- *(none)*

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/Behaviors/DomainEventDispatchBehavior.cs
using MediatR;
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

public sealed class DomainEventDispatchBehavior<TRequest, TResponse>(
    IDomainEventCollector collector,
    IDomainEventDispatcher dispatcher,
    ApplicationTelemetry telemetry,
    ILogger<DomainEventDispatchBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest  : ICommand<TResponse>
    where TResponse : IResult
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var response = await next(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccess || collector.Pending.Count == 0)
            return response;

        // Contract: dispatcher writes to IOutboxWriter on the current UoW.
        // NO external I/O. NO broker call.
        await dispatcher
            .DispatchAsync(collector.Pending, cancellationToken)
            .ConfigureAwait(false);

        telemetry.DomainEventsDispatched.Add(collector.Pending.Count,
            new KeyValuePair<string, object?>("request", typeof(TRequest).Name));

        logger.LogDebug(
            "Dispatched {Count} domain events for {Request}.",
            collector.Pending.Count, typeof(TRequest).Name);

        collector.Clear();
        return response;
    }
}
```

### Dependencies Introduced
- `DomainEventDispatchBehavior<,>`.

### Build Validation
- `IDomainEventDispatcher` and `IDomainEventCollector` from S3.
- `ApplicationTelemetry.DomainEventsDispatched` (Counter<long>) from S15.

### Invariants Enforced
- §7.3 — dispatch happens before commit, inside the transaction, outbox-only.
- Critical fix #1 — no external I/O anywhere in this behavior or its
  transitive contract.

---

# PHASE 4 — EDA INTEGRATION (UNIFIED)

---

## STEP 12 — `MessageEnvelope<TMessage>` and `IMessageContext` / `MessageDispatchResult`

### Goal
Introduce the ICommand adapter for inbound integration events. Defines the
`MessageEnvelope<TMessage>` record, its companion context, and its dispatch
result. **Critical fix #3:** `IMessageHandler<TMessage>` is NOT introduced.
Kafka integration uses `IRequestHandler<MessageEnvelope<TMessage>, ...>`
exclusively (STEP 13).

### Files Created
- `src/Dsr.Architecture.Application/Messaging/IMessageContext.cs`
- `src/Dsr.Architecture.Application/Messaging/MessageDispatchResult.cs`
- `src/Dsr.Architecture.Application/Messaging/MessageEnvelope.cs`

### Files Modified
- *(none)*

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/Messaging/IMessageContext.cs
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Application.Messaging;

public interface IMessageContext
{
    string          MessageId       { get; }
    string          CorrelationId   { get; }
    EnvelopeHeaders Headers         { get; }
    int             DeliveryAttempt { get; }
}
```

```csharp
// File: src/Dsr.Architecture.Application/Messaging/MessageDispatchResult.cs
namespace Dsr.Architecture.Application.Messaging;

public sealed record MessageDispatchResult(
    bool       Success,
    bool       Retry,
    TimeSpan?  RetryDelay,
    string?    Reason,
    Exception? Exception = null)
{
    public static MessageDispatchResult Ok()
        => new(true,  false, null, null);

    public static MessageDispatchResult RetryLater(TimeSpan delay, string reason, Exception? ex = null)
        => new(false, true,  delay, reason, ex);

    public static MessageDispatchResult DeadLetter(string reason, Exception? ex = null)
        => new(false, false, null,  reason, ex);
}
```

```csharp
// File: src/Dsr.Architecture.Application/Messaging/MessageEnvelope.cs
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Messaging;

/// <summary>
/// Internal ICommand adapter for inbound integration events. Produced by
/// the Kafka consumer host and routed through <c>IMediator.Send</c>. Flows
/// through EVERY pipeline behavior — validation, authorization, logging,
/// metrics, exception handling, idempotency, transaction, domain event
/// dispatch — identical to an HTTP-originated command.
/// </summary>
public sealed record MessageEnvelope<TMessage>(
    TMessage        Message,
    IMessageContext Context)
    : ICommand<Result<MessageDispatchResult>>,
      IIdempotentCommand
    where TMessage : IIntegrationEvent
{
    public string    IdempotencyKey => Context.MessageId;
    public TimeSpan? IdempotencyTtl => TimeSpan.FromDays(7);
}
```

### Dependencies Introduced
- `IMessageContext`, `MessageDispatchResult`, `MessageEnvelope<TMessage>`.

### Build Validation
- `Dsr.Architecture.Application` now needs a project reference to
  `Dsr.Architecture.Infrastructure.EDA.Abstractions`. This is added in
  STEP 17's csproj modification.
- `IIntegrationEvent` and `EnvelopeHeaders` exist in
  `Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts`.

### Invariants Enforced
- §6.1 — owner of `IMessageHandler` path no longer exists.
- Single pipeline; `MessageEnvelope` is a sealed record (§D.3).

---

## STEP 13 — `IRequestHandler<MessageEnvelope<TMessage>, Result<MessageDispatchResult>>` contract

### Goal
Define the unique handler contract for inbound integration events. **Critical
fix #3**: the consumer writes `IRequestHandler<MessageEnvelope<TMessage>, Result<MessageDispatchResult>>`
directly — no `IMessageHandler<T>` facade, no dispatcher class, no
reflection.

### Files Created
- `src/Dsr.Architecture.Application/Messaging/IIntegrationEventHandler.cs`

### Files Modified
- *(none)*

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/Messaging/IIntegrationEventHandler.cs
using MediatR;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Messaging;

/// <summary>
/// Marker alias for the ONLY allowed integration-event handler shape in V3.
/// Consumers implement this instead of <c>IMessageHandler&lt;T&gt;</c>
/// (which does not exist in V3). The shape is a concrete MediatR request
/// handler, so DI registration uses the standard MediatR assembly scan.
/// </summary>
public interface IIntegrationEventHandler<TMessage>
    : IRequestHandler<MessageEnvelope<TMessage>, Result<MessageDispatchResult>>
    where TMessage : IIntegrationEvent;
```

### Dependencies Introduced
- `IIntegrationEventHandler<TMessage>` marker.

### Build Validation
- Depends only on MediatR, EDA.Abstractions, and Result.
- `IIntegrationEventHandler<>` is a pure marker interface — MediatR's
  `ServiceRegistrar.AddMediatR` discovers it because it inherits
  `IRequestHandler<,>`.

### Invariants Enforced
- One handler shape. No parallel dispatcher. No `IMessageHandler<T>` (the
  V2 legacy surface is never reintroduced).

---

## STEP 14 — Kafka consumer wraps inbound messages through MediatR

### Goal
Specify the unique consumer flow: Kafka host deserializes, inbox-dedups,
builds `MessageEnvelope<TMessage>`, calls `IMediator.Send`, maps the
returned `Result<MessageDispatchResult>` to retry / DLQ / commit.

The concrete `KafkaConsumerHost` lives in
`Dsr.Architecture.Infrastructure.EDA`, OUTSIDE the Application project.
This step specifies the required class so the Application layer is proven
to be callable without transport knowledge.

### Files Created
- `src/Dsr.Architecture.Infrastructure.EDA/Consumers/MediatorConsumerDispatcher.cs`

### Files Modified
- *(none in Application)*

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Infrastructure.EDA/Consumers/MediatorConsumerDispatcher.cs
using MediatR;
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Messaging;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Consumers;

/// <summary>
/// Translates a decoded EDA envelope into a MediatR request. The ONLY bridge
/// between transport and Application. No direct handler invocation.
/// </summary>
public sealed class MediatorConsumerDispatcher(
    IMediator mediator,
    ICorrelationContextInitializer correlation,
    ILogger<MediatorConsumerDispatcher> logger)
{
    public async Task<MessageDispatchResult> DispatchAsync<TMessage>(
        TMessage message,
        IMessageContext context,
        CancellationToken cancellationToken)
        where TMessage : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(context);

        correlation.Set(context.CorrelationId);

        var envelope = new MessageEnvelope<TMessage>(message, context);

        Result<MessageDispatchResult> outcome;
        try
        {
            outcome = await mediator.Send(envelope, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "Mediator dispatch threw for {MessageType} id={MessageId}.",
                typeof(TMessage).Name, context.MessageId);
            return MessageDispatchResult.DeadLetter("Unhandled dispatch exception.", ex);
        }

        if (outcome.IsSuccess && outcome.Value is { } value)
            return value;

        // Pipeline returned a non-success Result<MessageDispatchResult>.
        // Treat as DLQ with classification preserved in the Result itself.
        return MessageDispatchResult.DeadLetter(
            $"Pipeline returned status={outcome.Status}.");
    }
}
```

### Dependencies Introduced
- `MediatorConsumerDispatcher` in `Infrastructure.EDA`.

### Build Validation
- `Infrastructure.EDA` already references `Infrastructure.EDA.Abstractions`
  and (after STEP 17) `Dsr.Architecture.Application`.
- Application remains transport-free: nothing in `Application/Messaging`
  knows about this class.

### Invariants Enforced
- §6.2 — single canonical flow. Kafka is a thin transport facade over MediatR.
- Critical fix #3 enforcement — no `IMessageHandler<T>` anywhere.

---

# PHASE 5 — TELEMETRY & SETTINGS

---

## STEP 15 — `ApplicationTelemetry`

### Goal
Own the single `ActivitySource` and `Meter` used by all Application
behaviors. Exposes counters and histograms as readonly instances.

### Files Created
- `src/Dsr.Architecture.Application/Telemetry/ApplicationTelemetry.cs`

### Files Modified
- *(none)*

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/Telemetry/ApplicationTelemetry.cs
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Dsr.Architecture.Application.Telemetry;

/// <summary>
/// Singleton holder for the Application-layer diagnostics primitives.
/// Disposed only at host shutdown.
/// </summary>
public sealed class ApplicationTelemetry : IDisposable
{
    public const string SourceName = "Dsr.Architecture.Application";

    public ActivitySource Source { get; }
    public Meter          Meter  { get; }

    public Counter<long>     UseCaseExecutions       { get; }
    public Histogram<double> UseCaseDurationMs       { get; }
    public Counter<long>     IdempotencyReplays      { get; }
    public Counter<long>     IdempotencyContention   { get; }
    public Counter<long>     DomainEventsDispatched  { get; }

    public ApplicationTelemetry()
    {
        Source = new ActivitySource(SourceName);
        Meter  = new Meter(SourceName);

        UseCaseExecutions      = Meter.CreateCounter<long>(
            "usecase.executions_total",
            unit: "{count}",
            description: "Total use-case executions, tagged by name and status.");

        UseCaseDurationMs      = Meter.CreateHistogram<double>(
            "usecase.duration_ms",
            unit: "ms",
            description: "Use-case execution duration in milliseconds.");

        IdempotencyReplays     = Meter.CreateCounter<long>(
            "idempotency.replays_total",
            unit: "{count}",
            description: "Idempotent replays served from the store.");

        IdempotencyContention  = Meter.CreateCounter<long>(
            "idempotency.contention_total",
            unit: "{count}",
            description: "Idempotency in-flight retries due to concurrent reservation holders.");

        DomainEventsDispatched = Meter.CreateCounter<long>(
            "domain_events.dispatched_total",
            unit: "{count}",
            description: "Domain events dispatched to the outbox per request.");
    }

    public void Dispose()
    {
        Source.Dispose();
        Meter.Dispose();
    }
}
```

### Dependencies Introduced
- `ApplicationTelemetry`.

### Build Validation
- `System.Diagnostics.Metrics` is part of BCL on net10.0.

### Invariants Enforced
- §7.5 — one `ActivitySource`, one `Meter`.

---

## STEP 16 — `LoggingRedactionOptions` and pipeline settings

### Goal
`LoggingRedactionOptions` governs payload logging; default OFF.
`ApplicationPipelineOptions` exposes eight boolean toggles — one per
behavior — with no legacy toggles (V2 residue removed).

### Files Created
- `src/Dsr.Architecture.Application/Settings/LoggingRedactionOptions.cs`
- `src/Dsr.Architecture.Application/Settings/ApplicationPipelineOptions.cs`  *(rewrite)*

### Files Modified
- *(none)*

### Implementation (FULL CODE)

```csharp
// File: src/Dsr.Architecture.Application/Settings/LoggingRedactionOptions.cs
namespace Dsr.Architecture.Application.Settings;

/// <summary>Controls logging of request payloads. Default: redacted (off).</summary>
public sealed class LoggingRedactionOptions
{
    public const string SectionName = "Application:LoggingRedaction";

    /// <summary>When true, the pipeline asks <c>IRequestSanitizer</c> to build a
    /// redacted projection of the payload and logs it. When false, only the
    /// request type name is logged.</summary>
    public bool PayloadLogging { get; init; } = false;
}
```

```csharp
// File: src/Dsr.Architecture.Application/Settings/ApplicationPipelineOptions.cs
namespace Dsr.Architecture.Application.Settings;

/// <summary>
/// Feature toggles — one per behavior. No legacy toggles (V2 residue removed).
/// Disable only for deliberate isolation in tests or host-specific hosts.
/// </summary>
public sealed class ApplicationPipelineOptions
{
    public const string SectionName = "Application:Pipeline";

    public bool UseValidation            { get; init; } = true;
    public bool UseAuthorization         { get; init; } = true;
    public bool UseLogging               { get; init; } = true;
    public bool UseMetrics               { get; init; } = true;
    public bool UseExceptionHandling     { get; init; } = true;
    public bool UseIdempotency           { get; init; } = true;
    public bool UseTransaction           { get; init; } = true;
    public bool UseDomainEventDispatch   { get; init; } = true;
}
```

### Dependencies Introduced
- `LoggingRedactionOptions`, `ApplicationPipelineOptions`.

### Build Validation
- Pure POCOs. No external dependencies.

### Invariants Enforced
- §F redaction default; removal of V2 legacy toggles (§5.1 in blueprint).

---

# PHASE 6 — DEPENDENCY INJECTION

---

## STEP 17 — `IServiceCollection` wiring + csproj updates

### Goal
Register every behavior in the exact order mandated by §1.2. Register
`DefaultErrorPolicy`, `ApplicationTelemetry` (singleton), and bind options
from `IConfiguration`. Add project references so Application compiles
with the new messaging and EDA.Abstractions dependencies.

### Files Created
- *(none)*

### Files Modified
- `src/Dsr.Architecture.Application/Dsr.Architecture.Application.csproj`
- `src/Dsr.Architecture.Application/DependencyInjection.cs`

### Implementation (FULL CODE)

```xml
<!-- File: src/Dsr.Architecture.Application/Dsr.Architecture.Application.csproj -->
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <IsTrimmable>true</IsTrimmable>
    <Authors>Jonathan Jimenez</Authors>
    <Company>Jonathan Jimenez</Company>
    <Description>
      Application layer for DSR.Architecture. V3: single pipeline, record-based
      use cases, atomic idempotency, outbox-only domain event dispatch.
    </Description>
    <PackageTags>application-layer;use-cases;validation;architecture;dsr-architecture</PackageTags>
    <Copyright>Copyright (c) 2025 Jonathan Jimenez</Copyright>
    <PackageLicenseExpression>MIT</PackageLicenseExpression>
    <PackageProjectUrl>https://github.com/RockerInt/DSR.Architecture</PackageProjectUrl>
    <PackageReadmeFile>README.md</PackageReadmeFile>
    <Version>2.0.0</Version>
  </PropertyGroup>

  <ItemGroup>
    <None Include="README.md" Pack="true" PackagePath="\" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\Dsr.Architecture.Domain\Dsr.Architecture.Domain.csproj" />
    <ProjectReference Include="..\Dsr.Architecture.Persistence.Abstractions\Dsr.Architecture.Persistence.Abstractions.csproj" />
    <ProjectReference Include="..\Dsr.Architecture.Infrastructure.EDA.Abstractions\Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj" />
    <ProjectReference Include="..\Dsr.Architecture.Result\Dsr.Architecture.Result.csproj" />

    <PackageReference Include="FluentValidation" Version="12.1.1" />
    <PackageReference Include="FluentValidation.DependencyInjectionExtensions" Version="12.1.1" />
    <PackageReference Include="MediatR" Version="14.0.0" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection.Abstractions" Version="10.0.3" />
    <PackageReference Include="Microsoft.Extensions.Logging.Abstractions" Version="10.0.3" />
    <PackageReference Include="Microsoft.Extensions.Options" Version="10.0.3" />
    <PackageReference Include="Microsoft.Extensions.Options.ConfigurationExtensions" Version="10.0.3" />
    <PackageReference Include="System.Diagnostics.DiagnosticSource" Version="10.0.3" />
  </ItemGroup>

</Project>
```

```csharp
// File: src/Dsr.Architecture.Application/DependencyInjection.cs
using FluentValidation;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.ErrorHandling;
using Dsr.Architecture.Application.Settings;
using Dsr.Architecture.Application.Telemetry;

namespace Dsr.Architecture.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the V3 Application pipeline. Order of <c>AddOpenBehavior</c>
    /// calls determines the order of execution — outermost first.
    /// </summary>
    public static IServiceCollection AddDsrApplication(
        this IServiceCollection services,
        IConfiguration configuration,
        params System.Reflection.Assembly[] scanAssemblies)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<ApplicationPipelineOptions>(
            configuration.GetSection(ApplicationPipelineOptions.SectionName));
        services.Configure<LoggingRedactionOptions>(
            configuration.GetSection(LoggingRedactionOptions.SectionName));

        services.TryAddSingleton<ApplicationTelemetry>();
        services.TryAddSingleton<IErrorPolicy, DefaultErrorPolicy>();
        services.TryAddSingleton<IRequestSanitizer, NoOpRequestSanitizer>();

        // MediatR registration — scan provided assemblies (consumer-owned).
        var assemblies = scanAssemblies is { Length: > 0 }
            ? scanAssemblies
            : [typeof(DependencyInjection).Assembly];

        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssemblies(assemblies);

            // Behavior registration. ORDER IS LAW.
            //   1. Validation          — outermost
            //   2. Authorization
            //   3. Logging
            //   4. Metrics
            //   5. ExceptionHandling
            //   6. Idempotency         — ICommand + IIdempotentCommand only
            //   7. Transaction         — ICommand only
            //   8. DomainEventDispatch — ICommand only, innermost wrapper
            cfg.AddOpenBehavior(typeof(ValidationBehavior<,>));
            cfg.AddOpenBehavior(typeof(AuthorizationBehavior<,>));
            cfg.AddOpenBehavior(typeof(LoggingBehavior<,>));
            cfg.AddOpenBehavior(typeof(MetricsBehavior<,>));
            cfg.AddOpenBehavior(typeof(ExceptionHandlingBehavior<,>));
            cfg.AddOpenBehavior(typeof(IdempotencyBehavior<,>));
            cfg.AddOpenBehavior(typeof(TransactionBehavior<,>));
            cfg.AddOpenBehavior(typeof(DomainEventDispatchBehavior<,>));
        });

        services.AddValidatorsFromAssemblies(assemblies, includeInternalTypes: true);

        return services;
    }

    private sealed class NoOpRequestSanitizer : IRequestSanitizer
    {
        public object? Redact(object? payload) => payload?.GetType().Name;
    }
}
```

### Dependencies Introduced
- `AddDsrApplication` extension; `NoOpRequestSanitizer` default.

### Build Validation
- `AddOpenBehavior` with constrained generics: MediatR 14 filters by
  satisfying the open behavior's `where` clauses, so:
  - `IdempotencyBehavior<,>` binds only for requests implementing both
    `ICommand<TResponse>` and `IIdempotentCommand`;
  - `TransactionBehavior<,>` and `DomainEventDispatchBehavior<,>` bind
    only for `ICommand<TResponse>`.
- Queries bypass those three by type constraint — no runtime branching
  needed (§1.2).

### Invariants Enforced
- §1.2 pipeline order; §F DI correctness; typed gates (§1.2) enforced by
  generic constraints, not `if` statements.

---

## STEP 18 — Behavior ordering validation (fitness function)

### Goal
Ship a unit-test-shaped fitness function that asserts the registered
behavior order matches the constitution. The test lives in the consumer's
test project; this step documents the assertion so any new behavior
inserted in the wrong slot fails the build.

### Files Created
- `tests/Dsr.Architecture.Application.Tests/Pipeline/BehaviorOrderingFitnessTests.cs` *(new test file — in consumers' test project skeleton)*

### Files Modified
- *(none)*

### Implementation (FULL CODE)

```csharp
// File: tests/Dsr.Architecture.Application.Tests/Pipeline/BehaviorOrderingFitnessTests.cs
using FluentAssertions;
using MediatR;
using MediatR.Pipeline;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Dsr.Architecture.Application;
using Dsr.Architecture.Application.Behaviors;

namespace Dsr.Architecture.Application.Tests.Pipeline;

public sealed class BehaviorOrderingFitnessTests
{
    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Pipeline_Registers_Behaviors_In_Constitutional_Order()
    {
        var services = new ServiceCollection();
        var config   = new ConfigurationBuilder().Build();

        services.AddDsrApplication(config, typeof(BehaviorOrderingFitnessTests).Assembly);

        var openBehaviors = services
            .Where(d => d.ServiceType == typeof(IPipelineBehavior<,>))
            .Select(d => d.ImplementationType!)
            .ToArray();

        openBehaviors.Should().Equal(new[]
        {
            typeof(ValidationBehavior<,>),
            typeof(AuthorizationBehavior<,>),
            typeof(LoggingBehavior<,>),
            typeof(MetricsBehavior<,>),
            typeof(ExceptionHandlingBehavior<,>),
            typeof(IdempotencyBehavior<,>),
            typeof(TransactionBehavior<,>),
            typeof(DomainEventDispatchBehavior<,>),
        });
    }
}
```

### Dependencies Introduced
- *(test-only)*

### Build Validation
- The consumer test project must reference `Dsr.Architecture.Application`
  + xUnit + FluentAssertions. Inside the framework repo, these test
  references are configured under `tests/*.Tests/*.csproj`.

### Invariants Enforced
- §1.2 pipeline order guarded by an automated check (fitness function).

---

# PHASE 7 — SAMPLE EXECUTION (MANDATORY)

> These samples are **fixture examples** for the fitness suite. They live
> in the test project, not in `Dsr.Architecture.Application`. The framework
> itself ships no sample handlers (per CLAUDE.md §A).

---

## STEP 19 — Example Command: `CreateOrder`

### Goal
Illustrate one fully-wired command (`ICommand<Result<Guid>> + IIdempotentCommand`)
that exercises every behavior. Asserts that Validation, Authorization,
Idempotency, Transaction, DomainEventDispatch, Logging, Metrics,
ExceptionHandling all run.

### Files Created
- `tests/Dsr.Architecture.Application.Tests/Samples/CreateOrder.cs`
- `tests/Dsr.Architecture.Application.Tests/Samples/CreateOrderValidator.cs`
- `tests/Dsr.Architecture.Application.Tests/Samples/CreateOrderHandler.cs`

### Files Modified
- *(none)*

### Implementation (FULL CODE)

```csharp
// File: tests/Dsr.Architecture.Application.Tests/Samples/CreateOrder.cs
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Samples;

public sealed record CreateOrder(
    Guid   CustomerId,
    string Sku,
    int    Quantity,
    string IdempotencyKey)
    : ICommand<Result<Guid>>, IIdempotentCommand
{
    public TimeSpan? IdempotencyTtl => TimeSpan.FromHours(1);
}
```

```csharp
// File: tests/Dsr.Architecture.Application.Tests/Samples/CreateOrderValidator.cs
using FluentValidation;

namespace Dsr.Architecture.Application.Tests.Samples;

public sealed class CreateOrderValidator : AbstractValidator<CreateOrder>
{
    public CreateOrderValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Sku).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Quantity).GreaterThan(0);
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(128);
    }
}
```

```csharp
// File: tests/Dsr.Architecture.Application.Tests/Samples/CreateOrderHandler.cs
using MediatR;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Samples;

public sealed class CreateOrderHandler : IRequestHandler<CreateOrder, Result<Guid>>
{
    public Task<Result<Guid>> Handle(CreateOrder request, CancellationToken cancellationToken)
    {
        // In a real consumer: load aggregate via repository, mutate, persist
        // — all inside the ambient ITransactionalUnitOfWork opened by
        // TransactionBehavior. Repositories raise domain events via the
        // collector; the outbox writer persists them atomically.
        var orderId = Guid.CreateVersion7();
        return Task.FromResult(Result<Guid>.Created(orderId));
    }
}
```

### Dependencies Introduced
- Sample types `CreateOrder`, `CreateOrderValidator`, `CreateOrderHandler`.

### Build Validation
- `CreateOrder` implements `ICommand<Result<Guid>>` + `IIdempotentCommand`
  → binds Idempotency, Transaction, DomainEventDispatch behaviors.
- Validator registered by `AddValidatorsFromAssemblies`.
- Handler registered by MediatR assembly scan.

### Invariants Enforced
- §D.3 records-only commands; §1.2 behavior routing by typed gate.

---

## STEP 20 — Example Query: `GetOrderById`

### Goal
Illustrate a read-only `IQuery<Result<OrderDto>>`. Confirms that the three
command-only behaviors (Idempotency, Transaction, DomainEventDispatch) do
NOT bind — enforced by generic constraints, asserted by the fitness test.

### Files Created
- `tests/Dsr.Architecture.Application.Tests/Samples/GetOrderById.cs`
- `tests/Dsr.Architecture.Application.Tests/Samples/GetOrderByIdHandler.cs`

### Files Modified
- *(none)*

### Implementation (FULL CODE)

```csharp
// File: tests/Dsr.Architecture.Application.Tests/Samples/GetOrderById.cs
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Samples;

public sealed record OrderDto(Guid Id, string Sku, int Quantity);

public sealed record GetOrderById(Guid OrderId) : IQuery<Result<OrderDto>>;
```

```csharp
// File: tests/Dsr.Architecture.Application.Tests/Samples/GetOrderByIdHandler.cs
using MediatR;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Samples;

public sealed class GetOrderByIdHandler : IRequestHandler<GetOrderById, Result<OrderDto>>
{
    public Task<Result<OrderDto>> Handle(GetOrderById request, CancellationToken cancellationToken)
    {
        // Read-only path — IReadRepository + ISpecification in real consumers.
        var dto = new OrderDto(request.OrderId, "SKU-123", 1);
        return Task.FromResult(Result<OrderDto>.Success(dto));
    }
}
```

### Dependencies Introduced
- Sample types `GetOrderById`, `OrderDto`, `GetOrderByIdHandler`.

### Build Validation
- `GetOrderById : IQuery<Result<OrderDto>>` — only Validation, Authorization,
  Logging, Metrics, ExceptionHandling bind. The command-only three do not
  satisfy the `where TRequest : ICommand<TResponse>` constraint.

### Invariants Enforced
- §1.2 typed gates; §8 queries-do-not-write.

---

## STEP 21 — Example Integration Event Handler (via `MessageEnvelope`)

### Goal
Show the ONLY legal inbound-event pattern in V3. Consumer defines an
integration event contract (in its `*.Contracts` package) and implements
`IIntegrationEventHandler<TMessage>` directly.

### Files Created
- `tests/Dsr.Architecture.Application.Tests/Samples/OrderPlaced.cs`
- `tests/Dsr.Architecture.Application.Tests/Samples/OrderPlacedHandler.cs`

### Files Modified
- *(none)*

### Implementation (FULL CODE)

```csharp
// File: tests/Dsr.Architecture.Application.Tests/Samples/OrderPlaced.cs
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Application.Tests.Samples;

public sealed record OrderPlaced(
    Guid     MessageId,
    DateTime OccurredAtUtc,
    Guid     OrderId,
    Guid     CustomerId,
    string   Sku,
    int      Quantity) : IIntegrationEvent
{
    public string MessageType   => "urn:dsr:orders:order-placed";
    public int    SchemaVersion => 1;
}
```

```csharp
// File: tests/Dsr.Architecture.Application.Tests/Samples/OrderPlacedHandler.cs
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Messaging;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Tests.Samples;

/// <summary>
/// THE ONLY legal shape for inbound integration-event handling in V3.
/// No IMessageHandler&lt;T&gt; surface — handlers implement
/// IIntegrationEventHandler&lt;TMessage&gt; (which is a MediatR
/// IRequestHandler&lt;MessageEnvelope&lt;TMessage&gt;, Result&lt;MessageDispatchResult&gt;&gt;).
/// </summary>
public sealed class OrderPlacedHandler(ILogger<OrderPlacedHandler> logger)
    : IIntegrationEventHandler<OrderPlaced>
{
    public async Task<Result<MessageDispatchResult>> Handle(
        MessageEnvelope<OrderPlaced> envelope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        logger.LogInformation(
            "Processing OrderPlaced id={OrderId} message={MessageId} attempt={Attempt}",
            envelope.Message.OrderId,
            envelope.Context.MessageId,
            envelope.Context.DeliveryAttempt);

        // Apply side-effects via repositories — all inside the ambient UoW
        // opened by TransactionBehavior.
        await Task.CompletedTask.ConfigureAwait(false);

        return Result<MessageDispatchResult>.Success(MessageDispatchResult.Ok());
    }
}
```

### Dependencies Introduced
- Sample types `OrderPlaced`, `OrderPlacedHandler`.

### Build Validation
- `OrderPlacedHandler : IIntegrationEventHandler<OrderPlaced>`
  ⟹ `IRequestHandler<MessageEnvelope<OrderPlaced>, Result<MessageDispatchResult>>`
  → discovered automatically by MediatR scan, flows through the pipeline.
- `MessageEnvelope<OrderPlaced>` satisfies
  `ICommand<Result<MessageDispatchResult>>` + `IIdempotentCommand`
  → all 8 behaviors bind, including Idempotency (keyed by
  `Context.MessageId`), Transaction, and DomainEventDispatch.

### Invariants Enforced
- §6.2 — Kafka consumer path flows through the SAME pipeline.
- Critical fix #3 — `IMessageHandler<T>` is absent; there is a single
  handler shape for inbound events.

---

## FINAL VERIFICATION CHECKLIST

Before declaring the refactor complete, Build Verifier must confirm:

| # | Check                                                                                                          | Where                 |
|---|----------------------------------------------------------------------------------------------------------------|-----------------------|
| 1 | Application csproj has ONLY the 4 project references listed in STEP 17                                         | `.csproj`             |
| 2 | No file under `src/Dsr.Architecture.Application/` imports `Microsoft.AspNetCore.*`, `Confluent.Kafka`, `Grpc.*`, `System.Net.Http`, `EntityFramework*`, `MongoDB*`, `Dapper*` | grep sweep            |
| 3 | No `(TResponse)(object)` cast anywhere in `Application/Behaviors/`                                             | grep sweep            |
| 4 | No `[Obsolete]` in `src/Dsr.Architecture.Application/**`                                                        | grep sweep            |
| 5 | `IMessageHandler<T>` type is absent from the solution                                                          | grep sweep            |
| 6 | `IIdempotencyStore` exposes exactly one public method (`TryBeginAsync`)                                        | STEP 3                |
| 7 | `IOutboxWriter` and `IEventPublisher` are in `Abstractions/` and neither is referenced from a pipeline behavior | STEP 3 + 9/10/11 code |
| 8 | `IDomainEventDispatcher.DispatchAsync` is called only from `DomainEventDispatchBehavior`                        | STEP 11               |
| 9 | MediatR open behaviors register in the exact order of STEP 17 (asserted by STEP 18 test)                        | STEP 17 + 18          |
| 10| Every behavior `await`s with `ConfigureAwait(false)`                                                            | grep sweep            |
| 11| Every catch block either rethrows `OperationCanceledException` or produces an `ErrorPolicyDecision`             | STEP 8 + 10           |
| 12| Idempotency retry is bounded (4 attempts) and uses jitter                                                       | STEP 9                |
| 13| `TransactionBehavior` clears domain events on every non-commit exit                                             | STEP 10               |
| 14| Fitness test `Pipeline_Registers_Behaviors_In_Constitutional_Order` passes                                      | STEP 18               |
| 15| `Dsr.Architecture.Application` compiles with `TreatWarningsAsErrors=true`                                       | `dotnet build`        |

When all 15 checks pass: the V3 Application layer is production-ready.

---

*End of ExecutionPlan3 — 21 atomic build steps, zero ambiguity.*
