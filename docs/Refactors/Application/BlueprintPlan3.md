# `Dsr.Architecture.Application` — V3 Clean Architecture + Direct Refactor

> **Source:** `docs/Refactors/Application/BlueprintPlan.md`,
> `BlueprintPlan2.md` (+ companions).
> **Status:** DEFINITIVE. Pre-production. No external consumers. No back-compat.
> **Principle:** One correct design. One execution path. Zero legacy.

---

## 0. V3 CHARTER

The V2 blueprint was execution-ready but carried migration scaffolding — a
compatibility layer, feature flags, phased bumps, deprecation markers, dual
implementations of `IIdempotencyStore` and `TransactionBehavior`. None of
that survives V3.

**Operating constraints:**

| Constraint                   | Status       |
|------------------------------|--------------|
| External consumers           | NONE         |
| Backward compatibility       | NOT REQUIRED |
| Legacy adapters              | FORBIDDEN    |
| Feature flags for old paths  | FORBIDDEN    |
| `[Obsolete]` markers         | FORBIDDEN    |
| Dual-mode execution          | FORBIDDEN    |
| Transitional abstractions    | FORBIDDEN    |
| Phase plans / migration docs | NOT APPLICABLE |

**Forbidden symbols & type fragments in V3:**

```
Legacy*   Compat*   *V1   *V2   UseLegacy*   *Shim   *Adapter(forLegacy)
[Obsolete]   Migrat*   dynamic   (TResponse)(object)
```

---

## 1. FINAL ARCHITECTURE (L3)

### 1.1 Folder Structure — DEFINITIVE

```
src/Dsr.Architecture.Application/
├── Abstractions/
│   ├── ICurrentUserService.cs
│   ├── ICorrelationContext.cs
│   ├── ICorrelationContextInitializer.cs
│   ├── IUseCaseAuthorizer.cs
│   ├── IUseCaseMetrics.cs
│   ├── IRequestSanitizer.cs
│   ├── IIdempotencyStore.cs
│   ├── IIdempotencyReservation.cs
│   ├── IDomainEventCollector.cs
│   ├── IDomainEventDispatcher.cs
│   └── IErrorPolicy.cs
├── UseCases/
│   ├── IUseCase.cs
│   ├── ICommand.cs
│   ├── IQuery.cs
│   └── IIdempotentCommand.cs
├── Behaviors/
│   ├── ValidationBehavior.cs
│   ├── AuthorizationBehavior.cs
│   ├── LoggingBehavior.cs
│   ├── MetricsBehavior.cs
│   ├── ExceptionHandlingBehavior.cs
│   ├── IdempotencyBehavior.cs
│   ├── TransactionBehavior.cs
│   └── DomainEventDispatchBehavior.cs
├── ErrorHandling/
│   ├── ErrorCategory.cs
│   ├── ErrorPolicyDecision.cs
│   └── DefaultErrorPolicy.cs
├── Messaging/
│   ├── IMessageHandler.cs
│   ├── IMessageContext.cs
│   ├── MessageDispatchResult.cs
│   └── MessageEnvelope.cs        # Application-side context carrier (no Kafka)
├── Results/
│   └── ResultFactory.cs
├── Validation/
│   └── FluentValidationResultExtensions.cs
├── Settings/
│   ├── ApplicationPipelineOptions.cs
│   └── LoggingRedactionOptions.cs
├── Telemetry/
│   └── ApplicationTelemetry.cs
└── DependencyInjection.cs
```

**Project-level invariants:**

- `TreatWarningsAsErrors=true`
- `Nullable=enable`
- `ImplicitUsings=enable`
- `IsTrimmable=true`
- `LangVersion=latest`
- No reference to any transport (`Microsoft.AspNetCore.*`, `Confluent.Kafka`,
  `Grpc.*`, `System.Net.Http`) at any level.
- Only project references: `Domain`, `Persistence.Abstractions`,
  `Infrastructure.EDA.Abstractions`.

### 1.2 Behavior Pipeline — DEFINITIVE ORDER

```
outermost ─► ValidationBehavior<TReq,TRes>            where TReq : IUseCase<TRes>
          ─► AuthorizationBehavior<TReq,TRes>         where TReq : IUseCase<TRes>
          ─► LoggingBehavior<TReq,TRes>               where TReq : IUseCase<TRes>
          ─► MetricsBehavior<TReq,TRes>               where TReq : IUseCase<TRes>
          ─► ExceptionHandlingBehavior<TReq,TRes>     where TReq : IUseCase<TRes>
          ─► IdempotencyBehavior<TReq,TRes>           where TReq : ICommand<TRes>, IIdempotentCommand
          ─► TransactionBehavior<TReq,TRes>           where TReq : ICommand<TRes>
          ─► DomainEventDispatchBehavior<TReq,TRes>   where TReq : ICommand<TRes>
innermost ─► Handler
```

**Typed gates (constitutional):**

- `IQuery<TRes>` bypasses Idempotency, Transaction, DomainEventDispatch via
  **generic constraints** — not runtime checks.
- `ICommand<TRes>` without `IIdempotentCommand` bypasses Idempotency via
  generic constraints.
- No `if (request is ...)` dispatching. No reflection. No boxing.

### 1.3 Interaction Flows — SINGLE EXECUTION PATH

#### 1.3.1 Command (HTTP origin)

```
Controller/Minimal API  ──►  IMediator.Send(command)
  ├─ Validation
  ├─ Authorization (IUseCaseAuthorizer<TReq>[])
  ├─ Logging (ActivitySource=Dsr.Architecture.Application, redacted payload)
  ├─ Metrics (Meter=Dsr.Architecture.Application, counter + histogram)
  ├─ ExceptionHandling (IErrorPolicy, rethrow OCE)
  ├─ Idempotency (ICommand+IIdempotentCommand only)
  │     ├─ TryBeginAsync(key, ttl)
  │     │     ├─ !IsOwner ─► return Existing (as TResponse via ResultFactory)
  │     │     └─ IsOwner  ─► continue inward
  ├─ Transaction (ICommand only)
  │     └─ uow.ExecuteInTransactionAsync(async ct =>
  │          ├─ DomainEventDispatch
  │          │     └─ Handler ─► response
  │          │  if success → dispatcher.DispatchAsync(collector.Pending)
  │          └─ reservation.CompleteAsync(response)     // same txn as outbox
  │        )
  ├─ Metrics.Record(status, elapsed)
  └─ Logging.End(activity, category)
```

**Atomicity invariant:** aggregate write + outbox row + idempotency record
are committed in one transaction or none.

#### 1.3.2 Query

```
Controller  ──►  IMediator.Send(query)
  ├─ Validation
  ├─ Authorization
  ├─ Logging
  ├─ Metrics
  ├─ ExceptionHandling
  └─ Handler (read-only, IReadRepository + ISpecification)
```

No UoW. No events. No idempotency. Enforced by generic constraints.

#### 1.3.3 Kafka / Event Consumer

```
Kafka Consumer Host  ──►  IKafkaConsumer.ConsumeAsync(envelope)
  ├─ Deserialize EventEnvelope<TMessage>           (Infrastructure.EDA)
  ├─ InboxStore.TryMarkReceivedAsync(messageId)    (Infrastructure.EDA)
  │     ├─ duplicate  ─► commit offset, skip
  │     └─ owner      ─► continue
  ├─ Build IMessageContext from envelope headers
  ├─ IMediator.Send(new MessageEnvelope<TMessage>(payload, context))
  │     └─ Flows through the SAME pipeline:
  │        Validation → Authorization (system principal) → Logging →
  │        Metrics → ExceptionHandling → Idempotency (if IIdempotentCommand)
  │        → Transaction → DomainEventDispatch → IMessageHandler<TMessage>
  ├─ On failure ShouldRetry  ─► requeue with backoff
  ├─ On failure !ShouldRetry ─► DLQ
  └─ Commit offset only after inbox COMPLETION
```

The consumer pipeline is identical to the command pipeline. One
`IPipelineBehavior<,>` set. No parallel dispatcher. The Kafka adapter simply
wraps the message as a `MessageEnvelope<TMessage> : ICommand<Result<Unit>>`
and calls `IMediator.Send`.

---

## 2. CORE CONTRACTS (FINAL)

### 2.1 Use Case markers

```csharp
namespace Dsr.Architecture.Application.UseCases;

public interface IUseCase<out TResponse> : IRequest<TResponse>
    where TResponse : IResult;

public interface ICommand<out TResponse> : IUseCase<TResponse>
    where TResponse : IResult;

public interface IQuery<out TResponse> : IUseCase<TResponse>
    where TResponse : IResult;

public interface IIdempotentCommand
{
    string IdempotencyKey { get; }
    TimeSpan? IdempotencyTtl => null;
}
```

**Hard rules:**

- Markers only. No properties. No defaults beyond `IdempotencyTtl`.
- No base classes. Consumers declare `sealed record CreateOrder(...) : ICommand<Result<Guid>>`.
- Covariant `out TResponse` so `IUseCase<Result<Guid>>` flows naturally.

### 2.2 Idempotency

```csharp
namespace Dsr.Architecture.Application.Abstractions;

public interface IIdempotencyStore
{
    Task<IIdempotencyReservation> TryBeginAsync(
        string key,
        TimeSpan? ttl,
        CancellationToken cancellationToken = default);
}

public interface IIdempotencyReservation : IAsyncDisposable
{
    string Key { get; }
    bool IsOwner { get; }
    IResult? Existing { get; }
    Task CompleteAsync(IResult result, CancellationToken cancellationToken = default);
}
```

One method. Atomic reserve. The reservation commits **inside the same
transaction** as the aggregate write. No `GetAsync`. No `SaveAsync`. No
TOCTOU window.

### 2.3 Transactional unit of work (lives in `Persistence.Abstractions`)

```csharp
namespace Dsr.Architecture.Persistence.Abstractions;

public interface ITransactionalUnitOfWork
{
    Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> work,
        CancellationToken cancellationToken = default);

    Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken = default);
}
```

One API. No `SaveChangesAsync()` surface on this abstraction. No
provider-specific exception type leaked; providers translate native
concurrency exceptions to `ConcurrencyConflictException` (defined in
`Persistence.Abstractions`).

### 2.4 Domain events

```csharp
namespace Dsr.Architecture.Domain.Events;

public interface IDomainEvent
{
    Guid EventId { get; }
    DateTime OccurredOnUtc { get; }
}

namespace Dsr.Architecture.Application.Abstractions;

public interface IDomainEventCollector
{
    void Collect(IDomainEvent domainEvent);
    IReadOnlyCollection<IDomainEvent> Pending { get; }
    void Clear();
}

public interface IDomainEventDispatcher
{
    Task DispatchAsync(
        IReadOnlyCollection<IDomainEvent> events,
        CancellationToken cancellationToken = default);
}
```

Collector is a **scoped** service. Aggregates raise via
`AggregateRoot.RaiseEvent`, repository save pulls and hands to the collector
(repository → collector wiring is a Persistence concern).

### 2.5 Error policy

```csharp
namespace Dsr.Architecture.Application.ErrorHandling;

public enum ErrorCategory
{
    Success = 0,
    Validation,
    NotFound,
    Conflict,
    Unauthorized,
    Forbidden,
    Transient,
    BusinessRule,
    Critical,
}

public sealed record ErrorPolicyDecision(
    Result.Result Result,
    ErrorCategory Category,
    bool LogAsError,
    bool LogAsWarning,
    bool ShouldRetry,
    TimeSpan? RetryAfter,
    bool IsReplay);

namespace Dsr.Architecture.Application.Abstractions;

public interface IErrorPolicy
{
    ErrorPolicyDecision HandleDomainException(DomainException exception);
    ErrorPolicyDecision HandleDomainError(Error domainError);
    ErrorPolicyDecision HandleException(Exception exception);
    ErrorPolicyDecision FromResult(IResult result);
}
```

**No `HttpStatusCode`. No transport types.** HTTP/gRPC mapping lives in
`Dsr.Architecture.Api.ErrorHandling` and is outside the Application package.

### 2.6 Messaging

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
    public static MessageDispatchResult Ok()
        => new(true, false, null, null);
    public static MessageDispatchResult RetryLater(TimeSpan delay, string reason, Exception? ex = null)
        => new(false, true, delay, reason, ex);
    public static MessageDispatchResult DeadLetter(string reason, Exception? ex = null)
        => new(false, false, null, reason, ex);
}

/// <summary>
/// Internal ICommand adapter that routes an inbound integration event through
/// the single pipeline. Produced by the Kafka consumer host.
/// </summary>
public sealed record MessageEnvelope<TMessage>(
    TMessage Message,
    IMessageContext Context)
    : ICommand<Result<MessageDispatchResult>>,
      IIdempotentCommand
    where TMessage : IIntegrationEvent
{
    public string IdempotencyKey => Context.MessageId;
    public TimeSpan? IdempotencyTtl => TimeSpan.FromDays(7);
}
```

### 2.7 Sanitization and correlation

```csharp
public interface IRequestSanitizer
{
    object? Redact(object? payload);
}

public interface ICorrelationContext
{
    string? CorrelationId { get; }
}

public interface ICorrelationContextInitializer
{
    void Set(string? correlationId);
}
```

Read/write split. Middleware and consumer hosts own `Initializer`. Pipeline
behaviors consume `ICorrelationContext` only.

### 2.8 Result factory

```csharp
namespace Dsr.Architecture.Application.Results;

public static class ResultFactory
{
    public static TResponse ForResponse<TResponse>(IResult source)
        where TResponse : IResult;

    public static TResponse Failure<TResponse>(ErrorCategory category, string message)
        where TResponse : IResult;
}
```

Mandatory usage in all behaviors. `(TResponse)(object) ...` is banned by
analyzer DSR0003.

---

## 3. PIPELINE (FINAL IMPLEMENTATION)

All behaviors: `sealed`, stateless, allocation-disciplined, `ConfigureAwait(false)`
everywhere, no `dynamic`, no unsafe casts, no reflection on the hot path.
Constructors use primary-constructor syntax; fields cached for enumerations.

### 3.1 ValidationBehavior

```csharp
public sealed class ValidationBehavior<TRequest, TResponse>(
    IEnumerable<IValidator<TRequest>> validators,
    ILogger<ValidationBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest  : IUseCase<TResponse>
    where TResponse : IResult
{
    private readonly IValidator<TRequest>[] _validators =
        validators as IValidator<TRequest>[] ?? validators.ToArray();

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        if (_validators.Length == 0)
            return await next().ConfigureAwait(false);

        var ctx = new ValidationContext<TRequest>(request);
        var errors = new List<Error>();

        for (var i = 0; i < _validators.Length; i++)
        {
            var result = await _validators[i].ValidateAsync(ctx, ct).ConfigureAwait(false);
            if (!result.IsValid) errors.AddRange(result.AsErrors());
        }

        if (errors.Count == 0)
            return await next().ConfigureAwait(false);

        logger.LogWarning("Validation failed for {Request} with {Count} errors.",
            typeof(TRequest).Name, errors.Count);

        return ResultFactory.ForResponse<TResponse>(Result.Result.Invalid(errors));
    }
}
```

### 3.2 AuthorizationBehavior

```csharp
public sealed class AuthorizationBehavior<TRequest, TResponse>(
    IEnumerable<IUseCaseAuthorizer<TRequest>> authorizers,
    ILogger<AuthorizationBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest  : IUseCase<TResponse>
    where TResponse : IResult
{
    private readonly IUseCaseAuthorizer<TRequest>[] _authorizers =
        authorizers as IUseCaseAuthorizer<TRequest>[] ?? authorizers.ToArray();

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        for (var i = 0; i < _authorizers.Length; i++)
        {
            var decision = await _authorizers[i].AuthorizeAsync(request, ct).ConfigureAwait(false);
            if (!decision.IsSuccess)
            {
                logger.LogWarning("Authorization denied for {Request} (status={Status}).",
                    typeof(TRequest).Name, decision.Status);
                return ResultFactory.ForResponse<TResponse>(decision);
            }
        }
        return await next().ConfigureAwait(false);
    }
}
```

### 3.3 LoggingBehavior

```csharp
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
        CancellationToken ct)
    {
        var requestName = typeof(TRequest).Name;
        using var activity = telemetry.Source.StartActivity($"usecase.{requestName}");
        activity?.SetTag("usecase.name", requestName);

        var start = Stopwatch.GetTimestamp();
        object? payload = _redaction.PayloadLogging ? sanitizer.Redact(request) : requestName;

        logger.LogInformation("Handling {Request} payload={Payload}", requestName, payload);

        TResponse response;
        try
        {
            response = await next().ConfigureAwait(false);
        }
        catch
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            throw;
        }

        var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        activity?.SetTag("usecase.status", response.Status.ToString());

        if (response.IsSuccess)
            logger.LogInformation("{Request} completed in {Elapsed}ms status={Status}.",
                requestName, elapsedMs, response.Status);
        else
            logger.LogWarning("{Request} failed in {Elapsed}ms status={Status}.",
                requestName, elapsedMs, response.Status);

        return response;
    }
}
```

### 3.4 MetricsBehavior

```csharp
public sealed class MetricsBehavior<TRequest, TResponse>(
    IEnumerable<IUseCaseMetrics> sinks,
    ApplicationTelemetry telemetry,
    ILogger<MetricsBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest  : IUseCase<TResponse>
    where TResponse : IResult
{
    private readonly IUseCaseMetrics[] _sinks = sinks as IUseCaseMetrics[] ?? sinks.ToArray();

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        var name = typeof(TRequest).Name;
        var start = Stopwatch.GetTimestamp();
        try
        {
            var response = await next().ConfigureAwait(false);
            var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            telemetry.UseCaseExecutions.Add(1,
                new KeyValuePair<string, object?>("name", name),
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
                new KeyValuePair<string, object?>("name", name),
                new KeyValuePair<string, object?>("status", "exception"));
            throw;
        }
    }
}
```

### 3.5 ExceptionHandlingBehavior

```csharp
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
        CancellationToken ct)
    {
        try
        {
            return await next().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;   // cooperative cancellation rethrow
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
            logger.LogError(ex, "{Request} failed: status={Status} category={Category}",
                name, decision.Result.Status, decision.Category);
        else if (decision.LogAsWarning)
            logger.LogWarning(ex, "{Request} failed: status={Status} category={Category}",
                name, decision.Result.Status, decision.Category);
    }
}
```

### 3.6 IdempotencyBehavior

```csharp
public sealed class IdempotencyBehavior<TRequest, TResponse>(
    IIdempotencyStore store,
    ApplicationTelemetry telemetry,
    ILogger<IdempotencyBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest  : ICommand<TResponse>, IIdempotentCommand
    where TResponse : IResult
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        var key = request.IdempotencyKey;
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException(
                $"{typeof(TRequest).Name}.IdempotencyKey must be non-empty.");

        await using var reservation = await store
            .TryBeginAsync(key, request.IdempotencyTtl, ct)
            .ConfigureAwait(false);

        if (!reservation.IsOwner)
        {
            telemetry.IdempotencyReplays.Add(1,
                new KeyValuePair<string, object?>("name", typeof(TRequest).Name));
            logger.LogInformation("Idempotent replay {Request} key={Key}.",
                typeof(TRequest).Name, key);
            return ResultFactory.ForResponse<TResponse>(reservation.Existing!);
        }

        var response = await next().ConfigureAwait(false);
        await reservation.CompleteAsync(response, ct).ConfigureAwait(false);
        return response;
    }
}
```

**Contract guarantee:** the store's `Existing` is never null when
`IsOwner == false`. Violation is a store bug, not an Application concern.

### 3.7 TransactionBehavior

```csharp
public sealed class TransactionBehavior<TRequest, TResponse>(
    ITransactionalUnitOfWork uow,
    IDomainEventCollector events,
    ILogger<TransactionBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest  : ICommand<TResponse>
    where TResponse : IResult
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        TResponse response = default!;
        try
        {
            await uow.ExecuteInTransactionAsync(async innerCt =>
            {
                response = await next().ConfigureAwait(false);
                if (!response.IsSuccess)
                    throw new TransactionRollbackSignal();
            }, ct).ConfigureAwait(false);

            return response;
        }
        catch (TransactionRollbackSignal)
        {
            events.Clear();
            logger.LogDebug("Rollback {Request} (handler returned failure).",
                typeof(TRequest).Name);
            return response;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            events.Clear();
            throw;
        }
        catch (ConcurrencyConflictException ex)
        {
            events.Clear();
            logger.LogWarning(ex, "Concurrency conflict for {Request}.", typeof(TRequest).Name);
            return ResultFactory.Failure<TResponse>(ErrorCategory.Conflict,
                "Concurrency conflict. Please retry.");
        }
        catch (Exception ex)
        {
            events.Clear();
            logger.LogError(ex, "Transaction failed for {Request}.", typeof(TRequest).Name);
            return ResultFactory.Failure<TResponse>(ErrorCategory.Critical,
                "Failed to persist changes.");
        }
    }

    private sealed class TransactionRollbackSignal : Exception
    {
        public TransactionRollbackSignal() : base("Handler returned failure; rolling back.") { }
    }
}
```

**Atomicity note:** `DomainEventDispatchBehavior` is registered **inside**
this one (later in registration order, closer to the handler). Its dispatch
call therefore runs inside `ExecuteInTransactionAsync`. So do repository
writes. So does `reservation.CompleteAsync`. Everything is one transaction.

### 3.8 DomainEventDispatchBehavior

```csharp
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
        CancellationToken ct)
    {
        var response = await next().ConfigureAwait(false);
        if (!response.IsSuccess || collector.Pending.Count == 0)
            return response;

        await dispatcher.DispatchAsync(collector.Pending, ct).ConfigureAwait(false);

        telemetry.DomainEventsDispatched.Add(collector.Pending.Count,
            new KeyValuePair<string, object?>("request", typeof(TRequest).Name));
        logger.LogDebug("Dispatched {Count} domain events for {Request}.",
            collector.Pending.Count, typeof(TRequest).Name);

        return response;
    }
}
```

---

## 4. SIMPLIFICATION PASS — V2 ➜ V3

Each row is a deletion. Justification is the improvement it produces.

| Removed (V2)                                                    | Why V3 is better                                                                       |
|-----------------------------------------------------------------|----------------------------------------------------------------------------------------|
| `Compatibility/*` folder and shim types                         | One execution path. No mental overhead of "which variant runs?".                       |
| `UseCase<TResponse>`, `UseCase<TRequest,TResponse>`, `Command<>`, `Query<>` abstract bases | No inheritance coupling. Records + markers are AOT-safe, immutable, testable.          |
| `dynamic? Request` property on `IUseCase<TResponse>`            | Cardinal §F.1. Restores static typing; removes AOT/trimming hazard.                    |
| Old `IUseCase<TRequest, TResponse>`                              | Two-param marker always encouraged "request as DTO property"; records subsume it.       |
| Legacy `IIdempotencyStore.GetAsync` / `SaveAsync`               | TOCTOU class eliminated. Single atomic `TryBeginAsync`.                                |
| `ApplicationPipelineOptions.UseLegacyIdempotency`, `UseLegacyTransaction`, `UseLegacyUseCase` | No runtime branching. Options shrink to true feature toggles only.                    |
| Phase 1/2/3 migration plan, `DEPRECATIONS.md` entries            | Not applicable — no consumers. Eliminates doc debt.                                   |
| `[Obsolete]` everywhere                                         | Nothing to deprecate. Zero warning noise.                                              |
| `DSR0004` analyzer (legacy store usage)                         | The legacy surface is gone; analyzer unnecessary.                                      |
| `ErrorPolicyDecision.HttpStatusCode`                             | Transport-free Application; §C.2 compliance.                                           |
| HTTP mapping extensions in `Application`                         | Moved to `Dsr.Architecture.Api.ErrorHandling` at the edge.                             |
| `ITimeProviderService`                                           | Duplicate of BCL `TimeProvider`. Removal bias win.                                     |
| `ICacheService` in `Application/Abstractions`                    | Relocated to `Infrastructure.Caching.Abstractions`. Application unaware of caching.    |
| `Behaviors/FluentValidationResultExtension.cs` (old path)        | Moved under `Validation/FluentValidationResultExtensions.cs` (plural).                 |
| Separate `MessageHandlerDispatcher` for Kafka                    | Replaced by `MessageEnvelope<TMessage> : ICommand<...>` → single pipeline.             |
| `IInboxStore` surfacing in `Application`                         | Inbox is transport/infrastructure-level. Application only knows `IMessageHandler<>`.   |
| "Dual registration" in DI                                        | DI registers the one-and-only pipeline unconditionally.                                |
| Per-phase `ApiCompat` baselines and `PublicAPI.Shipped.txt`     | Greenfield; first shipped surface **is** V3.                                           |

**Net cognitive load:**

- Public surface: −23 types versus the V2 additive-plus-legacy footprint.
- Branching in behaviors: 0 `if (useLegacy*)` checks.
- Number of ways to write a command: 1 (`sealed record X(...) : ICommand<Result<T>>`).
- Number of transactional paths: 1 (`ITransactionalUnitOfWork`).
- Number of idempotency semantics: 1 (atomic reserve).
- Number of pipelines: 1 (HTTP = background = Kafka).

---

## 5. DIRECT REFACTOR PLAN (NO MIGRATION)

Apply all of the following. The system becomes V3 atomically.

### 5.1 DELETE

```
# Compatibility scaffolding — V2 leftovers
src/Dsr.Architecture.Application/Compatibility/            (entire folder, if present)
src/Dsr.Architecture.Application/UseCases/UseCase.cs
src/Dsr.Architecture.Application/UseCases/Command.cs
src/Dsr.Architecture.Application/UseCases/Query.cs

# Duplicate / relocated abstractions
src/Dsr.Architecture.Application/Abstractions/ITimeProviderService.cs
src/Dsr.Architecture.Application/Abstractions/ICacheService.cs

# Legacy file naming
src/Dsr.Architecture.Application/Behaviors/FluentValidationResultExtension.cs

# Documents that assume migration/phased adoption
docs/Refactors/Application/BlueprintPlan2.CompatibilityLayer.md
docs/Refactors/Application/BlueprintPlan2.MigrationScript.md
```

(Other `BlueprintPlan2.*.md` docs may remain as historical reference but do
not reflect V3.)

### 5.2 CREATE

```
src/Dsr.Architecture.Application/Abstractions/IIdempotencyReservation.cs
src/Dsr.Architecture.Application/Abstractions/IIdempotencyStore.cs            (rewrite)
src/Dsr.Architecture.Application/Abstractions/IDomainEventDispatcher.cs
src/Dsr.Architecture.Application/Abstractions/IDomainEventCollector.cs
src/Dsr.Architecture.Application/Abstractions/IRequestSanitizer.cs
src/Dsr.Architecture.Application/Abstractions/ICorrelationContext.cs          (split rewrite)
src/Dsr.Architecture.Application/Abstractions/ICorrelationContextInitializer.cs
src/Dsr.Architecture.Application/Abstractions/IErrorPolicy.cs                 (rewrite)

src/Dsr.Architecture.Application/ErrorHandling/ErrorCategory.cs
src/Dsr.Architecture.Application/ErrorHandling/ErrorPolicyDecision.cs
src/Dsr.Architecture.Application/ErrorHandling/DefaultErrorPolicy.cs

src/Dsr.Architecture.Application/Results/ResultFactory.cs

src/Dsr.Architecture.Application/Behaviors/TransactionBehavior.cs             (rewrite)
src/Dsr.Architecture.Application/Behaviors/IdempotencyBehavior.cs             (rewrite)
src/Dsr.Architecture.Application/Behaviors/DomainEventDispatchBehavior.cs

src/Dsr.Architecture.Application/Messaging/IMessageHandler.cs
src/Dsr.Architecture.Application/Messaging/IMessageContext.cs
src/Dsr.Architecture.Application/Messaging/MessageDispatchResult.cs
src/Dsr.Architecture.Application/Messaging/MessageEnvelope.cs

src/Dsr.Architecture.Application/Validation/FluentValidationResultExtensions.cs

src/Dsr.Architecture.Application/Settings/LoggingRedactionOptions.cs
src/Dsr.Architecture.Application/Telemetry/ApplicationTelemetry.cs

src/Dsr.Architecture.Domain/Events/IDomainEvent.cs                            (if not present)
src/Dsr.Architecture.Persistence.Abstractions/ITransactionalUnitOfWork.cs     (if not present)
src/Dsr.Architecture.Persistence.Abstractions/Exceptions/ConcurrencyConflictException.cs
```

### 5.3 MODIFY

```
src/Dsr.Architecture.Application/Dsr.Architecture.Application.csproj
    → TreatWarningsAsErrors=true, IsTrimmable=true, add Persistence.Abstractions
      + Infrastructure.EDA.Abstractions references, add Microsoft.Extensions.Options,
      System.Diagnostics.DiagnosticSource.

src/Dsr.Architecture.Application/UseCases/IUseCase.cs
    → marker only; remove `dynamic? Request`; out-covariant TResponse.

src/Dsr.Architecture.Application/UseCases/ICommand.cs
src/Dsr.Architecture.Application/UseCases/IQuery.cs
    → marker only; out-covariant TResponse.

src/Dsr.Architecture.Application/UseCases/IIdempotentCommand.cs
    → add `TimeSpan? IdempotencyTtl => null`.

src/Dsr.Architecture.Application/Behaviors/ValidationBehavior.cs
src/Dsr.Architecture.Application/Behaviors/AuthorizationBehavior.cs
src/Dsr.Architecture.Application/Behaviors/LoggingBehavior.cs
src/Dsr.Architecture.Application/Behaviors/MetricsBehavior.cs
src/Dsr.Architecture.Application/Behaviors/ExceptionHandlingBehavior.cs
    → switch every `(TResponse)(object) ...` site to
      `ResultFactory.ForResponse<TResponse>(...)`; cache enumerations as arrays;
      add `ConfigureAwait(false)`; rethrow `OperationCanceledException` when
      `ct.IsCancellationRequested`.

src/Dsr.Architecture.Application/Settings/ApplicationPipelineOptions.cs
    → drop UseLegacyTransaction, UseLegacyIdempotency, UseLegacyUseCase;
      keep only the eight Use* toggles for the eight real behaviors.

src/Dsr.Architecture.Application/DependencyInjection.cs
    → Register (in order): Validation, Authorization, Logging, Metrics,
      ExceptionHandling, Idempotency, Transaction, DomainEventDispatch.
      Register DefaultErrorPolicy, ApplicationTelemetry (singleton),
      scoped IDomainEventCollector, scoped IIdempotencyStore consumer,
      default NoOp IRequestSanitizer (host overrides).
```

**Provider projects receive mirrored changes** (live in Infrastructure):

```
src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/
    EfTransactionalUnitOfWork.cs          : ITransactionalUnitOfWork
    EfIdempotencyStore.cs                 : IIdempotencyStore (UPSERT + xmin row lock)
    EfDomainEventCollector.cs             : IDomainEventCollector (scoped)
    EfConcurrencyExceptionTranslator.cs

src/Dsr.Architecture.Infrastructure.Persistence.Mongo/
    MongoTransactionalUnitOfWork.cs       : ITransactionalUnitOfWork (IClientSessionHandle)
    MongoIdempotencyStore.cs              : IIdempotencyStore (FindOneAndUpdate upsert)
    MongoDomainEventCollector.cs          : IDomainEventCollector

src/Dsr.Architecture.Infrastructure.EDA/
    OutboxDomainEventDispatcher.cs        : IDomainEventDispatcher
    KafkaConsumerHost.cs                  → wraps messages as MessageEnvelope<T>
                                            and routes through IMediator
    InboxStore implementations            (unchanged in semantics)
```

Executing the above list lands V3 in a single commit series. No phased bump,
no migration toggles, no `[Obsolete]` markers, no compatibility code.

---

## 6. EDA INTEGRATION (FINAL)

### 6.1 Layer ownership

| Concern                                        | Owner                                           |
|------------------------------------------------|-------------------------------------------------|
| `IMessageHandler<TMessage>`                     | `Application/Messaging` (contract + handler)   |
| `MessageEnvelope<TMessage>` (ICommand adapter)  | `Application/Messaging`                        |
| Pipeline behaviors                              | `Application/Behaviors`                         |
| `IOutboxStore`, `IInboxStore`, `IIntegrationEvent`, `EventEnvelope<T>` | `Infrastructure.EDA.Abstractions`              |
| Outbox relay (DB → Kafka publisher)            | `Infrastructure.EDA`                            |
| Kafka consumer host / dispatcher loop          | `Infrastructure.EDA`                            |
| Provider-specific outbox writers (EF, Mongo)   | `Infrastructure.EDA.Outbox.{Provider}`          |
| `IDomainEventDispatcher` implementation (outbox-backed) | `Infrastructure.EDA`                           |

**Application never references:** `Confluent.Kafka`, EF, Mongo, Dapper. It
references only `Infrastructure.EDA.Abstractions` for the `IIntegrationEvent`
marker and envelope shape.

### 6.2 Consumer flow (canonical)

1. Kafka consumer host pulls envelope.
2. `IInboxStore.TryMarkReceivedAsync(messageId)` guarantees
   at-least-once-with-dedup semantics.
3. Host constructs `MessageEnvelope<TMessage>(payload, context)` and calls
   `IMediator.Send(envelope, ct)`.
4. The envelope is `ICommand<Result<MessageDispatchResult>> + IIdempotentCommand`
   with `IdempotencyKey = Context.MessageId`. It therefore flows through
   **every** behavior — no special-cased Kafka pipeline.
5. The inner handler is the consumer's `IMessageHandler<TMessage>` wrapped
   by a generated `IRequestHandler<MessageEnvelope<TMessage>, Result<MessageDispatchResult>>`
   (registered in `Messaging.DependencyInjection`).
6. Inbox completion, outbox writes, and the inbox → outbox transition all
   live inside the single `ITransactionalUnitOfWork` scope opened by
   `TransactionBehavior`.
7. Offset is committed by the host **after** the mediator call returns
   success. A failed dispatch results in retry or DLQ per
   `MessageDispatchResult`.

### 6.3 Inbox / Outbox / Idempotency boundaries

| Concept               | Purpose                                                        | Scope              |
|-----------------------|----------------------------------------------------------------|--------------------|
| Inbox                 | Dedup inbound Kafka messages by `MessageId`                    | Consumer-side only |
| Idempotency           | Dedup inbound **commands** (HTTP or Kafka-derived) by key       | Application-level  |
| Outbox                | Transactional publication of outbound integration events       | Producer-side      |

For Kafka-originated commands the two dedup gates reduce to one record
because `MessageEnvelope.IdempotencyKey = Context.MessageId`. Inbox
remains for offset-level guarantees; Idempotency handles handler-level
replay safety.

### 6.4 Retry / DLQ

| Situation                                            | Outcome                                      |
|------------------------------------------------------|----------------------------------------------|
| `IErrorPolicy.HandleException → ShouldRetry=true`    | `MessageDispatchResult.RetryLater(...)`     |
| `MaxDeliveryAttempts` exceeded                       | DLQ with enriched envelope                   |
| `ConcurrencyConflictException` in transaction        | RetryLater (brief backoff)                   |
| `DomainException` / non-transient failure            | DLQ                                          |
| `OperationCanceledException` (consumer shutdown)     | Propagate; host handles drain                |

Retry backoff and DLQ topic are transport-layer config in
`Infrastructure.EDA`, not Application.

---

## 7. FAILURE-SAFE DESIGN

### 7.1 Idempotency — atomic only

- A command with `IIdempotentCommand` **must** produce a stable
  `IdempotencyKey`. Null / empty / whitespace throws
  `InvalidOperationException` at the behavior boundary (cannot be a silent
  success).
- `IIdempotencyStore.TryBeginAsync` is the **only** method. Implementations
  must:
  - Insert-or-read under a unique constraint (EF UPSERT,
    Mongo `FindOneAndUpdate { upsert: true }`).
  - Return `IsOwner=true` when the row was created **by this call**.
  - Return `IsOwner=false` + `Existing≠null` when a completed record exists.
  - On in-flight conflicts (row present but not complete): throw
    `ConcurrencyConflictException` → surfaces as retry via
    `TransactionBehavior`.
- `Reservation.CompleteAsync(result, ct)` writes the serialized result on
  the **same session / DbContext** that owns the enclosing transaction.
  Completion is atomic with the aggregate write.
- `Reservation.DisposeAsync` releases the in-flight row if the caller neither
  completed nor saw `IsOwner=false` (handler crashed before
  `CompleteAsync`); implementation marks the reservation as expired so
  retries can proceed.
- **Failure of the stored result is not cached.** If `response.IsSuccess=false`
  the `TransactionBehavior` throws `TransactionRollbackSignal`, rolling back
  the reservation row with the aggregate write. A retried command therefore
  gets a fresh attempt instead of being pinned to the prior failure. This is
  the explicit fix for the V2 hazard "failure caching via idempotency".

### 7.2 Transaction boundaries

- `ITransactionalUnitOfWork.ExecuteInTransactionAsync` is the **only**
  transactional primitive surfaced to Application code. No
  `SaveChangesAsync` in the Application layer, ever.
- Failure result → sentinel exception → full rollback, including
  reservation row and outbox rows.
- `OperationCanceledException` during a transaction → rollback, rethrow.
- `ConcurrencyConflictException` → rollback, surfaced as
  `ErrorCategory.Conflict`.
- Unexpected exception → rollback, logged as Error, surfaced as
  `ErrorCategory.Critical`.
- `IDomainEventCollector.Clear()` is called on every non-commit path to
  prevent ghost events leaking into a subsequent request on the same scope.

### 7.3 Event dispatch safety

- Dispatch happens **before commit**, still inside the UoW scope. Outbox
  rows are therefore written atomically with the aggregate.
- Publishing to Kafka is a **post-commit** responsibility of the outbox
  relay, never the request thread. Application is never blocked on a
  broker.
- In-process handlers invoked by the dispatcher run inside the same
  transaction. If any throws, the transaction rolls back — aggregate,
  outbox row, and idempotency record all undone together.
- Dispatcher is idempotent: calling twice for the same collector snapshot
  is safe (dispatcher enqueues outbox row keyed by `IDomainEvent.EventId`).

### 7.4 Cancellation and draining

- All behaviors use `ConfigureAwait(false)`.
- `OperationCanceledException` while
  `cancellationToken.IsCancellationRequested` always rethrows.
- Consumer host drains in-flight `IMediator.Send` before closing the
  `ITransactionalUnitOfWork` scope.
- `ApplicationTelemetry` is disposed at host shutdown only.

### 7.5 Observability guarantees

- Exactly one `ActivitySource` (`Dsr.Architecture.Application`) and one
  `Meter` (same name).
- Every command/query execution emits: one span, one counter increment, one
  histogram observation. Status tag derived from `IResult.Status`.
- Idempotent replays emit `idempotency.replays_total`.
- Event dispatches emit `domain_events.dispatched_total` with a `request`
  tag.

---

## 8. FINAL PRINCIPLES

> These are the laws of the Application layer. They apply to every future
> change, every provider addition, every transport host.

1. **There is one pipeline.** HTTP, background jobs, and Kafka flow through
   the same ordered `IPipelineBehavior<,>` chain. No parallel dispatcher
   exists.
2. **The Application layer never references a transport.** No HTTP, no
   Kafka, no gRPC types cross the assembly boundary.
3. **Use cases are records.** No abstract base classes under
   `UseCases/` or `Abstractions/`. Immutability is mandatory.
4. **All commands are transactional.** Writing outside
   `ITransactionalUnitOfWork.ExecuteInTransactionAsync` is a correctness
   bug.
5. **Commands, outbox, and idempotency commit atomically or not at all.**
   If one fails, all three roll back.
6. **Idempotency is atomic.** The only surface is `TryBeginAsync`. TOCTOU
   patterns are architectural failures.
7. **Failure is not cached.** Failed results do not pin an idempotency key;
   retries get a fresh attempt.
8. **Queries do not write.** Generic constraints enforce it; runtime checks
   are a code smell.
9. **Pipeline behaviors are sealed, stateless, and allocation-disciplined.**
   No `dynamic`. No `(TResponse)(object)` cast. All type conversions pass
   through `ResultFactory.ForResponse<TResponse>`.
10. **Error classification is semantic, not transport.** `ErrorCategory`
    is the lingua franca; HTTP/gRPC mapping is an edge concern.
11. **Logging redacts by default.** `LoggingRedactionOptions.PayloadLogging`
    is `false`. Payload emission requires explicit opt-in and an
    `IRequestSanitizer`.
12. **Cancellation is cooperative and lossless.**
    `OperationCanceledException` rethrows whenever the token is requested.
13. **Cross-provider parity is binding.** A feature added to Application
    works on EF, Mongo, and (when promoted) Dapper in the same commit. No
    feature ships without provider coverage.
14. **Domain events are dispatched inside the transaction.** Before-commit
    dispatch guarantees outbox atomicity; post-commit Kafka publication is
    the outbox relay's concern.
15. **Removal is the default answer.** Before adding a type, evaluate
    Remove → Merge → Reuse → Add. Coexisting APIs are forbidden.

---

*End of V3 blueprint.*
