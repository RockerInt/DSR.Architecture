# §4 — Pipeline Execution Trace (Real)

> Companion to `BlueprintPlan2.md`. Step-by-step traces of the full pipeline
> for three canonical flows. State mutations, DB calls, and logs are shown.

---

## 4.1 Command with idempotency — happy path

### Fixture

```csharp
public sealed record CreateOrder(Guid CustomerId, decimal Amount, string IdempotencyKey)
    : ICommand<Result<Guid>>, IIdempotentCommand
{
    public TimeSpan? IdempotencyTtl => TimeSpan.FromHours(24);
}

public sealed class CreateOrderHandler(
    IWriteRepository<Guid, Order> repo,
    IDomainEventCollector events)
    : IRequestHandler<CreateOrder, Result<Guid>>
{
    public async Task<Result<Guid>> Handle(CreateOrder req, CancellationToken ct)
    {
        var order = Order.Create(req.CustomerId, req.Amount);   // raises OrderCreated
        foreach (var evt in order.DequeueEvents())
            events.Collect(evt);
        await repo.AddAsync(order, ct);
        return Result<Guid>.Created(order.Id);
    }
}
```

### Request

```
mediator.Send(new CreateOrder(customerId, 49.90m, "order-2026-04-17-42"), ct);
```

### Step-by-step

| Step | Behavior                        | State / I/O                                                                                          |
|------|---------------------------------|------------------------------------------------------------------------------------------------------|
|  1   | `ValidationBehavior`            | 1 validator → passes. no I/O.                                                                        |
|  2   | `AuthorizationBehavior`         | 1 authorizer → `Result.Success`. no I/O.                                                             |
|  3   | `LoggingBehavior`               | `Activity "usecase.CreateOrder"` started. Log: `Handling CreateOrder payload=CreateOrder`.           |
|  4   | `MetricsBehavior`               | Stopwatch starts.                                                                                    |
|  5   | `ExceptionHandlingBehavior`     | try-block opens.                                                                                     |
|  6   | `IdempotencyBehavior`           | `store.TryBeginAsync("order-2026-04-17-42", 24h)` → row inserted, `IsOwner = true`, `Existing = null`. |
|  7   | `TransactionBehavior`           | `uow.ExecuteInTransactionAsync` begins: BEGIN TRANSACTION.                                           |
|  8   | `DomainEventDispatchBehavior`   | calls `next()`.                                                                                      |
|  9   | Handler                         | `Order.Create` raises `OrderCreated`; `events.Collect(evt)`; `repo.AddAsync(order)`.                |
| 10   | `DomainEventDispatchBehavior`   | `response.IsSuccess == true`, `_collector.Pending.Count == 1`. `dispatcher.DispatchAsync(pending)` → outbox INSERT (same DbContext). |
| 11   | `TransactionBehavior`           | SaveChanges → COMMIT TRANSACTION. Aggregate + outbox committed atomically.                          |
| 12   | `IdempotencyBehavior`           | `reservation.CompleteAsync(response)` → UPDATE idempotency row with serialized result.              |
| 13   | `ExceptionHandlingBehavior`     | no exception.                                                                                        |
| 14   | `MetricsBehavior`               | `use_case.executions_total{name=CreateOrder,status=Created}+=1`; histogram records 12.4 ms.         |
| 15   | `LoggingBehavior`               | `Activity.Stop`. Log: `CreateOrder handled in 12.4ms status=Created`.                               |

### Final state

- `Orders` row: 1 new.
- `Outbox` row: 1 pending `OrderCreated` integration event.
- `IdempotencyStore` row: `order-2026-04-17-42` → serialized `Result<Guid>.Created(id)`.
- Metrics: `use_case.executions_total{name=CreateOrder,status=Created}=1`.
- Returned: `Result<Guid>.Created(order.Id)`.

### Replay (same key within TTL)

| Step | Behavior               | Result                                                                                                              |
|------|------------------------|---------------------------------------------------------------------------------------------------------------------|
|  1–5 | V/A/L/M/EX             | unchanged.                                                                                                          |
|  6   | `IdempotencyBehavior`  | `store.TryBeginAsync(...)` → `IsOwner = false`, `Existing = Result<Guid>.Created(id)` (deserialized from store).    |
|  6b  | `IdempotencyBehavior`  | `_telemetry.IdempotencyReplays.Add(1)`. Returns `ResultFactory.ForResponse<Result<Guid>>(existing)`.                |
|  7+  | (skipped)              | TransactionBehavior never runs. Handler never runs. No DB mutation.                                                 |

---

## 4.2 Command with failure — rollback

### Fixture

```csharp
public sealed record TransferFunds(Guid From, Guid To, decimal Amount)
    : ICommand<Result>;

public sealed class TransferFundsHandler(
    IWriteRepository<Guid, Account> repo,
    IDomainEventCollector events)
    : IRequestHandler<TransferFunds, Result>
{
    public async Task<Result> Handle(TransferFunds req, CancellationToken ct)
    {
        var from = await repo.GetAsync(req.From, ct);
        var to   = await repo.GetAsync(req.To, ct);

        if (from.Balance < req.Amount)
            return Result.Result.Conflict("Insufficient funds.");

        from.Debit(req.Amount);   // raises Debited
        to.Credit(req.Amount);    // raises Credited

        foreach (var e in from.DequeueEvents()) events.Collect(e);
        foreach (var e in to.DequeueEvents())   events.Collect(e);

        await repo.UpdateAsync(from, ct);
        await repo.UpdateAsync(to, ct);
        return Result.Result.Success();
    }
}
```

### Step-by-step

| Step | Behavior                        | State / I/O                                                                                                 |
|------|---------------------------------|-------------------------------------------------------------------------------------------------------------|
|  1–6 | V/A/L/M/EX/Id                   | No idempotency marker → IdempotencyBehavior skipped.                                                        |
|  7   | `TransactionBehavior`           | BEGIN TRANSACTION.                                                                                          |
|  8   | `DomainEventDispatchBehavior`   | calls `next()`.                                                                                             |
|  9   | Handler                         | Reads both accounts. `from.Balance = 10`, `req.Amount = 50`. Returns `Result.Conflict("Insufficient funds.")`. No events collected. |
| 10   | `DomainEventDispatchBehavior`   | `response.IsSuccess == false`. Returns response untouched.                                                  |
| 11   | `TransactionBehavior`           | `response.IsSuccess == false` → throws `TransactionRollbackSentinel`. ROLLBACK TRANSACTION. `_events.Clear()`. Returns `response`. |
| 12   | `ExceptionHandlingBehavior`     | No uncaught exception (sentinel is caught by TransactionBehavior).                                          |
| 13   | `MetricsBehavior`               | `use_case.executions_total{name=TransferFunds,status=Conflict}+=1`.                                         |
| 14   | `LoggingBehavior`               | Log: `TransferFunds failed in 6.3ms status=Conflict payload=Conflict`.                                      |

### Final state

- No DB mutations.
- No outbox row.
- No idempotency record.
- Metrics: conflict counter.
- Returned: `Result.Conflict("Insufficient funds.")`.

### Failure variant — exception mid-handler

If `repo.UpdateAsync` throws a `DbUpdateConcurrencyException`:

| Step | Behavior                        | State / I/O                                                                                       |
|------|---------------------------------|---------------------------------------------------------------------------------------------------|
|  9   | Handler                         | Throws.                                                                                           |
| 10   | `DomainEventDispatchBehavior`   | Exception propagates.                                                                             |
| 11   | `TransactionBehavior`           | Catches `Exception`, `_events.Clear()`, ROLLBACK. Returns `ResultFactory.Failure<Result>(Critical, "Failed to persist changes.")`. |
| 12   | `ExceptionHandlingBehavior`     | No uncaught exception — TransactionBehavior already converted to a result.                         |

> The Phase-3 refinement introduces a typed `DbUpdateConcurrencyException` mapping
> inside `TransactionBehavior` that returns `ErrorCategory.Conflict` instead of
> `Critical`. See `TransactionBehavior.cs` in §1.29.

---

## 4.3 Kafka consumer flow

### Fixture

```csharp
public sealed record PaymentCaptured(
    Guid PaymentId, Guid OrderId, decimal Amount, DateTime OccurredOnUtc)
    : IIntegrationEvent;

public sealed class OnPaymentCaptured(
    IMediator mediator)
    : IMessageHandler<PaymentCaptured>
{
    public async Task<MessageDispatchResult> HandleAsync(
        PaymentCaptured msg, IMessageContext ctx, CancellationToken ct)
    {
        var result = await mediator.Send(
            new MarkOrderPaid(msg.OrderId, msg.PaymentId) { IdempotencyKey = msg.PaymentId.ToString() },
            ct);

        return result.IsSuccess
            ? MessageDispatchResult.Ok()
            : MessageDispatchResult.RetryLater(TimeSpan.FromSeconds(30),
                  result.Status.ToString());
    }
}
```

### Dispatcher (lives in Messaging/)

```csharp
internal sealed class MessageHandlerDispatcher(
    IServiceProvider sp,
    IInboxStore inbox,
    IErrorPolicy errorPolicy,
    ApplicationTelemetry telemetry,
    ILogger<MessageHandlerDispatcher> logger)
{
    public async Task<MessageDispatchResult> DispatchAsync<TMessage>(
        EventEnvelope<TMessage> envelope, CancellationToken ct)
        where TMessage : IIntegrationEvent
    {
        using var act = telemetry.Source.StartActivity(
            $"consume.{typeof(TMessage).Name}", ActivityKind.Consumer);
        act?.SetTag("messaging.message.id", envelope.Headers.MessageId);
        act?.SetTag("messaging.system", "kafka");

        var inboxEntry = await inbox
            .TryMarkReceivedAsync(envelope.Headers.MessageId, ct)
            .ConfigureAwait(false);

        if (!inboxEntry.IsOwner)
        {
            logger.LogInformation("Duplicate {MessageId} — skipped.",
                envelope.Headers.MessageId);
            return MessageDispatchResult.Ok();
        }

        var handler = sp.GetRequiredService<IMessageHandler<TMessage>>();
        var context = new MessageContext(envelope.Headers, envelope.DeliveryAttempt);

        try
        {
            var result = await handler.HandleAsync(envelope.Payload, context, ct)
                                      .ConfigureAwait(false);
            if (result.Success)
                await inbox.CompleteAsync(envelope.Headers.MessageId, ct)
                           .ConfigureAwait(false);

            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var decision = errorPolicy.HandleException(ex);
            logger.LogError(ex, "Handler failed for {MessageId} — category={Category}",
                envelope.Headers.MessageId, decision.Category);

            return decision.ShouldRetry
                ? MessageDispatchResult.RetryLater(
                    decision.RetryAfter ?? TimeSpan.FromSeconds(5),
                    decision.Category.ToString(), ex)
                : MessageDispatchResult.DeadLetter(decision.Category.ToString(), ex);
        }
    }

    private sealed class MessageContext(EnvelopeHeaders h, int attempt) : IMessageContext
    {
        public string MessageId     => h.MessageId;
        public string CorrelationId => h.CorrelationId ?? h.MessageId;
        public EnvelopeHeaders Headers => h;
        public int DeliveryAttempt  => attempt;
    }
}
```

### Step-by-step trace (Kafka consume)

Incoming envelope: `{ MessageId="m-987", CorrelationId="cor-123", Payload=PaymentCaptured(...) }`. Delivery attempt 1.

| Step | Component                        | Action                                                                                                 |
|------|----------------------------------|--------------------------------------------------------------------------------------------------------|
|  1   | Kafka consumer loop              | Deserialize envelope. Start `Activity consume.PaymentCaptured` (Consumer kind). Propagate `traceparent` from headers. |
|  2   | `MessageHandlerDispatcher`       | `inbox.TryMarkReceivedAsync("m-987")` → INSERT inbox row, `IsOwner = true`.                           |
|  3   | `MessageHandlerDispatcher`       | Resolve `IMessageHandler<PaymentCaptured>` from DI (scope created per message).                       |
|  4   | `OnPaymentCaptured.HandleAsync`  | Calls `mediator.Send(MarkOrderPaid(...))`.                                                             |
|  5   | *Enter MediatR pipeline* — same as §4.1 | Validation → Authorization(system principal) → Logging → Metrics → Exception → Idempotency(key=paymentId) → Transaction → DomainEventDispatch → Handler. |
|  6   | `IdempotencyBehavior`            | Key `payment-id` → new reservation (inbox already dedup-ed, but defense-in-depth).                    |
|  7   | `TransactionBehavior`            | BEGIN TRANSACTION.                                                                                     |
|  8   | Handler (`MarkOrderPaidHandler`) | `order.MarkPaid(paymentId)` raises `OrderPaid` → `events.Collect(...)`. `repo.UpdateAsync(order)`.   |
|  9   | `DomainEventDispatchBehavior`    | Flushes pending events → outbox INSERT (same DbContext).                                               |
| 10   | `TransactionBehavior`            | COMMIT TRANSACTION. All 3 tables (orders, outbox, idempotency) consistent.                            |
| 11   | `IdempotencyBehavior`            | `reservation.CompleteAsync(Result.Success())`.                                                        |
| 12   | Back in `OnPaymentCaptured`      | Result is success → returns `MessageDispatchResult.Ok()`.                                             |
| 13   | `MessageHandlerDispatcher`       | `inbox.CompleteAsync("m-987")` → UPDATE inbox row to `Processed`.                                     |
| 14   | Kafka consumer loop              | Commit offset for partition/message. Activity.Stop.                                                   |

### Failure variant — transient exception

Handler throws `TimeoutException`:

| Step | Component                        | Action                                                                                                 |
|------|----------------------------------|--------------------------------------------------------------------------------------------------------|
| 11   | `ExceptionHandlingBehavior`      | Catches → `errorPolicy.HandleException(ex)` → `ErrorCategory.Transient, ShouldRetry=true, RetryAfter=5s`. Returns `ResultFactory.Failure<Result>(Transient, ...)`. |
| 12   | `TransactionBehavior`            | Saw success==false (Result.Unavailable) → throws sentinel → ROLLBACK.                                 |
| 13   | `IdempotencyBehavior`            | Reservation `IsOwner=true` → `CompleteAsync` stores the failure result. Next retry sees idempotent replay. |
| 14   | `OnPaymentCaptured`              | `result.IsSuccess == false` → returns `MessageDispatchResult.RetryLater(30s, "Unavailable")`.         |
| 15   | `MessageHandlerDispatcher`       | DOES NOT call `inbox.CompleteAsync`. Returns RetryLater.                                               |
| 16   | Kafka consumer loop              | Requeue with backoff. Commit offset only after inbox completion (no commit here).                     |

> Note: storing a failure result in the idempotency store is intentional — but
> it means retry attempts for transient failures will always return the cached
> failure. For truly transient failures we RECOMMEND NOT caching unsuccessful
> results. A cleaner variant of `IdempotencyBehavior` only calls
> `CompleteAsync` when `response.IsSuccess` is `true` OR
> `response.Status is not ResultStatus.Unavailable`. Adjust per consumer policy
> (future knob: `IIdempotentCommand.CacheFailures => bool`).

### Failure variant — poison message (final attempt)

After `maxDeliveryAttempts`:

| Step | Component                        | Action                                                                                                 |
|------|----------------------------------|--------------------------------------------------------------------------------------------------------|
| 16   | Kafka consumer loop              | Detects `DeliveryAttempt >= max`. Publishes envelope to DLQ topic with metadata headers (`originalTopic`, `failureReason`, `failedAt`). Commits offset on original topic. Inbox row marked `Failed`. |

---

## 4.4 Query flow (trivial, for completeness)

Request: `mediator.Send(new GetOrderById(orderId), ct)`. `GetOrderById : IQuery<Result<OrderDto>>`.

| Step | Behavior                        | Action                                                           |
|------|---------------------------------|-----------------------------------------------------------------|
|  1   | `ValidationBehavior`            | validators.length = 0 → skip.                                    |
|  2   | `AuthorizationBehavior`         | runs.                                                            |
|  3–5 | Logging → Metrics → Exception    | instrumentation only.                                            |
|  6   | `IdempotencyBehavior`           | generic constraint `ICommand<TRes>` not satisfied → SKIPPED.     |
|  7   | `TransactionBehavior`           | generic constraint `ICommand<TRes>` not satisfied → SKIPPED.     |
|  8   | `DomainEventDispatchBehavior`   | generic constraint `ICommand<TRes>` not satisfied → SKIPPED.     |
|  9   | Handler                         | Reads. Returns `Result<OrderDto>.Success(...)`.                  |

No transaction, no events, no idempotency record. Zero side-effects.

---

*End of §4 — Pipeline Execution Trace.*
