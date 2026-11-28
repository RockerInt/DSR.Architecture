# `Dsr.Architecture.Application` — Upgrade Blueprint Plan

> **Source review:** `docs/Refactors/Application/ReviewReport.md`
> **Target state:** Production-grade, EDA-ready, AOT-safe, transport-agnostic
> Application layer for DSR.Architecture.
> **Audience:** Framework maintainers executing the refactor; downstream
> consumer teams migrating to the new surface.
> **Status:** Blueprint — implementation-ready. No prose where code suffices.

---

## 1. Target Architecture (L3 — Executable)

### 1.1 Final Folder Structure

```
src/Dsr.Architecture.Application/
├── Abstractions/
│   ├── ICurrentUserService.cs
│   ├── ICorrelationContext.cs
│   ├── ICorrelationContextInitializer.cs   # write-side split
│   ├── IUseCaseAuthorizer.cs
│   ├── IUseCaseMetrics.cs
│   ├── IDomainEventDispatcher.cs           # NEW
│   ├── IIdempotencyStore.cs                # REDESIGNED
│   ├── IIdempotencyReservation.cs          # NEW
│   ├── IRequestSanitizer.cs                # NEW
│   └── IErrorPolicy.cs                     # Transport-free
├── ErrorHandling/
│   ├── ErrorCategory.cs                    # semantic only
│   ├── ErrorPolicyDecision.cs
│   └── DefaultErrorPolicy.cs
├── Behaviors/
│   ├── ValidationBehavior.cs
│   ├── AuthorizationBehavior.cs
│   ├── LoggingBehavior.cs
│   ├── MetricsBehavior.cs
│   ├── ExceptionHandlingBehavior.cs
│   ├── IdempotencyBehavior.cs              # REDESIGNED
│   ├── TransactionBehavior.cs              # REDESIGNED
│   └── DomainEventDispatchBehavior.cs      # NEW
├── UseCases/
│   ├── IUseCase.cs                         # marker only, no dynamic
│   ├── ICommand.cs
│   ├── IQuery.cs
│   └── IIdempotentCommand.cs
├── Messaging/
│   ├── IMessageHandler.cs                  # NEW — EDA parity
│   ├── IMessageContext.cs
│   ├── MessageDispatchResult.cs
│   └── MessageHandlerDispatcher.cs
├── Results/
│   └── ResultFactory.cs                    # NEW — type-safe response factory
├── Validation/
│   └── FluentValidationResultExtensions.cs # moved + renamed file
├── Settings/
│   ├── ApplicationPipelineOptions.cs
│   └── LoggingRedactionOptions.cs          # NEW
├── Telemetry/
│   └── ApplicationTelemetry.cs             # single ActivitySource + Meter
└── DependencyInjection.cs
```

### 1.2 Key Contracts (signatures only)

```csharp
// ===== UseCases =====
public interface IUseCase<out TResponse> : IRequest<TResponse>
    where TResponse : IResult;

public interface ICommand<out TResponse> : IUseCase<TResponse>
    where TResponse : IResult;

public interface IQuery<out TResponse> : IUseCase<TResponse>
    where TResponse : IResult;

public interface IIdempotentCommand
{
    string IdempotencyKey { get; }
    TimeSpan? IdempotencyTtl => null;   // optional override
}

// ===== Error policy (transport-agnostic) =====
public enum ErrorCategory
{
    Success,
    Validation,
    NotFound,
    Conflict,
    Unauthorized,
    Forbidden,
    Transient,
    BusinessRule,
    Critical
}

public sealed record ErrorPolicyDecision(
    Result.Result Result,
    ErrorCategory Category,
    bool LogAsError,
    bool LogAsWarning,
    bool ShouldRetry,
    TimeSpan? RetryAfter,
    bool IsReplay);

public interface IErrorPolicy
{
    ErrorPolicyDecision HandleDomainException(DomainException exception);
    ErrorPolicyDecision HandleDomainError(Error domainError);
    ErrorPolicyDecision HandleException(Exception exception);
    ErrorPolicyDecision FromResult(IResult result);
}

// ===== Idempotency (atomic reserve) =====
public interface IIdempotencyReservation : IAsyncDisposable
{
    string Key { get; }
    bool IsOwner { get; }                    // true → caller runs handler
    IResult? Existing { get; }               // non-null when !IsOwner
    Task CompleteAsync(IResult result, CancellationToken ct = default);
}

public interface IIdempotencyStore
{
    Task<IIdempotencyReservation> TryBeginAsync(
        string key,
        TimeSpan? ttl,
        CancellationToken cancellationToken = default);
}

// ===== Domain event dispatch =====
public interface IDomainEventDispatcher
{
    Task DispatchAsync(
        IReadOnlyCollection<IDomainEvent> events,
        CancellationToken cancellationToken = default);
}

// ===== Messaging parity (EDA) =====
public interface IMessageHandler<in TMessage>
    where TMessage : IIntegrationEvent
{
    Task<MessageDispatchResult> HandleAsync(
        TMessage message,
        IMessageContext context,
        CancellationToken cancellationToken);
}

public interface IMessageContext
{
    string MessageId { get; }
    string CorrelationId { get; }
    EnvelopeHeaders Headers { get; }
    int DeliveryAttempt { get; }
}

public sealed record MessageDispatchResult(
    bool Success,
    bool Retry,
    TimeSpan? RetryDelay,
    string? Reason,
    Exception? Exception = null);

// ===== Safe result factory =====
public static class ResultFactory
{
    public static TResponse ForResponse<TResponse>(IResult source)
        where TResponse : IResult;
    public static TResponse Failure<TResponse>(ErrorCategory cat, string msg)
        where TResponse : IResult;
}

// ===== Request sanitization =====
public interface IRequestSanitizer
{
    object? Redact(object? payload);
}
```

### 1.3 Behavior Pipeline (ordered, typed)

```
outermost
│
├── ValidationBehavior<TReq, TRes>
│     where TReq : IUseCase<TRes>
│
├── AuthorizationBehavior<TReq, TRes>
│     where TReq : IUseCase<TRes>
│
├── LoggingBehavior<TReq, TRes>              (Activity span start)
│
├── MetricsBehavior<TReq, TRes>              (counter/histogram via Meter)
│
├── ExceptionHandlingBehavior<TReq, TRes>    (rethrows OCE)
│
├── IdempotencyBehavior<TReq, TRes>          (only when IIdempotentCommand)
│     where TReq : ICommand<TRes>, IIdempotentCommand
│
├── TransactionBehavior<TReq, TRes>          (only ICommand, true txn)
│     where TReq : ICommand<TRes>
│
├── DomainEventDispatchBehavior<TReq, TRes>  (only ICommand, inside txn)
│     where TReq : ICommand<TRes>
│
└── Handler
innermost
```

**Rule:** `IQuery<TRes>` bypasses `Idempotency`, `Transaction`, and
`DomainEventDispatch` via generic constraints.

### 1.4 Interaction Diagrams

#### Command (HTTP) — happy path with events

```
Client ─► API controller ─► IMediator.Send(command)
  │
  └─► Validation  ─┐
       Authorization (claims + IUseCaseAuthorizer<TReq>)
       Logging      (starts Activity, correlation, sanitized payload)
       Metrics      (starts histogram)
       ExceptionHandling
       IdempotencyBehavior.TryBeginAsync(key)
         ├─ Existing? → return cached IResult
         └─ Owner →
              TransactionBehavior:
                ITransactionalUnitOfWork.ExecuteInTransactionAsync(async ct =>
                {
                   response = await next();              // Handler
                   if (response.IsSuccess) {
                      await DomainEventDispatchBehavior.Dispatch(
                          events, ct);                   // OUTBOX WRITE IN TXN
                   }
                })
              IdempotencyBehavior.CompleteAsync(response)
       Metrics.Record(status, elapsed)
       Logging.End(Activity, result category)
  ◄─ Result.ForResponse<TResponse>
```

#### Query flow

```
Client ─► API ─► IMediator.Send(query)
  │
  └─► Validation ─► Authorization ─► Logging ─► Metrics
       ExceptionHandling ─► Handler (read-only, no UoW, no events)
  ◄─ Result<T>
```

#### Kafka consumer flow (single execution pipeline)

```
Kafka ─► Consumer loop
  │
  ├─► Deserialize EventEnvelope<TMessage>
  ├─► IInboxStore.TryMarkReceivedAsync(messageId, ct)
  │       ├─ duplicate → commit offset, skip
  │       └─ owner →
  │             MessageHandlerDispatcher:
  │               Validation → Authorization (system principal)
  │                 → Logging (Activity w/ traceparent from headers)
  │                 → Metrics → ExceptionHandling
  │                 → IdempotencyBehavior (TReq = wrapped command)
  │                 → TransactionBehavior
  │                     ├── IMessageHandler<TMessage>.HandleAsync
  │                     └── DomainEventDispatchBehavior (outbox)
  │                 → IInbox.CompleteAsync(messageId)
  ├─► On MessageDispatchResult.Retry → requeue with backoff
  ├─► On fatal failure → DLQ
  └─► Commit offset only after inbox completion
```

---

## 2. Core Design Decisions (Non-Negotiables)

| # | Rule                                                       | Rationale                                                                                       | Enforcement                                                                                       |
|---|------------------------------------------------------------|-------------------------------------------------------------------------------------------------|---------------------------------------------------------------------------------------------------|
| 1 | **No `dynamic` anywhere in public API.**                   | Violates §F.1. Breaks AOT, trimming, static type safety.                                        | Roslyn analyzer `DSR0001`. CI `ApiCompat`. `governance/abstraction-leakage-detector`.            |
| 2 | **No abstract base classes in `Abstractions/` or `UseCases/`.** | §E.2. Inheritance-coupled frameworks block adoption.                                            | Analyzer `DSR0002`. Architecture test `ArchUnitNet`: `Types().That().ResideInNamespace("UseCases").Should().NotBeAbstract()`. |
| 3 | **All behavior responses flow through `ResultFactory.ForResponse<TResponse>`.** | `(TResponse)(object)` throws on `Result<T>`. Type safety is constitutional.                     | Analyzer `DSR0003` bans `(TResponse)(object)` in `Dsr.Architecture.*`. Unit tests.               |
| 4 | **Commands are atomic: aggregate write + outbox + idempotency in one transaction.** | At-least-once EDA demands atomicity; otherwise exactly-once becomes a lie.                      | Integration tests (§K.2.13, `testing/eda`). `ITransactionalUnitOfWork` is the only txn primitive. |
| 5 | **Idempotency is a first-class invariant.**                 | `IIdempotentCommand` must use atomic reserve. No TOCTOU.                                        | Analyzer `DSR0004` forbids naïve `GetAsync/SaveAsync` patterns. `distributed-systems/failure-mode-validator`. |
| 6 | **Application is transport-agnostic.**                      | No HTTP status codes; no Kafka types; no gRPC codes. `ErrorCategory` is the lingua franca.      | Analyzer `DSR0005` forbids `System.Net.HttpStatusCode` / `Microsoft.AspNetCore.*` in `Application.*`. |
| 7 | **Logging redacts by default.**                              | PII/PCI exposure at framework default is unacceptable.                                          | `IRequestSanitizer` is mandatory. `LoggingRedactionOptions.PayloadLogging = false` default.       |
| 8 | **Cancellation is cooperative.**                             | `OperationCanceledException` where `ct.IsCancellationRequested` rethrows.                       | Test `ExceptionHandlingBehavior_Should_Rethrow_When_OCE_And_CTCanceled`.                          |
| 9 | **No duplicate BCL abstractions.**                           | `ITimeProviderService` ≡ `TimeProvider`. §H removal bias.                                       | Deleted in cleanup phase.                                                                         |
| 10| **Pipeline behaviors are stateless and allocation-disciplined.** | High-RPS hot path.                                                                              | BenchmarkDotNet baselines (`performance/hot-path-optimizer`).                                     |

---

## 3. Code-Level Blueprint

### 3.1 UseCase Model

**Before:**

```csharp
public interface IUseCase<TResponse> : IRequest<TResponse>
    where TResponse : IResult
{
    public dynamic? Request { get; set; }   // ❌ §F.1
}

public abstract class UseCase<TResponse>(object? request = null)
    : IUseCase<TResponse>
    where TResponse : IResult
{
    public dynamic? Request { get; set; } = request;   // ❌
}

public abstract class UseCase<TRequest, TResponse>
    : UseCase<TResponse>, IUseCase<TRequest, TResponse>
    where TResponse : IResult
{
    public UseCase(TRequest? request) : base(request) => Request = request;
    public new TRequest? Request { get => (TRequest?)base.Request; set => base.Request = value; }
}
```

**After:**

```csharp
namespace Dsr.Architecture.Application.UseCases;

/// <summary>Marker for any use-case request returning <typeparamref name="TResponse"/>.</summary>
public interface IUseCase<out TResponse> : IRequest<TResponse>
    where TResponse : IResult;

/// <summary>Marker for write-side use cases (apply Transaction + Outbox).</summary>
public interface ICommand<out TResponse> : IUseCase<TResponse>
    where TResponse : IResult;

/// <summary>Marker for read-side use cases (no Transaction, no events).</summary>
public interface IQuery<out TResponse> : IUseCase<TResponse>
    where TResponse : IResult;

/// <summary>Opt-in marker making a command exactly-once for a given key.</summary>
public interface IIdempotentCommand
{
    string IdempotencyKey { get; }
    TimeSpan? IdempotencyTtl => null;
}
```

**Consumer migration example:**

```csharp
// Before (v1.0.x)
public sealed class CreateOrder : Command<CreateOrderRequest, Result<Guid>>
{
    public CreateOrder(CreateOrderRequest req) : base(req) {}
}

// After (v2.0)
public sealed record CreateOrder(CreateOrderRequest Request)
    : ICommand<Result<Guid>>;
```

No abstract base. Immutable. Supports record equality for idempotency-hash
heuristics. AOT-safe.

---

### 3.2 Pipeline Behaviors — Remove Unsafe Casts

**Before (`ValidationBehavior.cs:60`):**

```csharp
return (TResponse)(object)Result.Result.Invalid(errors);   // ❌
```

**After — `ResultFactory` + behavior:**

```csharp
namespace Dsr.Architecture.Application.Results;

public static class ResultFactory
{
    /// <summary>
    /// Converts an <see cref="IResult"/> to the pipeline's TResponse type.
    /// Handles both <c>Result.Result</c> and <c>Result&lt;T&gt;</c>.
    /// </summary>
    public static TResponse ForResponse<TResponse>(IResult source)
        where TResponse : IResult
    {
        if (source is TResponse matched)
            return matched;

        // TResponse = Result.Result (non-generic)
        if (typeof(TResponse) == typeof(Result.Result))
            return (TResponse)(object)ToResult(source);

        // TResponse = Result<T>
        var tRes = typeof(TResponse);
        if (tRes.IsGenericType && tRes.GetGenericTypeDefinition() == typeof(Result<>))
        {
            var payloadType = tRes.GetGenericArguments()[0];
            return (TResponse)ResultBridge.FromFailure(payloadType, source);
        }

        throw new InvalidOperationException(
            $"Unsupported TResponse '{tRes}'. Expected Result.Result or Result<T>.");
    }

    public static TResponse Failure<TResponse>(ErrorCategory category, string message)
        where TResponse : IResult
        => ForResponse<TResponse>(category switch
        {
            ErrorCategory.Validation    => Result.Result.Invalid(new Error { Message = message }),
            ErrorCategory.NotFound      => Result.Result.NotFound(message),
            ErrorCategory.Conflict      => Result.Result.Conflict(message),
            ErrorCategory.Unauthorized  => Result.Result.Unauthorized(message),
            ErrorCategory.Forbidden     => Result.Result.Forbidden(message),
            ErrorCategory.Transient     => Result.Result.Unavailable(message),
            ErrorCategory.Critical      => Result.Result.CriticalError(message),
            _                            => Result.Result.Error(message),
        });

    private static Result.Result ToResult(IResult source)
        => source as Result.Result
           ?? Result.Result.Error(source.ErrorMessages.FirstOrDefault() ?? "Error");
}

// Support bridge — lives in Result project (one-time change)
internal static class ResultBridge
{
    public static IResult FromFailure(Type payloadType, IResult source)
    {
        var openMethod = typeof(Result<>).MakeGenericType(payloadType)
            .GetMethod(nameof(Result<object>.FromFailure),
                       BindingFlags.Public | BindingFlags.Static)!;
        return (IResult)openMethod.Invoke(null, new object?[] { source })!;
    }
}
```

**`Result<T>.FromFailure`** (added once to `Dsr.Architecture.Result`):

```csharp
public static Result<T> FromFailure(IResult source)
{
    if (source.IsSuccess)
        throw new ArgumentException("Source must be a failure result.", nameof(source));
    return new Result<T>(default!) { Status = source.Status, Errors = source.Errors.ToList() };
}
```

**Behavior usage (ValidationBehavior, after):**

```csharp
public async Task<TResponse> Handle(
    TRequest request,
    RequestHandlerDelegate<TResponse> next,
    CancellationToken ct)
{
    if (_validators.Length == 0)
        return await next().ConfigureAwait(false);

    var ctx = new ValidationContext<TRequest>(request);
    var failures = new List<Error>();

    for (var i = 0; i < _validators.Length; i++)
    {
        var r = await _validators[i].ValidateAsync(ctx, ct).ConfigureAwait(false);
        if (!r.IsValid) failures.AddRange(r.AsErrors());
    }

    if (failures.Count == 0)
        return await next().ConfigureAwait(false);

    _logger.LogWarning(
        "Validation failed for {Request} with {Count} errors",
        typeof(TRequest).Name, failures.Count);

    return ResultFactory.ForResponse<TResponse>(Result.Result.Invalid(failures));
}
```

Same pattern replaces every `(TResponse)(object)` site in
`AuthorizationBehavior`, `ExceptionHandlingBehavior`, `IdempotencyBehavior`,
`TransactionBehavior`.

---

### 3.3 TransactionBehavior — True Transactional UoW

**Before:**

```csharp
var response = await next().ConfigureAwait(false);
if (response.IsSuccess)
{
    try { await _unitOfWork.SaveChangesAsync(ct); }
    catch (Exception ex)
    {
        _logger.LogError(ex, "...");
        return (TResponse)(object)Result.Result.CriticalError("Failed to persist changes.");
    }
}
return response;
```

Problems: no rollback, no outbox atomicity, unsafe cast, not per-provider
portable.

**After — uses existing `ITransactionalUnitOfWork.ExecuteInTransactionAsync`:**

```csharp
public sealed class TransactionBehavior<TRequest, TResponse>(
    ITransactionalUnitOfWork uow,
    IDomainEventCollector events,
    ILogger<TransactionBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
    where TResponse : IResult
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        TResponse response = default!;
        Exception? handlerException = null;

        try
        {
            await uow.ExecuteInTransactionAsync(async innerCt =>
            {
                response = await next().ConfigureAwait(false);

                if (!response.IsSuccess)
                    throw new TransactionRollbackSentinel();   // rollback on failure

                // Events are emitted inside the same transaction (outbox-friendly)
                await events.FlushAsync(innerCt).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);

            return response;
        }
        catch (TransactionRollbackSentinel)
        {
            logger.LogDebug("Rolled back transaction for {Request} — handler returned failure.",
                typeof(TRequest).Name);
            return response;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            logger.LogWarning(ex, "Concurrency conflict for {Request}.", typeof(TRequest).Name);
            return ResultFactory.Failure<TResponse>(ErrorCategory.Conflict,
                "Concurrency conflict. Please retry.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Transaction failed for {Request}.", typeof(TRequest).Name);
            return ResultFactory.Failure<TResponse>(ErrorCategory.Critical,
                "Failed to persist changes.");
        }
    }

    private sealed class TransactionRollbackSentinel : Exception { }
}

public interface IDomainEventCollector
{
    void Collect(IDomainEvent evt);
    Task FlushAsync(CancellationToken ct);                   // delegates to outbox + in-process
}
```

**`DbUpdateConcurrencyException`** reference lives in
`Persistence.Abstractions` as a sealed wrapper type, not the EF type — to
preserve §C.2 provider-leak prohibition. The concrete provider maps its
native concurrency exception to the abstraction.

---

### 3.4 IdempotencyBehavior — Atomic Reservation

**Before — TOCTOU:**

```csharp
var existing = await _store.GetAsync(key, ct);
if (existing is not null) return (TResponse)existing;       // ❌
var response = await next();
await _store.SaveAsync(key, response, ct);                  // ❌ outside txn
return response;
```

**After — atomic reservation, TTL-aware, same-txn completion:**

```csharp
public sealed class IdempotencyBehavior<TRequest, TResponse>(
    IIdempotencyStore store,
    ILogger<IdempotencyBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>, IIdempotentCommand
    where TResponse : IResult
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        var key = request.IdempotencyKey;
        if (string.IsNullOrWhiteSpace(key))
            return await next().ConfigureAwait(false);

        await using var reservation =
            await store.TryBeginAsync(key, request.IdempotencyTtl, ct).ConfigureAwait(false);

        if (!reservation.IsOwner)
        {
            logger.LogInformation(
                "Idempotent replay for {Request} key {Key}; returning stored result.",
                typeof(TRequest).Name, key);
            return ResultFactory.ForResponse<TResponse>(reservation.Existing!);
        }

        var response = await next().ConfigureAwait(false);
        await reservation.CompleteAsync(response, ct).ConfigureAwait(false);
        return response;
    }
}
```

**Concrete contract shape for the store (EF Core reference implementation):**

```csharp
public sealed class EfIdempotencyStore(IdempotencyDbContext db) : IIdempotencyStore
{
    public async Task<IIdempotencyReservation> TryBeginAsync(
        string key, TimeSpan? ttl, CancellationToken ct)
    {
        // UPSERT with unique constraint on key:
        //   INSERT ... ON CONFLICT DO NOTHING RETURNING xmin
        // If insert returned 0 rows, read existing.
        var inserted = await db.Idempotency
            .Where(x => x.Key == key)
            .ExecuteInsertAsync(new IdempotencyRecord { Key = key, ExpiresAt = Now() + ttl }, ct);

        if (inserted)
            return new Reservation(db, key, owner: true, existing: null);

        var existing = await db.Idempotency.SingleAsync(x => x.Key == key, ct);
        if (existing.IsComplete)
            return new Reservation(db, key, owner: false, existing: existing.Deserialize());

        // In-flight: either wait with timeout or treat as conflict.
        throw new IdempotencyConflictException(key);
    }
}
```

The reservation is committed **within the same transaction** as the aggregate
(`TransactionBehavior` wraps `IdempotencyBehavior` on the inside per §1.3).

---

### 3.5 Error Policy — Remove HTTP Coupling

**Before:**

```csharp
public sealed record ErrorPolicyDecision(
    Result.Result Result,
    int HttpStatusCode,               // ❌ transport leak
    bool LogAsError, bool LogAsWarning,
    bool ShouldRetry, TimeSpan? RetryAfter,
    bool IsReplay);
```

**After:**

```csharp
public enum ErrorCategory
{
    Success,
    Validation,
    NotFound,
    Conflict,
    Unauthorized,
    Forbidden,
    Transient,
    BusinessRule,
    Critical
}

public sealed record ErrorPolicyDecision(
    Result.Result Result,
    ErrorCategory Category,
    bool LogAsError,
    bool LogAsWarning,
    bool ShouldRetry,
    TimeSpan? RetryAfter,
    bool IsReplay);

public sealed class DefaultErrorPolicy : IErrorPolicy
{
    public ErrorPolicyDecision FromResult(IResult result)
    {
        var cat = result.Status switch
        {
            ResultStatus.Ok or ResultStatus.Created or ResultStatus.NoContent
                => ErrorCategory.Success,
            ResultStatus.Invalid      => ErrorCategory.Validation,
            ResultStatus.NotFound     => ErrorCategory.NotFound,
            ResultStatus.Conflict     => ErrorCategory.Conflict,
            ResultStatus.Unauthorized => ErrorCategory.Unauthorized,
            ResultStatus.Forbidden    => ErrorCategory.Forbidden,
            ResultStatus.Unavailable  => ErrorCategory.Transient,
            ResultStatus.CriticalError => ErrorCategory.Critical,
            _                          => ErrorCategory.Critical
        };

        var shouldRetry = cat is ErrorCategory.Transient;
        var concrete = result as Result.Result
                        ?? Result.Result.Error(result.ErrorMessages.FirstOrDefault() ?? "Error");

        return new ErrorPolicyDecision(
            Result: concrete,
            Category: cat,
            LogAsError: cat is ErrorCategory.Critical or ErrorCategory.BusinessRule,
            LogAsWarning: cat is not (ErrorCategory.Success or ErrorCategory.Critical),
            ShouldRetry: shouldRetry,
            RetryAfter: shouldRetry ? TimeSpan.FromSeconds(5) : null,
            IsReplay: false);
    }
    // ... other overloads mirror above
}
```

**Host-side mapping extension** (lives in `Dsr.Architecture.Api`, not
Application):

```csharp
public static class ErrorCategoryHttpMapping
{
    public static int ToHttpStatus(this ErrorCategory c) => c switch
    {
        ErrorCategory.Success       => StatusCodes.Status200OK,
        ErrorCategory.Validation    => StatusCodes.Status400BadRequest,
        ErrorCategory.NotFound      => StatusCodes.Status404NotFound,
        ErrorCategory.Conflict      => StatusCodes.Status409Conflict,
        ErrorCategory.Unauthorized  => StatusCodes.Status401Unauthorized,
        ErrorCategory.Forbidden     => StatusCodes.Status403Forbidden,
        ErrorCategory.Transient     => StatusCodes.Status503ServiceUnavailable,
        ErrorCategory.BusinessRule  => StatusCodes.Status422UnprocessableEntity,
        ErrorCategory.Critical or _ => StatusCodes.Status500InternalServerError,
    };
}
```

---

### 3.6 Domain Event Dispatching + Outbox Integration

**New abstractions:**

```csharp
// Application layer
public interface IDomainEventDispatcher
{
    Task DispatchAsync(
        IReadOnlyCollection<IDomainEvent> events,
        CancellationToken ct = default);
}

public interface IDomainEventCollector
{
    void Collect(IDomainEvent evt);
    IReadOnlyCollection<IDomainEvent> Pending { get; }
    Task FlushAsync(CancellationToken ct);
}
```

**Behavior (runs inside `TransactionBehavior`):**

```csharp
public sealed class DomainEventDispatchBehavior<TRequest, TResponse>(
    IDomainEventCollector collector,
    IDomainEventDispatcher dispatcher,
    ILogger<DomainEventDispatchBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
    where TResponse : IResult
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        var response = await next().ConfigureAwait(false);
        if (!response.IsSuccess) return response;

        var events = collector.Pending;
        if (events.Count > 0)
            await dispatcher.DispatchAsync(events, ct).ConfigureAwait(false);

        return response;
    }
}
```

**Outbox-backed dispatcher (lives in `Infrastructure.EDA`):**

```csharp
public sealed class OutboxDomainEventDispatcher(
    IOutboxStore outbox,
    IIntegrationEventMapper mapper,
    IInProcessEventDispatcher inProc,
    ApplicationTelemetry telemetry)
    : IDomainEventDispatcher
{
    public async Task DispatchAsync(
        IReadOnlyCollection<IDomainEvent> events, CancellationToken ct)
    {
        using var act = telemetry.Source.StartActivity("domain-events.dispatch");
        foreach (var domainEvt in events)
        {
            var integration = mapper.TryMap(domainEvt);
            if (integration is not null)
                await outbox.EnqueueAsync(OutboxRecord.From(integration), ct).ConfigureAwait(false);

            await inProc.PublishAsync(domainEvt, ct).ConfigureAwait(false);
        }
    }
}
```

Atomicity: `outbox.EnqueueAsync` uses the *same `DbContext` / session* as the
aggregate write. When `ITransactionalUnitOfWork` commits, both rows become
visible simultaneously. The outbox relay then publishes to Kafka after
commit (standard pattern).

---

## 4. EDA / Kafka Integration Blueprint

### 4.1 Consumer-side pipeline parity

```csharp
namespace Dsr.Architecture.Application.Messaging;

public interface IMessageHandler<in TMessage>
    where TMessage : IIntegrationEvent
{
    Task<MessageDispatchResult> HandleAsync(
        TMessage message,
        IMessageContext context,
        CancellationToken cancellationToken);
}

public interface IMessageContext
{
    string MessageId { get; }
    string CorrelationId { get; }
    EnvelopeHeaders Headers { get; }
    int DeliveryAttempt { get; }
}

public sealed record MessageDispatchResult(
    bool Success,
    bool Retry,
    TimeSpan? RetryDelay,
    string? Reason,
    Exception? Exception = null)
{
    public static MessageDispatchResult Ok() => new(true, false, null, null);
    public static MessageDispatchResult RetryLater(TimeSpan delay, string reason, Exception? ex = null)
        => new(false, true, delay, reason, ex);
    public static MessageDispatchResult DeadLetter(string reason, Exception? ex = null)
        => new(false, false, null, reason, ex);
}
```

### 4.2 Dispatcher (reuses Application pipeline)

```csharp
internal sealed class MessageHandlerDispatcher(
    IServiceProvider sp,
    IInboxStore inbox,
    ITransactionalUnitOfWork uow,
    IDomainEventCollector events,
    IErrorPolicy errorPolicy,
    IEnumerable<IRequestSanitizer> sanitizers,
    ApplicationTelemetry telemetry)
{
    public async Task<MessageDispatchResult> DispatchAsync<TMessage>(
        EventEnvelope<TMessage> envelope, CancellationToken ct)
        where TMessage : IIntegrationEvent
    {
        using var act = telemetry.Source.StartActivity(
            $"consume.{typeof(TMessage).Name}", ActivityKind.Consumer);
        act?.SetTag("messaging.message.id", envelope.Headers.MessageId);

        var inboxEntry = await inbox.TryMarkReceivedAsync(envelope.Headers.MessageId, ct);
        if (!inboxEntry.IsOwner) return MessageDispatchResult.Ok(); // duplicate

        var handler = sp.GetRequiredService<IMessageHandler<TMessage>>();
        var context = new MessageContext(envelope.Headers, envelope.DeliveryAttempt);

        try
        {
            MessageDispatchResult result = default!;
            await uow.ExecuteInTransactionAsync(async innerCt =>
            {
                result = await handler.HandleAsync(envelope.Payload, context, innerCt);
                if (result.Success)
                {
                    await events.FlushAsync(innerCt);
                    await inbox.CompleteAsync(envelope.Headers.MessageId, innerCt);
                }
                else
                {
                    throw new MessageHandlerFailure(result);
                }
            }, ct);
            return result;
        }
        catch (MessageHandlerFailure f) { return f.Result; }
        catch (Exception ex)
        {
            var decision = errorPolicy.HandleException(ex);
            return decision.ShouldRetry
                ? MessageDispatchResult.RetryLater(decision.RetryAfter ?? TimeSpan.FromSeconds(5),
                                                   decision.Category.ToString(), ex)
                : MessageDispatchResult.DeadLetter(decision.Category.ToString(), ex);
        }
    }
}
```

### 4.3 Outbox publisher + Inbox store contracts

Already defined in `Dsr.Architecture.Infrastructure.EDA.Abstractions`. Application
does **not** depend on Kafka — only on the `IIntegrationEvent` marker and
the `IOutboxStore`/`IInboxStore` abstractions.

### 4.4 Retry + DLQ Strategy

| Layer                | Strategy                                                                                      |
|----------------------|-----------------------------------------------------------------------------------------------|
| Transient failure    | `IErrorPolicy.HandleException` → `MessageDispatchResult.RetryLater(exponential backoff)`.    |
| Poison message       | After `maxDeliveryAttempts` → DLQ topic, metadata-enriched envelope.                          |
| Inbox deduplication  | Required before handler execution; commit offset only after inbox completion.                 |
| Outbox retry         | Relay implements independent retry with jittered backoff; exactly-once publishing to Kafka via partition-key + `idempotent producer`. |
| Schema evolution     | `IntegrationEvent` carries `schemaVersion`; consumers negotiate via envelope header.         |

### 4.5 Single execution pipeline

The same behavior set executes for:

- **HTTP:** `MediatR IRequest` → pipeline → handler.
- **Background jobs:** wrap job payload as `ICommand<T>`; pass to `IMediator`.
- **Kafka:** `MessageHandlerDispatcher` replays Validation / Authorization
  (system principal) / Logging / Metrics / Exception / Idempotency /
  Transaction / DomainEventDispatch / Handler via a parallel orchestrator
  that re-uses the `IPipelineBehavior<,>` collection.

**Shared code:** behaviors are transport-agnostic because they depend only on
`TRequest : IUseCase<TResponse>`. The Kafka dispatcher wraps a message into
a synthetic `IMessageCommand<TMessage>` that implements `ICommand<Result>`
and routes through the same pipeline.

---

## 5. Migration Plan (Zero-Risk Execution)

### Phase 1 — Safe Additive Refactors (no break, minor bump 1.1.0)

| Change                                                              | Tier | Compatibility           |
|---------------------------------------------------------------------|------|--------------------------|
| Add `ResultFactory`                                                 | T2   | Additive.                |
| Add `Result<T>.FromFailure`                                         | T2   | Additive.                |
| Add `ErrorCategory` enum + new `ErrorPolicyDecision` ctor overload  | T2   | Keep old ctor `[Obsolete("Use ErrorCategory", false)]`; new ctor adds property. |
| Add `IDomainEventDispatcher`, `IDomainEventCollector`               | T2   | Additive, default no-op implementation registered. |
| Add `IIdempotencyReservation` + new `TryBeginAsync` overload        | T2   | Keep `GetAsync`/`SaveAsync` `[Obsolete]`. Adapter binds old to new. |
| Add `IMessageHandler<>`, `IMessageContext`, dispatcher              | T2   | Fully additive, off by default. |
| Introduce `ApplicationTelemetry` (ActivitySource + Meter)           | T2   | Additive.                |
| Introduce `IRequestSanitizer` + `LoggingRedactionOptions` default=false | T2 | Payload logging remains opt-in; existing behavior unchanged until flag flipped at 2.0. |

**Rollback:** revert the PR; nothing is removed.

### Phase 2 — Dual-Mode Compatibility (1.2.0)

| Change                                                                              | Compatibility |
|-------------------------------------------------------------------------------------|---------------|
| `ValidationBehavior` / `AuthorizationBehavior` / `ExceptionHandlingBehavior` / `IdempotencyBehavior` / `TransactionBehavior` switch to `ResultFactory.ForResponse`. | Binary-compatible. Fixes latent `InvalidCastException`. |
| `TransactionBehavior` uses `ITransactionalUnitOfWork` when available, falls back to old `SaveChangesAsync` otherwise. | If consumer has not registered `ITransactionalUnitOfWork`, old path runs. Both safe. |
| `IdempotencyBehavior` uses `TryBeginAsync` when store implements new contract; falls back to `GetAsync/SaveAsync` with a warning. | Dual-mode. |
| New `DomainEventDispatchBehavior` registered only if `IDomainEventCollector` is registered (not by default). | Opt-in. |
| Mark `dynamic? Request` property with `[EditorBrowsable(Never)]` + `[Obsolete("Will be removed in 2.0.0. Use IUseCase<TRequest, TResponse>.Request.", error: false)]`. | No break. Warns consumers. |
| Mark abstract base classes `UseCase<>`/`Command<>`/`Query<>` `[Obsolete(..., error: false)]` with target removal version `2.0.0`. | No break. |
| `ErrorPolicyDecision.HttpStatusCode` `[Obsolete("Use Category", error: false)]`. | No break. |

**Rollback:** feature flags `ApplicationPipelineOptions.UseLegacyIdempotency`
and `UseLegacyTransaction` permit per-consumer revert.

### Phase 3 — Cutover (2.0.0, major bump)

| Change                                                                  |
|-------------------------------------------------------------------------|
| Remove `dynamic` entirely. `IUseCase<TResponse>` now has no `Request` member. |
| Remove `UseCase<>`, `Command<>`, `Query<>` abstract base classes.       |
| Remove `ErrorPolicyDecision.HttpStatusCode`.                            |
| Remove legacy `IIdempotencyStore.GetAsync/SaveAsync`.                   |
| Remove legacy fallback in `TransactionBehavior`.                        |
| `ITimeProviderService` removed (consumers migrate to BCL `TimeProvider`). |
| Enable `LoggingRedactionOptions.PayloadLogging = false` by default.     |
| `ICacheService` relocated to `Infrastructure.Caching.Abstractions`.     |

**Rollback:** consumers pin to 1.x until migration complete.

### Phase 4 — Cleanup (2.0.1+)

| Change                                                                 |
|------------------------------------------------------------------------|
| Delete deprecated markers, adapters, feature flags.                    |
| Delete `FluentValidationResultExtension.cs` legacy filename.           |
| Consolidate `ActivitySource` references.                               |
| BenchmarkDotNet baselines locked in repo.                              |

---

## 6. Cross-Module Alignment

### 6.1 Domain

| Integration point    | Contract                                                                                  |
|----------------------|--------------------------------------------------------------------------------------------|
| Aggregates           | `AggregateRoot<TId>` raises `IDomainEvent` via protected `RaiseEvent(evt)`. Repositories call `_collector.Collect(evt)` on save. |
| Domain events        | Application's `IDomainEventCollector` receives and flushes inside `TransactionBehavior`.  |
| Specifications       | Application handlers consume `ISpecification<TId, TAggregate>` through `IReadRepository`. No inline LINQ (§E.6). |
| Validation           | Domain uses `ValidationCollector` / `Validator.Against`; Application uses FluentValidation only for *request shape*. No overlap. |

### 6.2 Infrastructure

| Concern            | Binding                                                                                          |
|--------------------|--------------------------------------------------------------------------------------------------|
| EF Core            | `EfTransactionalUnitOfWork : ITransactionalUnitOfWork`; `EfOutboxStore : IOutboxStore`; `EfIdempotencyStore : IIdempotencyStore`; `EfDomainEventCollector : IDomainEventCollector`. |
| MongoDB            | `MongoTransactionalUnitOfWork` uses `IClientSessionHandle` (replica set required); same collector + outbox implementations per provider. §K.6 compliance. |
| Dapper             | Phase-2 only if parity is achieved. Otherwise deferred (§J Known Debt: Dapper alpha). |
| Caching            | `ICacheService` moves to `Infrastructure.Caching.Abstractions`; Application no longer knows. |
| Observability      | `ApplicationTelemetry.Source` = `ActivitySource("Dsr.Architecture.Application")`. Metrics via `Meter("Dsr.Architecture.Application")` — counters `use_case.executions_total`, histograms `use_case.duration_ms`. |

### 6.3 EDA

| Flow               | Integration                                                                                       |
|--------------------|---------------------------------------------------------------------------------------------------|
| Producer           | `OutboxDomainEventDispatcher` enqueues into `IOutboxStore`; relay publishes to `IEventBus` (Kafka). |
| Consumer           | `MessageHandlerDispatcher` invokes `IMessageHandler<TMessage>` through the full pipeline.         |
| Outbox             | `Infrastructure.EDA.Outbox.EntityFramework` stores rows in same DbContext. Commit atomicity via `ITransactionalUnitOfWork`. |
| Inbox              | `IInboxStore.TryMarkReceivedAsync` enforces exactly-once consumption.                             |
| Schema             | `IIntegrationEvent` + `EventEnvelope` versioned; breaking changes go through `api-contract/breaking-change-pipeline`. |

---

## 7. Governance & Enforcement

### 7.1 Roslyn analyzers (ship in `Dsr.Architecture.Analyzers`)

| ID        | Rule                                                                 | Severity | Scope                        |
|-----------|----------------------------------------------------------------------|----------|-------------------------------|
| DSR0001   | `dynamic` forbidden in any `Dsr.Architecture.*` public API.          | Error    | Public members only.          |
| DSR0002   | Abstract classes forbidden in `UseCases/` and `Abstractions/`.       | Error    | Namespaces filter.            |
| DSR0003   | `(TResponse)(object)` cast where `TResponse : IResult` forbidden.    | Error    | Pipeline behaviors.           |
| DSR0004   | `IIdempotencyStore.GetAsync`/`SaveAsync` usage in framework code.    | Warning (Phase 2) → Error (Phase 3). | All Application code. |
| DSR0005   | `System.Net.HttpStatusCode` / `Microsoft.AspNetCore.*` in Application. | Error   | Application project only.     |
| DSR0006   | `ILogger` with string-interpolation first argument.                  | Warning  | All.                          |
| DSR0007   | `.Result` / `.Wait()` / `Task.Run` in framework code.                | Error    | §F.2 concurrency-safety.      |
| DSR0008   | `DateTime.UtcNow` / `DateTime.Now` in framework code.                | Error    | Use `TimeProvider`.           |
| DSR0009   | `Newtonsoft.Json` reference.                                         | Error    | §F.3.                          |

### 7.2 Architecture tests (`NetArchTest.Rules` / `ArchUnitNET`)

```csharp
[Fact]
public void Application_Cannot_Reference_Infrastructure()
    => Types.InAssembly(typeof(IUseCase<>).Assembly)
            .That().DoNotResideInNamespaceStartingWith("Dsr.Architecture.Application.Messaging")
            .ShouldNot().HaveDependencyOnAny(
                "Dsr.Architecture.Infrastructure.Persistence.EntityFramework",
                "Dsr.Architecture.Infrastructure.Persistence.Mongo",
                "Dsr.Architecture.Infrastructure.Caching",
                "Microsoft.EntityFrameworkCore",
                "MongoDB.Driver",
                "Dapper",
                "Confluent.Kafka",
                "Microsoft.AspNetCore")
            .GetResult()
            .IsSuccessful.Should().BeTrue();

[Fact]
public void UseCases_Must_Be_Immutable_Records_Or_Interfaces()
    => Types.InNamespace("Dsr.Architecture.Application.UseCases")
            .That().AreClasses()
            .Should().BeSealed().And().NotBeAbstract()
            .GetResult().IsSuccessful.Should().BeTrue();

[Fact]
public void Behaviors_Must_Implement_IPipelineBehavior_And_Be_Sealed()
    => Types.InNamespace("Dsr.Architecture.Application.Behaviors")
            .That().AreClasses()
            .Should().ImplementInterface(typeof(IPipelineBehavior<,>))
                   .And().BeSealed()
            .GetResult().IsSuccessful.Should().BeTrue();
```

### 7.3 CI validation

```
pipeline:
  - name: dotnet restore
  - name: dotnet build /warnaserror
  - name: dotnet test --filter Category=Unit
  - name: dotnet test --filter Category=Conformance         # multi-provider parity
  - name: dotnet test --filter Category=Architecture
  - name: ApiCompat Dsr.Architecture.Application --baseline PublicAPI.Shipped.txt
  - name: BenchmarkDotNet regression (≤ 5% hot-path delta)
  - name: Governance-skill evaluation (Claude Code)
```

### 7.4 Forbidden patterns (code review checklist)

- [ ] No `dynamic` anywhere in `Dsr.Architecture.*`.
- [ ] No `(TResponse)(object)` cast — always `ResultFactory.ForResponse`.
- [ ] No `HttpStatusCode` in `Dsr.Architecture.Application`.
- [ ] No abstract classes in `UseCases/` or `Abstractions/`.
- [ ] No `new Random()`, `DateTime.UtcNow`, `Thread.Sleep` (framework).
- [ ] No `.Result`, `.Wait()`, sync-over-async.
- [ ] Commands implement `ICommand<TResponse>` and are `sealed record`s.
- [ ] Idempotent commands implement `IIdempotentCommand` with stable keys.
- [ ] Domain events raised by aggregates → verify `DomainEventDispatchBehavior` in pipeline.
- [ ] No payload logging without `[Sensitive]`/`IRequestSanitizer` consideration.
- [ ] Every new behavior has a parity test covering `Result` *and* `Result<T>`.
- [ ] Every idempotency change covered by TOCTOU test (§K.2.13).
- [ ] Every new public type has an `ArchUnit` boundary test.

### 7.5 Skill enforcement mapping

| Area                                   | Skill                                                       |
|----------------------------------------|-------------------------------------------------------------|
| Cardinal rule §F.1 (dynamic)           | `governance/abstraction-leakage-detector`                   |
| §E.2 abstract bases                    | `governance/over-engineering-guard`                         |
| §F.2 concurrency                        | `governance/concurrency-safety`                             |
| Public surface diff                    | `api-contract/public-surface-diff`, `breaking-change-pipeline` |
| Provider parity                        | `persistence/provider-convergence`                          |
| Transactional correctness              | `persistence/provider-convergence`, `testing/persistence`   |
| Idempotency TOCTOU                     | `distributed-systems/failure-mode-validator`, `testing/eda` |
| Outbox atomicity                       | `distributed-systems/event-contract-stability`, `testing/eda` |
| Observability standards                | `observability/observability-standards`                     |
| Over-engineering / removal bias        | `architecture/system-simplifier`                            |

---

## 8. Final Deliverable — Execution Roadmap

### 30-day plan (Phase 1)

**Week 1 — Foundations**
- Land `Dsr.Architecture.Analyzers` scaffold (DSR0001–DSR0005 disabled).
- Add `Result<T>.FromFailure` + `ResultFactory`.
- Add `ApplicationTelemetry`, `LoggingRedactionOptions`, `IRequestSanitizer`.

**Week 2 — Additive contracts**
- Add `ErrorCategory` + new `ErrorPolicyDecision` overload.
- Add `IIdempotencyReservation`, new `TryBeginAsync`.
- Add `IDomainEventDispatcher`, `IDomainEventCollector`.

**Week 3 — Safe behavior refactors**
- Replace every `(TResponse)(object)` with `ResultFactory.ForResponse`.
- Fix `OperationCanceledException` propagation.
- Switch `ValidationBehavior` to structured logging.
- Cache `IEnumerable<IValidator<>>` and `IReadOnlyCollection<IAuthorizer>` via `ToArray`.

**Week 4 — Test harness**
- Add `Architecture` test project with `NetArchTest`.
- Add `Category=Conformance` tests for pipeline behaviors using both
  `Result` and `Result<T>`.
- BenchmarkDotNet hot-path baselines.

**Ship:** v1.1.0 (additive).

### 60-day plan (Phase 2)

**Week 5–6 — Transactional correctness**
- Migrate `TransactionBehavior` to `ITransactionalUnitOfWork`.
- Provide EF + Mongo implementations with conformance tests (§K.2.10–12).
- Introduce `TransactionRollbackSentinel` and `DbUpdateConcurrencyException` wrapper.

**Week 7 — Idempotency redesign**
- EF reference `EfIdempotencyStore` with UPSERT semantics.
- Rewrite `IdempotencyBehavior` around `TryBeginAsync`.
- TOCTOU integration tests (§K.2.13).

**Week 8 — Domain events + outbox**
- Wire `DomainEventDispatchBehavior` into pipeline.
- `OutboxDomainEventDispatcher` + EF outbox row writer.
- Conformance: "events committed iff aggregate committed" (§K.2.10 + §K.2.11).

**Ship:** v1.2.0 (dual-mode, deprecations announced).

### 90-day plan (Phase 3 preview + EDA landing)

**Week 9–10 — Messaging pipeline**
- `IMessageHandler<>`, `MessageHandlerDispatcher`.
- Inbox store EF reference implementation.
- Kafka consumer host in `Infrastructure.EDA` consumes `MessageHandlerDispatcher`.

**Week 11 — Transport decoupling**
- Remove HTTP from `IErrorPolicy` in Application.
- Move HTTP mapping extension to `Dsr.Architecture.Api.ErrorHandling`.
- Consumers migrate (sample in repo).

**Week 12 — Cutover prep**
- Enable analyzers DSR0001–DSR0009 as errors in CI.
- ApiCompat diff finalized.
- RC for v2.0.0.

**Ship:** v2.0.0-rc (cutover). v2.0.0 GA after consumer ack.

### Priority order (strict)

1. **Fix the unsafe casts (ResultFactory).** Highest risk — production
   exception waiting. Block on nothing.
2. **Fix `TransactionBehavior` atomicity + concurrency handling.** Data
   integrity.
3. **Redesign `IIdempotencyStore` (atomic reserve).** Correctness invariant.
4. **Introduce `IDomainEventDispatcher` + outbox.** Unblocks EDA.
5. **Remove `dynamic`.** Cardinal rule; must precede any AOT work.
6. **Decouple HTTP from `IErrorPolicy`.** Unblocks Kafka consumers.
7. **Remove abstract bases.** Adoption friction.
8. **Sanitize logging defaults.** Compliance.
9. **Remove `ITimeProviderService` / `ICacheService`.** Surface hygiene.

### Risk analysis

| Risk                                                              | Prob. | Impact | Mitigation                                                                       |
|-------------------------------------------------------------------|-------|--------|-----------------------------------------------------------------------------------|
| Latent `InvalidCastException` leaks to prod before ResultFactory. | High  | High   | Prioritize Phase-1 Week 3. Add regression tests covering `Result<T>`.              |
| Consumer teams refuse to migrate from abstract `Command<>` base.  | Med   | Med    | 2 minor-version deprecation window; generator-rule to suggest record conversion.  |
| Mongo replica-set unavailable in CI → transactional tests fail.   | Med   | High   | Testcontainers-based replica set (§K.6); skip with tracked issue only.             |
| Outbox relay publishes duplicate events to Kafka.                 | Med   | Med    | Kafka idempotent producer; partition-key derived from event id; inbox dedup.      |
| HTTP removal breaks existing ASP.NET apps.                         | High  | Low    | Provide `Dsr.Architecture.Api.ErrorHandling` extension package; migration script. |
| Analyzer DSR0003 generates noise in non-framework consumer code.  | Low   | Low    | Scope analyzer to `assembly: InternalsVisibleTo("Dsr.Architecture.*")`.            |
| Idempotency UPSERT incompatible with Mongo → need alternate path. | Med   | Med    | Provider-specific `IIdempotencyStore` — Mongo uses `FindOneAndUpdate` with upsert. |
| Behavior re-ordering breaks a consumer relying on implicit order. | Low   | Med    | Document order in `docs/Application-Layer-Patterns.md`; expose `IBehaviorOrder`.   |

---

## Appendix A — Decision Summary (per §J Conflict Resolution)

`Evaluate(Blueprint v2.0) → CONDITIONAL_APPROVE`

**REQUIRE:**

1. Every PR in Phase 1–3 includes architecture tests proving the
   cardinal-rule mapping is intact.
2. Phase-2 PRs include provider-convergence conformance tests (EF + Mongo,
   §K.2.11).
3. Phase-3 removal PRs include a signed migration guide in `DEPRECATIONS.md`
   (§C Rule 5).
4. No phase lands without `ApiCompat` attestation + BenchmarkDotNet
   regression check.

**Winning rule (on conflict):** Section C Rule 3 (public surface is a wire
protocol) — all changes must pass through `api-contract/*`. Section D
priority 1 (correctness of abstraction contract) pre-empts §D priority 5
(AI usability) wherever they conflict (e.g., keeping abstract bases for
"nicer" ergonomics is rejected).

---

*End of blueprint.*
