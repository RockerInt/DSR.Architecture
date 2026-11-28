# Kafka Provider — Architecture & Atomic Implementation Plan (v2.1)

**Package:** `Dsr.Architecture.Infrastructure.EDA.Providers.Kafka`
**Status:** DESIGN — execution-ready (V4 atomic build)
**SSOT inputs:** `docs/Refactors/EDA/ExecutionBlueprint2.md`, `docs/Refactors/EDA/KafkaPlan.md`
**Reference provider:** `Dsr.Architecture.Infrastructure.EDA.InMemory`
**Decision tier:** T2 — additive provider package, **0 diff** in `EDA.Abstractions` / `EDA.Core`.
**Authoring agents:** ARCHITECT_AGENT · INFRASTRUCTURE_AGENT · APPLICATION_AGENT · SAFETY_AGENT · REVIEW_AGENT

---

## 0. Cardinal Constraint Restatement (binding)

| # | Rule |
|---|---|
| R1 | `Confluent.Kafka` types MUST NOT appear in any signature exposed by `EDA.Abstractions` or `EDA.Core`. |
| R2 | The provider is a **pure adapter**: `EventEnvelope ↔ Message<byte[], byte[]>`. No business behavior. |
| R3 | The provider sees **only** the binary `EventEnvelope` (`EnvelopeHeaders` + `ReadOnlyMemory<byte> Body`). The typed `EventEnvelope<TEvent>` lives strictly between `IEventBus` and `EnvelopeFactory` and never crosses the outbox boundary. |
| R4 | NO retry, NO idempotency, NO DLQ classification inside the provider. Owners: `OutboxDispatcher` (retry policy), `IInboxStore` (effective-once), `IPoisonClassifier` (poison), `IConsumerDispositionResolver` (verdict). The provider executes the verdict only. |
| R5 | Any conflict with `ExecutionBlueprint2.md` → REJECT design. |
| R6 | Mapping is **lossless and reversible** over `EnvelopeHeaders` + `Body` — proven by property-based round-trip test (§12.2). |
| R7 | Each failure has exactly ONE owner (§5 / §6 / §7). No shared retry counters, no shared dedup state. |

REVIEW_AGENT verdict on rules: ✅ honored end-to-end; no waivers requested.

---

# 1. ARCHITECTURAL OVERVIEW

## 1.1 Role of the Kafka provider

The Kafka package is a **transport adapter** that plugs into two existing seams:

- **`IEventPublisher`** — invoked exclusively by `OutboxDispatcher`.
- **`IConsumerHost` (+ `IHostedService`)** — drives the registered `ConsumerPipelineFactory`.

It introduces **zero new abstractions**. It supplies six concrete public types
(`KafkaTransportBuilder`, `KafkaOptions`, `KafkaSecurity`, `CommitMode`,
`PartitioningMode`, `KafkaHealthState`) and ten internal types
(publisher, host, mapper, partition strategy, producer factory, consumer factory,
rebalance coordinator, header keys, DLQ writer, log source).

## 1.2 Boundaries

```
┌──────────────────────────── Application ──────────────────────────────┐
│ IEventBus.PublishAsync<TEvent>(typedEvent)                            │
└──────────────────────────────┬────────────────────────────────────────┘
                               │  typed; serializer runs HERE
┌──────────────────────────────▼────────────────────────────────────────┐
│ EDA.Core   EnvelopeFactory.Build → IOutboxStore.EnqueueAsync          │
└──────────────────────────────┬────────────────────────────────────────┘
                               │  binary EventEnvelope (canonical wire)
┌──────────────────────────────▼────────────────────────────────────────┐
│ EDA.Core   OutboxDispatcher → IEventPublisher.PublishAsync            │
└──────────────────────────────┬────────────────────────────────────────┘
                               │
================ TRANSPORT BOUNDARY (binary only past this line) =======
                               │
┌──────────────────────────────▼────────────────────────────────────────┐
│ KAFKA PROVIDER                                                        │
│   KafkaEventPublisher    → IProducer<byte[], byte[]>                  │
│   KafkaConsumerHost      ← IConsumer<byte[], byte[]>                  │
│   KafkaMessageMapper     ↔ EventEnvelope ↔ Confluent.Kafka.Message    │
│   KafkaPartitionStrategy                                              │
│   KafkaProducerFactory   (lifetime, fault, rebuild)                   │
│   KafkaConsumerFactory   (per-bus, rebalance handlers)                │
│   KafkaRebalanceCoordinator                                           │
│   KafkaDeadLetterWriter                                               │
└──────────────────────────────┬────────────────────────────────────────┘
                               │
================ TRANSPORT BOUNDARY (binary only past this line) =======
                               │
┌──────────────────────────────▼────────────────────────────────────────┐
│ EDA.Core   ConsumerRegistry → ConsumerPipelineFactory                 │
│            (TraceContext → Metrics → ExceptionHandling →              │
│             InboxIdempotency → RetryClassifier →                      │
│             terminal: deserialize + invoke handler)                   │
└──────────────────────────────┬────────────────────────────────────────┘
                               │
┌──────────────────────────────▼────────────────────────────────────────┐
│ Application  IEventConsumer<TEvent>.HandleAsync                       │
└───────────────────────────────────────────────────────────────────────┘
```

**Inviolable boundary properties** (SAFETY_AGENT):

- The Kafka project depends on `EDA.Abstractions` (contracts, builder base) and on
  `EDA.Core` **only** for `EdaActivitySource` and `EdaMeters` (telemetry seam,
  authorized by their public XML-doc remarks).
- The Kafka project owns its `KafkaOptions` and `KafkaTransportBuilder`.
  No public type from this package is referenced from `EDA.Abstractions` or
  `EDA.Core` (`api-contract/public-surface-diff` against both must be **0 lines**).

## 1.3 Interaction with Outbox / Dispatcher / Consumer pipeline

| Counterpart | Direction | Contract | Notes |
|---|---|---|---|
| `OutboxDispatcher` | → publisher | `IEventPublisher.PublishAsync(EventEnvelope, ct)` | Dispatcher opens the producer span; classifies retries on returned `Result`. |
| `IOutboxStore` | (none) | — | Provider **never** touches the outbox. |
| `ConsumerRegistry` | ← host | `IConsumerRegistry.Registrations` snapshot at `StartAsync`. |
| `ConsumerPipelineFactory` | ← host | `registration.PipelineFactory(scopedSp)` once per envelope. |
| `IConsumerDispositionResolver` | ← host | `Resolve(envelope, result)` → `ConsumerDisposition`. |
| `IInboxStore` | (none, indirect) | — | Lives inside the pipeline; host never touches it. |
| `IEventSerializer` | (none) | — | Serialization happens at `EventBus` and inside the terminal pipeline middleware; provider sees bytes only. |

INFRASTRUCTURE_AGENT: every wire is satisfied by an existing seam → no
abstractions package change → R1 holds trivially.

---

# 2. COMPONENT DESIGN

Each component states: responsibilities · interfaces · data flow · failure model.

## 2.1 `KafkaEventPublisher` — `internal sealed class : IEventPublisher`

### Responsibilities
- Implement `IEventPublisher.PublishAsync` and `PublishBatchAsync`.
- Borrow the active `IProducer<byte[], byte[]>` from `KafkaProducerFactory`.
- Map `EventEnvelope` → `Message<byte[], byte[]>` via `KafkaMessageMapper`.
- Translate `DeliveryResult`, `KafkaException`, `ProduceException<,>` into
  `Result.Result` — never throw on transient/poison conditions.

### Interfaces
- `IEventPublisher` (singleton — Confluent's `IProducer<,>` is thread-safe and
  expensive to allocate).

### Data flow (`PublishAsync`)
1. `var message = KafkaMessageMapper.ToKafkaMessage(envelope);`
2. `var producer = _factory.GetOrCreate();`
3. `var dr = await producer.ProduceAsync(envelope.Headers.Topic, message, ct);`
4. Enrich `Activity.Current` with `messaging.kafka.destination.partition` and
   `messaging.kafka.message.offset` (§8.1).
5. Map `dr.Status`:
   - `Persisted` → `Result.Success()`.
   - `NotPersisted` → `Result.Unavailable("kafka: not persisted")`.
   - `PossiblyPersisted` → `Result.Unavailable("kafka: possibly persisted")`.
6. On `ProduceException` with `Error.IsFatal == true`:
   `_factory.MarkFaulted(producer); return Result.CriticalError(ex.Error.Reason);`
7. On `ProduceException` non-fatal: return `Result.Unavailable(ex.Error.Reason)`.
8. On `OperationCanceledException` with `ct.IsCancellationRequested`: return
   `Result.Unavailable("cancelled")` (mirrors `InMemoryPublisher`).

### Batch path (`PublishBatchAsync`)
- For each envelope: `producer.Produce(topic, message, deliveryHandler)` (fire-and-forget).
- `await producer.FlushAsync(ct)` once at the end.
- Aggregate per-item delivery handler results; first non-success becomes the
  returned `Result.Unavailable`/`CriticalError`.
- Order is preserved within a partition (Kafka guarantee + idempotent producer).

### Failure model
| Symptom | Mapping | Owner of next step |
|---|---|---|
| Broker unreachable, retriable | `Unavailable` | Dispatcher reschedules per `IRetryPolicy`. |
| ACL / authorization | `CriticalError` | Dispatcher: retry until exhausted → `MoveToDeadLetterAsync`. |
| Producer fenced (epoch bump) | `CriticalError` + `factory.MarkFaulted` | Dispatcher backs off; next call rebuilds producer. |
| `MessageSizeTooLarge` | `Result.Invalid("POISON: message too large")` | Dispatcher: `MoveToDeadLetterAsync` (poison). |
| Cancellation | `Unavailable` | Dispatcher exits batch. |
| `ArgumentNull` / programmer error | Throw | Dispatcher catches at iteration boundary; logs + advances. |

R4 compliance: no Polly loop, no internal retry counter, no "wait and re-produce".

## 2.2 `KafkaConsumerHost` — `internal sealed partial class : IConsumerHost, IHostedService`

### Responsibilities
- Run **one** background poll loop per bus.
- Translate `ConsumerDisposition` to Kafka primitives: `StoreOffset` + `Commit`,
  `Seek`, or DLQ-publish-then-commit.
- Surface rebalance callbacks to `KafkaRebalanceCoordinator` (§6).

### Interfaces
- `IConsumerHost` — `ProviderName => "kafka"`, `BusName => _options.BusName`.
- `IHostedService` — `StartAsync` / `StopAsync` for `Microsoft.Extensions.Hosting`.

### Data flow (`StartAsync` → `PollLoop`)
```
StartAsync(ct):
  if running: return                                  // idempotent
  topics = _registry.Registrations.Select(r => r.Topic).Distinct()
  _consumer = _consumerFactory.CreateFor(busName, topics, _coordinator)
  _consumer.Subscribe(topics)
  _hostCts = CancellationTokenSource.CreateLinkedTokenSource(ct)
  _runTask = Task.Run(() => PollLoop(_hostCts.Token))

PollLoop(ct):
  while !ct.IsCancellationRequested:
    cr = _consumer.Consume(_options.PollTimeout)
    if cr is null or cr.IsPartitionEOF: continue

    envelope = KafkaMessageMapper.FromKafkaMessage(cr)
    reg = _registry.Find(cr.Topic, envelope.Headers.MessageType)
    if reg is null:
        Log.UnknownMessageType(cr.Topic, envelope.Headers.MessageType)
        _consumer.StoreOffset(cr); MaybeCommit(); continue          // not poison

    using activity = EdaActivitySource.Source.StartActivity(
        $"{cr.Topic} receive", ActivityKind.Consumer,
        parentContext: ExtractW3C(envelope.Headers))
    using scope = _scopeFactory.CreateScope()
    pipeline = reg.PipelineFactory(scope.ServiceProvider)
    context  = new ConsumerContext(reg.ConsumerName, BusName,
                                   DeliveryAttempt: 1,
                                   DequeuedAtUtc: _time.GetUtcNow().UtcDateTime,
                                   Activity: activity)
    using envelopeCts = _coordinator.CreateLinkedCts(cr.TopicPartition, ct)

    Result result;
    try     { result = await pipeline(envelope, context, envelopeCts.Token); }
    catch (OCE) when (ct.IsCancellationRequested) { break; }
    catch (Exception ex)
            { result = Result.CriticalError(ex.Message); }

    var disposition = _resolver.Resolve(envelope, result)
    ApplyDisposition(cr, envelope, disposition)
```

`ApplyDisposition`:
| Disposition | Kafka actions |
|---|---|
| `Ack` | `_consumer.StoreOffset(cr); MaybeCommit();` |
| `Retry` | DO NOT store/commit. `_consumer.Seek(cr.TopicPartitionOffset);` Optional `Task.Delay(_options.RetryBackoff, ct)`. |
| `DeadLetter` | `await _dlqWriter.WriteAsync(cr, envelope, result, ct); _consumer.StoreOffset(cr); MaybeCommit();` |

`MaybeCommit`:
- `PerMessage` → `_consumer.Commit(cr)`.
- `Periodic` → no-op; `_periodicCommitTimer` runs `_consumer.Commit()`
  every `PeriodicCommitInterval`. Final `Commit()` happens on `StopAsync` and on
  every `OnPartitionsRevoked` (§6.3).

### Failure model
| Failure | Action |
|---|---|
| `ConsumeException` retryable | Log warning (EventId 311); do NOT commit; loop continues. |
| `ConsumeException` fatal | Log error (EventId 312); stop host; throw — `IHostedService.StopAsync` chain triggers. |
| `OperationCanceledException` | Graceful shutdown. |
| Rebalance callback exception | Fail host (§6 — handlers must be trivial). |
| Pipeline exception | Captured; converted to `Result.CriticalError`; resolver decides DLQ vs retry. |

## 2.3 `KafkaMessageMapper` — `internal static class`

### Responsibilities
- Pure functions; no DI; byte-for-byte bidirectional adapter.
- Codify §4 in `KafkaHeaderKeys` constants.

### Contract
```csharp
public static Message<byte[], byte[]> ToKafkaMessage(EventEnvelope envelope);
public static EventEnvelope FromKafkaMessage(ConsumeResult<byte[], byte[]> cr);
```

`ToKafkaMessage`:
- `Key` = `KafkaPartitionStrategy.Resolve(envelope.Headers)` (UTF-8 bytes or null).
- `Value` = `envelope.Body.ToArray()` (verbatim bytes).
- `Headers` = `MapHeaders(envelope.Headers)` per §4 table; reserved
  `dsr.eda.*` keys take precedence over `Extensions` collisions.
- `Timestamp` = `new(envelope.Headers.OccurredAtUtc, TimestampType.CreateTime)`.

`FromKafkaMessage`:
- `Headers` = parse §4 table; non-reserved Kafka headers flow into
  `EnvelopeHeaders.Extensions` verbatim (lossless round-trip).
- Topic = `cr.Topic`; PartitionKey = (UTF-8 decode of `cr.Message.Key`)
  if present and non-empty.
- `Body` = `new ReadOnlyMemory<byte>(cr.Message.Value ?? Array.Empty<byte>())`.

### Failure model
- Null inputs → `ArgumentNullException` (programmer error).
- Empty/missing `dsr.eda.message.id` header → throw `InvalidOperationException`
  ("envelope missing required header dsr.eda.message.id"). Caught by host loop
  → resolver returns `DeadLetter` via `Result.Invalid`.

## 2.4 `KafkaPartitionStrategy` — `internal sealed class`

### Responsibilities
Single method:
```csharp
internal sealed class KafkaPartitionStrategy
{
    public byte[]? Resolve(EnvelopeHeaders headers);
}
```

### Selection rules (in order)
1. `Headers.PartitionKey` non-null/non-empty → `Encoding.UTF8.GetBytes(...)`.
2. Else `Headers.Subject` non-null/non-empty → `Encoding.UTF8.GetBytes(...)`.
3. Else `null` → driver picks via sticky/round-robin partitioner.

R4: NEVER hash the payload. The source of ordering MUST be declared by the
publisher via `PublishOptions.PartitionKey`; anything else would silently change
consumer ordering across versions.

### Failure model
- Never throws. Null header bag tolerated by upstream contract; `null` returned.

## 2.5 `KafkaOptions` — `public sealed class`

### Shape
```csharp
public sealed class KafkaOptions
{
    public string BusName { get; set; } = "default";          // overwritten by builder
    public string BootstrapServers { get; set; } = "";        // required
    public string GroupIdPrefix { get; set; } = "dsr.eda";    // group.id = $"{prefix}.{BusName}"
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
    public bool EnableIdempotence { get; set; } = true;       // driver-level; NOT business idempotency
    public int LingerMs { get; set; } = 5;
    public CompressionType Compression { get; set; } = CompressionType.Zstd;
    public TimeSpan ProducerFlushTimeout { get; set; } = TimeSpan.FromSeconds(10);

    // DLQ
    public string? DeadLetterTopic { get; set; }              // null → "{originalTopic}.dlq"

    // Partitioning
    public PartitioningMode Partitioning { get; set; } = PartitioningMode.KeyHash;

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

public enum CommitMode      { PerMessage, Periodic }
public enum PartitioningMode { KeyHash, Sticky }
```

### Defaults justification
| Setting | Default | Reason |
|---|---|---|
| `Acks` | `All` | Required for durability guarantee under idempotent producer. |
| `EnableIdempotence` | `true` | Cheap insurance against driver-level dupes; orthogonal to `IInboxStore`. |
| `Compression` | `Zstd` | Best ratio at low CPU for JSON envelopes. |
| `AutoOffsetReset` | `Earliest` | Outbox-driven publishers ⇒ consume backlog on new join. |
| `enable.auto.commit` | `false` (forced) | Disposition-driven commits only. |
| `enable.auto.offset.store` | `false` (forced) | Only `Ack` stores offsets. |
| `allow.auto.create.topics` | `false` (forced) | Topic schema is operational, not implicit. |
| `CommitMode` | `Periodic` | Throughput-friendly; `PerMessage` for stricter at-least-once windows. |

### Validation (`KafkaOptionsValidator.Validate`)
- REJECT empty `BootstrapServers`.
- REJECT `Plaintext` against any non-loopback host.
- REJECT `MaxPollIntervalMs < 2 × SessionTimeoutMs`.
- REJECT `PeriodicCommitInterval ≤ 0` when `CommitMode == Periodic`.
- REJECT `AdditionalProperties` keys overriding any of:
  `enable.auto.commit`, `enable.auto.offset.store`, `allow.auto.create.topics`,
  `enable.idempotence`, `acks`.
- REJECT `Security.Protocol` requiring SASL when `SaslMechanism` is null.

### Failure model
- `ValidateOnStart()` causes startup failure on misconfiguration.

## 2.6 `KafkaTransportBuilder` — `public sealed class : EdaTransportBuilder`

### Shape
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
            .Configure(o => KafkaOptionsCloner.CopyInto(Options, o))
            .Validate(KafkaOptionsValidator.Validate, "Kafka options invalid")
            .ValidateOnStart();

        services.TryAddSingleton<KafkaProducerFactory>();
        services.TryAddSingleton<KafkaConsumerFactory>();
        services.TryAddSingleton<KafkaRebalanceCoordinator>();
        services.TryAddSingleton<KafkaDeadLetterWriter>();

        services.AddSingleton<IEventPublisher, KafkaEventPublisher>();

        services.AddSingleton<KafkaConsumerHost>();
        services.AddSingleton<IConsumerHost>(sp => sp.GetRequiredService<KafkaConsumerHost>());
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<KafkaConsumerHost>());
    }
}
```

### Caller idiom (parity with InMemory)
```csharp
services.AddEda("orders", b => b
    .UseSerializer<SystemTextJsonEventSerializer>()
    .AddOutbox<EfOutboxStore>()
    .AddTransport<KafkaTransportBuilder>(k =>
    {
        k.Options.BootstrapServers = "kafka:9092";
        k.Options.Security.Protocol = SecurityProtocol.SaslSsl;
        k.Options.Security.SaslMechanism = SaslMechanism.ScramSha512;
        k.Options.Security.SaslUsername = "orders-svc";
        k.Options.Security.SaslPassword = cfg["KAFKA_PASSWORD"];
    })
    .MapEvent<OrderPlaced>(m => m.WithTopic("orders.placed"))
    .MapConsumer<OrderPlaced, SendOrderConfirmation>());
```

### Failure model
- Composition errors raised by `EdaCompositionValidator` at
  `BuildServiceProvider(validateScopes: true)`.

APPLICATION_AGENT: handler graph compiles unchanged against InMemory or Kafka;
only the builder line differs.

---

# 3. DATA FLOW (MANDATORY)

## 3.1 Producer flow

```
EventBus.PublishAsync<TEvent>(typedEvent, opts, ct)
  └─ EnvelopeFactory.Build(typedEvent, IEventSerializer.Serialize)        // typed → bytes HERE
       └─ Activity.Current → headers.TraceParent / TraceState / Baggage
       └─ headers.PartitionKey ← opts.PartitionKey
       └─ returns binary EventEnvelope
  └─ IOutboxStore.EnqueueAsync(record)                                     // transactional
                                ⇣
OutboxDispatcher (BackgroundService)
  └─ store.LeasePendingAsync(batchSize, leaseDuration)
  └─ for each leased record:
       └─ EdaActivitySource.Source.StartActivity("{topic} dispatch", Producer)
       └─ KafkaEventPublisher.PublishAsync(record.Envelope, ct)
              ├─ message  = KafkaMessageMapper.ToKafkaMessage(envelope)
              ├─ producer = KafkaProducerFactory.GetOrCreate()
              ├─ result   = await producer.ProduceAsync(topic, message, ct)
              ├─ enrich Activity.Current with partition + offset + client.id
              ├─ DeliveryStatus → Result
              └─ IsFatal → factory.MarkFaulted(producer); Result.CriticalError
       └─ Result.Success → store.MarkSentAsync
       └─ else → IRetryPolicy.Evaluate → MarkFailedAsync | MoveToDeadLetterAsync
```

Boundary check: bytes-only past `EventBus`. The provider never sees `TEvent`.

## 3.2 Consumer flow

```
KafkaConsumerHost.StartAsync(ct)
  └─ topics   = registry.Registrations.Select(r => r.Topic).Distinct()
  └─ consumer = KafkaConsumerFactory.CreateFor(busName, topics, coordinator)
  └─ consumer.Subscribe(topics)
  └─ runTask  = Task.Run(() => PollLoop(linkedCt))

PollLoop(ct):
  while !ct.IsCancellationRequested:
    cr = consumer.Consume(options.PollTimeout)                  // null on timeout, EOF benign
    if cr is null or cr.IsPartitionEOF: continue

    envelope = KafkaMessageMapper.FromKafkaMessage(cr)
    reg      = registry.Find(cr.Topic, envelope.Headers.MessageType)
    if reg is null: log + StoreOffset + MaybeCommit; continue   // not poison

    using activity      = StartConsumerActivity(envelope.Headers)
    using scope         = scopeFactory.CreateScope()
    using envelopeCts   = coordinator.CreateLinkedCts(cr.TopicPartition, ct)
    pipeline            = reg.PipelineFactory(scope.ServiceProvider)
    context             = new ConsumerContext(reg.ConsumerName, busName,
                              DeliveryAttempt: 1,
                              DequeuedAtUtc: time.GetUtcNow().UtcDateTime,
                              Activity: activity)

    Result result;
    try     { result = await pipeline(envelope, context, envelopeCts.Token); }
    catch (OCE) when (ct.IsCancellationRequested) { break; }
    catch (Exception ex)
            { result = Result.CriticalError(ex.Message); }

    disposition = resolver.Resolve(envelope, result)
    ApplyDisposition(cr, envelope, disposition)
```

Boundary check: pipeline receives the binary envelope; deserialization to
`TEvent` happens inside its terminal middleware, NOT in the provider.

---

# 4. CONTRACT MAPPING (STRICT TABLE — wire SSOT)

Mapping is **lossless and reversible** over `(EnvelopeHeaders, Body)`. Any
addition is a T3 break and requires the deprecation pipeline.

| `EnvelopeHeaders` field | Kafka representation | Direction |
|---|---|---|
| `MessageId` (Guid) | header `dsr.eda.message.id` (UTF-8 Guid `"D"`) | both |
| `MessageType` (string) | header `dsr.eda.message.type` | both |
| `SchemaVersion` (int) | header `dsr.eda.schema.version` (UTF-8 int) | both |
| `CorrelationId` (Guid) | header `dsr.eda.correlation.id` (UTF-8 Guid `"D"`) | both |
| `CausationId` (Guid?) | header `dsr.eda.causation.id` (omitted if null) | both |
| `UserId` (string?) | header `dsr.eda.user.id` (omitted if null) | both |
| `TenantId` (string?) | header `dsr.eda.tenant.id` (omitted if null) | both |
| `Source` (string?) | header `dsr.eda.source` (omitted if null) | both |
| `TraceParent` (string?) | header `traceparent` (W3C standard) | both |
| `TraceState` (string?) | header `tracestate` (W3C standard) | both |
| `Baggage` (string?) | header `baggage` | both |
| `Topic` (string) | producer: `Message.Topic` arg / consumer: `cr.Topic`; **also** echoed as `dsr.eda.topic` for replay tooling | both |
| `PartitionKey` (string?) | `Message.Key` (UTF-8) — fallback chain in §2.4 | producer ⇒ key; consumer ⇒ UTF-8 decode of key |
| `Subject` (string?) | header `dsr.eda.subject` (omitted if null) | both |
| `ContentType` (string) | header `content-type` | both |
| `ContentEncoding` (string?) | header `content-encoding` (omitted if null) | both |
| `OccurredAtUtc` (DateTime) | `Message.Timestamp` (`TimestampType.CreateTime`) **and** header `dsr.eda.occurred.at` (ISO-8601, UTC, `"O"`) | both |
| `EnqueuedAtUtc` (DateTime?) | header `dsr.eda.enqueued.at` (ISO-8601, omitted if null) | both |
| `ExpiresAtUtc` (DateTime?) | header `dsr.eda.expires.at` (ISO-8601, omitted if null) | both |
| `DeliveryAttempt` (int) | header `dsr.eda.delivery.attempt` (UTF-8 int) — provider NEVER increments | both |
| `IdempotencyKey` (string?) | header `dsr.eda.idempotency.key` (omitted if null) | both |
| `Extensions` (`IReadOnlyDictionary`) | 1:1 with non-reserved Kafka headers; on round-trip, reserved `dsr.eda.*` collisions in `Extensions` are **dropped** in favor of canonical fields | both |
| `Body` (`ReadOnlyMemory<byte>`) | `Message.Value` byte[] — verbatim, no re-encoding | both |

**Reversibility invariant** (R6, proven in Step 2):
`FromKafkaMessage(ToKafkaMessage(e)) == e` byte-for-byte over headers and body.

ARCHITECT_AGENT: any header-key rename is T3 per `EnvelopeHeaders` doc remarks.

---

# 5. ERROR & FAILURE MODEL

## 5.1 Producer failures

| Failure | Detection | Provider action | Downstream owner |
|---|---|---|---|
| Broker unreachable, retriable | `KafkaException`/`ProduceException` w/ retriable `ErrorCode` | `Result.Unavailable(reason)` | `OutboxDispatcher` reschedules via `IRetryPolicy`. |
| Authorization (`TopicAuthorizationFailed`, `GroupAuthorizationFailed`) | `KafkaException.Error.Code` | `Result.CriticalError(reason)` | Dispatcher retries until exhausted → `MoveToDeadLetterAsync`. |
| Producer fenced (epoch bump) | `ProduceException.Error.IsFatal == true` | `Result.CriticalError` + `factory.MarkFaulted(producer)` | Dispatcher backs off; next call rebuilds. |
| `MessageSizeTooLarge` | `ProduceException.Error.Code == MsgSizeTooLarge` | `Result.Invalid("POISON: message too large")` | Dispatcher: poison → `MoveToDeadLetterAsync`. |
| Cancellation | `OperationCanceledException` w/ `ct.IsCancellationRequested` | `Result.Unavailable("cancelled")` | Dispatcher exits batch. |
| Programmer error (`ArgumentNull`) | Throw | Dispatcher iteration `catch` logs + advances. |

R4: NO Polly loop, NO sleep, NO internal counter. The provider is stateless
across publish calls (modulo producer instance).

## 5.2 Consumer failures

| Failure | Provider action |
|---|---|
| `ConsumeException` retriable | Log warning EventId 311; do NOT commit; loop continues. |
| `ConsumeException` fatal | Log error EventId 312; throw → `IHostedService.StopAsync` → orchestration restart. |
| `OperationCanceledException` | Graceful shutdown. |
| Rebalance callback exception | Fail host (§6 — handlers must be trivial). |
| Pipeline exception | Catch in poll loop; convert to `Result.CriticalError`; resolver decides DLQ vs Retry. |

## 5.3 Deserialization handling

R3 + R4 — the Kafka layer does **not** deserialize bodies. The terminal
pipeline middleware calls `IEventSerializer.Deserialize`. A `JsonException`
there:

1. Bubbles to `ExceptionHandlingMiddleware`.
2. Becomes `Result.Invalid("POISON: deserialize failed: …")`.
3. `IPoisonClassifier` maps `Invalid` → `IsPoison = true`.
4. `IConsumerDispositionResolver` returns `DeadLetter`.
5. Provider publishes to DLQ topic, then commits the original.

Provider has zero knowledge of payload shape; zero special-casing.

## 5.4 Poison flow

DLQ topic resolution (`KafkaDeadLetterWriter`):
`dlqTopic = options.DeadLetterTopic ?? $"{cr.Topic}.dlq"`.

DLQ message preserves ALL original headers and adds:
- `dsr.eda.deadletter.reason` — first error message from pipeline result.
- `dsr.eda.deadletter.original.topic` — `cr.Topic`.
- `dsr.eda.deadletter.original.partition` — `cr.Partition.Value` (UTF-8 int).
- `dsr.eda.deadletter.original.offset` — `cr.Offset.Value` (UTF-8 long).
- `dsr.eda.deadletter.timestamp` — `_time.GetUtcNow()` ISO-8601 `"O"`.
- `dsr.eda.deadletter.consumer` — `registration.ConsumerName`.

DLQ key = original `cr.Message.Key` (preserves partition affinity for replay tooling).

## 5.5 Concern ownership (single-owner invariant — R7)

| Concern | Kafka | EDA |
|---|:-:|:-:|
| TCP reconnect | ✅ | — |
| Producer driver-side dedupe (idempotent producer) | ✅ | — |
| Replication / durability (`acks=all`) | ✅ | — |
| Partition assignment / rebalance | ✅ | — |
| Offset tracking | ✅ | EDA decides **when** to commit (post-disposition) |
| Outbox transactional publish | — | ✅ `OutboxDispatcher` |
| Business-level retry policy | — | ✅ `IRetryPolicy` (dispatcher) |
| Receiver dedup (effective-once) | — | ✅ `IInboxStore` |
| Poison classification | — | ✅ `IPoisonClassifier` |
| DLQ destination decision | — | ✅ `IConsumerDispositionResolver` |
| DLQ wire publish | ✅ (`KafkaDeadLetterWriter`) | — |
| Trace propagation | shared (Kafka carries W3C; EDA enriches spans) | shared |

SAFETY_AGENT: each row has exactly one decision owner. R7 satisfied.

---

# 6. REBALANCE SAFETY (MANDATORY)

Rebalance is the single event most likely to break at-least-once semantics.
This section binds the coordination between the driver callbacks and the
provider's commit cursor.

## 6.1 Invariants (inviolable)

| # | Invariant |
|---|---|
| I1 | No in-flight envelope is `Ack`'d into a partition the consumer no longer owns. |
| I2 | All stored offsets are flushed to the broker BEFORE revocation returns. |
| I3 | The `IInboxStore` (pipeline-owned) MUST absorb any duplicate that results from unflushed offsets. |
| I4 | Rebalance callbacks are TRIVIAL (commit + cancel + log). They never call into the pipeline directly. |
| I5 | Per partition, at most ONE envelope is in flight (driver-enforced; provider preserves by single-threaded poll). |

## 6.2 `OnPartitionsAssigned`

Invoked by Confluent driver AFTER the group has agreed on the new assignment
and BEFORE the next `Consume` returns a record from the new set.

Behavior (in `KafkaRebalanceCoordinator.OnAssigned`):
1. Log Info EventId 305: assigned `TopicPartitionOffset` list.
2. `EdaMeters.ConsumerAssignments.Add(1, busName)` (advisory).
3. **Return assignment unchanged** — driver uses committed offsets by default.
   The provider does NOT inject custom offsets ("restart from committed"
   matches at-least-once and avoids skipping).
4. Clear any `Retry`-mode local seek state for partitions NOT in the new
   assignment (now owned by another consumer).

Return value: original assignment, never mutated.

## 6.3 `OnPartitionsRevoked`

Invoked BEFORE the driver releases the partitions. The poll loop is NOT running
concurrently (the driver serializes the callback with `Consume`).

Behavior:
1. Log Info EventId 306: revoked list.
2. **Synchronously commit stored offsets** for the revoked partitions:
   ```csharp
   try { _consumer.Commit(revokedTopicPartitionOffsets); }
   catch (KafkaException ex) { Log.RevokeCommitFailed(ex); }   // EventId 307
   ```
   If commit fails, the new owner will rewind to the last committed offset;
   duplicates absorbed by `IInboxStore` per I3.
3. **Cancel the in-flight envelope's CTS** for the revoked partitions:
   `_coordinator.CancelInFlight(revokedTopicPartitions)`.
   The pipeline `ct` is linked to the host CTS AND a per-`TopicPartition` CTS
   created by the coordinator at `CreateLinkedCts` time.
4. Return after commit — driver proceeds with revocation.

## 6.4 `OnPartitionsLost` (hard revocation)

Called when the session is lost (network partition, GC pause exceeding
`SessionTimeoutMs`). Partitions may already be reassigned elsewhere.

Behavior:
1. Log Warning EventId 308: lost partitions.
2. **Do NOT attempt to commit** — the broker has already reassigned; commit
   would be rejected or stale.
3. Cancel in-flight envelope CTS (same as §6.3 step 3).
4. `IInboxStore` absorbs duplicates in the new owner per I3.

## 6.5 Message-loss / offset-corruption proof

| Scenario | Outcome | Reasoning |
|---|---|---|
| Revoke while envelope in-flight (pre-disposition) | Duplicate delivered to new owner; Inbox short-circuits. | Offset for in-flight record NOT stored → broker returns same offset to new owner. |
| Revoke immediately after `Ack` in `Periodic` mode | Revoke's sync commit (§6.3 step 2) flushes the Ack. If commit fails, new owner re-delivers → Inbox absorbs. | StoreOffset+Commit ordering preserves I2. |
| Revoke while `Retry` (seek done) | Seek state is local to the consumer; new owner re-fetches same offset from broker. Idempotent. | No commit happened → broker returns same record. |
| Revoke mid-DLQ publish | DLQ publish completes by new owner on redelivery. DLQ may receive duplicate; downstream tooling dedupes by `dsr.eda.message.id`. | Acceptable — DLQ duplicates are observably benign. |
| Lost partition during `StoreOffset`-not-yet-Commit window | Duplicate; Inbox short-circuits. | I3. |
| GC pause exceeds `SessionTimeoutMs` | Same as §6.4 — lost; CTS cancel; new owner picks up; Inbox absorbs. | I3 + I4. |

SAFETY_AGENT: no scenario produces message loss. Offset corruption is prevented
by forced `enable.auto.offset.store = false` + `enable.auto.commit = false`
(validator rejects overrides per §2.5).

## 6.6 Interaction with `InboxIdempotency`

The rebalance coordinator has NO reference to `IInboxStore`. The two concerns
compose strictly through the pipeline:

```
Rebalance → duplicate redelivery → PollLoop re-invokes pipeline →
  InboxIdempotencyMiddleware.TryRecordProcessedAsync(MessageId) →
    already-processed → short-circuit Result.Success → Ack → commit offset
```

R4 respected: rebalance safety is provider-local; effective-once is
pipeline-local.

---

# 7. PRODUCER LIFECYCLE MANAGEMENT (MANDATORY)

`IProducer<,>` is thread-safe but can transition to a fatal state
(epoch fencing, broker protocol violation). The provider MUST handle rebuild
without deadlock and without losing outbox records.

## 7.1 Creation strategy

`KafkaProducerFactory` (singleton) owns producer lifetime:

```csharp
internal sealed class KafkaProducerFactory : IDisposable
{
    private readonly KafkaOptions _options;
    private readonly ILogger<KafkaProducerFactory> _log;
    private readonly object _lock = new();
    private volatile IProducer<byte[], byte[]>? _current;
    private int _generation;                 // monotonic; observable for tests
    private volatile bool _disposed;

    public IProducer<byte[], byte[]> GetOrCreate();
    public void MarkFaulted(IProducer<byte[], byte[]> instance);
    public int CurrentGeneration => Volatile.Read(ref _generation);
    public void Dispose();
}
```

- First `GetOrCreate` builds via `ProducerBuilder<byte[], byte[]>(producerConfig)`
  where `producerConfig` is derived from `KafkaOptions`. Forced settings:
  `EnableIdempotence = true`, `Acks = All`, `AllowAutoCreateTopics = false`.
- Subsequent calls return `_current` via volatile read (fast path).
- Dispose flushes for up to `Options.ProducerFlushTimeout` then disposes.

## 7.2 Fatal error recovery

When `KafkaEventPublisher` catches `ProduceException` with `Error.IsFatal == true`:

1. Capture the producer reference returned by `GetOrCreate`.
2. Return `Result.CriticalError(...)` to the dispatcher (R4 — no internal retry).
3. Call `factory.MarkFaulted(producerRef)`.

`MarkFaulted`:
```csharp
public void MarkFaulted(IProducer<byte[], byte[]> instance)
{
    lock (_lock)
    {
        if (_disposed) return;
        if (_current is null || !ReferenceEquals(_current, instance))
            return;                          // newer generation already replaced
        var faulted = _current;
        _current = null;                     // next GetOrCreate rebuilds
        Interlocked.Increment(ref _generation);
        try { faulted.Dispose(); } catch { /* best-effort */ }
    }
}
```

The next `GetOrCreate` call (driven by the next dispatcher tick) rebuilds. No
dispatcher retry is short-circuited — rebuild is lazy and on the hot path,
which is acceptable because the dispatcher is already in exponential backoff
after a `CriticalError`.

## 7.3 Thread-safety guarantees

| Operation | Concurrency model |
|---|---|
| `GetOrCreate` (hot path) | Lock-free volatile read of `_current`. |
| `GetOrCreate` (cold path) | `lock (_lock)` + double-checked init. |
| `MarkFaulted` | `lock (_lock)`. Concurrent reporters compare by reference; losers no-op. |
| `Dispose` | `lock (_lock)` + `_disposed` gate. |
| `IProducer.Produce` / `ProduceAsync` | Confluent guarantee: thread-safe across publishers. |

## 7.4 Rebuild strategy

- **Lazy.** Rebuild happens on next `GetOrCreate` (= next dispatcher tick).
- **Single-flight.** `lock (_lock)` ensures one rebuild even under concurrent
  dispatcher workers.
- **No drain.** `ProduceAsync` on the faulted instance has already returned
  (with exception); no in-flight queue to drain.
- **Backoff bound.** Dispatcher's `IRetryPolicy` bounds rebuild frequency. The
  factory adds NO backoff (R4).

## 7.5 Consumer lifetime (symmetry note)

Consumers are simpler: one per bus, created at `StartAsync`, disposed at
`StopAsync`. There is **no rebuild-on-fault** for consumers — a fatal
`ConsumeException` stops the host and relies on orchestration
(Kubernetes/systemd) to restart the process. Matches Confluent guidance and
avoids silent restart-loop pathologies.

## 7.6 Graceful shutdown order

`KafkaConsumerHost.StopAsync(ct)`:
1. Signal `_hostCts.Cancel()`.
2. `await _runTask.WaitAsync(ct)` (bounded by host shutdown timeout).
3. `_consumer.Close()` — commits stored offsets, leaves group cleanly.
4. Dispose consumer.

`KafkaProducerFactory.Dispose`:
1. `producer.Flush(Options.ProducerFlushTimeout)`.
2. Dispose producer.

Process shutdown order: host first (no new records produced after host stop),
factory second (flush pending outbound).

---

# 8. OBSERVABILITY MODEL

## 8.1 Trace propagation (W3C)

- **Producer span** — already opened by `OutboxDispatcher`
  (`"{topic} dispatch"`, `ActivityKind.Producer`). Publisher enriches:
  - `messaging.system = "kafka"`
  - `messaging.operation = "publish"`
  - `messaging.destination.name` = topic
  - `messaging.kafka.destination.partition` = `dr.Partition.Value`
  - `messaging.kafka.message.offset` = `dr.Offset.Value`
  - `messaging.kafka.client_id` = `Options.ClientId`
- Outbound `traceparent`/`tracestate` headers are written from
  `envelope.Headers.TraceParent` / `TraceState` (populated upstream by
  `EnvelopeFactory`).
- **Consumer span** — opened by host as `"{topic} receive"`,
  `ActivityKind.Consumer`, parented to the extracted `traceparent`. Tags:
  - `messaging.system = "kafka"`
  - `messaging.operation = "receive"`
  - `messaging.kafka.consumer.group = $"{prefix}.{busName}"`
  - `messaging.kafka.source.partition = cr.Partition.Value`
  - `messaging.kafka.message.offset = cr.Offset.Value`
  - `messaging.message.id = headers.MessageId`

## 8.2 Metrics

Emitted on the shared `EdaMeters` — no provider-private meter (R4 / observability simplicity).

| Metric | Tag additions | Source |
|---|---|---|
| `dsr.eda.published` | (dispatcher records) | `EdaMeters.Published` |
| `dsr.eda.publish.duration` | (dispatcher records) | `EdaMeters.PublishDuration` |
| `dsr.eda.consumed` | `topic`, `consumer`, `result` | `EdaMeters.Consumed` |
| `dsr.eda.consumer.assignments` | `bus` | `EdaMeters.ConsumerAssignments` |

Provider adds **zero** new global instruments in v1. Kafka-internal lag
(offset-vs-high-watermark) is reserved for v1.1 behind a flag.

## 8.3 Logging

- Source-generated `LoggerMessage` partial class per Confluent guidance.
  Mirrors `InMemoryConsumerHost` style.
- EventIds reserved: **300–319** (Kafka).
  - 300: producer started
  - 301: producer published
  - 302: producer fatal (rebuild scheduled)
  - 303: consumer started
  - 304: consumer stopped
  - 305: partitions assigned
  - 306: partitions revoked
  - 307: revoke commit failed
  - 308: partitions lost
  - 309: DLQ published
  - 310: unknown message type (skipped)
  - 311: consume retriable error
  - 312: consume fatal error
  - 313: pipeline exception captured
  - 314–319: reserved
- **NEVER** log payload bytes, SASL credentials, SSL key passwords, or full
  Kafka client config (filtered through `KafkaConfigRedactor`).

## 8.4 End-to-end trace continuity (proof obligation)

Continuity holds iff:
1. `EnvelopeFactory` populates `TraceParent` from `Activity.Current` (already does).
2. Mapper writes header `traceparent` (§4).
3. Consumer host parents `"{topic} receive"` from extracted `traceparent` (§8.1).

Step 7 of the implementation plan asserts this with an `ActivityListener`-based
test (`ProducerSpan.TraceId == ConsumerSpan.TraceId`,
`ConsumerSpan.ParentSpanId == ProducerSpan.SpanId`).

REVIEW_AGENT: continuity holds without any abstraction change.

---

# 9. PERFORMANCE & SCALABILITY

## 9.1 Partitioning strategy

- `Headers.PartitionKey` (or `Headers.Subject` fallback) drives the natural
  Kafka partitioner.
- For aggregate-scoped ordering, callers MUST set
  `PublishOptions.PartitionKey = aggregate.Id.ToString()` (documented on
  `PublishOptions`).
- Topic partition count is broker-side; provider **does not auto-create
  topics** (`allow.auto.create.topics = false` is forced and protected by
  validator).

## 9.2 Consumer scaling model

- Horizontal scale = add process replicas; each runs one `KafkaConsumerHost`
  per bus.
- Per-partition concurrency = 1 (Kafka invariant; provider preserves).
- Per-process concurrency = partitions assigned to this group member.
- Throughput-bound consumer: increase topic partition count → add replicas;
  no provider config change required.

## 9.3 Throughput considerations

- Singleton `IProducer<,>` per process (thread-safe, heavy to allocate).
- `Acks=All` + `EnableIdempotence=true` cap throughput at ~10–50k msg/s per
  partition; raise `LingerMs` (default 5ms) to amortize syscalls under larger
  dispatcher batches.
- `Compression=Zstd` typically yields 3–5× wire reduction for JSON envelopes.
- `producer.Produce` (fire-and-forget) used in `PublishBatchAsync`; awaited via
  `FlushAsync`. `PublishAsync` uses `ProduceAsync` for deterministic `Result`
  mapping.
- **No `Channel<ConsumeResult>` buffering.** Buffering would pull ahead of the
  commit cursor and break at-least-once semantics.

ARCHITECT_AGENT: scaling is standard Kafka ops; no novel patterns introduced.

---

# 10. EDGE CASES

| Case | Handling |
|---|---|
| Duplicate delivery (rebalance, replay) | `IInboxStore.TryRecordProcessedAsync` short-circuits; provider does nothing special. |
| Rebalance mid-processing | §6.3 — sync commit on revoke; in-flight CTS cancelled; new owner re-delivers; Inbox absorbs. |
| Large messages | `MessageSizeTooLarge` → `Result.Invalid` → DLQ. No auto-chunking (out of scope). |
| Unknown message type on subscribed topic | Log EventId 310; commit (drop). Not poison — subscribing app simply isn't bound to that type. |
| Network partitions (broker unreachable) | Publisher returns `Unavailable`; dispatcher backs off. Consumer keeps polling, log-rate-limited. If session lost → §6.4. |
| Tombstones (`Value == null`) | Treated as `Body = ReadOnlyMemory<byte>.Empty`. Pipeline concern (`Body.Length == 0` typically → deserialize error → poison → DLQ). |
| Consumer host start before dispatcher | Independent; producer side waits on outbox; consumer side polls immediately. |
| Graceful shutdown | §7.6. |
| Schema-version skew (consumer behind) | `SchemaVersion` header read; deserialize mismatch → `Invalid` → DLQ. Versioning is application-level. |
| Out-of-order events | Kafka guarantees order per partition only. Application MUST scope ordering by `PartitionKey`. |
| Producer fatal mid-batch | §7.2 — `Result.CriticalError` + lazy rebuild on next call. |
| DLQ topic missing (no auto-create) | `KafkaDeadLetterWriter` returns `Result.Unavailable`; host logs + retains offset (does NOT commit) — operator must create DLQ. |
| Reserved header collision in `Extensions` | Mapper drops reserved keys from Extensions on round-trip; canonical fields win (R6). |

---

# 11. ATOMIC IMPLEMENTATION PLAN (CRITICAL)

All steps target a new project at
`src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/`.

Project file:
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <LangVersion>latest</LangVersion>
    <IsPackable>true</IsPackable>
    <PackageId>Dsr.Architecture.Infrastructure.EDA.Providers.Kafka</PackageId>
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

Reference to `EDA.Core` is authorized **only** for `EdaActivitySource` and
`EdaMeters`. ApiCompat must show no other type usage from EDA.Core.

---

### Step 1 — `KafkaOptions` + validator

**Files**
- `Configuration/KafkaOptions.cs` (+ `KafkaSecurity`, `CommitMode`, `PartitioningMode`).
- `Configuration/KafkaOptionsValidator.cs` (`internal static bool Validate(KafkaOptions, out string? error)`).
- `Configuration/KafkaOptionsCloner.cs` — `internal static void CopyInto(KafkaOptions src, KafkaOptions dst)` (named-options support).

**Dependencies** — none (POCO + `Confluent.Kafka` enum types).

**Expected output**
- Compiles clean; only external public-surface dependency is the `Confluent.Kafka` enum re-exposure on `KafkaOptions` (allow-listed in §12.1 reflection test).
- `Validate` enforces every §2.5 rule.

**Validation criteria**
- Unit tests: every invalid state produces a specific failure message.
- Unit test: default `KafkaOptions` with `BootstrapServers = "localhost:9092"` passes.
- Unit test: `AdditionalProperties` containing any forbidden key produces REJECT.

---

### Step 2 — `KafkaMessageMapper` + `KafkaHeaderKeys`

**Files**
- `Serialization/KafkaHeaderKeys.cs` — `internal static class` with `const string` for every §4 row.
- `Serialization/KafkaMessageMapper.cs` — `internal static class`.

**Dependencies** — Step 1; `EDA.Abstractions`.

**Expected output**
- Pure functions `ToKafkaMessage` / `FromKafkaMessage`.
- 100% header round-trip per §4.

**Validation criteria**
- Property-based test (FsCheck-style) over arbitrary `EnvelopeHeaders`:
  `FromKafkaMessage(ToKafkaMessage(envelope))` byte-equal to original
  `(Headers, Body)` (R6).
- Unit test: reserved-key collision in `Extensions` is dropped on round-trip;
  canonical field wins.
- Unit test: missing `dsr.eda.message.id` throws `InvalidOperationException`.

---

### Step 3 — `KafkaPartitionStrategy`

**Files**
- `Routing/KafkaPartitionStrategy.cs` — `internal sealed class`.

**Dependencies** — Step 2 (mapper consumes it).

**Expected output**
- Single method per §2.4.

**Validation criteria**
- Three rule-driven unit tests (explicit `PartitionKey`; `Subject` fallback; null → null).
- Fuzz test: `Resolve` never throws over 10k random header combinations.

---

### Step 4 — `KafkaProducerFactory` + `KafkaEventPublisher`

**Files**
- `Internal/KafkaProducerFactory.cs` — §7 lifecycle, `IDisposable`.
- `Internal/KafkaConfigBuilder.cs` — `internal static ProducerConfig BuildProducerConfig(KafkaOptions)` and `ConsumerConfig BuildConsumerConfig(KafkaOptions, string groupId)` with forced invariants.
- `Bus/KafkaEventPublisher.cs` — `internal sealed class : IEventPublisher`.

**Dependencies** — Steps 1, 2, 3.

**Expected output**
- Implements `PublishAsync` / `PublishBatchAsync` per §2.1.
- Maps producer outcomes per §5.1.
- Throws zero exceptions for transient/poison conditions.
- Fatal error path calls `factory.MarkFaulted(producer)` per §7.2.

**Validation criteria**
- Unit tests for `KafkaProducerFactory.MarkFaulted`:
  (a) marks current as null + increments generation;
  (b) stale reference is no-op;
  (c) next `GetOrCreate` rebuilds (observed via `CurrentGeneration` delta);
  (d) concurrent `GetOrCreate` after fault → single rebuild (single-flight).
- Integration test (Testcontainers Confluent image): publish 1 envelope →
  consume via raw `IConsumer<byte[], byte[]>` → assert full §4 header
  round-trip and body byte-equality.

---

### Step 5 — `KafkaConsumerFactory` + `KafkaRebalanceCoordinator` + `KafkaConsumerHost` + `KafkaDeadLetterWriter`

**Files**
- `Internal/KafkaConsumerFactory.cs` — `CreateFor(busName, topics, coordinator)`. Forces
  `EnableAutoCommit = false`, `EnableAutoOffsetStore = false`,
  `AllowAutoCreateTopics = false`. Wires `SetPartitionsAssignedHandler`,
  `SetPartitionsRevokedHandler`, `SetPartitionsLostHandler`.
- `Internal/KafkaRebalanceCoordinator.cs` — §6 callbacks; owns per-`TopicPartition` `CancellationTokenSource` map; `CreateLinkedCts(TopicPartition, ct)` and `CancelInFlight(IEnumerable<TopicPartition>)`.
- `Bus/KafkaDeadLetterWriter.cs` — `internal sealed class`. Owns its own `IProducer<byte[], byte[]>` borrowed from `KafkaProducerFactory` (no separate connection); writes per §5.4.
- `Consumers/KafkaConsumerHost.cs` — `internal sealed partial class : IConsumerHost, IHostedService`. Source-generated logger.

**Dependencies** — Steps 1–4.

**Expected output**
- Mirrors `InMemoryConsumerHost` lifecycle shape (`StartAsync`, `StopAsync`, idempotent).
- Disposition → Kafka mapping per §2.2.
- Rebalance callbacks wired per §6.
- `LoggerMessage`-source-generated logs, EventIds 300–319.

**Validation criteria**
- Integration test: end-to-end produce → consume → handler invoked → `Ack`
  commits offset (verified by re-subscribe seeing nothing).
- Disposition matrix (Testcontainers):
  - `Ack` commits offset.
  - `Retry` does NOT commit; next `Consume` returns same offset.
  - `DeadLetter` publishes to `{topic}.dlq` AND commits original.
- Rebalance test: spin 2 consumer hosts on same group; kill one mid-flight;
  assert (a) no message loss; (b) duplicate absorbed by `IInboxStore` (fake
  asserts `TryRecord` returns false on second call); (c) final committed
  offset matches produced count.
- Rebalance unit test with recording fake: `OnRevoked` commits, `OnLost` does
  not commit, both cancel CTS.

---

### Step 6 — `KafkaTransportBuilder`

**Files**
- `Configuration/KafkaTransportBuilder.cs` — `public sealed class : EdaTransportBuilder` per §2.6.

**Dependencies** — Steps 1–5.

**Expected output**
- Plug-in composition registers exactly:
  `IEventPublisher` (Kafka), `IConsumerHost` (Kafka), `IHostedService` (same instance),
  `KafkaProducerFactory`, `KafkaConsumerFactory`, `KafkaRebalanceCoordinator`,
  `KafkaDeadLetterWriter`, `IOptions<KafkaOptions>` with `ValidateOnStart`.

**Validation criteria**
- Composition test: `services.AddEda("orders", b => b
  .AddOutbox<EfOutboxStore>().AddTransport<KafkaTransportBuilder>(...))` →
  `BuildServiceProvider(validateScopes: true)` succeeds.
- `EdaCompositionValidator` passes: exactly one publisher per bus, host
  registered, no double registration.

---

### Step 7 — Observability hardening

**Files**
- `Telemetry/KafkaActivityEnrichment.cs` — internal helper adding `messaging.kafka.*` tags to an existing `Activity`.
- `Telemetry/KafkaConfigRedactor.cs` — internal helper redacting SASL/SSL fields when logging configuration.
- Touch `KafkaEventPublisher` (post-produce enrich `Activity.Current`).
- Touch `KafkaConsumerHost` (open consumer activity per §8.1).

**Dependencies** — Steps 4, 5.

**Expected output**
- Trace continuity test using in-process `ActivityListener`:
  produce + consume one envelope; assert `ProducerSpan.TraceId == ConsumerSpan.TraceId`
  and `ConsumerSpan.ParentSpanId == ProducerSpan.SpanId`.
- Span tag set matches §8.1 exactly.
- ZERO new metric instruments (R4).

**Validation criteria**
- Unit-level assertion on collected tag set against §8.1.
- Logger-output snapshot test asserts redaction of `SaslPassword`, `SslKeyPassword`.

---

### Step 8 — Governance validation (REQUIRED, non-code)

**Actions**
- Run `governance/abstraction-leakage-detector` against the new package — REJECT if any
  `Confluent.Kafka` type appears in a public signature (allow-list:
  `KafkaOptions` exposing `Acks`, `CompressionType`, `AutoOffsetReset`,
  `SecurityProtocol`, `SaslMechanism` enums).
- Run `governance/dependency-direction-enforcer` — confirm only the two
  authorized references (Abstractions, Core) and no inward edges.
- Run `api-contract/public-surface-diff` against `EDA.Abstractions` and
  `EDA.Core` — assert **0 diff** (R1 evidence).
- Run `persistence/provider-convergence` (adapted: EDA-conformance pack) — new
  provider passes the InMemory conformance suite unchanged.
- Update `src/Dsr.Architecture.sln` with the new project + tests project.
- Append audit summary to `docs/Refactors/EDA/AuditReport.md` under
  "Kafka provider — V4".

**Validation criteria**
- All four skill runs report zero REJECT. Any REJECT fails the step.

---

# 12. VALIDATION STRATEGY

## 12.1 No abstraction leakage (R1, R2)

- Static analysis: `governance/abstraction-leakage-detector` against
  `EDA.Abstractions` and `EDA.Core` — they MUST NOT compile against the Kafka
  project.
- `api-contract/public-surface-diff` on both packages = 0 lines.
- Reflection test in `Kafka.Tests`: enumerate all public types in the new
  package; assert no public method or property references any `Confluent.*`
  type EXCEPT the explicitly allow-listed enum surface on `KafkaOptions` and
  `KafkaSecurity`.

## 12.2 End-to-end correctness (R3, R6)

Three integration tests under Testcontainers (single-broker Confluent image):

1. **Producer-only.** Publish via `IEventBus`; lease + dispatch in-process;
   consume via raw `IConsumer<byte[], byte[]>` — assert §4 header table and
   body bytes byte-equal.
2. **Consumer-only.** Produce via raw `IProducer<byte[], byte[]>`; run
   `KafkaConsumerHost` bound to a stub `IEventConsumer<TEvent>`; assert
   handler called with the correctly deserialized event AND offset is
   committed (verified by `IConsumer.Committed`).
3. **Round-trip + rebalance.** Two replicas of the consumer host on the same
   group; kill one mid-flight; assert each message is handled exactly once
   (Inbox-backed) and offsets converge to produced count.

Plus property-based test in `Kafka.Tests` proving R6 reversibility.

## 12.3 Provider pluggability (R5)

- Composition test: identical `MapConsumer` graph compiles against
  `AddTransport<InMemoryTransportBuilder>` and
  `AddTransport<KafkaTransportBuilder>` — only the transport-builder line
  differs. Diff between both compositions is one line.
- Conformance suite (extension of the InMemory conformance pack) runs
  unchanged against the Kafka host: same handler, same `Result` outcomes,
  same disposition semantics observed.

## 12.4 Trace continuity (R4 — observability share, not duplication)

- In-process OTEL `ActivityListener` captures `EdaActivitySource`.
- Publish → consume one envelope; assert:
  - exactly one Producer span and one Consumer span,
  - both share `TraceId`,
  - Consumer span's `ParentSpanId == ProducerSpan.SpanId`.

## 12.5 Rebalance safety (§6)

- Unit test on `KafkaRebalanceCoordinator` with a recording fake consumer:
  asserts commit-on-revoke, no-commit-on-lost, CTS cancellation on both.
- Integration test (§12.2 case 3) covers the full live rebalance under load.

## 12.6 Producer lifecycle (§7)

- Unit tests for `KafkaProducerFactory.MarkFaulted`:
  (a) marks current as null + increments generation;
  (b) stale reference is no-op;
  (c) next `GetOrCreate` rebuilds (observed via `CurrentGeneration` delta);
  (d) concurrent `GetOrCreate` after fault → single rebuild;
  (e) `Dispose` flushes within `ProducerFlushTimeout` and is idempotent.

## 12.7 Test taxonomy

| Layer | Tier | Skill |
|---|---|---|
| Unit (mapper, partition, options, factory, coordinator) | K.2.7, K.2.6 | `testing/governance`, `testing/concurrency` |
| Integration (Testcontainers Confluent) | K.2.10, K.2.11 | `testing/persistence` (EDA mode), `testing/eda` |
| Idempotency replay (≥2× delivery) | K.2.13 | `testing/eda` |
| Eventual-consistency offset assertions | K.2.15 | `testing/eda` (bounded polling) |
| Trace listener test | K.3.4 | `testing/observability` |

All tests use `FakeTimeProvider` (K.5#2), seeded RNG (K.5#6), unique consumer
group per test (`Guid.NewGuid()` suffix on `GroupIdPrefix`) for isolation
(K.2.5 analog for EDA).

---

# 🧠 MULTI-AGENT VALIDATION

| Agent | Findings | Verdict |
|---|---|---|
| ARCHITECT_AGENT | Adapter-only design reuses two existing seams; zero abstraction additions; header table is wire SSOT; rebalance + lifecycle isolated to provider internals; mapping reversibility provable. | ✅ APPROVE |
| INFRASTRUCTURE_AGENT | Full wiring achievable via `Confluent.Kafka` + existing DI; mirrors InMemory shape; producer/consumer factories encapsulate all driver-specific construction; forced-invariant config blocks unsafe overrides. | ✅ APPROVE |
| APPLICATION_AGENT | Handler code, `MapConsumer`, and `IEventBus.PublishAsync` are byte-identical between InMemory and Kafka; only the transport-builder line differs. Caller idiom validated end-to-end. | ✅ APPROVE |
| SAFETY_AGENT | Single-owner invariant holds across §5, §6, §7; no retry/idempotency duplication; producer driver-idempotence is orthogonal to business idempotency; rebalance scenarios provably lossless; CTS-cancellation contract closes the in-flight window. | ✅ APPROVE |
| REVIEW_AGENT | All seven hard rules satisfied; `ExecutionBlueprint2.md` unchanged; no public surface change in Abstractions/Core; both v2-mandatory sections (§6 rebalance, §7 lifecycle) fully specified with invariants and failure tables; KafkaPlan2 supersedes KafkaPlan1 by adding `KafkaDeadLetterWriter` decomposition, options-cloner for named-options, redactor in logging, and explicit `CurrentGeneration` observable for tests. | ✅ APPROVE |

---

# 🚨 FAILURE CONDITIONS (re-evaluated)

| Stop condition | Status |
|---|---|
| Kafka leaks into core | ❌ NO — Step 8 gates via `abstraction-leakage-detector` + `public-surface-diff = 0`. |
| Typed events cross transport boundary | ❌ NO — R3; mapper operates on binary `EventEnvelope` only. |
| Mapping incomplete | ❌ NO — §4 table is exhaustive over `EnvelopeHeaders`; §12.2 asserts round-trip. |
| Flow undefined | ❌ NO — §3.1 + §3.2 cover both directions terminal-to-terminal. |
| Rebalance unsafe | ❌ NO — §6 invariants I1–I5 with proof table §6.5. |
| Producer lifecycle ambiguous | ❌ NO — §7 specifies creation, fault, rebuild, dispose, ordering, observability. |
| Provider performs retry / idempotency | ❌ NO — §5.5 ownership table; R4. |
| Cross-bus state leakage | ❌ NO — factories are bus-scoped via named options + per-bus `IConsumerRegistry` snapshot. |

---

# 🎯 FINAL DELIVERABLE

This plan is **execution-ready** for the V4 atomic build:

- 8 atomic steps, each producing independently buildable files with concrete validation criteria.
- All seams already exist; **0 changes** to `EDA.Abstractions` or `EDA.Core` (beyond authorized telemetry consumption).
- Header mapping (§4), error mapping (§5), disposition mapping (§2.2),
  rebalance behavior (§6), and producer lifecycle (§7) are wire-/state-binding
  tables — no further design decisions required during build.
- Validation strategy is enumerable and automatable (4 governance skills + 3
  integration tests + 1 trace test + 1 rebalance integration + 5 lifecycle
  unit tests + property-based round-trip).

**Meta-rule satisfied:** this plan proves the EDA architecture supports a real
distributed transport without abstraction change. The provider is a pure
adapter over the binary `EventEnvelope` boundary; every concern outside the
adapter contract has exactly one owner located in EDA.Core or the pipeline,
never in the provider.

End of plan v2.1.
