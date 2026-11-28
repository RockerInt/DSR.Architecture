# Kafka Provider — Architecture & Atomic Implementation Plan (v2)

**Package:** `Dsr.Architecture.Infrastructure.EDA.Providers.Kafka`
**Status:** DESIGN — execution-ready (V4 atomic build)
**SSOT:** `docs/Refactors/EDA/ExecutionBlueprint2.md`
**Reference provider:** `Dsr.Architecture.Infrastructure.EDA.InMemory`
**Authoring agents:** ARCHITECT_AGENT · INFRASTRUCTURE_AGENT · APPLICATION_AGENT · SAFETY_AGENT · REVIEW_AGENT
**Decision tier:** T2 — new provider package, additive to surface, no abstraction change.

---

## 0. Cardinal Constraint Restatement

| Rule | Binding statement |
|---|---|
| R1 | Kafka concepts (topics-as-types, consumer groups, offsets, `IConsumer<,>`, `Confluent.Kafka` types) MUST NOT appear in `EDA.Abstractions` or `EDA.Core`. |
| R2 | Provider is a **pure adapter**: `EventEnvelope ↔ Kafka Message<byte[], byte[]>`. |
| R3 | Kafka transport sees **only the binary `EventEnvelope`** (`Headers + ReadOnlyMemory<byte> Body`). The typed `EventEnvelope<TEvent>` MUST never leak past `EventBus`. |
| R4 | NO retry / idempotency / business behavior in the provider. The dispatcher owns retries; `IInboxStore` owns dedup; `IPoisonClassifier` owns DLQ classification. |
| R5 | Any conflict with `ExecutionBlueprint2.md` → REJECT the design. |
| R6 | Mapping MUST be lossless and reversible over `EnvelopeHeaders` (§4 is the binding SSOT). |
| R7 | Every failure mode has exactly ONE owner (§5, §6, §7 tables). |

REVIEW_AGENT: rules honored end-to-end; no waivers requested.

---

# 1. ARCHITECTURAL OVERVIEW

## 1.1 Role of the Kafka Provider

A first-class **transport adapter** that plugs into the existing EDA core via the
two contractual seams already in place:

- `IEventPublisher` — invoked exclusively by `OutboxDispatcher`.
- `IConsumerHost` (also `IHostedService`) — drives the consumer pipeline factory
  produced by `ConsumerRegistry` / `ConsumerPipelineFactory`.

The provider adds **zero new abstractions**. It supplies six concrete types
(publisher, consumer host, mapper, partition strategy, options, builder) plus
internal factories for producer/consumer lifecycle management, wired through
the existing `IEdaBuilder.AddTransport<KafkaTransportBuilder>(…)` seam.

## 1.2 Boundaries (Core vs Provider)

```
┌──────────────────────── Application ───────────────────────────┐
│ IEventBus.PublishAsync<TEvent>                                 │
└──────────────┬─────────────────────────────────────────────────┘
               │  (typed; serializer runs HERE)
┌──────────────▼─────────────────────────────────────────────────┐
│ EDA.Core            EnvelopeFactory → IOutboxStore.EnqueueAsync│
└──────────────┬─────────────────────────────────────────────────┘
               │  binary EventEnvelope (canonical wire shape)
┌──────────────▼─────────────────────────────────────────────────┐
│ EDA.Core            OutboxDispatcher → IEventPublisher.PublishAsync
└──────────────┬─────────────────────────────────────────────────┘
               │
========== TRANSPORT BOUNDARY (binary only past this line) =======
               │
┌──────────────▼─────────────────────────────────────────────────┐
│ KAFKA PROVIDER                                                 │
│   KafkaEventPublisher  → IProducer<byte[], byte[]>             │
│   KafkaConsumerHost    ← IConsumer<byte[], byte[]>             │
│   KafkaMessageMapper   ↔ envelope ↔ Confluent.Kafka.Message    │
│   KafkaPartitionStrategy                                       │
│   KafkaProducerFactory (lifecycle, rebuild)                    │
│   KafkaConsumerFactory (per-bus, rebalance handlers)           │
└──────────────┬─────────────────────────────────────────────────┘
               │
========== TRANSPORT BOUNDARY (binary only past this line) =======
               │
┌──────────────▼─────────────────────────────────────────────────┐
│ EDA.Core            ConsumerRegistry → ConsumerPipelineFactory │
│                     (TraceContext → Metrics → ExceptionHandling│
│                      → InboxIdempotency → RetryClassifier      │
│                      → typed terminal: deserialize + invoke)   │
└──────────────┬─────────────────────────────────────────────────┘
               │
┌──────────────▼─────────────────────────────────────────────────┐
│ Application         IEventConsumer<TEvent>.HandleAsync         │
└────────────────────────────────────────────────────────────────┘
```

**Inviolable boundary properties** (SAFETY_AGENT):

- The Kafka project depends on `EDA.Abstractions` (contracts) and on `EDA.Core`
  **only** for `EdaActivitySource` + `EdaMeters` (telemetry seam, explicitly
  authorized by `EdaTransportBuilder` XML doc remarks).
- The Kafka project ships its own `KafkaOptions` and `KafkaTransportBuilder`.
  No public type from this package is referenced by `EDA.Abstractions` or
  `EDA.Core`.

## 1.3 Interaction with Outbox / Dispatcher / Consumer pipeline

| Counterpart | Direction | Contract | Notes |
|---|---|---|---|
| `OutboxDispatcher` | → publisher | `IEventPublisher.PublishAsync(EventEnvelope, ct)` | Dispatcher opens the Producer span, classifies retries on `Result`, marks outbox state. |
| `IOutboxStore` | (none) | — | Provider does NOT touch the outbox. |
| `ConsumerRegistry` | ← host | `IConsumerRegistry.Registrations` | Snapshot read at `StartAsync`. |
| `ConsumerPipelineFactory` | ← host | `ConsumerRegistration.PipelineFactory(scopedSp)` | One DI scope per envelope. |
| `IConsumerDispositionResolver` | ← host | `Resolve(envelope, result)` → `ConsumerDisposition` | Translates pipeline result to commit / no-commit / DLQ-publish. |
| `IInboxStore` | (none, indirect) | — | Lives inside the pipeline; host never touches it. |
| `IEventSerializer` | (none) | — | Serialization happens at `EventBus`; provider sees bytes only. |

INFRASTRUCTURE_AGENT: every wire is satisfied by an existing seam → no
abstractions package change → R1 holds trivially.

---

# 2. COMPONENT DESIGN

## 2.1 KafkaEventPublisher

### Responsibilities
- Implement `IEventPublisher`.
- Borrow the current `IProducer<byte[], byte[]>` from `KafkaProducerFactory`
  (§7 owns its lifecycle).
- Map `EventEnvelope` → `Message<byte[], byte[]>` via `KafkaMessageMapper`.
- Convert producer outcomes (`DeliveryResult`, `KafkaException`,
  `ProduceException<,>`) into `Result.Result` — never throw on expected
  transient/poison conditions.

### Interfaces
- `IEventPublisher` (singleton — producer is thread-safe and heavy to allocate).

### Data flow (`PublishAsync`)
1. `OutboxDispatcher` invokes `PublishAsync(envelope, ct)`.
2. `KafkaMessageMapper.ToKafkaMessage(envelope)` → `Message<byte[], byte[]>`.
3. `producer = _factory.GetOrCreate()` (§7).
4. `await producer.ProduceAsync(envelope.Headers.Topic, message, ct)`.
5. Inspect `DeliveryResult<,>`:
   - `Persisted` → `Result.Success()`.
   - `NotPersisted` → `Result.Unavailable("kafka: not persisted")`.
   - Other → `Result.Unavailable("kafka: " + status)`.
6. On `ProduceException` with `Error.IsFatal == true` → report to factory
   (§7 rebuild contract) and return `Result.CriticalError(...)`.

### Failure model
| Symptom | Mapping | Why |
|---|---|---|
| Broker unreachable, retriable | `Unavailable` | Dispatcher reschedules per `IRetryPolicy`. |
| Authorization, schema, fatal producer | `CriticalError` | Dispatcher retries until exhausted then `MoveToDeadLetterAsync`. |
| Cancellation | `Unavailable` | Matches InMemory provider. |
| Programmer error (`ArgumentNull`) | Throw | Bug, not transport state. |

R4 compliance: NO Polly/retry loop inside the publisher.

### Batch path
`PublishBatchAsync` enqueues through `producer.Produce(...)` (fire-and-forget
delivery handler) and `await producer.FlushAsync(ct)` once at the end.
Per-item failure is reported as the first error in the returned `Result`.

## 2.2 KafkaConsumerHost

### Responsibilities
- Implement `IConsumerHost` + `IHostedService`.
- Run ONE background poll loop per bus.
- Apply `ConsumerDisposition` → Kafka commit / seek / DLQ.
- Surface rebalance callbacks to `KafkaRebalanceCoordinator` (§6).

### Data flow (`StartAsync` → poll loop)
1. `consumer = KafkaConsumerFactory.CreateFor(busName, distinctTopics, rebalanceHandlers)`.
2. `consumer.Subscribe(distinctTopics)`.
3. `runTask = Task.Run(PollLoop)`.

**PollLoop:**
```
while !ct.IsCancellationRequested:
  cr = consumer.Consume(Options.PollTimeout)
  if cr is null or cr.IsPartitionEOF: continue

  envelope = KafkaMessageMapper.FromKafkaMessage(cr)
  registration = registry.Find(cr.Topic, envelope.Headers.MessageType)
  if registration is null:
      log + StoreOffset + Commit  (unknown messageType, NOT poison)
      continue

  using activity = EdaActivitySource.Source.StartActivity(
      $"{cr.Topic} receive", ActivityKind.Consumer, parent: envelope.Headers.TraceParent)
  using scope = scopeFactory.CreateScope()
  pipeline = registration.PipelineFactory(scope.ServiceProvider)
  context  = new ConsumerContext(registration.ConsumerName, busName, ...)
  try:
      result = await pipeline(envelope, context, ct)
      disposition = dispositionResolver.Resolve(envelope, result)
  catch (OCE) when ct.IsCancellationRequested: break
  catch (Exception ex):
      disposition = dispositionResolver.Resolve(envelope, Result.CriticalError(ex.Message))

  ApplyDisposition(cr, disposition)
```

### Failure model
| Failure | Action |
|---|---|
| `ConsumeException` retryable | Log warning, do NOT commit, loop continues. |
| `ConsumeException` fatal | Stop host, throw — `IHostedService.StopAsync` chain triggers. |
| `OperationCanceledException` | Graceful shutdown. |
| Rebalance callback exception | Fail host (R7 — handler must be trivial; see §6). |

### Disposition → Kafka
| Disposition | Action |
|---|---|
| `Ack` | `consumer.StoreOffset(cr)`; commit per `Options.CommitMode`. |
| `Retry` | DO NOT commit. `consumer.Seek(cr.TopicPartitionOffset)` (bounded `Options.RetryBackoff` optional). |
| `DeadLetter` | Publish original message to DLQ topic + reason headers, THEN `StoreOffset` + commit original. |

## 2.3 KafkaMessageMapper

### Responsibilities
- Pure static class; no DI; byte-for-byte bidirectional adapter.
- `ToKafkaMessage(EventEnvelope)` → `Message<byte[],byte[]>`.
- `FromKafkaMessage(ConsumeResult<byte[],byte[]>)` → `EventEnvelope`.
- Codify §4 header table in `KafkaHeaderKeys` constants.

### Contract
```
ToKafkaMessage(EventEnvelope envelope)
    → Message<byte[], byte[]>
    {
        Key       = KafkaPartitionStrategy.Resolve(envelope.Headers),
        Value     = envelope.Body.ToArray(),
        Headers   = MapHeaders(envelope.Headers),
        Timestamp = new(envelope.Headers.OccurredAtUtc, TimestampType.CreateTime)
    }

FromKafkaMessage(ConsumeResult<byte[], byte[]> cr)
    → new EventEnvelope(
          MapHeadersBack(cr.Topic, cr.Message.Key, cr.Message.Timestamp, cr.Message.Headers),
          new ReadOnlyMemory<byte>(cr.Message.Value))
```

### Failure model
- `null`/empty headers → `ArgumentException` (programmer error, thrown).
- Unknown extra Kafka headers → flow into `EnvelopeHeaders.Extensions` (lossless round-trip).
- Reserved `dsr.eda.*` collision in `Extensions` → deduped by skipping
  Extensions write for reserved keys (prefers envelope canonical value).

## 2.4 KafkaPartitionStrategy

### Responsibilities
One internal class with one method:

```csharp
internal sealed class KafkaPartitionStrategy
{
    public byte[]? Resolve(EnvelopeHeaders headers);
}
```

### Key selection rules (in order)
1. `Headers.PartitionKey` non-null → UTF-8 bytes.
2. Else `Headers.Subject` non-null → UTF-8 bytes.
3. Else `null` → Kafka sticky/round-robin partitioner.

R4: NO "compute hash from payload". The source of ordering MUST be declared
by the publisher via `PublishOptions.PartitionKey`; anything else would silently
change consumer ordering across versions.

### Failure model
- Never throws. Null input → `null` return.

## 2.5 KafkaOptions

### Shape
```csharp
public sealed class KafkaOptions
{
    public string BusName { get; set; } = "default";
    public string BootstrapServers { get; set; } = "";      // required
    public string GroupIdPrefix { get; set; } = "dsr.eda";  // group.id = $"{prefix}.{BusName}"
    public string? ClientId { get; set; }
    public AutoOffsetReset AutoOffsetReset { get; set; } = AutoOffsetReset.Earliest;

    // Consumer
    public int SessionTimeoutMs { get; set; } = 30_000;
    public int MaxPollIntervalMs { get; set; } = 300_000;
    public TimeSpan PollTimeout { get; set; } = TimeSpan.FromMilliseconds(250);
    public CommitMode CommitMode { get; set; } = CommitMode.Periodic;
    public TimeSpan PeriodicCommitInterval { get; set; } = TimeSpan.FromSeconds(5);
    public TimeSpan RetryBackoff { get; set; } = TimeSpan.FromMilliseconds(100);

    // Producer
    public Acks Acks { get; set; } = Acks.All;
    public bool EnableIdempotence { get; set; } = true;     // Kafka driver idempotence; NOT business idempotency
    public int LingerMs { get; set; } = 5;
    public CompressionType Compression { get; set; } = CompressionType.Zstd;
    public TimeSpan ProducerFlushTimeout { get; set; } = TimeSpan.FromSeconds(10);

    // DLQ
    public string? DeadLetterTopic { get; set; } = null;    // null → "{topic}.dlq"

    // Security
    public KafkaSecurity Security { get; set; } = new();

    // Escape hatch — merged into ProducerConfig/ConsumerConfig last.
    public IDictionary<string, string> AdditionalProperties { get; set; }
        = new Dictionary<string, string>(StringComparer.Ordinal);
}

public sealed class KafkaSecurity
{
    public SecurityProtocol Protocol { get; set; } = SecurityProtocol.Plaintext;
    public SaslMechanism? SaslMechanism { get; set; }
    public string? SaslUsername { get; set; }
    public string? SaslPassword { get; set; }
    public string? SslCaLocation { get; set; }
    public string? SslCertificateLocation { get; set; }
    public string? SslKeyLocation { get; set; }
    public string? SslKeyPassword { get; set; }
}

public enum CommitMode { PerMessage, Periodic }
```

### Defaults (justification)
| Setting | Default | Why |
|---|---|---|
| `Acks` | `All` | Required for durability with idempotent producer. |
| `EnableIdempotence` | `true` | Cheap insurance against driver-level dupes. |
| `Compression` | `Zstd` | Best ratio at low CPU for JSON envelopes. |
| `AutoOffsetReset` | `Earliest` | Outbox-driven ⇒ consume backlog on new join. |
| `enable.auto.commit` | `false` (forced by factory) | Disposition-driven commit only. |
| `enable.auto.offset.store` | `false` (forced by factory) | Only `Ack` stores offsets. |
| `CommitMode` | `Periodic` | Throughput; `PerMessage` for stricter at-least-once window. |

### Validation rules (`KafkaOptionsValidator.Validate`)
- REJECT empty `BootstrapServers`.
- REJECT `Plaintext` against non-loopback host.
- REJECT `MaxPollIntervalMs < SessionTimeoutMs * 2`.
- REJECT `PeriodicCommitInterval <= 0` when `CommitMode == Periodic`.
- REJECT any `AdditionalProperties` key that overrides
  `enable.auto.commit`, `enable.auto.offset.store`, `allow.auto.create.topics`
  (these are invariants of the provider).

### Failure model
- Validator runs at `ValidateOnStart()`; misconfiguration fails app startup.

## 2.6 KafkaTransportBuilder

### Shape
Concrete subclass of `EdaTransportBuilder`, registered via the existing
`IEdaBuilder.AddTransport<KafkaTransportBuilder>`:

```csharp
public sealed class KafkaTransportBuilder : EdaTransportBuilder
{
    public override string ProviderName => "kafka";
    public KafkaOptions Options { get; } = new();

    protected internal override void Build(IEdaBuilder builder)
    {
        var services = builder.Services;
        Options.BusName = builder.BusName;

        services.AddOptions<KafkaOptions>(builder.BusName)
            .Configure(o => CopyFrom(Options, o))
            .Validate(KafkaOptionsValidator.Validate, "Kafka options invalid")
            .ValidateOnStart();

        services.AddSingleton<KafkaProducerFactory>();
        services.AddSingleton<KafkaConsumerFactory>();
        services.AddSingleton<KafkaRebalanceCoordinator>();

        services.AddSingleton<IEventPublisher, KafkaEventPublisher>();

        services.AddSingleton<KafkaConsumerHost>();
        services.AddSingleton<IConsumerHost>(sp => sp.GetRequiredService<KafkaConsumerHost>());
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<KafkaConsumerHost>());
    }
}
```

### Caller idiom (identical shape to InMemory)
```csharp
services.AddEda("orders", b => b
    .UseSerializer<SystemTextJsonEventSerializer>()
    .AddOutbox<EfOutboxStore>()
    .AddTransport<KafkaTransportBuilder>(k =>
    {
        k.Options.BootstrapServers = "kafka:9092";
        k.Options.Security.Protocol = SecurityProtocol.SaslSsl;
        k.Options.Security.SaslMechanism = SaslMechanism.ScramSha512;
    })
    .MapEvent<OrderPlaced>(m => m.WithTopic("orders.placed"))
    .MapConsumer<OrderPlaced, SendOrderConfirmation>());
```

### Failure model
- Builder misuse → fails at `services.BuildServiceProvider(validateScopes: true)`
  time via `EdaCompositionValidator`.

APPLICATION_AGENT: parity with InMemory at the call-site → consumer code moves
between providers without diff.

---

# 3. DATA FLOW (MANDATORY)

## 3.1 Producer Flow

```
EventBus.PublishAsync<TEvent>(typedEvent)
  └─ EnvelopeFactory.Build(typedEvent, IEventSerializer.Serialize)
       └─ Returns binary EventEnvelope  (TraceParent populated from Activity.Current)
  └─ IOutboxStore.EnqueueAsync(record)                       [transactional]
                                ⇣
OutboxDispatcher (BackgroundService, polls)
  └─ store.LeasePendingAsync(batchSize, leaseDuration)
  └─ for each record:
       └─ EdaActivitySource.Source.StartActivity("{topic} dispatch", Producer)
       └─ KafkaEventPublisher.PublishAsync(record.Envelope, ct)
              └─ producer = KafkaProducerFactory.GetOrCreate()   (§7)
              └─ KafkaMessageMapper.ToKafkaMessage(envelope)
              └─ producer.ProduceAsync(envelope.Headers.Topic, message, ct)
              └─ Enrich Activity.Current with partition+offset  (§8)
              └─ Map DeliveryResult → Result
              └─ On fatal ProduceException → factory.MarkFaulted(producer)  (§7)
       └─ if Success → store.MarkSentAsync
       └─ else → IRetryPolicy.Evaluate → MarkFailedAsync | MoveToDeadLetterAsync
```

Boundary check: bytes only past `EventBus`; no typed payload reaches the
provider.

## 3.2 Consumer Flow

```
KafkaConsumerHost (IHostedService.StartAsync)
  └─ consumer = KafkaConsumerFactory.CreateFor(busName, distinctTopics, rebalanceCoordinator)
  └─ consumer.Subscribe(topics)
  └─ runTask = Task.Run(PollLoop)

PollLoop:
  while !ct.IsCancellationRequested:
    cr = consumer.Consume(Options.PollTimeout)
    if cr is null or cr.IsPartitionEOF: continue

    envelope     = KafkaMessageMapper.FromKafkaMessage(cr)
    registration = registry.Find(cr.Topic, envelope.Headers.MessageType)
    if registration is null:
        log + StoreOffset + Commit (skip — unknown messageType, not poison)
        continue

    using activity = EdaActivitySource.Source.StartActivity(
        $"{cr.Topic} receive", ActivityKind.Consumer, parent: envelope.Headers.TraceParent)
    using scope = scopeFactory.CreateScope()
    pipeline = registration.PipelineFactory(scope.ServiceProvider)
    context  = new ConsumerContext(
        registration.ConsumerName, BusName,
        DeliveryAttempt: 1,                                   // pipeline's inbox owns attempt semantics
        DequeuedAtUtc: timeProvider.GetUtcNow().UtcDateTime,
        Activity: activity)

    try:
        result = await pipeline(envelope, context, ct)
        disposition = dispositionResolver.Resolve(envelope, result)
    catch (OCE) when ct.IsCancellationRequested: break
    catch (Exception ex):
        disposition = dispositionResolver.Resolve(envelope, Result.CriticalError(ex.Message))

    switch disposition:
      Ack:        StoreOffset(cr); maybe Commit (per Options.CommitMode)
      Retry:      Seek(cr.TopicPartitionOffset); optional Task.Delay(Options.RetryBackoff)
      DeadLetter: producer.Produce(dlqTopic, dlqMessage); StoreOffset; maybe Commit
```

---

# 4. CONTRACT MAPPING (STRICT TABLE)

Mapping is **lossless** and **reversible** over `EnvelopeHeaders`. Any addition
is a T3 break. This table is the wire SSOT for this provider.

| EnvelopeHeaders field | Kafka representation | Direction |
|---|---|---|
| `MessageId` (Guid) | header `dsr.eda.message.id` (utf-8 Guid "D") | both |
| `MessageType` (string) | header `dsr.eda.message.type` | both |
| `SchemaVersion` (int) | header `dsr.eda.schema.version` (utf-8 int) | both |
| `CorrelationId` | header `dsr.eda.correlation.id` | both |
| `CausationId` | header `dsr.eda.causation.id` | both |
| `UserId` | header `dsr.eda.user.id` | both |
| `TenantId` | header `dsr.eda.tenant.id` | both |
| `Source` | header `dsr.eda.source` | both |
| `TraceParent` | header `traceparent` (W3C standard) | both |
| `TraceState` | header `tracestate` (W3C standard) | both |
| `Baggage` | header `baggage` | both |
| `Topic` | `Message.Topic` (= `cr.Topic`); echoed in `dsr.eda.topic` for replay tooling | producer→`Topic` arg; consumer→`cr.Topic` |
| `PartitionKey` | `Message.Key` (UTF-8) | producer; consumer reconstructs from key |
| `Subject` | header `dsr.eda.subject` | both |
| `ContentType` | header `content-type` | both |
| `ContentEncoding` | header `content-encoding` (omitted when null) | both |
| `OccurredAtUtc` | `Message.Timestamp` (`TimestampType.CreateTime`) AND header `dsr.eda.occurred.at` (ISO-8601 fallback) | both |
| `EnqueuedAtUtc` | header `dsr.eda.enqueued.at` | both |
| `ExpiresAtUtc` | header `dsr.eda.expires.at` (omitted when null) | both |
| `DeliveryAttempt` | header `dsr.eda.delivery.attempt` (int) — provider NEVER increments | both |
| `IdempotencyKey` | header `dsr.eda.idempotency.key` | both |
| `Extensions` (opaque bag) | 1:1 — Kafka headers NOT in the above rows flow into `Extensions` on consume; on produce, `Extensions` keys NOT colliding with reserved `dsr.eda.*` are written verbatim | both |
| `Body` | `Message.Value` (byte[]) — **verbatim**, no re-encoding (Kafka topic-level compression handles wire compression) | both |

**Reversibility invariant:** `FromKafkaMessage(ToKafkaMessage(e)) == e`
byte-for-byte over `(Headers, Body)` — property-based test required in Step 2.

ARCHITECT_AGENT: any header-key rename is T3 per `EnvelopeHeaders` doc remarks.

---

# 5. ERROR & FAILURE MODEL

## 5.1 Producer failures

| Failure | Detection | Provider action | Downstream owner |
|---|---|---|---|
| Broker unreachable, retriable | `KafkaException` w/ retryable `ErrorCode` | `Result.Unavailable` | Dispatcher schedules retry |
| Authorization (ACL) | `KafkaException` w/ `TopicAuthorizationFailed` | `Result.CriticalError` | Dispatcher retries → DLQ |
| Producer fenced (epoch bump) | `ProduceException.Error.IsFatal == true` | `Result.CriticalError` + `factory.MarkFaulted(producer)` (§7 rebuilds on next call) | Dispatcher retries |
| Message too large | `MessageSizeTooLarge` | `Result.Invalid` (poison) | Disposition: DLQ |
| Cancellation | OCE w/ `ct.IsCancellationRequested` | `Result.Unavailable` | Dispatcher exits batch |
| Unknown / programmer error | Rethrow | Caught by dispatcher iteration `catch` | Logged + next iteration |

## 5.2 Consumer failures

| Failure | Provider action |
|---|---|
| `ConsumeException` retryable | Log warning, do NOT commit, loop continues. |
| `ConsumeException` fatal | Stop host, throw — `IHostedService.StopAsync` chain. |
| `OperationCanceledException` | Graceful shutdown. |
| Rebalance callback exception | Fail host (§6 — handler must be trivial). |

## 5.3 Deserialization handling

R3 + R4 — the Kafka layer does NOT deserialize the body. The terminal
middleware inside the pipeline factory calls `IEventSerializer.Deserialize`.
A `JsonException` there:

1. Bubbles to `ExceptionHandlingMiddleware`.
2. Becomes `Result.Invalid("POISON: deserialize failed: …")`.
3. `IPoisonClassifier` sees `Invalid` → `IsPoison = true`.
4. `IConsumerDispositionResolver` returns `DeadLetter`.
5. Provider publishes to `DeadLetterTopic`, commits the original.

Provider has zero knowledge of payload shape; zero special-case for deserialization.

## 5.4 Poison flow

DLQ topic resolution: `dlqTopic = Options.DeadLetterTopic ?? $"{originalTopic}.dlq"`.

DLQ message preserves ALL headers and adds:
- `dsr.eda.deadletter.reason` — first error message from pipeline result
- `dsr.eda.deadletter.original.topic` — `cr.Topic`
- `dsr.eda.deadletter.original.partition` — `cr.Partition.Value`
- `dsr.eda.deadletter.original.offset` — `cr.Offset.Value`
- `dsr.eda.deadletter.timestamp` — `timeProvider.GetUtcNow()` ISO-8601

## 5.5 Concern ownership (single-owner invariant)

| Concern | Kafka responsibility | EDA responsibility |
|---|---|---|
| Network-layer retry (TCP reconnect) | ✅ | — |
| Producer-side dedupe (idempotent producer) | ✅ | — |
| Replication / durability | ✅ (acks=all) | — |
| Partition assignment / rebalancing | ✅ | — |
| Offset tracking | ✅ | EDA decides WHEN to commit (post-disposition) |
| Outbox transactional publish | — | ✅ `OutboxDispatcher` |
| Business-level retry policy | — | ✅ `IRetryPolicy` (dispatcher) |
| Receiver dedup (effective once) | — | ✅ `IInboxStore` |
| Poison classification | — | ✅ `IPoisonClassifier` |
| DLQ destination decision | — | ✅ `IConsumerDispositionResolver` |
| DLQ wire mechanism | ✅ (publish to DLQ topic) | — |
| Trace propagation | shared — Kafka carries W3C; EDA enriches | shared |

SAFETY_AGENT: each row has exactly one owner. R7 satisfied.

---

# 6. REBALANCE SAFETY (NEW — MANDATORY)

Rebalance is the single event most likely to break at-least-once semantics in a
Kafka provider. This section defines the exact coordination between the driver
and the provider's commit cursor.

## 6.1 Invariants (inviolable)

| # | Invariant |
|---|---|
| I1 | No in-flight message is `Ack`'d into a partition the consumer no longer owns. |
| I2 | All stored offsets are flushed to the broker BEFORE revocation returns. |
| I3 | The InboxStore (pipeline-owned) MUST absorb any duplicate that results from unflushed offsets. |
| I4 | Rebalance callbacks never touch the pipeline directly (trivial handler only). |
| I5 | Poll-loop state is single-threaded per partition; the provider never spawns concurrent work per partition. |

## 6.2 `OnPartitionsAssigned`

Invoked by the Confluent driver AFTER the group has agreed on the new
assignment and BEFORE the next `Consume` returns a record from the new set.

Behavior (via `KafkaRebalanceCoordinator`):
1. Log at Info with EventId 305: assigned `TopicPartitionOffset` list.
2. `EdaMeters.ConsumerAssignments.Add(1, tag: busName)` (advisory metric).
3. Return assignment **unchanged** — the driver uses committed offsets by default.
   The provider does NOT inject custom offsets; "restart from committed"
   matches the at-least-once contract and avoids skipping records.
4. Clear any `Retry`-mode seek state for partitions NOT in the new assignment
   (they are owned by another consumer now).

Return value: the original assignment (never mutated).

## 6.3 `OnPartitionsRevoked`

Invoked BEFORE the driver releases the partitions. The poll loop is NOT
running concurrently (the driver serializes the callback with `Consume`).

Behavior:
1. Log at Info with EventId 306: revoked list.
2. **Synchronously commit stored offsets** for the revoked partitions:
   `consumer.Commit(revokedTopicPartitionOffsets)` wrapped in a
   `try/catch(KafkaException)` — if commit fails, log Warning EventId 307
   and proceed (the consumer that picks up the partition will rewind to the
   last committed offset; duplicates absorbed by Inbox per I3).
3. Abort any in-flight pipeline invocation for a revoked partition by
   cancelling the per-envelope `CancellationTokenSource`. (The poll loop
   uses one envelope at a time per consumer, but an in-flight `await` may
   still be running when revoke arrives.) The pipeline `ct` is linked to
   both the host CTS and a per-revocation CTS created by the coordinator.
4. If `disposition == DeadLetter` was already invoked for the in-flight
   envelope, the DLQ publish is fire-and-forget; the InboxStore in the new
   owner absorbs any duplicate delivery → exactly-once **effective** DLQ.
5. Return after commit — driver proceeds with revocation.

## 6.4 `OnPartitionsLost` (hard revocation)

Called when the session is lost (network partition, GC pause exceeding
`SessionTimeoutMs`). Partitions may already be assigned elsewhere.

Behavior:
1. Log Warning EventId 308: lost partitions.
2. Do NOT attempt to commit — the broker has already reassigned; a commit
   would be rejected or stale.
3. Cancel in-flight envelope token (same as §6.3 step 3).
4. InboxStore absorbs duplicate in the new owner (I3).

## 6.5 Message-loss / offset-corruption proof

| Scenario | Outcome | Reasoning |
|---|---|---|
| Revoke while envelope in-flight (pre-disposition) | Duplicate delivered to new owner; Inbox short-circuits. | Offsets for in-flight record NOT stored → broker returns same offset to new owner. |
| Revoke immediately after `Ack` (disposition computed) in `Periodic` mode | Revoke's sync commit (§6.3 step 2) flushes the Ack. If it fails, new owner re-delivers → Inbox short-circuits. | Store+Commit order preserves I2. |
| Revoke while `Retry` (seek done) | Seek state is local to consumer; new owner re-fetches same offset from broker. Idempotent. | No commit happened → broker returns same record. |
| Revoke mid-DLQ publish | DLQ publish retried by new owner on redelivery; Inbox short-circuits at handler; DLQ receives duplicate which downstream tooling dedupes by `dsr.eda.message.id`. | Acceptable — DLQ duplicates are observably benign. |
| Lost partition during `StoreOffset`-not-yet-Commit window | Duplicate; Inbox short-circuits. | I3. |

SAFETY_AGENT: no scenario produces message loss. Offset corruption is
prevented by forced `enable.auto.offset.store = false` + `enable.auto.commit = false`
(options validator rejects overrides, §2.5).

## 6.6 Interaction with `InboxIdempotency`

The rebalance coordinator has NO reference to `IInboxStore`. The two concerns
compose via the pipeline:

```
Rebalance → duplicate redelivery → PollLoop re-invokes pipeline →
  InboxIdempotencyMiddleware.TryRecordProcessedAsync(MessageId) →
    already-processed → short-circuit with Success → Ack → commit offset
```

R4 respected: rebalance safety is provider-local; effective-once is pipeline-local.

---

# 7. PRODUCER LIFECYCLE MANAGEMENT (NEW — MANDATORY)

`IProducer<,>` is thread-safe but can transition to a fatal state (epoch
fencing, broker protocol violation). The provider MUST handle rebuild without
deadlock and without losing outbox records.

## 7.1 Creation strategy

`KafkaProducerFactory` (singleton) owns the producer lifetime.

```csharp
internal sealed class KafkaProducerFactory : IDisposable
{
    private readonly KafkaOptions _options;
    private readonly ILogger<KafkaProducerFactory> _logger;
    private readonly object _lock = new();
    private IProducer<byte[], byte[]>? _current;
    private int _generation;                    // monotonic
    private volatile bool _disposed;

    public IProducer<byte[], byte[]> GetOrCreate();
    public void MarkFaulted(IProducer<byte[], byte[]> instance);
    public void Dispose();                      // flush + dispose
}
```

- First `GetOrCreate` call builds the producer via `ProducerBuilder<byte[],byte[]>(config)`
  where `config` is derived from `KafkaOptions` (with `enable.idempotence = true`,
  `acks = all`, `allow.auto.create.topics = false` forced).
- Subsequent calls return `_current` without locking (volatile read after
  publish of `_current`).
- Disposal flushes for up to `Options.ProducerFlushTimeout`.

## 7.2 Fatal error recovery

When `KafkaEventPublisher` catches `ProduceException` with `Error.IsFatal == true`:

1. Capture the instance reference.
2. Return `Result.CriticalError(...)` to the dispatcher (R4 — no internal retry).
3. Call `factory.MarkFaulted(instance)` (fire-and-forget; no await).

`MarkFaulted`:
```csharp
public void MarkFaulted(IProducer<byte[], byte[]> instance)
{
    lock (_lock)
    {
        if (_current is null || !ReferenceEquals(_current, instance))
            return;   // newer generation already replaced it — no-op
        var faulted = _current;
        _current = null;  // next GetOrCreate rebuilds
        _generation++;
        try { faulted.Dispose(); } catch { /* best-effort */ }
    }
}
```

The **next** `GetOrCreate` call (driven by the next dispatcher tick) rebuilds.
No dispatcher retry is short-circuited — the rebuild is lazy and occurs on the
hot path, which is acceptable because the dispatcher is already in an
exponential-backoff window after a `CriticalError`.

## 7.3 Thread-safety guarantees

| Operation | Concurrency model |
|---|---|
| `GetOrCreate` | Lock-free common path (volatile read of `_current`); one-time `lock`-guarded creation. Double-checked initialization. |
| `MarkFaulted` | `lock (_lock)`. Safe against concurrent publishers — losers compare by reference and no-op. |
| `Dispose` | `lock (_lock)` + `_disposed = true` gate. |
| `IProducer.Produce` / `ProduceAsync` | Thread-safe per Confluent driver contract. Multiple dispatcher workers may share the same instance. |

## 7.4 Rebuild strategy

- **Lazy.** Rebuild happens on the next `GetOrCreate` (the dispatcher's next
  tick after backoff).
- **Single-flight.** The `lock (_lock)` in `GetOrCreate`'s slow path ensures
  only one rebuild occurs even under concurrent dispatcher workers.
- **No in-flight drain.** `ProduceAsync` on the faulted instance has already
  returned to the caller (with exception). No drain needed.
- **Backoff bound.** Dispatcher's `IRetryPolicy` bounds rebuild frequency —
  the factory does not add its own backoff (R4).

## 7.5 Consumer lifetime (symmetry note)

Consumers are simpler: one per bus, created at `StartAsync`, disposed at
`StopAsync`. There is NO rebuild-on-fault for consumers — a fatal
`ConsumeException` stops the host and relies on orchestration
(Kubernetes/systemd) to restart the process. This matches Confluent guidance
and avoids silent-restart-loop pathologies.

## 7.6 Graceful shutdown order

`KafkaConsumerHost.StopAsync`:
1. Signal poll-loop CTS.
2. Await `runTask` with bounded timeout.
3. `consumer.Close()` — commits stored offsets, leaves the group cleanly.
4. Dispose consumer.

`KafkaProducerFactory.Dispose`:
1. `producer.Flush(Options.ProducerFlushTimeout)`.
2. Dispose producer.

Process shutdown: host first (no new records published by the process after
host stop), factory second (flush pending outbound records).

---

# 8. OBSERVABILITY MODEL

## 8.1 Trace propagation (W3C)
- **Producer span** — already opened by `OutboxDispatcher`
  (`"{topic} dispatch"`, `ActivityKind.Producer`). Publisher adds:
  - `messaging.kafka.destination.partition` (from `DeliveryResult.Partition.Value`)
  - `messaging.kafka.message.offset` (from `DeliveryResult.Offset.Value`)
  - `messaging.kafka.client_id` (from options)
- Outbound `traceparent` / `tracestate` headers are written from
  `envelope.Headers.TraceParent` (populated upstream by `EnvelopeFactory`).
- **Consumer span** — opened by host as `"{topic} receive"`,
  `ActivityKind.Consumer`, parented to the extracted `traceparent`. Tags:
  - `messaging.system = "kafka"`
  - `messaging.operation = "receive"`
  - `messaging.kafka.consumer.group = $"{prefix}.{busName}"`
  - `messaging.kafka.source.partition`
  - `messaging.kafka.message.offset`
  - `messaging.message.id` from `Headers.MessageId`

## 8.2 Metrics

Emitted on the shared `EdaMeters` — no provider-private meter.

| Metric | Tags added by Kafka | Source meter |
|---|---|---|
| `dsr.eda.published` | (dispatcher already records) | `EdaMeters.Published` |
| `dsr.eda.publish.duration` | (dispatcher already records) | `EdaMeters.PublishDuration` |
| `dsr.eda.consumed` | `topic`, `consumer`, `result` | `EdaMeters.Consumed` |
| `dsr.eda.consumer.lag` | (already emitted) | `EdaMeters.ConsumerLag` |

Provider adds ZERO new global metrics in v1. Kafka-internal lag
(offset-vs-high-watermark) is reserved for v1.1 behind a flag.

## 8.3 Logging
- `LoggerMessage`-source-generated, mirrors `InMemoryConsumerHost` style.
- EventIds reserved: **300–319** (Kafka).
  - 300: producer started
  - 301: producer published
  - 302: producer fatal
  - 303: consumer started
  - 304: consumer stopped
  - 305: partitions assigned
  - 306: partitions revoked
  - 307: revoke-commit failed
  - 308: partitions lost
  - 309: DLQ published
  - 310–319: reserved
- NEVER log payload bytes; NEVER log SASL credentials or SSL key passwords.

## 8.4 End-to-end trace continuity proof

A producer→consumer trace is end-to-end iff:
1. `EnvelopeFactory` populates `TraceParent` from `Activity.Current` ✅ (already does).
2. Mapper writes header `traceparent` ✅ (§4).
3. Consumer host reads header `traceparent` and parents the receive span ✅ (§8.1).

REVIEW_AGENT: continuity holds without any abstraction change.

---

# 9. PERFORMANCE & SCALABILITY

## 9.1 Partitioning strategy
- `PartitionKey` (or `Subject` fallback) drives the natural Kafka partitioner.
- For aggregate-scoped ordering, callers MUST set
  `PublishOptions.PartitionKey = aggregate.Id.ToString()` (documented on
  `PublishOptions`).
- Topic partition count is broker-side; provider does not auto-create topics
  (`allow.auto.create.topics = false` is enforced and cannot be overridden via
  `AdditionalProperties`).

## 9.2 Consumer scaling model
- Horizontal scale = add process replicas (each runs one `KafkaConsumerHost`).
- Per-partition concurrency = 1 (Kafka invariant).
- Per-process concurrency = partitions assigned to this group member.
- Throughput-bound consumer: increase topic partition count → add replicas;
  no provider config change needed.

## 9.3 Throughput considerations
- Singleton `IProducer<,>` per process (thread-safe, heavy to allocate).
- `Acks=All` + `EnableIdempotence=true` cap throughput around 10–50k msg/s per
  partition; raise `LingerMs` (default 5ms) to amortize syscalls on larger
  dispatcher batches.
- `Compression=Zstd` typically yields 3–5× wire reduction for JSON envelopes.
- `producer.Produce` (fire-and-forget) used in `PublishBatchAsync`; awaited via
  `FlushAsync`. `PublishAsync` uses `ProduceAsync` for deterministic `Result`
  mapping.
- No `Channel<ConsumeResult>` buffering — would pull ahead of commit cursor
  and break at-least-once semantics.

ARCHITECT_AGENT: scaling is standard Kafka ops; no novel patterns introduced.

---

# 10. EDGE CASES

| Case | Handling |
|---|---|
| Duplicate delivery (rebalance, replay) | `IInboxStore.TryRecordProcessedAsync` short-circuits; provider does nothing special. |
| Rebalance mid-processing | §6.3 — commit stored offsets on revoke; in-flight envelope's CTS cancelled; new owner re-delivers; Inbox absorbs. |
| Large messages | `MessageSizeTooLarge` → `Result.Invalid` → DLQ. No auto-chunking (out of scope). |
| Unknown message types on a subscribed topic | Log warning, commit (drop). NOT poison — subscribing app simply isn't bound. |
| Network partitions (broker unreachable) | Publisher returns `Unavailable`; dispatcher backs off. Consumer keeps polling, log-rate-limited. If session lost → §6.4. |
| Tombstones (`Value == null`) | Treated as `Body = ReadOnlyMemory<byte>.Empty`. Pipeline concern (`Body.Length == 0` → deserialize error → poison → DLQ). |
| Consumer host start before dispatcher | Independent; producer side waits on outbox; consumer side starts polling immediately. |
| Graceful shutdown | §7.6. |
| Schema-version skew (consumer behind) | `SchemaVersion` header read; deserialization mismatch → `Invalid` → DLQ. Versioning is application-level. |
| Out-of-order events | Kafka guarantees order per partition only. Application MUST scope ordering by `PartitionKey`. |
| Producer fatal mid-batch | §7.2 — `Result.CriticalError` + lazy rebuild on next call. |

---

# 11. ATOMIC IMPLEMENTATION PLAN (CRITICAL)

All steps target a new project:
`src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/`.

Project file:
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <LangVersion>latest</LangVersion>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\Dsr.Architecture.Infrastructure.EDA.Abstractions\Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj" />
    <ProjectReference Include="..\Dsr.Architecture.Infrastructure.EDA\Dsr.Architecture.Infrastructure.EDA.csproj" />
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="Confluent.Kafka" Version="2.5.*" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection.Abstractions" />
    <PackageReference Include="Microsoft.Extensions.Hosting.Abstractions" />
    <PackageReference Include="Microsoft.Extensions.Logging.Abstractions" />
    <PackageReference Include="Microsoft.Extensions.Options" />
  </ItemGroup>
</Project>
```

Reference to `EDA.Core` authorized **only** for `EdaActivitySource` / `EdaMeters`.
ApiCompat must show no other type usage from EDA.Core.

---

### Step 1 — `KafkaOptions` + validator

**Files**
- `Configuration/KafkaOptions.cs` (+ `KafkaSecurity`, `CommitMode`).
- `Configuration/KafkaOptionsValidator.cs` (`internal static bool Validate(KafkaOptions)`).

**Dependencies** — none (POCO).

**Expected output**
- Compile clean; zero external references beyond `Confluent.Kafka` enum types.
- `Validate` enforces §2.5 rules (incl. `AdditionalProperties` override rejection).

**Validation criteria**
- Unit tests: every invalid-state produces a specific failure message.
- Unit test: default `KafkaOptions` passes validation against `localhost:9092`.

---

### Step 2 — `KafkaMessageMapper`

**Files**
- `Serialization/KafkaMessageMapper.cs` (`internal static class`).
- `Serialization/KafkaHeaderKeys.cs` — codifies §4 table as `const string` fields.

**Dependencies** — Step 1; `EDA.Abstractions`.

**Expected output**
- Pure functions `ToKafkaMessage` / `FromKafkaMessage`.
- 100% header round-trip per §4.

**Validation criteria**
- Property-based test (FsCheck-style): arbitrary `EnvelopeHeaders` → produce →
  consume → byte-equal `Headers + Body`. (R6.)
- Static test: `Extensions` collisions with reserved keys are deduped.

---

### Step 3 — `KafkaPartitionStrategy`

**Files**
- `Routing/KafkaPartitionStrategy.cs` (`internal sealed class`).

**Dependencies** — Step 2 (mapper consumes it).

**Expected output**
- Single method `Resolve(EnvelopeHeaders) → byte[]?` per §2.4.

**Validation criteria**
- Three rule-driven unit tests (explicit `PartitionKey`; fallback to `Subject`; null → null).
- Fuzz test: `Resolve` never throws over 10k random header combinations.

---

### Step 4 — `KafkaProducerFactory` + `KafkaEventPublisher`

**Files**
- `Internal/KafkaProducerFactory.cs` — §7 lifecycle.
- `Bus/KafkaEventPublisher.cs` — `internal sealed class : IEventPublisher`.

**Dependencies** — Steps 1, 2, 3.

**Expected output**
- Implements `PublishAsync` / `PublishBatchAsync` per §2.1.
- Maps producer outcomes per §5.1.
- Throws zero exceptions for transient/poison conditions.
- Fatal error path calls `factory.MarkFaulted(producer)` per §7.2.

**Validation criteria**
- Unit test: `MarkFaulted` with stale reference is no-op (§7.2).
- Integration test (Testcontainers `Confluent.Kafka` image):
  publish 1 envelope → consume via raw `IConsumer<byte[],byte[]>` →
  assert full §4 header round-trip + body byte-equality.

---

### Step 5 — `KafkaConsumerFactory` + `KafkaConsumerHost` (+ rebalance coordinator)

**Files**
- `Internal/KafkaConsumerFactory.cs` — forces `EnableAutoCommit = false`,
  `EnableAutoOffsetStore = false`, `AllowAutoCreateTopics = false`.
- `Internal/KafkaRebalanceCoordinator.cs` — §6 callback implementation.
- `Consumers/KafkaConsumerHost.cs` — `internal sealed partial class : IConsumerHost, IHostedService`.

**Dependencies** — Steps 1–4 (publisher-factory reused for DLQ publishes via
injected `KafkaProducerFactory`; do NOT inject `IEventPublisher` for the DLQ
path to avoid double `Result` mapping on a fire-and-forget write).

**Expected output**
- Mirrors `InMemoryConsumerHost` lifecycle shape (`StartAsync`, `StopAsync`).
- Disposition → Kafka mapping per §2.2.
- Rebalance callbacks wired per §6.
- `LoggerMessage` source-generated logs, EventIds 300–319.

**Validation criteria**
- Integration test: end-to-end produce → consume → handler invoked → Ack
  commits offset (verified by re-subscribe seeing nothing).
- Disposition matrix (Testcontainers):
  - `Ack` commits offset.
  - `Retry` does NOT commit; next `Consume` returns same offset.
  - `DeadLetter` publishes to `{topic}.dlq` AND commits original.
- Rebalance test: spin 2 consumer hosts on same group; kill one mid-flight;
  assert (a) no message loss; (b) duplicate absorbed by `IInboxStore`
  (fake impl asserts `TryRecord` returns false on second call); (c) final
  committed offset matches produced count.

---

### Step 6 — `KafkaTransportBuilder`

**Files**
- `Configuration/KafkaTransportBuilder.cs` — public, sealed, subclass of
  `EdaTransportBuilder` per §2.6.

**Dependencies** — Steps 1–5.

**Expected output**
- Plug-in composition registers exactly: `IEventPublisher` (Kafka),
  `IConsumerHost` (Kafka), `IHostedService` (same instance),
  `KafkaProducerFactory`, `KafkaConsumerFactory`, `KafkaRebalanceCoordinator`,
  `IOptions<KafkaOptions>` with `ValidateOnStart`.

**Validation criteria**
- Composition test (unit-level): `services.AddEda("orders", b => b
  .AddOutbox<EfOutboxStore>().AddTransport<KafkaTransportBuilder>(...))` →
  `BuildServiceProvider(validateScopes: true)` succeeds.
- `EdaCompositionValidator` passes: exactly one publisher per bus, host
  registered, no double registration.

---

### Step 7 — Observability hardening

**Files**
- `Telemetry/KafkaActivityEnrichment.cs` — internal helper adding
  `messaging.kafka.*` tags to an existing `Activity`.
- Touch `KafkaEventPublisher` (post-produce enrich `Activity.Current`).
- Touch `KafkaConsumerHost` (open consumer activity per §8.1).

**Dependencies** — Steps 4, 5.

**Expected output**
- Trace continuity test: produce + consume under an OTEL `ActivityListener`;
  assert producer span and consumer span share `TraceId`; consumer span's
  `ParentSpanId == ProducerSpanId`.
- NO new metric instruments (R4 / observability simplicity).

**Validation criteria**
- Span tag set matches §8.1 exactly (unit-level assertion on collected tags).

---

### Step 8 — Governance validation (REQUIRED, non-code)

**Actions**
- Run `governance/abstraction-leakage-detector` — REJECT if any
  `Confluent.Kafka` type leaks via a public signature of the new package.
- Run `governance/dependency-direction-enforcer` — confirm only the two
  authorized references (Abstractions, Core).
- Run `api-contract/public-surface-diff` against `EDA.Abstractions` and
  `EDA.Core` — assert **0 diff**. (R1 evidence.)
- Run `persistence/provider-convergence` (adapted for EDA) — new provider
  passes the InMemory conformance suite unchanged.
- Update `Dsr.Architecture.sln` to include the new project + tests project.

**Expected output**
- Audit report appended to `docs/Refactors/EDA/AuditReport.md` under
  "Kafka provider — V4".

**Validation criteria**
- All four skill runs REJECT none. Any REJECT fails the step.

---

# 12. VALIDATION STRATEGY

## 12.1 No abstraction leakage
- Static check: `governance/abstraction-leakage-detector` against
  `EDA.Abstractions` and `EDA.Core` — they MUST NOT compile against the
  Kafka project.
- Public-API diff (Step 8) on both packages = 0 lines.
- Reflection test in `Kafka.Tests`: enumerate all public types in the new
  package; assert no public method or property references any
  `Confluent.*` type except enum re-exports via `KafkaOptions` (explicitly
  allow-listed).

## 12.2 End-to-end correctness
Three integration tests under Testcontainers (single-broker Confluent image):

1. **Producer-only.** Publish via `IEventBus`, lease+dispatch in-process,
   consume via raw `IConsumer` — assert §4 header table + body bytes.
2. **Consumer-only.** Produce via raw `IProducer`, run `KafkaConsumerHost`
   bound to a stub `IEventConsumer<TEvent>`, assert handler called with the
   correctly deserialized event AND offset is committed.
3. **Round-trip + rebalance.** Two replicas of the consumer host on the same
   group; kill one mid-flight; assert each message is handled exactly once
   (Inbox-backed) and offsets converge to produced count.

## 12.3 Provider pluggability
- Composition test: identical `MapConsumer` graph compiles against
  `AddInMemoryEda` and `AddTransport<KafkaTransportBuilder>` — only the
  transport-builder line differs. No application code change.
- Conformance suite (extension of the InMemory conformance pack) runs
  unchanged against the Kafka host: same handler, same `Result` outcomes,
  same disposition semantics observed.

## 12.4 Trace continuity
- In-process OTEL `ActivityListener` captures `EdaActivitySource`.
- Publish → consume one envelope; assert:
  - exactly one Producer span and one Consumer span,
  - both share `TraceId`,
  - Consumer span's `ParentSpanId == ProducerSpanId`.

## 12.5 Rebalance safety
- `KafkaRebalanceCoordinator` unit test with a recording fake consumer —
  asserts commit-on-revoke, no-commit-on-lost, CTS cancellation on both.

## 12.6 Producer lifecycle
- Unit test for `KafkaProducerFactory.MarkFaulted`:
  (a) marks current as null + increments generation;
  (b) stale reference is no-op;
  (c) next `GetOrCreate` rebuilds (observed via generation delta);
  (d) concurrent `GetOrCreate` after fault rebuilds once (single-flight).

---

# 🧠 MULTI-AGENT VALIDATION

| Agent | Findings | Verdict |
|---|---|---|
| ARCHITECT_AGENT | Adapter-only design reuses two existing seams; zero abstraction additions; header table is wire SSOT; rebalance + lifecycle isolated to provider internals. | ✅ APPROVE |
| INFRASTRUCTURE_AGENT | Full wiring achievable via `Confluent.Kafka` + existing DI; mirrors InMemory shape; producer/consumer factories encapsulate all driver-specific construction. | ✅ APPROVE |
| APPLICATION_AGENT | Handler code, `MapConsumer`, and `IEventBus.PublishAsync` are byte-identical between InMemory and Kafka; only the transport-builder line differs. | ✅ APPROVE |
| SAFETY_AGENT | Single-owner invariant holds across §5, §6, §7; no retry/idempotency duplication; producer driver-idempotence is orthogonal to business idempotency; rebalance scenarios provably lossless. | ✅ APPROVE |
| REVIEW_AGENT | All seven hard rules satisfied; `ExecutionBlueprint2.md` unchanged; no public surface change; both v2-mandatory sections (§6 rebalance, §7 lifecycle) fully specified with invariants and failure tables. | ✅ APPROVE |

---

# 🚨 FAILURE CONDITIONS (re-evaluated, all CLEAR)

| Stop condition | Status |
|---|---|
| Kafka leaks into core | NO — Step 8 gates via `abstraction-leakage-detector` + `public-surface-diff = 0`. |
| Typed events cross transport boundary | NO — R3; mapper operates on binary `EventEnvelope` only. |
| Mapping incomplete | NO — §4 table is exhaustive over `EnvelopeHeaders`; §12.2 asserts round-trip. |
| Flow undefined | NO — §3.1 + §3.2 cover both directions terminal-to-terminal. |
| Rebalance unsafe | NO — §6 invariants I1–I5 with proof table §6.5. |
| Producer lifecycle ambiguous | NO — §7 specifies creation, fault, rebuild, dispose, ordering. |

---

# 🎯 FINAL DELIVERABLE

This plan is **execution-ready** (V4 atomic build):

- 8 atomic steps, each producing independently buildable files with validation criteria.
- All seams already exist; zero changes to `EDA.Abstractions` or `EDA.Core`
  (beyond authorized telemetry consumption).
- Header mapping, error mapping, disposition mapping, rebalance behavior, and
  producer lifecycle are wire-/state-binding tables — no further design decisions
  required during build.
- Validation strategy is enumerable and automatable (governance skills + 3
  integration tests + trace test + rebalance test + lifecycle unit tests).

**Meta-rule satisfied:** this plan proves the EDA architecture supports a real
distributed transport without abstraction change. The provider is a pure
adapter over the binary `EventEnvelope` boundary.

End of plan v2.
