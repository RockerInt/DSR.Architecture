# Dsr.Architecture.Infrastructure.EDA — Architectural Blueprint

> **Status:** Draft v1 — Proposed for Phase 3 / Phase 4 of the v2 Growth Model.
> **Scope:** Framework module. Production-grade, AI-native, transport-agnostic.
> **Authority:** Principal Architect on duty. Subject to Cardinal Rules
> (CLAUDE.md §C) and the DSR Architecture Contract v2 (§5.1, §5.3).
> **Audience:** Framework maintainers, Staff+ engineers, **AI agents**
> (Claude Code, Codex, Gemini CLI) operating against this codebase.

---

## 0. Executive Posture

This blueprint defines the EDA subsystem of `Dsr.Architecture` as a
**three-tier, transport-agnostic, observability-first messaging core**
that turns the existing `IDomainEvent` substrate into a wire-grade
integration channel without polluting the Domain or coupling the
Application layer to any broker.

**Non-negotiables.** The design satisfies all five Cardinal Rules
(CLAUDE.md §C):

| # | Rule | How EDA satisfies it |
|---|------|-----------------------|
| 1 | Dependencies flow inward | EDA → Application → Persistence.Abstractions → Domain.Specifications → Domain. Brokers depend on `EDA.Abstractions`, never inward. |
| 2 | Provider concepts in provider projects | No `Confluent.Kafka`, `RabbitMQ.Client`, `Azure.Messaging.*` types appear in `EDA.Abstractions` or `EDA` core. |
| 3 | Public surface is a wire protocol | `IIntegrationEvent`, `EventEnvelope<T>`, `IEventBus`, `IEventConsumer<T>` are versioned contracts. ApiCompat-gated. |
| 4 | Cross-provider parity by default | Conformance suite covers Kafka, RabbitMQ, Azure Service Bus uniformly. No method ships on one provider only. |
| 5 | Deprecations are pipelines | Each surface change has `DEPRECATIONS.md` entry, removal version, dual-publish window. |

**Removal-bias check (CLAUDE.md §D.1).** Before introducing new types,
the design merges adjacent existing concerns:

- **Outbox** — currently locked in `Persistence.Mongo.Outbox`. The
  blueprint extracts `IOutboxStore` to `EDA.Abstractions` and ports the
  existing prototype as the first concrete provider. Net: −1 duplicated
  contract surface, −1 hidden coupling.
- **Domain event dispatch** — `IDomainEventDispatcher` (Domain) becomes
  the *internal* event bus. `IEventBus` (EDA) becomes the *integration*
  event bus. The mapping is explicit, not reflective.
- **Pipeline behaviors** — consumer-side cross-cutting reuses the
  Application layer's behavior pattern (validation → metrics → exception
  handling → idempotency). No new concept.
- **Result pattern** — every public method returns
  `Result` / `Result<T>`. No exception-based control flow in the public
  surface.

**AI-native first principle.** The framework is optimized for an LLM
that has 2k tokens of context, has never seen this codebase before, and
must perform the operation correctly **on the first attempt**. Section 11
defines the contract that makes this possible.

---

## 1. Architectural Vision

### 1.1 Position in the Framework

EDA sits at **Phase 2–4** of the v2 Growth Model (DSR Architecture
Contract v2 §6):

```
Phase 0: Domain + Application + Persistence            (CRUD)
Phase 1: + Specifications + Domain Events              (Clean Monolith)
Phase 2: + EDA.Outbox                                  (Consistency)
Phase 3: + EDA in-process bus + Outbox dispatcher      (Modular Monolith)
Phase 4: + EDA.Kafka / EDA.RabbitMQ / EDA.AzureSB      (Distributed)
Phase 5: + EventSourcing                               (Audit-grade)
```

A consumer must be able to **stop at any phase**. Phase 2 (outbox-only)
is a valid terminal state. Phase 4 (full broker) is also a valid
terminal state. EDA must never force a consumer past their needed phase.

### 1.2 Conceptual Boundaries

```mermaid
graph TB
    subgraph DOMAIN["Domain (no infra)"]
        DE[IDomainEvent]
        AR[AggregateRoot raises events]
    end

    subgraph APPLICATION["Application (orchestration)"]
        UC[Use case handler]
        DED[IDomainEventDispatcher in-process]
    end

    subgraph EDA_ABS["EDA.Abstractions (wire contract)"]
        IE[IIntegrationEvent]
        ENV[EventEnvelope T]
        BUS[IEventBus]
        CONS[IEventConsumer T]
        OUT[IOutboxStore]
        IN[IInboxStore]
    end

    subgraph EDA_CORE["EDA core (transport-agnostic)"]
        DISP[Outbox Dispatcher]
        ROUTE[Consumer Router]
        PIPE[Consumer pipeline]
        SER[Serializer registry]
    end

    subgraph PROVIDERS["EDA.Providers"]
        KAFKA[Kafka]
        RMQ[RabbitMQ]
        ASB[Azure Service Bus]
    end

    AR -->|raises| DE
    UC -->|invokes| DED
    DED -->|maps| IE
    IE -->|wrapped in| ENV
    UC -->|publish| BUS
    BUS --> OUT
    DISP -->|reads| OUT
    DISP -->|sends| KAFKA
    DISP -->|sends| RMQ
    DISP -->|sends| ASB
    KAFKA -->|delivers| ROUTE
    RMQ -->|delivers| ROUTE
    ASB -->|delivers| ROUTE
    ROUTE -->|dedups| IN
    ROUTE -->|invokes pipeline| PIPE
    PIPE -->|invokes handler| CONS
```

### 1.3 Integration with DDD, CQRS, and Event Sourcing

| Concern | Owner | EDA's role |
|---|---|---|
| Domain events (in-process) | `Domain` | Read-only consumer. Maps to integration events when needed. |
| Aggregate boundaries | `Domain` | EDA never crosses an aggregate's transaction boundary; outbox is co-transactional. |
| Commands / Queries | `Application` | Commands publish via `IEventBus`. Queries do not publish — enforced by generic constraints. |
| Use case pipeline | `Application` | EDA defines a parallel **consumer pipeline** with the same shape. |
| Event store | `EventSourcing` | Distinct abstraction. EDA may consume from it (read-side projector) but does not own it. |
| Outbox | `EDA.Abstractions` (new) | Owned here; persistence providers implement. |

### 1.4 What EDA Is Not

- **Not** a replacement for `IDomainEventDispatcher`. In-process
  dispatch remains the cheapest path; EDA is for crossing process or
  bounded-context boundaries.
- **Not** a workflow engine, saga orchestrator, or process manager.
  Sagas are a layer above EDA and out of scope for v1.
- **Not** an RPC framework. Request/reply is explicitly excluded;
  use `Infrastructure.Provider` for synchronous calls.
- **Not** a stream-processing engine. Kafka Streams / KSQL / Flink
  semantics are out of scope.

---

## 2. Core Abstractions Design

All contracts live in **`Dsr.Architecture.Infrastructure.EDA.Abstractions`**.
This package has zero broker dependencies and is the only one that
non-EDA framework packages may reference.

### 2.1 Event Contracts — `IIntegrationEvent` vs `IDomainEvent`

| Concern | `IDomainEvent` (Domain) | `IIntegrationEvent` (EDA.Abstractions) |
|---|---|---|
| Lifetime | In-process, transactional | Cross-process, eventual |
| Audience | This bounded context | Other bounded contexts |
| Schema stability | Internal (refactor-safe) | **Wire contract** (ApiCompat-gated) |
| Versioning | Implicit (`Version` int) | **Explicit** (`SchemaVersion` + `MessageType` URN) |
| Serialization | Never required | **Always required** |
| Routing key | None | **Required** (topic / exchange / queue) |
| Dependencies | None | None except `Dsr.Architecture.Domain.Events` |

**Canonical contract**:

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions;

/// <summary>
/// Marker for events crossing a bounded-context boundary.
/// Implementers MUST be immutable records and SHOULD live in a
/// dedicated *.Contracts package shared with consumers.
/// </summary>
public interface IIntegrationEvent
{
    Guid MessageId { get; }              // ULID/UUIDv7 preferred
    string MessageType { get; }          // URN: "urn:dsr:orders:order-placed"
    int SchemaVersion { get; }           // Monotonic integer
    DateTime OccurredAtUtc { get; }
}

public abstract record IntegrationEvent : IIntegrationEvent
{
    public Guid MessageId { get; init; } = Guid.CreateVersion7();
    public abstract string MessageType { get; }
    public virtual int SchemaVersion => 1;
    public DateTime OccurredAtUtc { get; init; } = DateTime.UtcNow;
}
```

**Why `MessageType` is a URN string, not `typeof(T).FullName`**: the
CLR type can be renamed, moved, or split without breaking the wire.
The URN is the contract; the CLR type is an implementation detail.
This decouples deployment topology from CLR layout.

### 2.2 Envelope Model — `EventEnvelope<T>`

The envelope is the **wire format**. It carries the event payload and
all infrastructure metadata needed for delivery, tracing, and replay.

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions;

public sealed record EventEnvelope<TEvent>(
    TEvent Body,
    EnvelopeHeaders Headers)
    where TEvent : IIntegrationEvent;

public sealed record EnvelopeHeaders
{
    // ── Identity ─────────────────────────────────────────
    public required Guid MessageId { get; init; }
    public required string MessageType { get; init; }
    public required int SchemaVersion { get; init; }

    // ── Causality (extends Domain.Events.EventMetadata) ──
    public required Guid CorrelationId { get; init; }
    public Guid? CausationId { get; init; }
    public string? UserId { get; init; }
    public string? TenantId { get; init; }
    public string? Source { get; init; }    // "urn:dsr:orders"

    // ── Tracing (W3C Trace Context) ──────────────────────
    public string? TraceParent { get; init; }   // 00-<traceid>-<spanid>-<flags>
    public string? TraceState { get; init; }
    public string? Baggage { get; init; }

    // ── Routing ──────────────────────────────────────────
    public required string Topic { get; init; }
    public string? PartitionKey { get; init; }  // ordering hint
    public string? Subject { get; init; }       // sub-topic / aggregate id

    // ── Wire protocol ────────────────────────────────────
    public required string ContentType { get; init; }     // "application/json"
    public string? ContentEncoding { get; init; }         // "gzip", "br", null

    // ── Time ─────────────────────────────────────────────
    public required DateTime OccurredAtUtc { get; init; }
    public DateTime? EnqueuedAtUtc { get; init; }
    public DateTime? ExpiresAtUtc { get; init; }

    // ── Delivery ─────────────────────────────────────────
    public int DeliveryAttempt { get; init; } = 1;
    public string? IdempotencyKey { get; init; }

    // ── Provider-controlled metadata (opaque pass-through) ──
    public IReadOnlyDictionary<string, string> Extensions { get; init; }
        = ReadOnlyDictionary<string, string>.Empty;
}
```

**Design rationale**:

- Mirrors the existing `EventMetadata` (Domain.Events) but extends it
  for wire concerns. Mapping is one-way (`EventMetadata → EnvelopeHeaders`).
- Aligns with **CloudEvents v1.0** core attributes (id, source, type,
  specversion, time) for interop. CloudEvents is a *target serialization*,
  not a runtime dependency.
- Aligns with **W3C Trace Context** (`traceparent`, `tracestate`) — the
  framework propagation contract; OTEL pulls from these headers.
- `Extensions` is opaque to the core; providers may stuff broker-native
  headers there without leaking provider types into abstractions.

### 2.3 Publishing — `IEventBus` and `IEventPublisher`

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions;

/// <summary>
/// The application-facing publish API. Application code targets this
/// interface; outbox / direct dispatch is a registration choice.
/// </summary>
public interface IEventBus
{
    Task<Result> PublishAsync<TEvent>(
        TEvent @event,
        PublishOptions? options = null,
        CancellationToken cancellationToken = default)
        where TEvent : IIntegrationEvent;

    Task<Result> PublishBatchAsync<TEvent>(
        IReadOnlyCollection<TEvent> events,
        PublishOptions? options = null,
        CancellationToken cancellationToken = default)
        where TEvent : IIntegrationEvent;
}

public sealed record PublishOptions(
    string? Topic = null,             // override convention
    string? PartitionKey = null,      // ordering hint
    DateTime? ScheduledAtUtc = null,  // delayed delivery
    TimeSpan? TimeToLive = null,
    string? IdempotencyKey = null);

/// <summary>
/// The transport-facing publish API. Implemented by providers.
/// Direct callers (outbox dispatcher, in-process tests) only.
/// </summary>
public interface IEventPublisher
{
    Task<Result> PublishAsync(
        EventEnvelope<IIntegrationEvent> envelope,
        CancellationToken cancellationToken = default);

    Task<Result> PublishBatchAsync(
        IReadOnlyCollection<EventEnvelope<IIntegrationEvent>> envelopes,
        CancellationToken cancellationToken = default);
}
```

**Two-tier split rationale**:

- `IEventBus` is **the only** API consumers should touch. It enforces
  the publish path (validation → outbox → dispatcher → publisher).
- `IEventPublisher` is the **transport seam**. Providers implement it.
  Bypassing the bus skips outbox guarantees — explicit by design.
- The split is identical in shape to the `IRepository` /
  `IReadRepository` / `IWriteRepository` split in Persistence.

### 2.4 Consuming — `IEventConsumer<T>` and `IConsumerHost`

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions;

/// <summary>
/// Implementers handle a single integration event type. Handlers MUST
/// be idempotent — see K.2.13 (CLAUDE.md). Concurrency is provider-managed.
/// </summary>
public interface IEventConsumer<TEvent>
    where TEvent : IIntegrationEvent
{
    Task<Result> HandleAsync(
        EventEnvelope<TEvent> envelope,
        ConsumerContext context,
        CancellationToken cancellationToken);
}

public sealed record ConsumerContext(
    string ConsumerName,
    int DeliveryAttempt,
    DateTime DequeuedAtUtc,
    Activity? Activity);   // current OTEL activity, may be null

/// <summary>
/// Marker contract for hosting infrastructure. Implementers run as
/// IHostedService. There is exactly one IConsumerHost per provider.
/// </summary>
public interface IConsumerHost
{
    string ProviderName { get; }
    Task StartAsync(CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
}
```

**Design rationale**:

- `IEventConsumer<TEvent>` is generic on the event type — this is the
  primary AI-discovery affordance. An LLM searching for "how do I
  handle X event" finds exactly one type.
- The handler returns `Result`, not `Task`. Failures are explicit;
  retry/DLQ decisions are derived from the result, not from caught
  exceptions. (Exceptions are still caught by the pipeline's
  `ExceptionHandlingMiddleware` for safety.)
- `ConsumerContext` is provided to handlers; **no service-locator
  pattern**. Anything the handler needs comes via DI or context.

### 2.5 Outbox & Inbox

Outbox is **promoted** from a Mongo-only feature to a first-class
abstraction.

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions;

public interface IOutboxStore
{
    /// <summary>
    /// Enqueues an envelope inside the caller's transaction. Caller is
    /// responsible for committing. Implementations MUST NOT open their
    /// own transaction; they MUST enlist in the ambient one.
    /// </summary>
    Task<Result> EnqueueAsync(
        EventEnvelope<IIntegrationEvent> envelope,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<OutboxRecord>>> LeasePendingAsync(
        int batchSize,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default);

    Task<Result> MarkSentAsync(
        Guid messageId,
        CancellationToken cancellationToken = default);

    Task<Result> MarkFailedAsync(
        Guid messageId,
        string error,
        DateTime nextAttemptAtUtc,
        CancellationToken cancellationToken = default);

    Task<Result> MoveToDeadLetterAsync(
        Guid messageId,
        string error,
        CancellationToken cancellationToken = default);

    Task<Result<int>> PurgeProcessedAsync(
        DateTime olderThanUtc,
        CancellationToken cancellationToken = default);
}

public interface IInboxStore
{
    /// <summary>
    /// Returns true if the message was newly recorded; false if already
    /// processed. Atomic, idempotent. Used to suppress duplicate delivery.
    /// </summary>
    Task<Result<bool>> TryRecordProcessedAsync(
        Guid messageId,
        string consumerName,
        CancellationToken cancellationToken = default);

    Task<Result<int>> PurgeOlderThanAsync(
        DateTime olderThanUtc,
        CancellationToken cancellationToken = default);
}

public sealed record OutboxRecord(
    Guid MessageId,
    EventEnvelope<IIntegrationEvent> Envelope,
    int DeliveryAttempt,
    DateTime CreatedAtUtc,
    DateTime? LastAttemptAtUtc,
    string? LastError);
```

**Critical contract**: `EnqueueAsync` must **not** open its own
transaction. Co-transactionality with the aggregate write is the entire
point of outbox. The Mongo prototype already enforces this via
`IClientSessionHandle`; the abstraction generalizes it via the active
ambient unit-of-work.

### 2.6 Serialization — `IEventSerializer`

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions;

public interface IEventSerializer
{
    string ContentType { get; }              // "application/json", etc.

    ReadOnlyMemory<byte> Serialize<TEvent>(TEvent body)
        where TEvent : IIntegrationEvent;

    TEvent Deserialize<TEvent>(ReadOnlySpan<byte> data)
        where TEvent : IIntegrationEvent;

    object Deserialize(ReadOnlySpan<byte> data, Type eventType);
}

public interface IEventSerializerRegistry
{
    IEventSerializer ForContentType(string contentType);
    IEventSerializer Default { get; }
}
```

**Defaults**: `System.Text.Json` is the only serializer shipped in
core. **No `Newtonsoft.Json`** (CLAUDE.md F.3). Schema-evolving formats
(Avro, Protobuf, MessagePack) ship as separate sub-packages
(`EDA.Serialization.Avro`, etc.) and are opt-in.

### 2.7 Topic Mapping — `ITopicResolver`

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions;

public interface ITopicResolver
{
    /// <summary>
    /// Resolves the destination topic for an event type. Default
    /// implementation derives from MessageType URN; overridable per type.
    /// </summary>
    string Resolve(Type eventType);
    string Resolve(IIntegrationEvent @event);
}
```

**Convention**: `urn:dsr:<context>:<event>` → topic
`dsr.<context>.<event>`. Convention is overridable per event via
`[Topic("...")]` attribute or per registration via fluent API.

### 2.8 Surface Inventory (v1.0.0)

| Type | Kind | Stability |
|------|------|-----------|
| `IIntegrationEvent` | Interface | **Wire protocol** |
| `IntegrationEvent` | Abstract record | Stable |
| `EventEnvelope<T>` | Record | **Wire protocol** |
| `EnvelopeHeaders` | Record | **Wire protocol** |
| `IEventBus` | Interface | Stable |
| `IEventPublisher` | Interface | Provider-facing |
| `IEventConsumer<T>` | Interface | Stable |
| `ConsumerContext` | Record | Stable |
| `IConsumerHost` | Interface | Provider-facing |
| `IOutboxStore` | Interface | Stable |
| `IInboxStore` | Interface | Stable |
| `OutboxRecord` | Record | Internal-shape, not wire |
| `IEventSerializer` | Interface | Stable |
| `IEventSerializerRegistry` | Interface | Stable |
| `ITopicResolver` | Interface | Stable |
| `PublishOptions` | Record | Stable |

**Rule**: anything marked **Wire protocol** is gated by ApiCompat. Any
field rename or removal is a major bump.

---

## 3. Execution Model

### 3.1 Publish Path (Application Side)

```mermaid
sequenceDiagram
    autonumber
    participant H as CommandHandler
    participant B as IEventBus
    participant V as Envelope Validator
    participant E as Enricher chain
    participant O as IOutboxStore
    participant U as IUnitOfWork
    participant D as OutboxDispatcher
    participant P as IEventPublisher
    participant BR as Broker

    H->>B: PublishAsync(integrationEvent)
    B->>V: validate(event)
    V->>E: enrich(envelope) [TraceContext, Correlation, Tenant]
    E->>O: EnqueueAsync(envelope) [enlists in ambient UoW]
    O-->>B: Result
    H->>U: SaveChangesAsync() [TransactionBehavior commits]
    Note over O,U: Outbox row + aggregate row commit ATOMICALLY
    rect rgb(245,245,250)
        Note over D,BR: Asynchronous, separate process / loop
        D->>O: LeasePendingAsync(batchSize, lease)
        O-->>D: List<OutboxRecord>
        loop per record
            D->>P: PublishAsync(envelope)
            P->>BR: send
            BR-->>P: ack
            alt success
                D->>O: MarkSentAsync
            else transient failure
                D->>O: MarkFailedAsync(nextAttemptAtUtc)
            else exhausted retries
                D->>O: MoveToDeadLetterAsync
            end
        end
    end
```

**Key invariants**:

- **Atomic publish**: outbox enqueue + domain write commit in a single
  transaction. The dispatcher is the *only* path to the broker.
- **No fire-and-forget direct publish in production code**. Direct
  `IEventPublisher` is reserved for tests and for the dispatcher itself.
- **TransactionBehavior already exists** in Application
  (Application/Behaviors/TransactionBehavior.cs:15). EDA does not add a
  second transaction behavior — it composes with the existing one.

### 3.2 Consume Path (Provider Side)

```mermaid
sequenceDiagram
    autonumber
    participant BR as Broker
    participant CH as IConsumerHost
    participant DS as Deserializer
    participant R as Consumer Router
    participant M as Middleware pipeline
    participant IN as IInboxStore
    participant C as IEventConsumer<T>

    BR->>CH: deliver raw message
    CH->>DS: deserialize(headers, body)
    DS-->>CH: EventEnvelope<T>
    CH->>R: route(envelope)
    R->>M: invoke pipeline
    M->>M: TraceContextMiddleware
    M->>M: ValidationMiddleware
    M->>M: LoggingMiddleware
    M->>M: MetricsMiddleware
    M->>M: ExceptionHandlingMiddleware
    M->>IN: TryRecordProcessedAsync(messageId, consumer)
    alt newly recorded
        M->>C: HandleAsync(envelope, context)
        alt success
            C-->>M: Result.Ok
            M-->>CH: ack
        else recoverable
            C-->>M: Result.Error (retryable)
            M-->>CH: nack + requeue
        else poison
            C-->>M: Result.Error (poison)
            M-->>CH: nack + DLQ
        end
    else duplicate
        IN-->>M: false (already processed)
        Note over M,CH: Skip handler, ack to broker
        M-->>CH: ack
    end
```

**Key invariants**:

- **Exactly-once handler execution** under at-least-once delivery,
  enforced by inbox dedup. Handler idempotency is still required for
  the rare race window — see §5.4.
- **Pipeline matches Application layer's behavior order** (Validation
  → Logging → Metrics → ExceptionHandling → Idempotency → Handler).
  This is intentional — same mental model, same config knobs.

### 3.3 Middleware Pipeline (Consumer Side)

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Pipeline;

public delegate Task<Result> ConsumerDelegate(
    EventEnvelope<IIntegrationEvent> envelope,
    ConsumerContext context,
    CancellationToken cancellationToken);

public interface IConsumerMiddleware
{
    Task<Result> InvokeAsync(
        EventEnvelope<IIntegrationEvent> envelope,
        ConsumerContext context,
        ConsumerDelegate next,
        CancellationToken cancellationToken);
}
```

**Built-in middleware (ordered, outer → inner)**:

| # | Middleware | Concern | Disable? |
|---|-----------|---------|----------|
| 1 | `TraceContextMiddleware` | OTEL activity from `traceparent` | No |
| 2 | `ValidationMiddleware` | FluentValidation against payload | Yes |
| 3 | `LoggingMiddleware` | Structured logs w/ correlation | Yes |
| 4 | `MetricsMiddleware` | OTEL meters | Yes |
| 5 | `ExceptionHandlingMiddleware` | Maps exceptions → Result | **No** |
| 6 | `InboxIdempotencyMiddleware` | Dedup via `IInboxStore` | Yes |
| 7 | `RetryClassifierMiddleware` | Sets ack/nack/DLQ on result | No |
| (last) | Handler invocation | `IEventConsumer<T>.HandleAsync` | — |

**Configuration mirrors `ApplicationPipelineOptions`**:

```csharp
public sealed class EdaConsumerPipelineOptions
{
    public bool UseValidation { get; set; } = true;
    public bool UseLogging { get; set; } = true;
    public bool UseMetrics { get; set; } = true;
    public bool UseInboxIdempotency { get; set; } = true;
    // ExceptionHandling, TraceContext, RetryClassifier are mandatory.
}
```

### 3.4 Ordering and Partitioning

EDA exposes **partition keys**, not partitions. Providers map keys to
their native ordering primitive:

| Provider | Partition primitive | Mapping |
|---|---|---|
| Kafka | Partition | `key.HashCode % partitionCount` (Murmur2) |
| RabbitMQ | Consistent-hash exchange | Header `x-partition-key` |
| Azure Service Bus | Session ID | `SessionId = PartitionKey` |

**Convention**: `PartitionKey ?? AggregateId.ToString()`. Events from
the same aggregate land on the same partition by default → ordering
preserved per aggregate, not globally.

### 3.5 Concurrency Model

- **Per-consumer parallelism** is provider-tunable, single field:
  `ConsumerConcurrency` (default: `Environment.ProcessorCount`).
- **Per-partition parallelism = 1** (ordering invariant). Providers
  that cannot guarantee per-partition serialization (e.g. RabbitMQ
  with multiple workers on a quorum queue) MUST document the gap and
  fail registration if `RequiresOrdering = true`.
- **Backpressure** is upstream-driven: the consumer host pulls from the
  broker only when the pipeline has capacity. No unbounded buffering.

---

## 4. Observability Model (Critical)

Observability is **enforced by design**. A consumer cannot publish or
consume without emitting OTEL signals. There is no silent path.

### 4.1 Tracing — OpenTelemetry Spans

EDA conforms to **OTEL Messaging semantic conventions**
(`messaging.system`, `messaging.destination.name`, `messaging.operation`,
`messaging.message.id`, etc.).

**Span topology**:

```
[publisher span: "<topic> publish"]
   └── (W3C trace context propagated via traceparent header)
        └── [broker hop — opaque, no span owned by EDA]
             └── [consumer span: "<topic> process"]
                  └── [handler span: "<EventType> handle"]
                       └── [user-created spans inside the handler]
```

**Mandatory attributes per span**:

| Attribute | Source | Span |
|---|---|---|
| `messaging.system` | Provider name (`kafka`, `rabbitmq`) | Both |
| `messaging.destination.name` | `EnvelopeHeaders.Topic` | Both |
| `messaging.operation` | `publish` / `process` | Both |
| `messaging.message.id` | `EnvelopeHeaders.MessageId` | Both |
| `messaging.message.conversation_id` | `EnvelopeHeaders.CorrelationId` | Both |
| `messaging.kafka.partition` | (Kafka) partition number | Provider-specific |
| `dsr.message.type` | `EnvelopeHeaders.MessageType` (URN) | Both |
| `dsr.message.schema_version` | `EnvelopeHeaders.SchemaVersion` | Both |
| `dsr.message.delivery_attempt` | `EnvelopeHeaders.DeliveryAttempt` | Process |

`ActivitySource` name: `Dsr.Architecture.Infrastructure.EDA`.

### 4.2 Metrics — OTEL Meters

`Meter` name: `Dsr.Architecture.Infrastructure.EDA`.

| Instrument | Type | Unit | Tags |
|---|---|---|---|
| `dsr.eda.published` | Counter | `{message}` | `topic`, `message_type`, `result` |
| `dsr.eda.consumed` | Counter | `{message}` | `topic`, `message_type`, `result`, `consumer` |
| `dsr.eda.publish.duration` | Histogram | `s` | `topic`, `message_type`, `result` |
| `dsr.eda.handle.duration` | Histogram | `s` | `topic`, `message_type`, `consumer`, `result` |
| `dsr.eda.outbox.depth` | UpDownCounter | `{message}` | `status` (pending/failed/dlq) |
| `dsr.eda.outbox.lag` | Histogram | `s` | (enqueued → published) |
| `dsr.eda.consumer.lag` | Histogram | `s` | `topic`, `consumer` (broker-reported when available) |
| `dsr.eda.retries` | Counter | `{retry}` | `topic`, `consumer` |
| `dsr.eda.deadletters` | Counter | `{message}` | `topic`, `consumer`, `reason` |

**Cardinality budget**: `message_type` cardinality is bounded
(integration events are a closed set known at deploy). `consumer` and
`topic` are bounded. **No user-id / tenant-id tags on metrics** to
prevent cardinality explosion. Trace attributes carry those.

### 4.3 Logging — Structured, Correlation-Propagating

Every middleware uses `ILogger<>` with a fixed structured schema:

| Log property | Source |
|---|---|
| `MessageId` | envelope |
| `MessageType` | envelope |
| `Topic` | envelope |
| `CorrelationId` | envelope |
| `CausationId` | envelope |
| `TraceId` | current activity |
| `SpanId` | current activity |
| `ConsumerName` | context |
| `DeliveryAttempt` | context |

**Log levels (canonical)**:

| Event | Level |
|---|---|
| Publish enqueue | `Debug` |
| Publish dispatch success | `Debug` |
| Publish dispatch failure (will retry) | `Warning` |
| Publish dispatch failure (DLQ) | `Error` |
| Consume start / stop | `Information` |
| Handler success | `Debug` |
| Handler failure (will retry) | `Warning` |
| Handler failure (DLQ) | `Error` |
| Duplicate suppressed | `Debug` |
| Pipeline misconfiguration | `Critical` |

### 4.4 Health Checks

Every provider package registers a `HealthCheck`:

| Check | Purpose |
|---|---|
| `eda.broker` | Broker reachable + auth OK |
| `eda.outbox` | `LeasePendingAsync` succeeds; depth < threshold |
| `eda.consumer.<name>` | Consumer host running; lag < SLO |

### 4.5 Enforcement-by-Design

- All built-in middleware emits its expected signals. Disabling
  `MetricsMiddleware` removes only the per-handler histograms; the
  publisher/consumer counters are *core* and not removable.
- Custom middleware MUST opt into the existing `Activity` and
  `Meter` — there is no second path.
- `observability/observability-standards` skill (CLAUDE.md §J)
  enforces this on every change to EDA code.

---

## 5. Reliability & Resilience

### 5.1 Delivery Guarantees

| Guarantee | EDA default | Achievable via |
|---|---|---|
| At-most-once | No | Direct `IEventPublisher` w/o outbox (test only) |
| **At-least-once** | **Yes** | Outbox + dispatcher + broker ack |
| Exactly-once (effective) | Opt-in | At-least-once + `IInboxStore` dedup |
| Exactly-once (transactional, e.g. Kafka EOS) | Opt-in | Provider-specific; documented per provider |

**Default = at-least-once + inbox = effective exactly-once**.
Consumer handlers are required to be idempotent regardless (race
window between TX commit and inbox write).

### 5.2 Retry Strategy

Centralized `IRetryPolicy`:

```csharp
public interface IRetryPolicy
{
    RetryDecision Evaluate(int attempt, Exception? exception, Result? result);
}

public sealed record RetryDecision(
    RetryAction Action,         // Retry, DeadLetter, Drop
    TimeSpan Delay,
    string? Reason);
```

**Default policy**: exponential backoff with jitter, capped at
`MaxAttempts` (default 5) and `MaxDelay` (default 5 minutes). Mirrors
the existing `OutboxDispatcherOptions` (Persistence.Mongo) but
generalized.

| Attempt | Delay (BaseDelay=2s, jitter ±25%) |
|---|---|
| 1 | 0 |
| 2 | 2–3s |
| 3 | 4–6s |
| 4 | 8–12s |
| 5 | 16–24s |
| 6+ | DLQ |

### 5.3 Dead Letter Queue

| Trigger | Action |
|---|---|
| Retry attempts exhausted | Move to DLQ |
| Deserialization failure | Move to DLQ immediately (poison) |
| Schema version unknown after upcasting | Move to DLQ |
| Handler returns `Result.Error(IsPoison: true)` | Move to DLQ |

**DLQ topology**: per-topic DLQ. Topic naming convention:
`<topic>.dlq`. Re-drive is an operator action (CLI/admin tooling), not
an automatic mechanism.

### 5.4 Idempotency Strategies

Three layers compose:

1. **Outbox idempotency key** — prevents duplicate enqueues of the
   same logical event (e.g. command retried by the API).
2. **Broker dedup** — Kafka producer idempotency, RabbitMQ publisher
   confirms; provider-specific opt-in.
3. **Inbox dedup** — receiver-side, enforced by `IInboxStore`. The
   only one EDA *guarantees*; the others reduce duplicate volume.

`MessageId` (UUIDv7) is the dedup key across all three layers.

### 5.5 Poison Message Handling

A message is "poison" when retrying is futile:

| Cause | Detection | Action |
|---|---|---|
| Schema unknown | Deserializer | DLQ + alert |
| Validation failure | `ValidationMiddleware` | DLQ + log |
| Domain constraint violated | Handler returns `Result.Conflict` w/ `IsPoison=true` | DLQ |
| Handler throws non-transient | `ExceptionHandlingMiddleware` classifies | DLQ |

**Classifier policy is replaceable**: `IPoisonClassifier`. Default
matches `IErrorPolicy` (Application) for consistency.

### 5.6 Failure Mode Matrix

| Failure | Pre-commit (publish path) | Post-commit, pre-dispatch | Post-dispatch, pre-ack | Post-ack |
|---|---|---|---|---|
| Process crash | Aggregate write rolled back; no enqueue | Outbox row exists; dispatcher retries on restart | Broker may have received; idempotent producer dedupes | Already delivered; safe |
| Broker down | (N/A — outbox absorbs) | Dispatcher retries with backoff | Same | Same |
| Inbox down | (N/A) | (N/A) | (N/A) | Consumer cannot dedup → fail-closed (nack + retry) |
| Slow consumer | (N/A) | Outbox depth grows → alert | Broker lag grows → alert | (N/A) |

**Fail-closed default**: if any infrastructure is uncertain, retry.
Never silently drop a message.

---

## 6. Configuration & DI Model

### 6.1 Composition Root API

The fluent registration API is the **single** entry point. It exists
to be **AI-discoverable**: an LLM searching for "register EDA" finds
exactly one method.

```csharp
namespace Dsr.Architecture.Infrastructure.EDA;

public static class EdaServiceCollectionExtensions
{
    public static IServiceCollection AddEda(
        this IServiceCollection services,
        Action<IEdaBuilder> configure);
}

public interface IEdaBuilder
{
    IEdaBuilder UseSerializer<TSerializer>()
        where TSerializer : class, IEventSerializer;

    IEdaBuilder UseTopicResolver<TResolver>()
        where TResolver : class, ITopicResolver;

    IEdaBuilder ConfigureConsumerPipeline(Action<EdaConsumerPipelineOptions> configure);

    IEdaBuilder AddTransport<TTransport>(Action<TTransport> configure)
        where TTransport : EdaTransportBuilder, new();

    IEdaBuilder AddOutbox<TOutboxStore>()
        where TOutboxStore : class, IOutboxStore;

    IEdaBuilder AddInbox<TInboxStore>()
        where TInboxStore : class, IInboxStore;

    IEdaBuilder MapEvent<TEvent>(Action<EventMappingBuilder<TEvent>>? configure = null)
        where TEvent : IIntegrationEvent;

    IEdaBuilder MapConsumer<TEvent, TConsumer>(Action<ConsumerMappingBuilder>? configure = null)
        where TEvent : IIntegrationEvent
        where TConsumer : class, IEventConsumer<TEvent>;
}
```

**Fluent grammar is intentional**:

- `Use*` — singletons (one per process)
- `Add*` — collections (multiple allowed)
- `Map*` — declarations (event ↔ topic, event ↔ consumer)
- `Configure*` — option mutation

This grammar mirrors ASP.NET Core conventions; LLMs trained on
.NET docs will get it right by default.

### 6.2 Multi-Bus / Multi-Tenant

A single process may host multiple logical buses (e.g. one per bounded
context, or one per tenant tier).

```csharp
services.AddEda("orders", b => b
    .AddTransport<KafkaTransportBuilder>(...)
    .MapEvent<OrderPlaced>()
    ...);

services.AddEda("billing", b => b
    .AddTransport<RabbitMqTransportBuilder>(...)
    ...);
```

Resolution: `IEventBusFactory.Get("orders")`. The keyed-services
pattern (.NET 8+) is the underlying mechanism. **No service-locator
anti-pattern**: each consumer's DI scope receives the bus it needs via
constructor injection.

### 6.3 Configuration Surface

Per-bus options live in `EdaOptions`:

```csharp
public sealed class EdaOptions
{
    public string BusName { get; set; } = "default";
    public string DefaultContentType { get; set; } = "application/json";
    public bool ValidateOnPublish { get; set; } = true;
    public TimeSpan PublishTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public RetryPolicyOptions DefaultRetry { get; set; } = new();
    public OutboxDispatcherOptions Outbox { get; set; } = new();
}
```

**Bound via `IOptions<EdaOptions>`**, named per bus. `IConfiguration`
section path: `Dsr:Eda:<BusName>`.

---

## 7. Provider Model

### 7.1 Plugin Architecture

A provider is **one NuGet package** that:

1. References `Dsr.Architecture.Infrastructure.EDA.Abstractions` only
   (no reverse dependency on EDA core).
2. Implements `IEventPublisher` and `IConsumerHost`.
3. Provides an `EdaTransportBuilder` subclass for fluent registration.
4. Exposes one extension method: `IEdaBuilder.AddXxxTransport(...)`.
5. Ships a **conformance test fixture** consuming the shared
   `EDA.Conformance` test suite.

### 7.2 Provider Contract Checklist

Every provider MUST:

| # | Requirement | Verified by |
|---|---|---|
| 1 | Translate `EnvelopeHeaders` → broker headers without loss | Round-trip conformance test |
| 2 | Honor `PartitionKey` (or fail registration if unsupported) | Conformance test: ordering |
| 3 | Implement at-least-once delivery semantics | Conformance test: failure-injection |
| 4 | Propagate W3C trace context | Conformance test: distributed trace |
| 5 | Expose health check `eda.broker.<provider>` | Conformance test: health endpoint |
| 6 | Map provider exceptions → `Result` (no exceptions on `IEventPublisher`) | Conformance test |
| 7 | Surface broker-reported lag via `dsr.eda.consumer.lag` | Conformance test: metric assertion |
| 8 | Document semantic gaps in provider README | Manual review |

A provider that fails any item is **not certified** and may not ship.

### 7.3 Anti-Corruption Layer

The provider **only** speaks `EventEnvelope<T>` outward. Internally:

```
Broker SDK message  ←→  Provider-internal adapter  ←→  EventEnvelope<T>
        (private)              (private)                (public abstraction)
```

The adapter is sealed, internal, and provider-local. Provider-specific
types (`ConsumeResult<TKey,TValue>`, `BasicDeliverEventArgs`, etc.)
**MUST NOT** appear in any signature visible to EDA core.

### 7.4 First-Class Providers (v1)

| Provider | Package | Status | Conformance |
|---|---|---|---|
| Kafka (Confluent.Kafka) | `Dsr.Architecture.Infrastructure.EDA.Kafka` | v1 | Required |
| RabbitMQ (RabbitMQ.Client) | `Dsr.Architecture.Infrastructure.EDA.RabbitMQ` | v1 | Required |
| In-Memory (testing) | `Dsr.Architecture.Infrastructure.EDA.InMemory` | v1 | Required |
| Azure Service Bus | `Dsr.Architecture.Infrastructure.EDA.AzureServiceBus` | v1.1 | Required |
| AWS SNS/SQS | `Dsr.Architecture.Infrastructure.EDA.Aws` | v1.2 | Required |

### 7.5 Outbox Providers (v1)

| Persistence | Package | Strategy |
|---|---|---|
| EF Core | `Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework` | `OutboxMessage` table; UoW participation |
| MongoDB | `Dsr.Architecture.Infrastructure.EDA.Outbox.Mongo` | Existing `outbox` collection; session participation |
| Dapper | `Dsr.Architecture.Infrastructure.EDA.Outbox.Dapper` | `outbox` table per supported dialect |

The existing `Persistence.Mongo.Outbox.*` types are deprecated in
favor of these (DEPRECATIONS.md entry required; removal target = v2.0).

---

## 8. Versioning & Evolution Strategy

### 8.1 Event Schema Versioning

Two complementary mechanisms:

**a) `SchemaVersion` integer on `IIntegrationEvent`** — coarse-grained.
Bumped on any non-additive change.

**b) Upcasters** — fine-grained, per-version transformations.

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions;

public interface IEventUpcaster<TEvent>
    where TEvent : IIntegrationEvent
{
    int FromVersion { get; }
    int ToVersion { get; }
    TEvent Upcast(TEvent oldEvent, EnvelopeHeaders headers);
}
```

**Resolution**: registry maintains a chain `v1 → v2 → v3`. Consumer
declares the version it understands; runtime walks the chain on
deserialization. Failure to find a chain → DLQ as poison.

This contract **mirrors `IEventUpcaster`** in `EventSourcing` for
naming/conceptual symmetry. The two are intentionally separate types:
event-sourcing upcasters operate on stored events; integration upcasters
operate on wire envelopes. Same shape, different lifecycle.

### 8.2 Compatibility Tiers

| Change | Tier | Mechanism |
|---|---|---|
| Add optional field | Backward-compatible | Bump `SchemaVersion` minor (no consumer change required) |
| Remove field | **Breaking** | Dual-publish `vN` and `vN+1`, deprecate `vN`, remove after grace period |
| Rename field | **Breaking** | Same as remove-then-add |
| Change field type | **Breaking** | Same |
| Change `MessageType` URN | **Breaking** | Treat as new event |

### 8.3 Dual Publishing

For breaking changes, the framework exposes a "dual publish" helper:

```csharp
services.AddEda("orders", b => b
    .MapEvent<OrderPlacedV1>(c => c.PublishAlsoAs<OrderPlacedV2>(MapV1ToV2)));
```

Producer publishes both during the migration window. Consumers migrate
independently. The topic for V1 is deprecated and removed per the
deprecation pipeline (CLAUDE.md §C.5).

### 8.4 Schema Registry (Optional)

Avro / Protobuf serializers integrate with a schema registry (Confluent,
Apicurio). The registry is a **provider concern**, not a core concern.
Core sees only `IEventSerializer`.

### 8.5 Deprecation Pipeline (Mandatory)

Every removed event/topic/header field requires:

1. `[Obsolete("...", error: false)]` with replacement and removal version
2. Entry in `DEPRECATIONS.md`
3. Dual-publish window of ≥ 1 minor version
4. Telemetry counter `dsr.eda.deprecated.published` to detect lingering use
5. Removal only after counter ≈ 0 for ≥ 1 minor

---

## 9. Performance Considerations

### 9.1 Hot Paths

The hot paths are:

1. **Publish enqueue** — must complete in O(serialize + 1 row insert)
2. **Outbox lease** — must complete in O(N rows fetched)
3. **Dispatch publish** — must complete in O(send + ack)
4. **Consumer deserialize + dedup + handle** — must complete in O(handler)

### 9.2 Allocations

| Type | Allocation strategy |
|---|---|
| `EventEnvelope<T>` | Record (heap) — accepted; one per message |
| `EnvelopeHeaders` | Record (heap) — accepted; constructed once |
| Serialized bytes | `ReadOnlyMemory<byte>` — pooled via `ArrayPool<byte>` for ≥ 16KB |
| Pipeline middleware chain | **Pre-built per consumer at startup**; no per-message LINQ |
| Logging scopes | Avoid string concat; use `ILogger.BeginScope` w/ struct dict |

### 9.3 Batching

Three batch surfaces:

| Surface | Knob | Default |
|---|---|---|
| `IEventBus.PublishBatchAsync` | API | n/a |
| Outbox dispatch batch | `Outbox.BatchSize` | 100 |
| Provider-native producer batch | Provider option | varies |

Batching is **not implicit**. Application code that calls
`PublishAsync` in a loop gets one outbox row per call. Use
`PublishBatchAsync` to coalesce.

### 9.4 Serialization Cost

- `System.Text.Json` source generators: required for high-throughput
  scenarios. The framework does not enable them by default
  (developer-experience trade-off), but the option is documented.
- Avro / Protobuf: smaller payloads, schema resolution cost amortized.

### 9.5 Throughput Targets (Non-Binding Reference)

| Scenario | Target |
|---|---|
| Outbox enqueue (in-process) | < 1 ms p99 |
| Outbox dispatch publish (Kafka, batched 100) | > 10k msg/s per dispatcher |
| Consumer pipeline overhead (excl. handler) | < 0.5 ms p99 |
| Inbox dedup (Redis-backed) | < 1 ms p99 |

**Enforcement**: BenchmarkDotNet baselines per release (CLAUDE.md
K.3.5). Performance regressions are T1 reject-default.

### 9.6 Compiled-Path Stability

Pipeline middleware is composed once at startup using a strategy
analogous to ASP.NET Core's `RequestDelegate` building. **No
reflection on hot path.** The composition function is a closed-over
`ConsumerDelegate` chain.

---

## 10. Developer Experience (DX)

### 10.1 Publishing an Event

The simplest possible API:

```csharp
public sealed class PlaceOrderHandler(IEventBus bus) : ICommand<PlaceOrderCommand, Result>
{
    public async Task<Result> Handle(PlaceOrderCommand cmd, CancellationToken ct)
    {
        // ... aggregate work, repository.AddAsync(...) ...
        await bus.PublishAsync(new OrderPlaced(orderId, total), cancellationToken: ct);
        return Result.Ok();
    }
}
```

**Guarantees from the framework**:

- TransactionBehavior commits aggregate + outbox row atomically
- Outbox dispatcher publishes to broker eventually
- Tracing, logging, metrics emitted automatically
- Retries handled automatically

**The handler does no infrastructure work.** This is the entire DX
goal.

### 10.2 Creating a Handler

```csharp
public sealed class SendOrderConfirmation(IEmailService email)
    : IEventConsumer<OrderPlaced>
{
    public async Task<Result> HandleAsync(
        EventEnvelope<OrderPlaced> envelope,
        ConsumerContext context,
        CancellationToken ct)
    {
        await email.SendAsync(envelope.Body.CustomerEmail, ct);
        return Result.Ok();
    }
}
```

Registration:

```csharp
services.AddEda("orders", b => b
    .AddTransport<KafkaTransportBuilder>(k => k.BootstrapServers = "...")
    .MapConsumer<OrderPlaced, SendOrderConfirmation>());
```

### 10.3 Debugging Flows

**Built-in diagnostics**:

| Need | Tool |
|---|---|
| Trace a message end-to-end | OTEL distributed trace; `MessageId` is the join key |
| Inspect outbox depth | Health check + metric `dsr.eda.outbox.depth` |
| Replay a DLQ message | `dotnet eda dlq replay --topic X --message-id ...` (admin CLI, v1.1) |
| Verify a consumer is registered | `dotnet eda consumers list` (admin CLI, v1.1) |
| See last 100 published events | OTEL traces; no in-memory inspection (avoid PII storage) |

### 10.4 Guardrails

The framework rejects, at startup, every misconfiguration that would
cause a runtime surprise:

| Misconfiguration | Detected at | Action |
|---|---|---|
| Event mapped to no topic | Startup | Fail fast |
| Two consumers for same `(event, group)` | Startup | Fail fast |
| Outbox configured but no persistence outbox provider | Startup | Fail fast |
| Inbox configured but no store registered | Startup | Fail fast |
| Provider declares `RequiresOrdering` but cannot guarantee it | Startup | Fail fast |
| Serializer mismatch between publisher and consumer | First message | DLQ + alert |
| Schema version unknown after upcasting | First message | DLQ + alert |

Startup validation runs in a `IValidateOptions<EdaOptions>` pass.

### 10.5 Testability

| Test type | Mechanism |
|---|---|
| Handler unit test | Construct handler, invoke `HandleAsync` — no infra needed |
| Pipeline test | `EDA.Testing` provides `TestEventBus` + `TestConsumerHost` |
| Conformance test | Shared `EDA.Conformance` xUnit collection |
| Integration test | Testcontainers per provider (Kafka, RabbitMQ) |

**`Thread.Sleep` and `DateTime.UtcNow` are forbidden** in tests
(CLAUDE.md K.5). The framework provides `FakeTimeProvider` integration.

---

## 11. AI-Friendly Design Layer (Critical & Differentiator)

This section is where this blueprint earns its name. Every design
decision in §1–§10 is made with the AI agent as a first-class user.

### 11.1 AI-Comprehensible Structure

**Naming conventions optimized for LLM token-efficient parsing**:

| Convention | Reason |
|---|---|
| `IEventBus`, `IEventPublisher`, `IEventConsumer<T>` — singular nouns | LLMs trained on .NET expect this exact shape |
| `Async` suffix on all I/O methods | Consistent with BCL; LLMs default to it |
| One concept per type, one type per file | Grep-friendly; minimizes false context |
| Public types only in expected namespaces | Predictable autocomplete trajectory |
| Verb-prefixed builder methods (`Use`, `Add`, `Map`, `Configure`) | Mirrors ASP.NET Core; LLMs guess correctly |
| URN-based message types (`urn:dsr:orders:order-placed`) | Self-describing; LLMs parse them without context |
| File-scoped namespaces | Reduces token count per file |

**Predictable interface patterns**: every `I*` interface has the same
structural shape — generic where the type matters, async-only,
`Result`-returning, `CancellationToken` last. Once an LLM learns
*one* EDA interface, it knows them *all*.

**Hierarchies are flat**:

| Hierarchy depth | Where used | Justification |
|---|---|---|
| 1 (interface only) | Most contracts | LLM context budget |
| 2 (interface + abstract base) | `IIntegrationEvent` / `IntegrationEvent` | Boilerplate elimination |
| 3+ | **Forbidden** | Cognitive load |

### 11.2 Skill-Oriented Architecture

EDA capabilities are mapped to **discrete AI Skills**:

| Skill (verb) | Surface | Inputs | Outputs |
|---|---|---|---|
| `eda.publish` | `IEventBus.PublishAsync` | event, options | `Result` |
| `eda.publish-batch` | `IEventBus.PublishBatchAsync` | events, options | `Result` |
| `eda.declare-event` | `MapEvent<T>()` | type, topic | builder |
| `eda.register-consumer` | `MapConsumer<T, C>()` | event type, consumer type | builder |
| `eda.configure-bus` | `AddEda(name, b => ...)` | name, builder | services |
| `eda.add-transport` | `AddTransport<TBuilder>` | provider builder | builder |
| `eda.add-outbox` | `AddOutbox<TStore>` | store type | builder |
| `eda.add-inbox` | `AddInbox<TStore>` | store type | builder |
| `eda.upcast-event` | `IEventUpcaster<T>` impl | old envelope | new envelope |
| `eda.diagnose-message` | OTEL trace + admin CLI | `messageId` | trace + outbox state |

**Rule**: each skill maps to **exactly one type or method** in the
public surface. There is **no skill that requires composing three
APIs to achieve**. If a skill needs that, the API is wrong.

**Discovery affordance for agents**: the `EDA.Abstractions` README
contains a machine-readable manifest:

```yaml
# eda-skills.yaml (shipped in EDA.Abstractions)
package: Dsr.Architecture.Infrastructure.EDA.Abstractions
version: 1.0.0
skills:
  - id: eda.publish
    surface: Dsr.Architecture.Infrastructure.EDA.Abstractions.IEventBus.PublishAsync
    purpose: Publish a single integration event
    inputs:
      - name: event
        type: IIntegrationEvent
        required: true
      - name: options
        type: PublishOptions
        required: false
    outputs:
      - type: Result
    failure_modes:
      - validation_failed
      - serialization_failed
      - outbox_unavailable
  - id: eda.register-consumer
    surface: Dsr.Architecture.Infrastructure.EDA.IEdaBuilder.MapConsumer
    purpose: Register a typed consumer for an event
    ...
```

This file is the **machine-readable contract** referenced in §11.3.

### 11.3 Machine-Readable Contracts

In addition to `eda-skills.yaml`, the framework ships:

| Artifact | Format | Purpose |
|---|---|---|
| `eda-skills.yaml` | YAML | AI agent skill index |
| `eda-events.json` | JSON Schema | Per-bus event catalog (generated at build) |
| `eda-topology.json` | JSON | Producers, consumers, topics, DLQs (generated) |
| `openapi-eda-admin.yaml` | OpenAPI 3.1 | Admin CLI / HTTP control plane |

**`eda-events.json` example**:

```json
{
  "bus": "orders",
  "events": [
    {
      "messageType": "urn:dsr:orders:order-placed",
      "schemaVersion": 1,
      "topic": "dsr.orders.order-placed",
      "clrType": "Acme.Orders.Events.OrderPlaced, Acme.Orders.Contracts",
      "schema": { "$ref": "#/$defs/OrderPlaced" },
      "consumers": [
        "Acme.Orders.SendOrderConfirmation",
        "Acme.Billing.ChargeCustomer"
      ]
    }
  ],
  "$defs": { "OrderPlaced": { "type": "object", "properties": { ... } } }
}
```

These artifacts are **generated by Roslyn source generators** at build
time. They are not hand-maintained. They give an AI agent (and any
human tool) a complete, accurate picture of the EDA topology without
reading code.

### 11.4 AI-Optimized Developer Flows

For each common task, there is **one canonical flow** with **one
correct answer**. An LLM that follows the flow produces working code
on the first attempt.

**Flow A — Add a new integration event**:

1. Create record extending `IntegrationEvent` in `*.Contracts` package
2. Override `MessageType` with URN (`urn:<org>:<context>:<event>`)
3. Register: `b.MapEvent<NewEvent>()` in composition root
4. (Optional) `[Topic("custom.topic")]` to override convention
5. **Done.** Build emits `eda-events.json` entry.

**Flow B — Add a handler for an existing event**:

1. Create class implementing `IEventConsumer<TheEvent>`
2. Inject required services in constructor
3. Return `Result.Ok()` / `Result.Error(...)` — never throw
4. Register: `b.MapConsumer<TheEvent, MyHandler>()`
5. **Done.**

**Flow C — Add a new transport provider**:

1. New project: `Dsr.Architecture.Infrastructure.EDA.<Name>`
2. Reference only `EDA.Abstractions`
3. Implement `IEventPublisher` and `IConsumerHost`
4. Add `<Name>TransportBuilder : EdaTransportBuilder`
5. Add extension `AddXxxTransport(this IEdaBuilder, ...)`
6. Inherit `EdaConformanceTests` in test project
7. **Done.** Conformance suite asserts the contract.

**Flow D — Evolve an event schema (additive)**:

1. Add nullable field to existing event record
2. Bump `SchemaVersion`
3. **Done.** No upcaster needed; consumers ignore unknown fields.

**Flow E — Evolve an event schema (breaking)**:

1. Define `EventNameV2` record
2. Implement `IEventUpcaster<EventNameV1>` returning `EventNameV2`
3. Configure dual-publish: `b.MapEvent<V1>(c => c.PublishAlsoAs<V2>(map))`
4. Add deprecation entry in `DEPRECATIONS.md`
5. After ≥ 1 minor + zero `dsr.eda.deprecated.published` counter,
   remove `V1`
6. **Done.**

Each flow is < 10 steps, has zero ambiguity, and the framework rejects
deviations at startup or build time.

### 11.5 Anti-Ambiguity Design

Explicit rejections of ambiguity-creating patterns:

| Anti-pattern | Why rejected | What we do instead |
|---|---|---|
| Convention-over-configuration topic naming with no override | LLM can't predict actual topic | Convention with explicit override; topology emitted to `eda-events.json` |
| Implicit handler discovery via assembly scanning | LLM can't tell what's registered | Explicit `MapConsumer<T, C>()` registration |
| Method overloading on parameter shape | LLMs frequently pick wrong overload | Distinct method names (`PublishAsync` vs `PublishBatchAsync`) |
| Boolean flags in public APIs | "Publish(true)" vs "Publish(false)" — unreadable | Explicit options records, e.g. `PublishOptions` |
| `dynamic` parameters | Defeats type-driven reasoning | Generic constraints only |
| Reflection-based registration | Hidden runtime behavior | Source-generator + explicit registration |
| Side-effecting getters | Caller can't know without reading impl | Pure properties only |
| Exceptions as control flow | Hidden non-local exits | `Result` everywhere |
| Magic strings for topics in handler code | Refactor-unsafe | Topics derived from `MessageType` URN; resolved by `ITopicResolver` |
| Service locator | Hidden dependencies | Constructor injection only |

### 11.6 LLM Sanity-Check Tests

A dedicated test suite, `EDA.LlmSafety.Tests`, asserts that:

- Every public method's XML doc summary fits in 200 characters
- Every interface has ≤ 8 members (cognitive-load budget, CLAUDE.md
  `ai-usability/cognitive-load-budget`)
- Every public type's name uniquely identifies its concern
- No two types differ by only one character in name (anti-typo)
- `eda-skills.yaml` covers every public method on `IEventBus`,
  `IEdaBuilder`, `IEventConsumer<T>`

These tests are run on every PR. Failures block merge.

---

## 12. Folder & Project Structure

### 12.1 Solution Layout

```
src/
├── Dsr.Architecture.Infrastructure.EDA.Abstractions/
│   ├── Contracts/
│   │   ├── IIntegrationEvent.cs
│   │   ├── IntegrationEvent.cs
│   │   ├── EventEnvelope.cs
│   │   └── EnvelopeHeaders.cs
│   ├── Bus/
│   │   ├── IEventBus.cs
│   │   ├── IEventPublisher.cs
│   │   ├── PublishOptions.cs
│   │   └── IEventBusFactory.cs
│   ├── Consumers/
│   │   ├── IEventConsumer.cs
│   │   ├── IConsumerHost.cs
│   │   └── ConsumerContext.cs
│   ├── Outbox/
│   │   ├── IOutboxStore.cs
│   │   └── OutboxRecord.cs
│   ├── Inbox/
│   │   └── IInboxStore.cs
│   ├── Serialization/
│   │   ├── IEventSerializer.cs
│   │   └── IEventSerializerRegistry.cs
│   ├── Routing/
│   │   ├── ITopicResolver.cs
│   │   └── TopicAttribute.cs
│   ├── Versioning/
│   │   └── IEventUpcaster.cs
│   ├── Reliability/
│   │   ├── IRetryPolicy.cs
│   │   ├── RetryDecision.cs
│   │   └── IPoisonClassifier.cs
│   ├── eda-skills.yaml
│   ├── README.md
│   └── Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj
│
├── Dsr.Architecture.Infrastructure.EDA/
│   ├── Bus/
│   │   ├── EventBus.cs                 (internal; implements IEventBus)
│   │   └── EventBusFactory.cs          (internal)
│   ├── Pipeline/
│   │   ├── ConsumerDelegate.cs
│   │   ├── IConsumerMiddleware.cs
│   │   ├── PipelineBuilder.cs
│   │   └── Middleware/
│   │       ├── TraceContextMiddleware.cs
│   │       ├── ValidationMiddleware.cs
│   │       ├── LoggingMiddleware.cs
│   │       ├── MetricsMiddleware.cs
│   │       ├── ExceptionHandlingMiddleware.cs
│   │       ├── InboxIdempotencyMiddleware.cs
│   │       └── RetryClassifierMiddleware.cs
│   ├── Dispatch/
│   │   ├── OutboxDispatcher.cs         (BackgroundService)
│   │   └── OutboxDispatcherOptions.cs
│   ├── Routing/
│   │   ├── DefaultTopicResolver.cs
│   │   └── ConsumerRouter.cs
│   ├── Serialization/
│   │   ├── SystemTextJsonEventSerializer.cs
│   │   └── EventSerializerRegistry.cs
│   ├── Reliability/
│   │   ├── ExponentialBackoffRetryPolicy.cs
│   │   └── DefaultPoisonClassifier.cs
│   ├── Configuration/
│   │   ├── EdaServiceCollectionExtensions.cs
│   │   ├── IEdaBuilder.cs
│   │   ├── EdaBuilder.cs               (internal)
│   │   ├── EdaOptions.cs
│   │   └── EdaConsumerPipelineOptions.cs
│   ├── Telemetry/
│   │   ├── EdaActivitySource.cs
│   │   └── EdaMeters.cs
│   ├── HealthChecks/
│   │   └── OutboxHealthCheck.cs
│   ├── README.md
│   └── Dsr.Architecture.Infrastructure.EDA.csproj
│
├── Dsr.Architecture.Infrastructure.EDA.InMemory/
│   └── (publisher + host for testing)
│
├── Dsr.Architecture.Infrastructure.EDA.Kafka/
│   ├── KafkaPublisher.cs
│   ├── KafkaConsumerHost.cs
│   ├── KafkaTransportBuilder.cs
│   ├── KafkaHealthCheck.cs
│   └── ...
│
├── Dsr.Architecture.Infrastructure.EDA.RabbitMQ/
│   └── (parallel structure)
│
├── Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/
│   ├── EfOutboxStore.cs
│   ├── OutboxMessageEntity.cs
│   ├── OutboxModelExtensions.cs
│   └── ...
│
├── Dsr.Architecture.Infrastructure.EDA.Outbox.Mongo/
│   └── (port of existing Persistence.Mongo.Outbox)
│
├── Dsr.Architecture.Infrastructure.EDA.Outbox.Dapper/
│
├── Dsr.Architecture.Infrastructure.EDA.Inbox.EntityFramework/
├── Dsr.Architecture.Infrastructure.EDA.Inbox.Mongo/
├── Dsr.Architecture.Infrastructure.EDA.Inbox.Redis/
│
├── Dsr.Architecture.Infrastructure.EDA.Serialization.Avro/
├── Dsr.Architecture.Infrastructure.EDA.Serialization.Protobuf/

tests/
├── Dsr.Architecture.Infrastructure.EDA.Abstractions.Tests/
├── Dsr.Architecture.Infrastructure.EDA.Tests/
├── Dsr.Architecture.Infrastructure.EDA.Conformance/  (xUnit collection)
├── Dsr.Architecture.Infrastructure.EDA.Kafka.Tests/  (Testcontainers)
├── Dsr.Architecture.Infrastructure.EDA.RabbitMQ.Tests/
├── Dsr.Architecture.Infrastructure.EDA.LlmSafety.Tests/
└── ...
```

### 12.2 Folder Naming Rules (AI-Discoverable)

| Rule | Why |
|---|---|
| One concern per folder | Predictable navigation |
| Folder name = plural of contained concept (`Bus/`, `Consumers/`) | LLM-intuitive |
| `Configuration/` always contains the DI extensions | Single discovery target |
| `Telemetry/` always contains `ActivitySource` + `Meter` | Single discovery target |
| `HealthChecks/` always contains `IHealthCheck` impls | Single discovery target |

### 12.3 Project Reference Discipline

| Project | May reference |
|---|---|
| `EDA.Abstractions` | `Domain.Events` only |
| `EDA` (core) | `EDA.Abstractions`, `Application`, `Persistence.Abstractions` |
| `EDA.<Provider>` | `EDA.Abstractions` only |
| `EDA.Outbox.<Persistence>` | `EDA.Abstractions`, `<Persistence>` |
| `EDA.Inbox.<Persistence>` | `EDA.Abstractions`, `<Persistence>` |
| `EDA.Serialization.<Format>` | `EDA.Abstractions` only |

**Enforced by `governance/dependency-direction-enforcer`.**

### 12.4 NuGet Packaging

Each `csproj` ships as a separate NuGet package. Versioning per the
existing per-package SemVer policy (CLAUDE.md §E.3). Initial baseline:
`1.0.0` for all packages.

---

## 13. Example End-to-End Flow

A canonical lifecycle from domain mutation to consumer reaction.

### 13.1 Phase 1 — Domain Layer (no infra)

An `Order` aggregate raises a domain event:

```csharp
public sealed class Order : AggregateRoot<OrderId>
{
    public void Place(Money total, EventMetadata metadata)
    {
        // ... invariant checks via Validator ...
        AddDomainEvent(new OrderPlacedDomainEvent(Id, total, metadata));
        IncrementVersion();
    }
}
```

`OrderPlacedDomainEvent` is a `DomainEvent` (record). It is **not** an
integration event. It exists for in-process consumption.

### 13.2 Phase 2 — Application Layer (use case orchestration)

```csharp
public sealed class PlaceOrderHandler(
    IRepository<OrderId, Order> repo,
    IEventBus bus,
    IEventContextAccessor ctx)
    : ICommand<PlaceOrderCommand, Result>
{
    public async Task<Result> Handle(PlaceOrderCommand cmd, CancellationToken ct)
    {
        var order = Order.New(cmd.CustomerId, cmd.Items, ctx.GetCurrent());
        var addResult = await repo.AddAsync(order, ct);
        if (!addResult.IsSuccess) return addResult;

        await bus.PublishAsync(
            OrderPlaced.From(order, ctx.GetCurrent()),
            cancellationToken: ct);

        return Result.Ok();
    }
}
```

The `TransactionBehavior` (Application/Behaviors/TransactionBehavior.cs:15)
commits the unit of work after `Handle` succeeds. The outbox row and
the order row commit together.

### 13.3 Phase 3 — EDA Bus (envelope construction)

`bus.PublishAsync` does the following synchronously, in this order:

1. Resolve topic via `ITopicResolver` (URN → `dsr.orders.order-placed`)
2. Build `EnvelopeHeaders` from current `Activity` + `EventMetadata`
3. Validate event via FluentValidation (if registered)
4. Serialize body via `IEventSerializer` (default: `System.Text.Json`)
5. Call `IOutboxStore.EnqueueAsync(envelope)` — enlists in ambient UoW

No broker contact yet. Returns `Result.Ok` if enqueue succeeds.

### 13.4 Phase 4 — Outbox Dispatcher (eventual)

`OutboxDispatcher` (BackgroundService) loops:

1. `LeasePendingAsync(batchSize: 100, lease: 30s)`
2. For each record: `IEventPublisher.PublishAsync(envelope)` (Kafka,
   RabbitMQ, etc.)
3. On success: `MarkSentAsync(messageId)`
4. On transient failure: `MarkFailedAsync(messageId, error, nextAttempt)`
5. On exhausted retries: `MoveToDeadLetterAsync(messageId, error)`

Dispatched envelope on the wire (Kafka example):

| Wire field | Source |
|---|---|
| Kafka key | `EnvelopeHeaders.PartitionKey ?? AggregateId` |
| Kafka value | Serialized body |
| `traceparent` header | `EnvelopeHeaders.TraceParent` |
| `dsr.message-id` header | `EnvelopeHeaders.MessageId` |
| `dsr.message-type` header | `EnvelopeHeaders.MessageType` |
| `dsr.schema-version` header | `EnvelopeHeaders.SchemaVersion` |
| `dsr.correlation-id` header | `EnvelopeHeaders.CorrelationId` |
| `content-type` header | `EnvelopeHeaders.ContentType` |

### 13.5 Phase 5 — Consumer (downstream service)

`KafkaConsumerHost` polls Kafka, deserializes:

1. Reads `dsr.message-type` header → looks up `Type` from registry
2. Calls `IEventSerializer.Deserialize(body, eventType)`
3. Walks upcaster chain if `dsr.schema-version` < current
4. Builds `EventEnvelope<T>` from headers + body
5. Hands to `ConsumerRouter.RouteAsync(envelope)`
6. Router invokes pipeline:
   - `TraceContextMiddleware` extracts `traceparent` → starts activity
   - `ValidationMiddleware` validates body
   - `LoggingMiddleware` logs `Information: handling OrderPlaced ...`
   - `MetricsMiddleware` starts histogram
   - `ExceptionHandlingMiddleware` wraps next in try/catch
   - `InboxIdempotencyMiddleware` calls `TryRecordProcessedAsync`
   - If new → `RetryClassifierMiddleware` → `IEventConsumer<OrderPlaced>.HandleAsync`
   - Returns `Result`
7. Pipeline maps `Result` to ack/nack/DLQ:
   - `Result.Ok` → ack
   - `Result.Error(retryable)` → nack + requeue (broker semantics)
   - `Result.Error(poison)` → nack + DLQ (or move via admin client)

### 13.6 Trace Visualization (OTEL)

```
trace_id: 7c8...
├── span: "ICommand:PlaceOrderCommand handle"   (Application)
│   ├── span: "Order.Place"                     (Domain — if instrumented)
│   ├── span: "EFCore: INSERT Orders"           (Persistence)
│   └── span: "dsr.orders.order-placed publish" (EDA publisher)
│       └── (broker hop — opaque)
└── span: "dsr.orders.order-placed process"     (EDA consumer)
    ├── span: "OrderPlaced handle"
    └── span: "SMTP: send"
```

One trace, one `correlationId`, one `messageId`. End-to-end.

---

## 14. Anti-Patterns to Avoid

This section is **prescriptive**. Each anti-pattern is enforced by a
named skill and a named test.

### 14.1 Architectural Anti-Patterns

| # | Anti-pattern | Why forbidden | Enforced by |
|---|---|---|---|
| A1 | Provider type in `EDA.Abstractions` | Cardinal Rule 2 | `governance/abstraction-leakage-detector` |
| A2 | `EDA.*` referenced from `Domain` or `Application` | Cardinal Rule 1 | `governance/dependency-direction-enforcer` |
| A3 | Direct `IEventPublisher` use in app code | Skips outbox guarantee | Roslyn analyzer + code review |
| A4 | `IIntegrationEvent` extending `IDomainEvent` | Conflates concerns | Compile-time (separate hierarchies) |
| A5 | Mutable envelope or event | Wire safety | `record` only, init-only properties |
| A6 | New methods on `IEventBus` without ApiCompat review | Surface growth | `api-contract/public-surface-diff` |
| A7 | Two coexisting publish APIs solving the same problem | Removal-bias | `architecture/system-simplifier` |

### 14.2 Implementation Anti-Patterns

| # | Anti-pattern | Why forbidden |
|---|---|---|
| B1 | `Newtonsoft.Json` in any EDA package | CLAUDE.md F.3 |
| B2 | `dynamic` in any signature | CLAUDE.md F.1 |
| B3 | Sync-over-async (`.Result`, `.Wait()`) | CLAUDE.md F.2 |
| B4 | Reflection on hot path | Performance §9.6 |
| B5 | Static mutable state | Concurrency safety; CLAUDE.md K.2.6 |
| B6 | Exceptions on `IEventPublisher.PublishAsync` | Result-everywhere contract §2.3 |
| B7 | Helper / Util / Manager / Common types | CLAUDE.md F.8 |
| B8 | Boolean parameters in new public methods | CLAUDE.md F.7 |
| B9 | Captured collections in compiled-spec predicates | CLAUDE.md F.6 |
| B10 | `Thread.Sleep` / `DateTime.UtcNow` in tests | CLAUDE.md K.2.1, K.5.1, K.5.2 |

### 14.3 AI-Hostile Anti-Patterns

| # | Anti-pattern | Why forbidden |
|---|---|---|
| C1 | Implicit handler discovery via assembly scan | Hidden behavior; LLM cannot enumerate |
| C2 | Convention-only topic naming with no override surface | Refactor-unsafe; LLM cannot predict topology |
| C3 | Multiple ways to publish (e.g. attribute-driven + API) | Two correct answers → LLM picks wrong |
| C4 | Magic constants for topics scattered across code | Refactor-unsafe; LLM produces typos |
| C5 | Documentation that says "see XYZ for examples" | Indirection; LLM cannot follow |
| C6 | Optional behavior controlled by environment variables not bound to options | Hidden runtime behavior |
| C7 | Overload sets that differ only by parameter type ordering | LLM picks wrong overload |

### 14.4 Operational Anti-Patterns

| # | Anti-pattern | Why forbidden |
|---|---|---|
| D1 | Auto-replay from DLQ on restart | Loops on poison messages |
| D2 | Outbox purge with no retention window | Loses audit trail |
| D3 | Inbox without TTL / purge | Unbounded storage growth |
| D4 | Producer without idempotent producer config (Kafka) | Duplicate amplification |
| D5 | Consumer without explicit group ID | Unpredictable partitioning |
| D6 | Logging full envelope payload at INFO | PII leakage |
| D7 | Metrics tagged with `userId` / `tenantId` | Cardinality explosion |

---

## 15. Risk Register & Open Questions

### 15.1 Identified Risks

| # | Risk | Impact | Mitigation |
|---|---|---|---|
| R1 | Outbox extraction breaks existing Mongo consumers | Medium | Keep `Persistence.Mongo.Outbox` as `[Obsolete]` shim for ≥ 1 minor; provide migration guide |
| R2 | Domain event ↔ integration event mapping becomes boilerplate-heavy | Low | Source-generator-based `From()` factories on integration events |
| R3 | OTEL semconv changes (still v1.x experimental) | Low | Pin to 1.27 release; revisit per release cycle |
| R4 | Provider parity drift (Kafka grows features RabbitMQ lacks) | Medium | Conformance test gates; capability matrix in README per provider |
| R5 | Schema registry coupling for Avro/Protobuf | Low | Optional sub-package; not in core |
| R6 | Outbox dispatcher single-point throughput limit | Medium | Multi-instance dispatcher + lease-based partitioning (v1.1) |
| R7 | LLM-generated handlers forget idempotency | High | InboxIdempotencyMiddleware ON by default; doc + test pattern in `EDA.Testing` |

### 15.2 Open Questions (require maintainer decision before v1.0)

| # | Question | Recommendation |
|---|---|---|
| Q1 | Use `Guid.CreateVersion7` (UUIDv7) or stick with `Guid.NewGuid()`? | UUIDv7 — ordering-friendly for outbox indices |
| Q2 | Adopt CloudEvents binary mode or structured mode by default? | Binary mode — aligns with broker-native headers |
| Q3 | Is `IEventBusFactory` worth the keyed-services indirection if 90% of users have one bus? | Yes — multi-bus is cheap to support; collapse on use site is trivial |
| Q4 | Should `EventEnvelope<T>` be a struct or record? | Record — heap allocation is negligible vs. broker I/O; immutability + equality matter more |
| Q5 | Should retries be in-process (dispatcher) or broker-native (Kafka retry topics)? | In-process for v1; broker-native as opt-in v1.2 |
| Q6 | Owning team for `EDA.Conformance` test suite? | Framework team; provider teams contribute fixtures |
| Q7 | Should outbox `PurgeProcessedAsync` be a `BackgroundService` or operator-driven? | Operator-driven (admin CLI / manual cron) — purge is irreversible |

---

## 16. Decision Log Summary (for ARCHITECTURE_BACKLOG.md)

If this blueprint is accepted, the following entries should be added:

```
EDA-001: Promote IOutboxStore to EDA.Abstractions
- Priority: High
- Category: Unification
- Removes: Persistence.Mongo.Outbox.IOutboxRepository
- Adds: EDA.Abstractions.IOutboxStore + EDA.Outbox.Mongo
- Target: v2.0 (next major)

EDA-002: Promote IInboxStore to EDA.Abstractions
- Priority: High
- Category: New capability (no existing surface)
- Adds: EDA.Abstractions.IInboxStore + EDA.Inbox.{Mongo,EF,Redis}

EDA-003: Define EventEnvelope<T> + EnvelopeHeaders as wire protocol
- Priority: Critical
- Category: New public surface
- ApiCompat: Wire-protocol stability gate from v1.0

EDA-004: Ship Kafka and RabbitMQ providers with conformance suite
- Priority: High
- Category: Provider parity
- Conformance: shared xUnit collection in EDA.Conformance

EDA-005: Generate eda-skills.yaml + eda-events.json via source generator
- Priority: Medium
- Category: AI usability
- Mandatory in EDA.LlmSafety.Tests
```

---

## 17. Conformance Checklist

Use this checklist when reviewing any change to EDA-related code.

### Public Surface
- [ ] Every public type appears in `eda-skills.yaml` (if API-bearing)
- [ ] Every public method has XML doc summary ≤ 200 chars
- [ ] No public type has > 8 members (cognitive-load budget)
- [ ] Every public method returns `Result` / `Result<T>` / `Task<...>`
- [ ] No `dynamic`, no `Newtonsoft.Json`, no sync-over-async

### Architecture
- [ ] Provider concepts isolated to provider packages
- [ ] No reverse dependency (Application/Domain → EDA)
- [ ] All new abstractions justify against `Remove → Merge → Reuse → Add`

### Wire Protocol
- [ ] `EnvelopeHeaders` field changes documented as breaking
- [ ] `MessageType` URN unchanged (or treated as new event)
- [ ] `SchemaVersion` bumped per change rules (§8.2)

### Reliability
- [ ] All publish paths route through outbox in production code
- [ ] Inbox dedup enabled by default for new consumers
- [ ] Retry / DLQ behavior documented per consumer

### Observability
- [ ] OTEL spans emit mandatory attributes (§4.1)
- [ ] Metrics use canonical instrument names (§4.2)
- [ ] Logging uses canonical structured fields (§4.3)

### Testing
- [ ] New abstractions covered in `EDA.Abstractions.Tests`
- [ ] New providers extend `EdaConformanceTests`
- [ ] Integration tests use Testcontainers, not in-memory brokers
- [ ] No `Thread.Sleep`, no `DateTime.UtcNow`, seeded randomness

### AI Usability
- [ ] New skills added to `eda-skills.yaml`
- [ ] Generated `eda-events.json` reflects new events
- [ ] LlmSafety tests pass

---

## 18. Closing Notes

This blueprint defines the **minimum viable architecture** for an
enterprise-grade, AI-native EDA module inside `Dsr.Architecture`. It
intentionally stops short of:

- Saga orchestration / process managers
- Stream-processing semantics (windowing, joins)
- CQRS read-model projection runtime
- Multi-region active/active topology

These are valid future modules and should be designed against this
foundation.

The defining promise of this blueprint is:

> **A senior engineer (or an AI agent) reading only `EDA.Abstractions`
> and `eda-skills.yaml` should be able to publish, consume, and reason
> about every integration event in the system without reading the
> implementation.**

If a future change makes that promise harder to keep, it is — by
construction — the wrong change.

---

## 19. AI Operability Layer (NEW — CRITICAL)

> **Purpose.** Sections §1–§18 made the framework **AI-Friendly** —
> readable, deterministic, low-ambiguity. This section makes it
> **AI-Operable** — every capability a human operator has, an AI agent
> has, exposed through the same contract, audited the same way, gated
> by the same safety rules.
>
> **Build-on, not redesign.** Every artefact in this section is a
> *thin layer* over an existing primitive from §1–§18. The skills
> defined in §11.2 become *executable*; the manifests in §11.3 become
> the *runtime registry*; the conformance checklist in §17 grows the
> AI-specific assertions in §19.9.

### 19.0 Layer Topology

```mermaid
graph TB
    subgraph AGENTS["AI Agent Substrate"]
        CC[Claude Code]
        CX[Codex]
        GC[Gemini CLI]
        MC[MCP Clients]
    end

    subgraph CTRL["Control Plane (one registry, three skins)"]
        CLI[dotnet eda CLI]
        API[HTTP API /api/eda]
        MCP[MCP Server stdio/http]
    end

    subgraph CORE["AI Operability Core (NEW)"]
        REG[ISkillRegistry]
        GUARD[IMutationGuard]
        AUDIT[ISkillAuditLog]
        DETECT[IAnomalyDetector]
        ADVISE[IRemediationAdvisor]
    end

    subgraph EXISTING["EDA Core (§1–§18, unchanged)"]
        BUS[IEventBus]
        OUT[IOutboxStore]
        IN[IInboxStore]
        TEL[OTEL Spans / Meters]
        CONS[IEventConsumer]
        UPC[IEventUpcaster]
    end

    AGENTS --> CTRL
    CTRL --> REG
    REG --> GUARD
    REG --> AUDIT
    REG --> BUS
    REG --> OUT
    REG --> CONS
    REG --> UPC
    DETECT --> TEL
    DETECT --> ADVISE
    ADVISE --> REG
```

The AI Operability Core is one new package:
**`Dsr.Architecture.Infrastructure.EDA.AI`** with optional adapter
packages **`...AI.Mcp`**, **`...AI.Cli`**, **`...AI.Http`**. Existing
EDA code is **untouched**.

---

### 19.1 AI Execution Model

#### 19.1.1 The Skill Execution Contract

Every skill — discovered or invoked — follows the same five-step
contract. No skill bypasses any step. No skill adds new steps.

```mermaid
sequenceDiagram
    autonumber
    participant A as AI Agent
    participant R as ISkillRegistry
    participant G as IMutationGuard
    participant Z as IAuthorizationGate
    participant T as ISkillTelemetry
    participant X as Skill Body (existing API)
    participant L as ISkillAuditLog

    A->>R: InvokeAsync(skillId, input, context)
    R->>R: 1. Resolve descriptor (from generated manifest)
    R->>R: 2. Validate input against InputSchema (JSON Schema 2020-12)
    R->>G: 3. Evaluate(descriptor, context)
    G-->>R: MutationDecision (Allow / RequireConfirmation / Reject / Refuse)
    alt Reject or Refuse
        R-->>A: SkillExecutionResult(Rejected, reason)
    end
    R->>Z: 4. Authorize(principal, requiredCapabilities)
    Z-->>R: granted | denied
    alt Denied
        R-->>A: SkillExecutionResult(AuthorizationDenied)
    end
    R->>T: 5a. Open span "skill.<id> invoke"
    R->>X: 5b. Execute (calls into IEventBus, IOutboxStore, etc.)
    X-->>R: result
    R->>T: 5c. Close span, emit metrics
    R->>L: 5d. Append immutable audit record
    R-->>A: SkillExecutionResult(Ok, output, diagnostics)
```

**Five-step contract**:

| # | Step | Failure mode | Determinism guarantee |
|---|------|---------------|------------------------|
| 1 | **Resolve** | `SkillNotFound` | Static lookup against generated manifest. O(1). |
| 2 | **Validate** | `ValidationFailed` (JSON Schema diagnostics returned verbatim) | Pure function of input + schema. |
| 3 | **Guard** | `Rejected` / `Refused` (with tier + reason) | Deterministic on `(SkillSafetyTier, SkillContext)`. |
| 4 | **Authorize** | `AuthorizationDenied` | Deterministic on `(principal, required capabilities)`. |
| 5 | **Execute** | `ExecutionFailed` (wrapped `Result.Error`) | Calls existing EDA API; same semantics as direct call. |

**Critical rule**: an AI agent invoking a skill **never** touches an
EDA primitive directly. The five-step contract is the **only** path.
This is what gives the system uniform audit, tracing, and safety.

#### 19.1.2 Skill → API → Runtime Behavior Mapping

The mapping is **declarative** (in `SkillDescriptor`) and **enforced**
by the source generator. Every public skill has exactly one row:

| Skill ID | Public API (existing §2/§6) | Runtime behavior | Side effect class |
|---|---|---|---|
| `eda.publish` | `IEventBus.PublishAsync<T>(event, options, ct)` | Validate → enqueue in outbox in ambient UoW | `Publish (eventual)` |
| `eda.publish-batch` | `IEventBus.PublishBatchAsync<T>(events, ...)` | Same, batched | `Publish (eventual)` |
| `eda.declare-event` | `IEdaBuilder.MapEvent<T>(...)` | Register event ↔ topic mapping at composition root | `ConfigChange (process restart)` |
| `eda.register-consumer` | `IEdaBuilder.MapConsumer<T,C>(...)` | Register consumer in DI + middleware pipeline | `ConfigChange (process restart)` |
| `eda.add-transport` | `IEdaBuilder.AddTransport<TBuilder>(...)` | Wire provider package | `ConfigChange (process restart)` |
| `eda.add-outbox` | `IEdaBuilder.AddOutbox<TStore>()` | Wire outbox store | `ConfigChange (process restart)` |
| `eda.add-inbox` | `IEdaBuilder.AddInbox<TStore>()` | Wire inbox store | `ConfigChange (process restart)` |
| `eda.upcast-event` | `IEventUpcaster<T>` registration | Register schema upcaster | `ConfigChange (process restart)` |
| `eda.diagnose-message` | OTEL trace lookup + outbox/inbox state read | Pure read | `Read` |
| `eda.topology.inspect` | Generated `eda-topology.json` read | Pure read | `Read` |
| `eda.events.list` | Generated `eda-events.json` read | Pure read | `Read` |
| `eda.consumers.list` | Generated `eda-events.json` read | Pure read | `Read` |
| `eda.consumer.health` | `HealthCheckService.CheckHealthAsync` | Pure read | `Read` |
| `eda.outbox.depth` | `dsr.eda.outbox.depth` gauge read | Pure read | `Read` |
| `eda.outbox.lease` | `IOutboxStore.LeasePendingAsync` | Read + lease (reversible) | `Write (reversible)` |
| `eda.dlq.list` | DLQ topic read | Pure read | `Read` |
| `eda.dlq.inspect` | Single DLQ message read | Pure read | `Read` |
| `eda.dlq.replay` | Re-publish from DLQ to live topic via `IEventPublisher` | `Publish (irreversible — message will be re-consumed)` |
| `eda.dlq.purge` | Delete DLQ messages | `Delete (irreversible)` |
| `eda.config.update` | `IOptionsMonitor.OnChange` | Live reconfiguration | `ConfigChange (live)` |
| `eda.consumer.pause` | `IConsumerHost.StopAsync(consumer)` | Graceful pause | `ProcessRestart (reversible)` |
| `eda.consumer.resume` | `IConsumerHost.StartAsync(consumer)` | Graceful resume | `ProcessRestart (reversible)` |

**Three core invariants of the mapping**:

1. **One skill ↔ one entry point**. No skill aggregates multiple APIs.
   If a workflow needs three APIs, it is three skills, not one.
2. **Side-effect class is part of the descriptor**. The mutation guard
   (§19.6) reads it; agents see it before invoking.
3. **No reflective dispatch.** The generated manifest holds delegates
   directly; invocation is a static lookup + delegate call.

---

### 19.2 Skill Runtime Registry

#### 19.2.1 Public Contracts

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI;

public interface ISkillRegistry
{
    IReadOnlyCollection<SkillDescriptor> All { get; }

    bool TryFind(string skillId, out SkillDescriptor descriptor);

    SkillDescriptor Get(string skillId);   // throws SkillNotFoundException

    Task<SkillExecutionResult> InvokeAsync(
        string skillId,
        SkillInvocation invocation,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<SkillDescriptor> QueryAsync(
        SkillQuery query,
        CancellationToken cancellationToken = default);
}

public sealed record SkillQuery(
    SkillCategory? Category = null,
    SkillSafetyTier? MaxSafetyTier = null,
    string? PurposeContains = null,
    bool? IsIdempotent = null);

public sealed record SkillDescriptor(
    string SkillId,                                  // "eda.publish"
    SemanticVersion Version,                         // "1.0.0"
    string Purpose,                                  // ≤ 200 chars
    SkillCategory Category,
    SkillSafetyTier SafetyTier,
    JsonDocument InputSchema,                        // JSON Schema 2020-12
    JsonDocument OutputSchema,
    SkillTraceability Traceability,
    ImmutableArray<string> RequiredCapabilities,
    ImmutableArray<SideEffect> SideEffects,
    bool IsIdempotent,
    bool RequiresConfirmation,
    ImmutableArray<string> RelatedSkills,
    ImmutableArray<string> Examples);                // canonical input examples

public sealed record SkillTraceability(
    string AssemblyName,
    string TypeFullName,
    string MemberName,
    string SourceFilePath,                           // repo-relative: "src/.../EventBus.cs"
    int SourceLineNumber,
    string SourceCommitSha);                         // git SHA at build time

public enum SkillCategory
{
    Publish, Consume, Topology, Diagnostics,
    Mutation, Lifecycle, Admin
}

public enum SkillSafetyTier
{
    ReadOnly,                  // No side effects (eda.topology.inspect)
    ReversibleMutation,        // Reversible without data loss (eda.consumer.pause)
    IrreversibleMutation,      // Permanent state change (eda.dlq.purge)
    RestrictedAdmin            // Reserved for human operators (eda.config.global-rotate)
}

public sealed record SideEffect(string Resource, SideEffectKind Kind);
public enum SideEffectKind
{
    Read, Write, Publish, Delete, ConfigChange, ProcessRestart
}

public sealed record SkillInvocation(
    JsonDocument Input,
    SkillContext Context);

public sealed record SkillContext(
    string PrincipalId,           // "agent:claude-code", "user:alice@..."
    string CorrelationId,         // links to OTEL trace
    bool DryRun = false,
    string? ConfirmationToken = null,
    IReadOnlyDictionary<string, string>? Tags = null);

public sealed record SkillExecutionResult(
    SkillExecutionStatus Status,
    JsonDocument? Output,
    SkillExecutionDiagnostics Diagnostics,
    string? RemediationHint,
    ImmutableArray<RemediationProposal> SuggestedNextSkills);

public enum SkillExecutionStatus
{
    Ok,
    ValidationFailed,
    AuthorizationDenied,
    Rejected,                  // mutation guard rejected
    Refused,                   // wire-contract / cardinal rule
    ConfirmationRequired,
    ExecutionFailed,
    SkillNotFound
}

public sealed record SkillExecutionDiagnostics(
    string TraceId,
    string SpanId,
    long ElapsedMicroseconds,
    ImmutableArray<string> ValidationErrors,
    string? AuditRecordId);
```

#### 19.2.2 Reflection-Free Discovery via Source Generator

Skills are declared with a single attribute on the **declaring method
of the existing API** (no parallel implementations). The
`Dsr.Architecture.Infrastructure.EDA.AI.SourceGenerators` analyzer
extracts them at build time.

```csharp
// IN: src/Dsr.Architecture.Infrastructure.EDA/Bus/EventBus.cs

internal sealed class EventBus : IEventBus
{
    [Skill(
        Id = "eda.publish",
        Category = SkillCategory.Publish,
        SafetyTier = SkillSafetyTier.ReversibleMutation,
        Purpose = "Publish a single integration event via the outbox.",
        IsIdempotent = true,
        RelatedSkills = new[] { "eda.publish-batch", "eda.diagnose-message" })]
    public Task<Result> PublishAsync<TEvent>(
        TEvent @event,
        PublishOptions? options = null,
        CancellationToken cancellationToken = default)
        where TEvent : IIntegrationEvent
    { ... }
}
```

The generator emits, at build time:

```csharp
// OUT: GeneratedSkillManifest.g.cs (compile-time, in the AI package)
// DO NOT EDIT — regenerated on every build.
internal static class GeneratedSkillManifest
{
    public static readonly ImmutableArray<SkillDescriptor> Skills = ImmutableArray.Create(
        new SkillDescriptor(
            SkillId: "eda.publish",
            Version: SemanticVersion.Parse("1.0.0"),
            Purpose: "Publish a single integration event via the outbox.",
            Category: SkillCategory.Publish,
            SafetyTier: SkillSafetyTier.ReversibleMutation,
            InputSchema: JsonDocument.Parse(EmbeddedSchemas.EdaPublish_Input),
            OutputSchema: JsonDocument.Parse(EmbeddedSchemas.EdaPublish_Output),
            Traceability: new SkillTraceability(
                AssemblyName: "Dsr.Architecture.Infrastructure.EDA",
                TypeFullName: "Dsr.Architecture.Infrastructure.EDA.Bus.EventBus",
                MemberName: "PublishAsync",
                SourceFilePath: "src/Dsr.Architecture.Infrastructure.EDA/Bus/EventBus.cs",
                SourceLineNumber: 42,
                SourceCommitSha: ThisAssembly.GitCommitSha),
            RequiredCapabilities: ImmutableArray.Create("eda:publish"),
            SideEffects: ImmutableArray.Create(new SideEffect("outbox", SideEffectKind.Write)),
            IsIdempotent: true,
            RequiresConfirmation: false,
            RelatedSkills: ImmutableArray.Create("eda.publish-batch", "eda.diagnose-message"),
            Examples: ImmutableArray.Create(EmbeddedExamples.EdaPublish_Canonical)),

        // ... all other skills
    );

    public static readonly ImmutableDictionary<string, SkillDelegate> Dispatch =
        ImmutableDictionary.CreateRange(new[]
        {
            KeyValuePair.Create<string, SkillDelegate>(
                "eda.publish",
                static (sp, input, ct) =>
                {
                    var bus = sp.GetRequiredService<IEventBus>();
                    var typed = SkillInputBinder.Bind<EdaPublishInput>(input);
                    return EdaPublishAdapter.InvokeAsync(bus, typed, ct);
                }),
            // ...
        });
}
```

**Properties of the generated manifest**:

| Property | Guarantee |
|---|---|
| Static dispatch | `O(1)` lookup; no `MakeGenericMethod`, no `Activator.CreateInstance` |
| Embedded JSON schemas | Generated from method signatures + records → stable hash |
| Stable order | Skills sorted lexicographically by `SkillId` |
| Build-time validation | Generator fails build if `[Skill]` violates §11.5 anti-ambiguity rules |
| Source traceability | `SourceFilePath` and `SourceLineNumber` from Roslyn syntax tree |
| Git pinning | `ThisAssembly.GitCommitSha` injected via MSBuild target |

**Default registry**: `GeneratedSkillRegistry` is registered by
`AddEdaAiOperability(this IServiceCollection)`. It accepts the
generated manifest as its only constructor argument. Reflection is
forbidden by an analyzer rule
(`RS0002: SkillRegistry must not use System.Reflection`).

#### 19.2.3 Registration / Discovery / Invocation Flows

| Flow | Mechanism | Output |
|---|---|---|
| **Register** | `[Skill]` attribute on existing API method | Compile-time manifest entry |
| **Discover (catalog)** | `ISkillRegistry.All` or `QueryAsync` | List of `SkillDescriptor` |
| **Discover (single)** | `TryFind(skillId, out d)` | Single descriptor + schemas |
| **Discover (semantic)** | `QueryAsync(SkillQuery { PurposeContains = "publish", MaxSafetyTier = ReversibleMutation })` | Filtered list |
| **Invoke** | `InvokeAsync(skillId, invocation, ct)` | `SkillExecutionResult` |
| **Dry-run** | `InvokeAsync` with `Context.DryRun = true` | Validation + guard only; no execution |
| **Replay** | `InvokeAsync` with `Context.CorrelationId = <prior>` | Idempotent re-execution if `IsIdempotent = true` |

---

### 19.3 MCP / Tooling Integration

#### 19.3.1 MCP Server Package

**Package**: `Dsr.Architecture.Infrastructure.EDA.AI.Mcp`.
**Transports**: stdio (CLI-attached AI agents) and Streamable HTTP
(remote agents, multi-tenant). Both are first-class.

**Mapping** (one-to-one with MCP protocol):

| MCP method | Skill registry call | Notes |
|---|---|---|
| `initialize` | server capabilities advertise | Returns supported tools, prompts, roots |
| `tools/list` | `ISkillRegistry.All` projected | Filtered by principal capabilities |
| `tools/call` | `ISkillRegistry.InvokeAsync` | Maps `arguments` → `SkillInvocation.Input` |
| `prompts/list` | Built-in prompt templates (see §19.7) | Lifecycle flow templates |
| `resources/list` | Generated artefacts (`eda-skills.yaml`, `eda-events.json`, `eda-topology.json`) | Read-only |
| `resources/read` | Read-through of those artefacts | UTF-8 |

#### 19.3.2 Tool Schema (Generated, JSON Schema 2020-12)

The MCP tool list is **derived** from `ISkillRegistry.All` — it is
not hand-maintained. Example output for `tools/list`:

```json
{
  "tools": [
    {
      "name": "eda.publish",
      "description": "Publish a single integration event via the outbox.",
      "inputSchema": {
        "$schema": "https://json-schema.org/draft/2020-12/schema",
        "type": "object",
        "required": ["bus", "messageType", "payload"],
        "properties": {
          "bus": {
            "type": "string",
            "description": "Logical bus name (default: 'default')",
            "default": "default"
          },
          "messageType": {
            "type": "string",
            "description": "URN identifying the event type",
            "pattern": "^urn:[a-z0-9-]+(:[a-z0-9-]+)+$",
            "examples": ["urn:dsr:orders:order-placed"]
          },
          "schemaVersion": {
            "type": "integer",
            "minimum": 1,
            "default": 1
          },
          "payload": {
            "type": "object",
            "description": "Event payload (validated against registered schema for messageType)"
          },
          "options": {
            "$ref": "#/$defs/PublishOptions"
          }
        },
        "$defs": {
          "PublishOptions": {
            "type": "object",
            "properties": {
              "topic": { "type": "string" },
              "partitionKey": { "type": "string" },
              "scheduledAtUtc": { "type": "string", "format": "date-time" },
              "timeToLive": { "type": "string", "format": "duration" },
              "idempotencyKey": { "type": "string" }
            }
          }
        }
      },
      "annotations": {
        "title": "Publish event",
        "readOnlyHint": false,
        "destructiveHint": false,
        "idempotentHint": true,
        "openWorldHint": true
      },
      "_dsr": {
        "skillId": "eda.publish",
        "version": "1.0.0",
        "category": "Publish",
        "safetyTier": "ReversibleMutation",
        "requiresConfirmation": false,
        "sideEffects": [{ "resource": "outbox", "kind": "Write" }],
        "traceability": {
          "file": "src/Dsr.Architecture.Infrastructure.EDA/Bus/EventBus.cs",
          "line": 42,
          "type": "Dsr.Architecture.Infrastructure.EDA.Bus.EventBus",
          "member": "PublishAsync",
          "commit": "<git-sha>"
        }
      }
    }
  ]
}
```

The `_dsr` extension carries DSR-specific metadata that MCP-aware
agents (e.g. Claude Code) can use for tier-aware decisions. The
existing MCP fields (`readOnlyHint`, `destructiveHint`,
`idempotentHint`, `openWorldHint`) are **derived** from
`SkillSafetyTier` + `IsIdempotent`:

| `SafetyTier` | `readOnlyHint` | `destructiveHint` | `idempotentHint` |
|---|---|---|---|
| `ReadOnly` | `true` | `false` | `true` |
| `ReversibleMutation` | `false` | `false` | from descriptor |
| `IrreversibleMutation` | `false` | `true` | from descriptor |
| `RestrictedAdmin` | `false` | `true` | from descriptor |

#### 19.3.3 Canonical Tool Schemas (Wire Contract)

These four are **stable contracts** subject to ApiCompat (§17). Field
renames are major bumps.

**`eda.publish` — input**:

```json
{
  "type": "object",
  "required": ["bus", "messageType", "payload"],
  "properties": {
    "bus": { "type": "string" },
    "messageType": { "type": "string", "pattern": "^urn:[a-z0-9-]+(:[a-z0-9-]+)+$" },
    "schemaVersion": { "type": "integer", "minimum": 1, "default": 1 },
    "payload": { "type": "object" },
    "options": { "$ref": "#/$defs/PublishOptions" }
  }
}
```

**`eda.register-consumer` — input**:

```json
{
  "type": "object",
  "required": ["bus", "eventType", "consumerType"],
  "properties": {
    "bus": { "type": "string" },
    "eventType": { "type": "string", "description": "Assembly-qualified CLR type" },
    "consumerType": { "type": "string" },
    "concurrency": { "type": "integer", "minimum": 1, "default": 1 },
    "consumerGroup": { "type": "string" },
    "requiresOrdering": { "type": "boolean", "default": false }
  }
}
```

**`eda.topology.inspect` — output**:

```json
{
  "type": "object",
  "properties": {
    "buses": {
      "type": "array",
      "items": {
        "type": "object",
        "properties": {
          "name": { "type": "string" },
          "transport": { "type": "string", "enum": ["kafka", "rabbitmq", "azureservicebus", "inmemory"] },
          "events": { "type": "array", "items": { "$ref": "#/$defs/EventEntry" } },
          "consumers": { "type": "array", "items": { "$ref": "#/$defs/ConsumerEntry" } },
          "outboxStore": { "type": "string" },
          "inboxStore": { "type": "string" }
        }
      }
    }
  }
}
```

**`eda.dlq.replay` — input**:

```json
{
  "type": "object",
  "required": ["bus", "topic"],
  "properties": {
    "bus": { "type": "string" },
    "topic": { "type": "string" },
    "messageId": { "type": "string", "format": "uuid", "description": "Single message; mutually exclusive with selector" },
    "selector": {
      "type": "object",
      "properties": {
        "messageType": { "type": "string" },
        "since": { "type": "string", "format": "date-time" },
        "until": { "type": "string", "format": "date-time" },
        "maxCount": { "type": "integer", "minimum": 1, "maximum": 10000 }
      }
    },
    "targetTopic": { "type": "string", "description": "Optional override; defaults to original topic" },
    "confirmationToken": {
      "type": "string",
      "description": "Required for IrreversibleMutation tier; produced by prior dry-run"
    }
  }
}
```

#### 19.3.4 MCP Authentication & Audit

| Concern | Mechanism |
|---|---|
| Agent identity | OAuth 2.0 client credentials → `principalId = "agent:<client_id>"` |
| Capability claims | OAuth scopes → `RequiredCapabilities` check |
| Per-call audit | `ISkillAuditLog.AppendAsync(record)` — immutable, append-only |
| Correlation | MCP `request.id` → `SkillContext.CorrelationId` → OTEL trace |
| Rate limiting | Per-principal token bucket; 429 on overflow |

---

### 19.4 AI Control Plane

The Control Plane is a **single registry, three skins**. The CLI, the
HTTP API, and the MCP server are *adapters* over `ISkillRegistry`.
Adding a feature means adding a skill — not adding three endpoints.

```mermaid
graph LR
    CLI[CLI: dotnet eda] --> A[Adapter Layer]
    HTTP[HTTP: /api/eda] --> A
    MCP[MCP: tools/call] --> A
    A --> R[ISkillRegistry]
    R --> G[IMutationGuard]
    R --> T[ISkillTelemetry]
    R --> L[ISkillAuditLog]
    R --> SK[Skill bodies = existing EDA APIs]
```

#### 19.4.1 CLI Surface

**Package**: `Dsr.Architecture.Infrastructure.EDA.AI.Cli` (a
`dotnet eda` global tool).

**Convention**: `dotnet eda <skillId> [--key=value ...]`.
Skill IDs are the **same** strings as in the registry. There is no
CLI-specific naming.

| Command | Skill | Notes |
|---|---|---|
| `dotnet eda eda.topology.inspect --bus orders --output json` | `eda.topology.inspect` | Returns `eda-topology.json` projection |
| `dotnet eda eda.events.list --bus orders` | `eda.events.list` | Lists events on a bus |
| `dotnet eda eda.consumer.health --bus orders` | `eda.consumer.health` | Health snapshot |
| `dotnet eda eda.outbox.depth --bus orders` | `eda.outbox.depth` | Current outbox depth |
| `dotnet eda eda.publish --bus orders --message-type urn:... --payload @payload.json` | `eda.publish` | Publishes from file |
| `dotnet eda eda.dlq.list --bus orders --topic dsr.orders.order-placed.dlq` | `eda.dlq.list` | DLQ listing |
| `dotnet eda eda.dlq.inspect --message-id <guid>` | `eda.dlq.inspect` | Single DLQ message |
| `dotnet eda eda.dlq.replay --message-id <guid> --dry-run` | `eda.dlq.replay` | Dry run validates only |
| `dotnet eda eda.dlq.replay --message-id <guid> --confirm <token>` | `eda.dlq.replay` | Real replay |
| `dotnet eda eda.consumer.pause --consumer SendOrderConfirmation` | `eda.consumer.pause` | Reversible |
| `dotnet eda eda.consumer.resume --consumer SendOrderConfirmation` | `eda.consumer.resume` | Reversible |
| `dotnet eda eda.config.update --key Eda:orders:Outbox:BatchSize --value 200 --confirm <token>` | `eda.config.update` | Live reconfig |
| `dotnet eda --list` | `ISkillRegistry.All` | Lists every skill on this binary |
| `dotnet eda --describe eda.publish` | `ISkillRegistry.Get` | Schemas + traceability |

**Output convention**: structured JSON to stdout, human summary to
stderr. AI agents pipe stdout. Humans read stderr. `--output table`
toggles for humans.

**Confirmation tokens**: produced by dry-run, valid for 60 s, single
use, signed by `IConfirmationTokenSigner`. An AI agent that wants to
execute an `IrreversibleMutation` skill MUST first invoke with
`--dry-run`, capture the token, then re-invoke with `--confirm`.

#### 19.4.2 HTTP API Surface

**Package**: `Dsr.Architecture.Infrastructure.EDA.AI.Http`. Hostable
in any ASP.NET Core app via `app.MapEdaAiOperability()`.

| Method | Path | Skill registry call |
|---|---|---|
| `GET` | `/api/eda/skills` | `ISkillRegistry.All` (or `QueryAsync` from query string) |
| `GET` | `/api/eda/skills/{skillId}` | `ISkillRegistry.Get` |
| `POST` | `/api/eda/skills/{skillId}:dryRun` | `InvokeAsync` with `DryRun = true` |
| `POST` | `/api/eda/skills/{skillId}:invoke` | `InvokeAsync` with body as `SkillInvocation` |
| `GET` | `/api/eda/audit?since=...` | `ISkillAuditLog.QueryAsync` |
| `GET` | `/api/eda/anomalies` | `IAnomalyDetector` snapshot |
| `GET` | `/api/eda/proposals` | Active `RemediationProposal` queue |

**OpenAPI**: generated from `ISkillRegistry.All` at startup;
`/api/eda/openapi.json` always reflects the current binary's skills.

#### 19.4.3 Unified Audit Log

Every invocation through any of the three adapters writes one record:

```csharp
public sealed record SkillAuditRecord(
    string AuditRecordId,                  // ULID
    DateTime InvokedAtUtc,
    string SkillId,
    SemanticVersion SkillVersion,
    string PrincipalId,
    string Adapter,                        // "cli" | "http" | "mcp"
    string CorrelationId,
    string TraceId,
    JsonDocument InputHash,                // SHA-256 hex of input
    SkillExecutionStatus Status,
    long ElapsedMicroseconds,
    string? ConfirmationTokenId,           // if applicable
    string? AuthorizationDecisionId);
```

**Storage**: append-only. Default sink:
`IAuditLogSink.Default = OpenTelemetryAuditLogSink` (emits as OTEL
log records). Optional sinks: `EfAuditLogSink`, `MongoAuditLogSink`,
`KafkaAuditLogSink`. Every PR that touches `ISkillRegistry` MUST
demonstrate that the audit record is emitted (verified by
`AI.Operability.Tests.AuditCoverageTests`).

---

### 19.5 AI Feedback Loop (Self-Healing System)

The feedback loop is **observation → signal → proposal → execution
→ verification**. It is the bridge from §4 (observability) to §19
(operability).

```mermaid
graph LR
    OTEL[OTEL Spans/Meters/Logs §4] --> DET[IAnomalyDetector]
    DET -->|AnomalySignal| ADV[IRemediationAdvisor]
    ADV -->|RemediationProposal| Q[Proposal Queue]
    Q --> AGENT[AI Agent]
    Q --> HUMAN[Human Operator]
    AGENT -->|low-tier| REG[ISkillRegistry.InvokeAsync]
    HUMAN -->|high-tier| REG
    REG --> EFFECT[Live system]
    EFFECT --> OTEL
```

#### 19.5.1 Anomaly Detection

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Feedback;

public interface IAnomalyDetector
{
    IAsyncEnumerable<AnomalySignal> StreamAsync(CancellationToken ct);
    Task<IReadOnlyList<AnomalySignal>> SnapshotAsync(CancellationToken ct);
}

public sealed record AnomalySignal(
    string SignalId,                       // stable hash of (kind, subject, window)
    AnomalyKind Kind,
    AnomalySeverity Severity,
    string Subject,                        // topic / consumer / bus
    DateTime DetectedAtUtc,
    DateTime WindowStartUtc,
    DateTime WindowEndUtc,
    JsonDocument MetricSnapshot,
    string Summary,                        // ≤ 200 chars
    string? RelatedTraceId,
    ImmutableArray<string> RelatedMessageIds);

public enum AnomalyKind
{
    DlqSpike,                  // dsr.eda.deadletters rate > 3σ above 7-day baseline
    RetryStorm,                // dsr.eda.retries / dsr.eda.consumed > 0.5
    ConsumerLag,               // dsr.eda.consumer.lag p95 > SLO threshold
    OutboxBacklog,             // dsr.eda.outbox.depth > threshold AND not draining
    SchemaMismatch,            // poison classifier: unknown schema version
    PublisherDown,             // dsr.eda.published rate = 0 for > 5 min in business hours
    ConfigDrift,               // running config != source config
    ProviderUnhealthy,         // health check 'eda.broker.<name>' failing
    HandlerLatencySpike        // dsr.eda.handle.duration p95 > 3σ
}

public enum AnomalySeverity { Informational, Warning, Critical }
```

**Default detectors** (all opt-in, registered via DI):

| Detector | Signal | Source |
|---|---|---|
| `DlqRateDetector` | `DlqSpike` | `dsr.eda.deadletters` counter |
| `RetryRatioDetector` | `RetryStorm` | `dsr.eda.retries` / `dsr.eda.consumed` |
| `ConsumerLagDetector` | `ConsumerLag` | `dsr.eda.consumer.lag` histogram |
| `OutboxDepthDetector` | `OutboxBacklog` | `dsr.eda.outbox.depth` gauge |
| `PoisonClassifierDetector` | `SchemaMismatch` | `IPoisonClassifier` audit stream |
| `HealthCheckDetector` | `ProviderUnhealthy` | `HealthCheckService` |
| `LatencyP95Detector` | `HandlerLatencySpike` | `dsr.eda.handle.duration` |

#### 19.5.2 Remediation Advice

```csharp
public interface IRemediationAdvisor
{
    Task<IReadOnlyList<RemediationProposal>> ProposeAsync(
        AnomalySignal signal,
        CancellationToken ct);
}

public sealed record RemediationProposal(
    string ProposalId,
    string SignalId,
    string Title,                          // ≤ 80 chars, action-oriented
    string Rationale,                      // why this fixes it
    string ExpectedOutcome,                // what success looks like
    string SkillId,                        // what to invoke
    JsonDocument PrefilledInput,           // ready to execute
    SkillSafetyTier SafetyTier,            // for routing decision
    Confidence Confidence,                 // Low | Medium | High
    string? RollbackSkillId,               // how to undo
    JsonDocument? RollbackInput,
    TimeSpan ProposedExpiry);              // proposal valid until

public enum Confidence { Low, Medium, High }
```

**Anomaly → action mappings (canonical, ship in v1)**:

| Anomaly | Proposal | Skill | Safety |
|---|---|---|---|
| `DlqSpike` (single message type) | "Inspect a representative DLQ message" | `eda.dlq.inspect` | `ReadOnly` |
| `DlqSpike` (poison schema) | "Register upcaster vN→vN+1" | `eda.upcast-event` (code mutation flow §19.7-F3) | `ReversibleMutation` (T1) |
| `RetryStorm` | "Increase backoff base from N to 2N" | `eda.config.update` | `ReversibleMutation` (T2) |
| `RetryStorm` (poison-loop) | "Pause consumer; route to DLQ" | `eda.consumer.pause` | `ReversibleMutation` (T1) |
| `ConsumerLag` | "Increase consumer concurrency from N to N+ceil(N×0.5)" | `eda.config.update` | `ReversibleMutation` (T2) |
| `OutboxBacklog` (dispatcher down) | "Restart outbox dispatcher" | `eda.consumer.resume` (dispatcher is hostedservice) | `ReversibleMutation` (T1) |
| `OutboxBacklog` (broker down) | "Verify broker health; do nothing else" | `eda.consumer.health` | `ReadOnly` |
| `SchemaMismatch` | "Inspect the offending message; confirm schema diff" | `eda.dlq.inspect` | `ReadOnly` |
| `PublisherDown` | "Check broker health + publisher health" | `eda.consumer.health` | `ReadOnly` |
| `ConfigDrift` | "Show diff; require human ACK" | (alert only — no auto-action) | `RestrictedAdmin` |
| `ProviderUnhealthy` | "Trigger broker reconnect" | `eda.consumer.resume` | `ReversibleMutation` (T1) |
| `HandlerLatencySpike` | "Profile handler; no action" | (alert only — no auto-action) | `ReadOnly` |

#### 19.5.3 Routing: Autonomous vs Escalated

The routing rule is **strict** and matches the mutation guard tiers:

```
SafetyTier = ReadOnly                  → AI executes autonomously, ALWAYS
SafetyTier = ReversibleMutation, T1    → AI executes autonomously WITH audit
SafetyTier = ReversibleMutation, T2    → AI proposes; human ACKs in queue
SafetyTier = IrreversibleMutation      → AI proposes; human ACKs in queue
SafetyTier = RestrictedAdmin           → AI alerts only; cannot propose
```

The proposal queue (`/api/eda/proposals`) is the single inbox. Human
operators see and ACK. AI agents poll for low-tier proposals they may
self-execute. **No proposal is ever auto-applied for tiers > T1.**

#### 19.5.4 Verification Loop

After every autonomous AI execution, the loop **re-checks**:

```mermaid
sequenceDiagram
    autonumber
    participant DET as Detector
    participant ADV as Advisor
    participant AI as AI Agent
    participant REG as ISkillRegistry
    participant SYS as Live system

    DET->>ADV: AnomalySignal A
    ADV-->>AI: RemediationProposal P (tier=T1, safety=ReversibleMutation)
    AI->>REG: InvokeAsync(P.SkillId, P.PrefilledInput)
    REG->>SYS: execute
    SYS-->>REG: result
    REG-->>AI: SkillExecutionResult(Ok)
    Note over AI,DET: Wait at least one observation window (default 5 min)
    DET->>AI: re-check signal A
    alt resolved
        AI->>REG: InvokeAsync("eda.audit.note", { signalId: A.id, status: "resolved" })
    else unresolved
        AI->>REG: InvokeAsync(P.RollbackSkillId, P.RollbackInput)
        AI->>REG: InvokeAsync("eda.audit.note", { signalId: A.id, status: "rolled-back" })
        Note over AI: Escalate to human; do NOT retry the same proposal
    end
```

**Cardinal rule of the feedback loop**: an AI agent never applies the
*same* failed proposal twice. After rollback, the proposal expires
and the signal is escalated.

---

### 19.6 Safe Mutation Boundaries

The mutation guard is the **enforcement seam** between the AI and the
framework's Cardinal Rules (CLAUDE.md §C). It maps every skill
invocation to a CLAUDE.md decision tier and applies the matching
verdict.

#### 19.6.1 Mutation Guard Contract

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Safety;

public interface IMutationGuard
{
    MutationDecision Evaluate(
        SkillDescriptor skill,
        SkillInvocation invocation,
        SkillContext context);
}

public sealed record MutationDecision(
    MutationVerdict Verdict,
    DecisionTier Tier,                     // CLAUDE.md §B mapping
    string Reason,
    string? RequiredCapability,
    bool RequiresConfirmationToken,
    ImmutableArray<string> RequiredApprovers);

public enum MutationVerdict
{
    Allow,                     // execute now
    RequireConfirmation,       // execute after dry-run + token
    Reject,                    // mutation guard says no (e.g. T3 attempt without human)
    Refuse                     // cardinal rule violation; never executable by AI
}

public enum DecisionTier { T0, T1, T2, T3, T4 }
```

#### 19.6.2 What AI **CAN** Modify (Allow / RequireConfirmation)

| Domain | Tier | Verdict | Rationale |
|---|---|---|---|
| Add new event type in `*.Contracts` package | T1 | Allow | Additive, reversible via revert |
| Register new consumer (`MapConsumer`) | T1 | Allow | Additive, reversible |
| Register new upcaster | T1 | Allow | Additive |
| Pause / resume a consumer | T1 | Allow | Reversible |
| Replay a single DLQ message | T1 | Allow with audit | Reversible (re-DLQ if fail) |
| Change `RetryPolicyOptions.MaxAttempts` (within ±50%) | T2 | RequireConfirmation | Production-impacting |
| Change `OutboxDispatcherOptions.BatchSize` (within ±100%) | T2 | RequireConfirmation | Production-impacting |
| Bulk DLQ replay (≤ 1000 messages) | T2 | RequireConfirmation | Volume-impacting |
| Increase consumer concurrency | T2 | RequireConfirmation | Resource-impacting |

#### 19.6.3 What AI **CANNOT** Modify (Reject / Refuse)

| Domain | Tier | Verdict | Rationale |
|---|---|---|---|
| Public API in `EDA.Abstractions` (any change) | T3 | Refuse | Wire protocol — Cardinal Rule 3 |
| `EnvelopeHeaders` field rename / removal | T3 | Refuse | Wire protocol |
| `IIntegrationEvent` member additions | T3 | Refuse | Wire protocol |
| `MessageType` URN change of an existing event | T3 | Refuse | Treated as new event; old continues |
| Provider-package types in `EDA.Abstractions` | T4 | Refuse | Cardinal Rule 2 |
| Reverse dependency (Application/Domain → EDA) | T4 | Refuse | Cardinal Rule 1 |
| Removing an `[Obsolete]` symbol before its removal version | T3 | Refuse | Deprecation pipeline |
| `[Obsolete]` without `DEPRECATIONS.md` entry | T3 | Refuse | CLAUDE.md §C.5 |
| Bulk DLQ purge (> 1000 messages) | T3 | Reject | Data loss potential |
| Disabling `ExceptionHandlingMiddleware` | T3 | Refuse | §3.3 mandatory middleware |
| Disabling OTEL emission | T3 | Refuse | §4.5 enforced-by-design |
| Cross-tenant operations (multi-tenant deployments) | T4 | Refuse | Tenant isolation invariant |
| Schema downgrade (V2 → V1) of an existing event | T3 | Reject | Lossy by definition |

#### 19.6.4 Enforcement Mechanisms

**Layer 1 — Compile time** (Roslyn analyzers in `EDA.AI.Analyzers`):

| Analyzer | Rule |
|---|---|
| `EDAAI001` | `[Skill]` may not be applied to `internal` static methods (ambiguous traceability) |
| `EDAAI002` | `[Skill]` `SafetyTier = ReadOnly` may not return `Task<Result>` from a method that touches `IUnitOfWork` |
| `EDAAI003` | `[Skill]` `SafetyTier = IrreversibleMutation` requires `RequiresConfirmation = true` |
| `EDAAI004` | A skill marked `IsIdempotent = true` must have an `IdempotencyKey` parameter or derive one deterministically |
| `EDAAI005` | New types in `EDA.Abstractions` are only allowed if their `[Skill]` annotation declares `SafetyTier = ReadOnly` |

**Layer 2 — Build time** (source generator + governance skills):

- `governance/abstraction-leakage-detector` (CLAUDE.md §J) runs on every PR
- `governance/dependency-direction-enforcer` runs on every PR
- `api-contract/public-surface-diff` blocks unannounced wire-contract changes

**Layer 3 — Runtime** (`IMutationGuard.Evaluate`):

- Every skill invocation passes through `Evaluate` before execution
- Refusals are logged and audited even when no execution occurs
- Confirmation tokens are signed, single-use, and time-boxed (60 s)

**Layer 4 — Post-execution** (`IPostMutationVerifier`):

- After any `ConfigChange` skill, verify the change against the
  expected diff
- If the realised diff differs from the proposed diff, automatic
  rollback and human escalation

---

### 19.7 AI-Assisted Development Lifecycle

Each lifecycle flow is a **deterministic sequence of skill
invocations** with named verification gates. Flows are MCP `prompts/list`
templates; an AI agent can invoke a flow by name and follow the steps.

#### 19.7.1 Flow F1 — AI Adds a New Event

**Precondition**: contract repo writable; CI green.

| # | Action | Skill | Tier | Verification |
|---|---|---|---|---|
| 1 | Resolve target bus and event metadata | `eda.topology.inspect` | T0 | Bus exists; `messageType` URN free |
| 2 | Generate event record file | (code-mutation skill: `eda.codegen.event`) | T1 | File compiles in `*.Contracts` |
| 3 | Register event in composition root | `eda.declare-event` | T1 | DI contains mapping |
| 4 | Re-run source generators | (build action) | T0 | `eda-events.json` updated |
| 5 | Run conformance subset | (test action: `eda.test.conformance --suite EventDeclaration`) | T0 | All green |
| 6 | Write commit with skill tag | (git skill) | T0 | Commit message contains `[skill:eda.codegen.event]` |
| 7 | Open PR with auto-summary | (git skill) | T0 | PR body lists invoked skills |

**Rollback**: revert the single commit. Source generator regenerates
manifests; no manual cleanup.

#### 19.7.2 Flow F2 — AI Fixes a Failing Consumer

**Precondition**: `IAnomalyDetector` produced an `AnomalySignal`.

| # | Action | Skill | Tier | Verification |
|---|---|---|---|---|
| 1 | Receive signal | `IAnomalyDetector` stream | n/a | Signal severity ≥ Warning |
| 2 | Inspect representative message | `eda.dlq.inspect` | T0 | Returns envelope + headers |
| 3 | Diagnose | `eda.diagnose-message` | T0 | Returns `DiagnosisReport` (cause + suggested skill) |
| 4 | If `cause = SchemaMismatch` → propose upcaster | `IRemediationAdvisor.ProposeAsync` | n/a | `RemediationProposal` |
| 5 | Generate upcaster file | `eda.codegen.upcaster` | T1 | File compiles |
| 6 | Register upcaster | `eda.upcast-event` | T1 | Registered in DI |
| 7 | Replay the original message (single) | `eda.dlq.replay --message-id <id> --dry-run` then `--confirm` | T1 | Replay succeeded |
| 8 | Re-check anomaly after observation window | `IAnomalyDetector.SnapshotAsync` | T0 | DLQ rate returned to baseline |
| 9 | If unresolved within 2 windows → roll back | `eda.dlq.replay` rollback chain + revert commit | T1 | Restore prior state |
| 10 | Write audit note | `eda.audit.note` | T0 | Audit log entry |

**Rollback**: each step has a paired rollback. The flow halts and
rolls back on the first failed verification.

#### 19.7.3 Flow F3 — AI Migrates a Schema (additive then breaking)

**Stage A — Additive (autonomous, T1)**:

| # | Action | Skill | Tier |
|---|---|---|---|
| 1 | Add nullable field to existing record | `eda.codegen.event-evolve --kind additive` | T1 |
| 2 | Bump `SchemaVersion` (minor) | (same skill) | T1 |
| 3 | Run conformance + LlmSafety tests | `eda.test.run` | T0 |
| 4 | Commit with deprecation note (none required) | (git skill) | T0 |

**Stage B — Breaking V1 → V2 (proposal, T2)**:

| # | Action | Skill | Tier |
|---|---|---|---|
| 1 | Generate `EventNameV2` record | `eda.codegen.event` | T1 |
| 2 | Generate `IEventUpcaster<EventNameV1>` impl | `eda.codegen.upcaster` | T1 |
| 3 | Configure dual-publish | `eda.config.dual-publish-enable --from V1 --to V2` | T2 (requires confirmation) |
| 4 | Add `DEPRECATIONS.md` entry | `eda.deprecation.add` | T1 |
| 5 | Monitor `dsr.eda.deprecated.published{message_type=V1}` for ≥ 1 minor + zero rate | `IAnomalyDetector` (custom signal) | n/a |
| 6 | Propose V1 removal | `IRemediationAdvisor.ProposeAsync` | T3 → human ACK |
| 7 | Human ACKs; AI executes removal | `eda.codegen.event-remove` | T3 (gated by ACK) |

**Rollback**: each stage is its own revertable commit. Stage B step 7
cannot be auto-rolled-back (it's the removal); human ACK gates it.

#### 19.7.4 Flow F4 — AI Replays from DLQ

| # | Action | Skill | Tier |
|---|---|---|---|
| 1 | List DLQ contents for topic | `eda.dlq.list --topic <T>` | T0 |
| 2 | Inspect candidates (loop) | `eda.dlq.inspect --message-id <id>` | T0 |
| 3 | Dry-run replay (single or selector) | `eda.dlq.replay --dry-run` | T0 |
| 4 | Capture confirmation token | (response field) | n/a |
| 5 | Execute replay | `eda.dlq.replay --confirm <token>` | T1 (single) / T2 (≤1000) / T3-Reject (>1000) |
| 6 | Verify success | `eda.consumer.health` + `eda.dlq.list` | T0 |

#### 19.7.5 Flow F5 — AI Tunes a Retry Policy

| # | Action | Skill | Tier |
|---|---|---|---|
| 1 | Detect `RetryStorm` | `IAnomalyDetector` | n/a |
| 2 | Analyze retry distribution | `eda.diagnose-message` (multi) | T0 |
| 3 | Propose `BaseDelaySeconds` 2 → 4 | `IRemediationAdvisor.ProposeAsync` | T2 |
| 4 | Human ACKs proposal | (proposal queue UI / API) | T2 |
| 5 | Execute config update | `eda.config.update` | T2 (with token) |
| 6 | Observe for 1 hour | `IAnomalyDetector.SnapshotAsync` | T0 |
| 7 | If retry ratio improved → finalize; else → auto-rollback | `eda.config.update` (rollback) | T2 |
| 8 | Write audit note | `eda.audit.note` | T0 |

#### 19.7.6 Flow Determinism Properties

For every flow F:

| Property | Mechanism |
|---|---|
| **Replayable** | All steps are skill invocations; flow runner records each step's input + output |
| **Verifiable** | Every step has a verification predicate; flow halts on failure |
| **Rollbackable** | Every mutation step declares its rollback skill |
| **Auditable** | Each step writes a `SkillAuditRecord` linked by `CorrelationId` |
| **Resumable** | Flow runner persists state between steps; can resume after process restart |
| **Idempotent** | Re-running a completed flow is a no-op (verification gates short-circuit) |

---

### 19.8 Skill-to-Code Traceability

The promise: from a `SkillDescriptor` alone, an AI agent can locate
the **exact file**, **exact type**, **exact method**, and **exact line**
that backs the skill — and modify it precisely without exploring the
codebase.

#### 19.8.1 Traceability Record

`SkillTraceability` (defined in §19.2) carries:

| Field | Source | Stability |
|---|---|---|
| `AssemblyName` | Generator from `Compilation.Assembly.Name` | Stable per package |
| `TypeFullName` | Generator from `INamedTypeSymbol.ToDisplayString()` | Tracks rename via `[Skill]` retention |
| `MemberName` | Generator from `IMethodSymbol.Name` | Same |
| `SourceFilePath` | Generator from `Location.SourceTree.FilePath`, normalised to repo-relative | Updated per build |
| `SourceLineNumber` | Generator from `Location.GetLineSpan().StartLinePosition.Line + 1` | Updated per build |
| `SourceCommitSha` | MSBuild `ThisAssembly.GitCommitSha` (via SourceLink) | Pinned per build |

**Rename safety**: if a method renames or moves, the `[Skill]`
attribute moves with it. The `SkillId` is stable; the
`Traceability` updates. Consumers should always join on `SkillId`.

#### 19.8.2 Skill Index Artefact

The build emits **`skill-index.json`** alongside the binary (and
publishes it as a NuGet content file in `EDA.AI`):

```json
{
  "$schema": "https://dsr-architecture.dev/schemas/skill-index/v1.json",
  "generatedAtUtc": "2026-04-16T12:34:56Z",
  "commitSha": "9ab37c2...",
  "skills": [
    {
      "skillId": "eda.publish",
      "version": "1.0.0",
      "category": "Publish",
      "safetyTier": "ReversibleMutation",
      "trace": {
        "assembly": "Dsr.Architecture.Infrastructure.EDA",
        "type": "Dsr.Architecture.Infrastructure.EDA.Bus.EventBus",
        "member": "PublishAsync",
        "file": "src/Dsr.Architecture.Infrastructure.EDA/Bus/EventBus.cs",
        "line": 42,
        "commit": "9ab37c2..."
      },
      "schemas": {
        "input": "schemas/eda.publish.input.v1.json",
        "output": "schemas/eda.publish.output.v1.json"
      },
      "examples": [ "examples/eda.publish.canonical.json" ]
    }
  ]
}
```

#### 19.8.3 Path Resolver API

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Tracing;

public interface IPathResolver
{
    /// <summary>Resolves the skill's source location to an absolute path on this host.</summary>
    SkillLocation Resolve(SkillDescriptor skill);

    /// <summary>Builds a clickable file URI (file://...) with line anchor.</summary>
    Uri ToFileUri(SkillDescriptor skill);

    /// <summary>Builds a remote source URL (e.g. GitHub blob with line anchor).</summary>
    Uri? ToRemoteUri(SkillDescriptor skill, string? sourceHostBaseUrl = null);
}

public sealed record SkillLocation(
    string AbsoluteFilePath,
    int LineNumber,
    string TypeFullName,
    string MemberName);
```

**Concrete usage by an AI agent**:

```
1. agent.tool("eda.skills/list") → returns skill list
2. agent picks "eda.publish"
3. agent.tool("eda.skills/describe", { skillId: "eda.publish" })
   → returns SkillDescriptor including Traceability
4. agent.tool("filesystem/read",
        { path: "src/Dsr.Architecture.Infrastructure.EDA/Bus/EventBus.cs",
          line: 42, context: 30 })
5. agent reads the exact method implementation
6. agent edits it (subject to §19.6 mutation guard for the file's package tier)
```

No grep. No exploration. Direct navigation.

#### 19.8.4 Reverse Lookup

Two reverse-lookup APIs make code-anchored navigation work both ways:

```csharp
public interface ISkillIndex
{
    SkillDescriptor? FindByLocation(string filePath, int lineNumber);
    IReadOnlyList<SkillDescriptor> FindByType(string typeFullName);
    IReadOnlyList<SkillDescriptor> FindByMember(string typeFullName, string memberName);
}
```

**Use case**: an AI agent reading `EventBus.cs:42` wants to know what
skill this method is. `ISkillIndex.FindByLocation("...EventBus.cs", 42)`
returns the descriptor.

#### 19.8.5 Test Enforcement

`EDA.AI.Operability.Tests.TraceabilityTests` asserts:

| Test | Assertion |
|---|---|
| `EverySkillHasResolvableTraceability` | `IPathResolver.Resolve(d).AbsoluteFilePath` exists |
| `EverySkillTraceabilityMatchesAttribute` | The file at `(File, Line)` contains the matching `[Skill(Id = ...)]` |
| `NoOrphanedSkillIds` | Every skill in `eda-skills.yaml` has a manifest entry |
| `NoOrphanedManifestEntries` | Every manifest entry appears in `eda-skills.yaml` |
| `EveryPublicApiHasSkillOrIsExempt` | Every public method on `IEventBus`/`IEdaBuilder`/`IEventConsumer<T>` either has a `[Skill]` or appears in `SkillExemptions.cs` with reason |

These run on every PR. Failures block merge.

---

### 19.9 Conformance Extensions (extends §17)

The following items are added to the §17 conformance checklist for any
PR that touches `EDA.AI.*`:

#### Skill Surface
- [ ] Every new public skill has a `[Skill]` attribute
- [ ] `SkillId` is unique and matches the canonical naming pattern
      `eda.<category>.<verb>` or `eda.<verb>`
- [ ] `Purpose` is ≤ 200 characters
- [ ] `InputSchema` and `OutputSchema` validate against JSON Schema 2020-12
- [ ] `Examples` ≥ 1 canonical example per skill
- [ ] `RelatedSkills` lists at least one navigation hint where applicable

#### Safety
- [ ] `SafetyTier` set per §19.6.2 / §19.6.3 mapping
- [ ] `RequiresConfirmation = true` if `SafetyTier ≥ IrreversibleMutation`
- [ ] `RequiredCapabilities` is a non-empty closed set
- [ ] No skill in `EDA.Abstractions` is `SafetyTier > ReadOnly`
- [ ] Mutation guard rule added or updated in `MutationGuardRules.cs`
- [ ] Wire-contract changes are gated by `MutationVerdict.Refuse`

#### Traceability
- [ ] `skill-index.json` regenerated and committed (CI verifies hash)
- [ ] `IPathResolver.Resolve` returns a valid path on the build agent
- [ ] Roslyn analyser `EDAAI001..005` passes
- [ ] `TraceabilityTests` green

#### Control Plane Coverage
- [ ] CLI verb wired (or N/A, justified)
- [ ] HTTP endpoint wired (or N/A, justified)
- [ ] MCP `tools/list` reflects the new skill (auto via registry; verify with `mcp.diff` test)
- [ ] OpenAPI regeneration verified

#### Feedback Loop
- [ ] If skill is auto-targeted by an `IRemediationAdvisor`, advisor
      mapping updated and test added in
      `RemediationAdvisorTests`
- [ ] Rollback skill declared (if applicable)

#### Observability
- [ ] Skill emits a span via `EdaActivitySource` (auto-wrapped by registry)
- [ ] Skill emits an audit record via `ISkillAuditLog`
- [ ] Anomaly detector for any new failure mode added or justified

#### LLM Safety
- [ ] `EDA.LlmSafety.Tests.SkillManifestCoverageTest` passes
- [ ] No skill name differs by ≤ 1 character from another skill
- [ ] No two skills share the same purpose phrase
- [ ] `eda-skills.yaml` regenerated and matches manifest hash

---

### 19.10 Defining Promise of the AI Operability Layer

The §18 promise was readability. The §19 promise is **operability**:

> **An AI agent equipped only with `ISkillRegistry`, `IMutationGuard`,
> `IAnomalyDetector`, and the published `skill-index.json` should be
> able to publish, consume, diagnose, repair, evolve, and migrate every
> integration event in the system — with no human in the loop for T0/T1
> work, with deterministic human escalation for T2+ work, with full
> audit trail at every tier, and with no possibility of a Cardinal Rule
> breach.**
>
> Anything that makes that promise harder is — by construction — the
> wrong change.

The framework is no longer just *understandable* by AI. It is now
*operable* by AI. AI is a first-class operator: same registry, same
audit, same safety gates as any human operator, but with deterministic,
machine-readable, programmatic affordances at every step.

---

## 20. Autonomous System Safety & Evolution Layer (NEW — CRITICAL)

> **Purpose.** §19 made the framework AI-Operable: agents can act.
> §20 makes the framework **autonomously safe, multi-agent resilient,
> and evolution-proof**: agents can act *concurrently*, *over time*,
> *under uncertainty*, *with bounded resources*, and *with full
> explainability* — without producing semantic drift, conflicting
> states, runaway costs, or contract decay.
>
> **Build-on, not redesign.** §20 layers on §19. It does not modify
> any §19 contract. It adds five new gates that every skill invocation
> traverses:
>
> 1. **Temporal precondition** (§20.1) — is the snapshot still valid?
> 2. **Multi-agent lock** (§20.2) — am I the sole owner of the resource?
> 3. **Semantic invariant** (§20.3) — does this preserve system intent?
> 4. **Cost budget** (§20.4) — do I have the resources to do this?
> 5. **Decision provenance** (§20.5) — is this action explainable?
>
> §20.6 closes the loop with skill-level versioning, deprecation, and
> compatibility — ensuring §20.1–§20.5 themselves remain stable as the
> framework evolves.

### 20.0 Layer Topology and Integration

```mermaid
graph TB
    subgraph S19["§19 AI Operability Core"]
        REG[ISkillRegistry]
        GUARD[IMutationGuard]
        AUDIT[ISkillAuditLog]
    end

    subgraph S20["§20 Autonomy Safety Core (NEW)"]
        SNAP[ISnapshotProvider §20.1]
        PRE[IPreconditionValidator §20.1]
        LOCK[ISkillLockManager §20.2]
        CONF[IConflictDetector §20.2]
        SEM[ISemanticInvariantEngine §20.3]
        COST[ISkillCostEstimator §20.4]
        BUDG[IBudgetEnforcer §20.4]
        PROV[IDecisionProvenanceStore §20.5]
        EVO[ISkillVersionResolver §20.6]
    end

    REG -->|invoke pre-execution| SNAP
    REG --> PRE
    REG --> LOCK
    REG --> SEM
    REG --> COST
    REG --> BUDG
    REG --> EVO
    REG -->|post-execution| PROV
    PROV --> AUDIT
    GUARD --> SEM
    CONF --> LOCK
```

**Where §20 hooks into the §19.1 five-step contract**: §20 inserts
**three** new sub-steps inside step 5 (Execute), preserving the §19
contract shape:

```
Step 1. Resolve                                 (§19.1, unchanged)
Step 2. Validate input                          (§19.1, unchanged)
Step 3. Mutation guard                          (§19.1 / §19.6, unchanged)
Step 4. Authorize                               (§19.1, unchanged)
Step 5. Execute:
   5.0  Snapshot + precondition validate       (§20.1, NEW)
   5.1  Acquire lease + idempotency check      (§20.2, NEW)
   5.2  Semantic invariant check               (§20.3, NEW)
   5.3  Cost estimate + budget enforcement     (§20.4, NEW)
   5.4  [original §19 execution]               (unchanged)
   5.5  Append decision record                 (§20.5, NEW)
   5.6  Release lease                          (§20.2, NEW)
   5.7  [original §19 audit append]            (unchanged)
```

A failure at any of 5.0–5.3 produces a `SkillExecutionResult` with a
new status (defined in §20.1.4) and **does not execute the body**.
This preserves §19's "five-step contract" promise: §20 widens what
"validate" and "execute" mean, but never bypasses them.

---

### 20.1 Temporal Consistency Model

#### 20.1.1 The Stale-Snapshot Problem

Between an AI's decision (T₀) and its execution (T₁), the system can
change underneath it: another agent published, a config rolled out,
the DLQ drained, a schema evolved. Acting on a T₀ view at T₁ produces
**phantom mutations** — actions that "made sense" against state that
no longer exists.

§20.1 closes this gap with **explicit, version-stamped snapshots** and
**precondition validation** at execute time. This is optimistic
concurrency for the entire control plane.

#### 20.1.2 State Versioning

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Temporal;

public sealed record StateVersion(
    long ConfigGeneration,         // monotonic; bumped on every IOptionsMonitor change
    long TopologyGeneration,       // bumped on event/consumer/upcaster registration change
    long DeploymentGeneration,     // package version composite hash
    DateTime ObservedAtUtc,
    string CompositeHash);         // SHA-256 of the four numbers above + observed metric window

public interface IStateVersionProvider
{
    StateVersion Current { get; }
    IObservable<StateVersion> Stream { get; }    // emits on every bump
    Task<StateVersion> AwaitGenerationAsync(StateGenerationKind kind, long minimum, CancellationToken ct);
}

public enum StateGenerationKind { Config, Topology, Deployment }
```

**Generation bump triggers**:

| Generation | Bumped on |
|---|---|
| `ConfigGeneration` | `IOptionsMonitor<*>.OnChange` for any `EdaOptions`-rooted type |
| `TopologyGeneration` | `IEdaBuilder.MapEvent` / `MapConsumer` / `Map*` invocation, or `eda.codegen.*` skill execution |
| `DeploymentGeneration` | Process start with new assembly version composite |

#### 20.1.3 Decision Snapshots

```csharp
public interface ISnapshotProvider
{
    Task<DecisionSnapshot> CaptureAsync(
        SnapshotScope scope,
        CancellationToken ct);

    Task<DecisionSnapshot?> GetAsync(string snapshotId, CancellationToken ct);
}

public sealed record SnapshotScope(
    ImmutableArray<string> Buses,
    ImmutableArray<string> Topics,
    ImmutableArray<string> Consumers,
    bool IncludeMetrics,
    TimeSpan? MetricsWindow);

public sealed record DecisionSnapshot(
    string SnapshotId,                       // ULID
    StateVersion Version,
    DateTime CapturedAtUtc,
    DateTime ValidUntilUtc,                  // typically Captured + 5 min
    JsonDocument Topology,                   // projection of eda-topology.json
    JsonDocument Configuration,              // bound EdaOptions snapshot
    JsonDocument Metrics,                    // metric window snapshot (counters + gauges)
    JsonDocument? OutboxState,               // depth, oldest, lag — if scope includes
    JsonDocument? DlqState);                 // per-topic counts — if scope includes
```

**Snapshot lifecycle**:

- Captured at decision time (e.g. when an `IRemediationAdvisor` builds
  a `RemediationProposal`).
- Carried in `SkillContext.Tags["snapshotId"]`.
- Validated at execute time against current state (§20.1.4).
- TTL is enforced; stale snapshots are rejected before execution.

#### 20.1.4 Precondition Validation

```csharp
public interface IPreconditionValidator
{
    PreconditionResult Validate(
        SkillDescriptor skill,
        SkillInvocation invocation,
        DecisionSnapshot snapshot,
        StateVersion currentVersion);
}

public sealed record PreconditionResult(
    bool Satisfied,
    StateDriftKind DriftKind,
    string? DriftDetail,
    StateVersion ObservedVersion,
    StateVersion CurrentVersion,
    DriftRemediation Remediation);

public enum StateDriftKind
{
    None,
    SnapshotExpired,                  // snapshot.ValidUntilUtc < now
    ConfigChanged,                    // ConfigGeneration moved
    TopologyChanged,                  // TopologyGeneration moved
    DeploymentChanged,                // process restarted with new bits
    TargetMessagesDrained,            // DLQ replay target gone
    TargetMessagesAlreadyProcessed,   // inbox already saw them
    SchemaEvolved,                    // SchemaVersion moved past snapshot
    BrokerChanged,                    // provider cluster identity changed
    RaceWithConcurrentAgent           // detected via fencing (§20.2)
}

public sealed record DriftRemediation(
    DriftRemediationKind Kind,
    string? RecaptureSkillId,         // skill to call to refresh snapshot
    string? RetryHint);

public enum DriftRemediationKind
{
    Recapture,                        // re-snapshot + re-attempt
    PartialExecute,                   // skip drifted items, proceed with rest
    AbortAndEscalate,                 // human review
    NoOp                              // outcome already achieved
}
```

**Result coupling**: a failed precondition produces a
`SkillExecutionResult` with **new status added to §19.2.1**:

```csharp
public enum SkillExecutionStatus
{
    // ... existing values from §19.2.1 ...
    PreconditionFailed,               // NEW (§20.1)
    LeaseUnavailable,                 // NEW (§20.2)
    ConflictDetected,                 // NEW (§20.2)
    InvariantViolated,                // NEW (§20.3)
    BudgetExceeded                    // NEW (§20.4)
}
```

These extend the §19.2.1 enum without renaming or removing existing
values; ApiCompat treats this as a minor addition.

#### 20.1.5 Skill Annotation: Required Preconditions

Skills declare which generations they depend on:

```csharp
[Skill(Id = "eda.dlq.replay", ...)]
[RequiresPrecondition(StateGenerationKind.Topology)]
[RequiresPrecondition(StateGenerationKind.Config)]
public Task<Result<ReplayReport>> ReplayAsync(...) { ... }
```

The source generator extracts these and the registry enforces them
automatically. No skill body code changes.

#### 20.1.6 Worked Example — DLQ Replay with Stale State

| T | Event | State |
|---|---|---|
| T₀ = 10:00:00 | `IRemediationAdvisor` snapshots: DLQ contains `{m1, m2, m3}` for topic `dsr.orders.order-placed`. Snapshot `S1` captured. `TopologyGen=42, ConfigGen=17`. ValidUntil=10:05. | DLQ = {m1, m2, m3} |
| T₁ = 10:00:05 | Advisor builds `RemediationProposal` referencing `snapshotId=S1`, target messages `[m1, m2, m3]`. | DLQ = {m1, m2, m3} |
| T₂ = 10:00:30 | Different agent invokes `eda.dlq.replay --message-id m2`. Succeeds. | DLQ = {m1, m3} |
| T₃ = 10:00:35 | Our agent invokes `eda.dlq.replay --message-ids m1,m2,m3` with `Context.Tags["snapshotId"] = S1`. | DLQ = {m1, m3} |
| T₃.1 | Registry step 5.0 → `IPreconditionValidator.Validate`. Compares `S1.Version` against current. `TopologyGen=42` ✓, `ConfigGen=17` ✓. Then domain-specific check: enumerate target IDs; `m2 not present`. | drift detected |
| T₃.2 | Returns `PreconditionResult { DriftKind = TargetMessagesDrained, Remediation = PartialExecute }`. | — |
| T₃.3 | Registry policy: `eda.dlq.replay` declares `OnDrift = PartialExecute`. Skip `m2`, proceed with `m1, m3`. Output reports `{ replayed: [m1, m3], skipped_drifted: [m2] }`. | DLQ = {} |
| T₃.4 | `DecisionRecord` (§20.5) records the drift, the partial execution, and the link back to `S1`. | — |

**Key property**: no message was double-replayed; no operator was
surprised; the action was explainable from the audit trail. Without
§20.1, the second agent would have re-replayed `m2`, causing
duplicate downstream effects in the (rare) window where a consumer
isn't yet idempotent.

---

### 20.2 Multi-Agent Coordination Model

#### 20.2.1 Lock & Lease Contracts

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Coordination;

public interface ISkillLockManager
{
    Task<LeaseAcquisition> AcquireAsync(
        SkillLockSpec spec,
        TimeSpan leaseDuration,
        TimeSpan acquireTimeout,
        CancellationToken ct);

    Task<LeaseAcquisition> RenewAsync(
        SkillLease lease,
        TimeSpan extension,
        CancellationToken ct);

    Task ReleaseAsync(SkillLease lease, CancellationToken ct);

    Task<IReadOnlyList<SkillLease>> ListActiveAsync(
        string? resourceFilter,
        CancellationToken ct);

    Task<bool> TryStealAsync(
        SkillLease expiredLease,
        string newOwnerPrincipalId,
        long expectedFencingToken,
        CancellationToken ct);
}

public sealed record SkillLockSpec(
    string Resource,                  // "topic:dsr.orders.order-placed.dlq"
    LockMode Mode,                    // Exclusive | Shared
    LockPriority Priority,            // Background | Normal | Operator
    string? OwnerHint,
    ImmutableArray<string> AlsoLocks); // co-locked resources

public enum LockMode { Exclusive, Shared }
public enum LockPriority { Background, Normal, Operator }

public sealed record SkillLease(
    string LeaseId,                   // ULID
    string Resource,
    LockMode Mode,
    string OwnerPrincipalId,
    DateTime AcquiredAtUtc,
    DateTime ExpiresAtUtc,
    long FencingToken);               // monotonic; backend-assigned

public sealed record LeaseAcquisition(
    LeaseAcquisitionStatus Status,
    SkillLease? Lease,
    SkillLease? Holder,               // present if denied
    TimeSpan? RetryAfter);

public enum LeaseAcquisitionStatus
{
    Acquired,
    Denied_HeldByOther,
    Denied_PriorityInsufficient,
    Denied_BudgetExceeded,
    TimedOut
}
```

#### 20.2.2 Resource Naming and Granularity

Resources are URN strings; the lock manager treats them opaquely.
Canonical hierarchy:

```
bus:<busName>                                  # whole-bus exclusive (very coarse)
bus:<busName>:topic:<topicName>                # per-topic
bus:<busName>:consumer:<consumerName>          # per-consumer
bus:<busName>:topic:<topicName>:dlq            # per-DLQ
bus:<busName>:outbox                           # outbox dispatcher restart
config:<configKey>                             # specific config knob
schema:<messageType>:<version>                 # schema evolution
deployment:<package>                           # release-window operations
```

**Locking rule by skill** (declared via `[RequiresLock(...)]` attribute,
extracted at build time):

| Skill | Default lock |
|---|---|
| `eda.publish` | none (publish is concurrent-safe by design) |
| `eda.dlq.replay` (single) | `bus:X:topic:Y:dlq` Shared |
| `eda.dlq.replay` (selector / bulk) | `bus:X:topic:Y:dlq` Exclusive |
| `eda.dlq.purge` | `bus:X:topic:Y:dlq` Exclusive |
| `eda.config.update` | `config:<key>` Exclusive |
| `eda.consumer.pause` / `resume` | `bus:X:consumer:Y` Exclusive |
| `eda.codegen.event` / `upcaster` | `deployment:<contracts-package>` Exclusive |
| `eda.declare-event` / `register-consumer` | `bus:X` Exclusive (topology change) |
| `eda.config.dual-publish-enable` | `schema:<messageType>:*` Exclusive |

#### 20.2.3 Fencing — Preventing Zombie Writes

Every `SkillLease` carries a monotonic `FencingToken`. Every mutation
operation that the skill body performs against backend state passes
the token. Backends (outbox store, config store, lock store) reject
writes whose token is < the highest seen.

```csharp
public interface IFenceableStore
{
    Task<Result> WriteAsync(
        WriteRequest request,
        long fencingToken,
        CancellationToken ct);
}
```

**Effect**: a paused agent that wakes after its lease expired and
attempts a write is rejected at the storage layer, even if it never
re-checks the lock. This is the canonical Chubby/etcd pattern — not a
new invention, but explicitly woven into the EDA AI plane.

#### 20.2.4 Idempotency Keys

Every mutation skill invocation has an **implicit, deterministic
idempotency key**:

```
IdempotencyKey = SHA-256(
    skillId + "|" +
    canonicalize(input) + "|" +
    correlationId + "|" +
    snapshotId)
```

The registry checks an `ISkillIdempotencyStore` before executing. A
re-invocation with the same key returns the cached result. This makes
**every skill safe to retry** at the transport layer (CLI re-runs,
HTTP retries, MCP reconnects).

```csharp
public interface ISkillIdempotencyStore
{
    Task<SkillExecutionResult?> GetAsync(string idempotencyKey, CancellationToken ct);
    Task SaveAsync(string idempotencyKey, SkillExecutionResult result, TimeSpan ttl, CancellationToken ct);
}
```

#### 20.2.5 Conflict Detection

```csharp
public interface IConflictDetector
{
    ConflictReport Detect(
        SkillDescriptor proposed,
        SkillInvocation proposedInvocation,
        IReadOnlyList<SkillLease> activeLeases,
        IReadOnlyList<RemediationProposal> queuedProposals);
}

public sealed record ConflictReport(
    bool HasConflict,
    ConflictKind Kind,
    ImmutableArray<string> ConflictingPrincipals,
    ImmutableArray<string> SharedResources,
    ConflictResolution Resolution);

public enum ConflictKind
{
    None,
    ResourceContention,           // active exclusive lease blocks
    OrderingViolation,            // two writes in different orders to same key
    PolicyOverride,               // two queued proposals for the same config knob
    SemanticConflict,             // both legal individually, illegal together (§20.3)
    PriorityInversion             // background skill blocking operator skill
}

public sealed record ConflictResolution(
    ConflictResolutionStrategy Strategy,
    string Rationale,
    TimeSpan? RetryAfter,
    string? EscalateTo);

public enum ConflictResolutionStrategy
{
    Wait,                         // queue behind holder
    Preempt,                      // higher-priority steals (with audit)
    Reject,                       // refuse this attempt
    Negotiate,                    // route to human for choice
    Merge                         // combine the two proposals (advisor-defined)
}
```

#### 20.2.6 Concurrent Scenarios

**Scenario A — Two agents replay the same DLQ message**:

| T | Agent X | Agent Y | Outcome |
|---|---|---|---|
| 0 | Acquires `bus:orders:topic:T:dlq` Exclusive (Lease L1, fence=100) | — | X holds |
| 1 | — | Tries to acquire same; denied → `Denied_HeldByOther` with `RetryAfter=2s` | Y waits |
| 2 | Replays m1, fence=100; outbox writes accepted | — | m1 replayed |
| 3 | Releases L1 | Acquires (Lease L2, fence=101) | Y holds |
| 4 | — | Recaptures snapshot via §20.1, sees m1 already drained, returns `NoOp` (DriftRemediation) | no double-replay |

**Scenario B — Operator preempts a background agent**:

| T | Agent X (background) | Operator Y (Operator priority) | Outcome |
|---|---|---|---|
| 0 | Acquires `config:Eda:orders:Outbox:BatchSize` (Lease L1, fence=200) | — | X holds |
| 1 | Performs config rollout, mid-flight | Wants same lock with `Operator` priority | preemption check |
| 2 | — | `IConflictDetector` returns `Preempt`; X's lease invalidated | Y wins |
| 3 | X attempts continued write with fence=200; rejected by `IFenceableStore` (current fence=201) | Y proceeds, fence=201 | safety preserved |
| 4 | X's `SkillExecutionResult = ExecutionFailed { reason = LeasePreempted }`; auto-rollback per §19.5.4 | Y completes | no corrupted state |

**Scenario C — Two proposals for the same config knob**:

| T | Advisor A | Advisor B | Outcome |
|---|---|---|---|
| 0 | Proposes `BatchSize: 100 → 200` | Proposes `BatchSize: 100 → 50` | both queued |
| 1 | — | — | `IConflictDetector.Detect` → `PolicyOverride` |
| 2 | — | — | Resolution: `Negotiate` — both proposals tagged `conflictGroupId`; queued for human ACK as a *single* decision |
| 3 | Operator picks B | — | A is auto-rejected with `Status = ConflictDetected`, `Reason = "Superseded by proposal P-B"` |

---

### 20.3 Semantic Guard System

#### 20.3.1 Why a Third Validation Layer

The framework already has:

- **JSON Schema** (§19.2) — *syntactic* validation. Is the input well-formed?
- **Mutation Guard** (§19.6) — *tier-based* validation. Is the agent allowed?

§20.3 adds a third layer: **semantic** validation. *Even if the input
is well-formed and the agent is allowed, does this action preserve
the system's stated invariants?*

#### 20.3.2 SystemIntent and Invariant Engine

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Semantic;

public sealed record SystemIntent(
    string IntentId,                    // "eda.invariants.event-ordering"
    string Subject,                     // pattern: "topic:dsr.orders.*"
    EnforcementLevel Level,
    string Rationale,                   // why this invariant exists
    JsonDocument Constraint,            // declarative spec (CEL or JSONPath)
    InvariantScope Scope);

public enum EnforcementLevel
{
    Advisory,                  // log + signal; no block
    SoftBlock,                 // require justification token to override
    HardBlock                  // refuse, no override
}

public enum InvariantScope { Global, Bus, Topic, Consumer, Schema }

public interface ISemanticInvariantEngine
{
    InvariantResult Evaluate(
        SkillDescriptor skill,
        SkillInvocation invocation,
        DecisionSnapshot snapshot,
        IReadOnlyList<SystemIntent> applicableIntents);

    Task<IReadOnlyList<SystemIntent>> ApplicableForAsync(
        SkillDescriptor skill,
        SkillInvocation invocation,
        CancellationToken ct);
}

public sealed record InvariantResult(
    bool Violated,
    ImmutableArray<InvariantViolation> Violations);

public sealed record InvariantViolation(
    string IntentId,
    EnforcementLevel Level,
    string Reason,
    JsonDocument Evidence,
    string? RemediationHint,
    string? OverrideTokenAcceptable);   // for SoftBlock only
```

#### 20.3.3 Invariant Sources

```csharp
public interface IIntentRegistry
{
    IReadOnlyCollection<SystemIntent> All { get; }
    Task<SystemIntent> RegisterAsync(SystemIntent intent, CancellationToken ct);
    Task DeprecateAsync(string intentId, string reason, CancellationToken ct);
}
```

Intents come from three sources:

| Source | Lifetime | Examples |
|---|---|---|
| **Built-in** | Ship with framework | event-ordering, schema-monotonicity, retry-bounds |
| **Generated** | Compile-time from `[Invariant]` attributes on event/consumer/option types | per-type constraints |
| **Operator-declared** | Runtime, via `eda.invariant.declare` skill (`RestrictedAdmin`) | tenant-specific policies |

#### 20.3.4 Built-In Invariants (ship with v1)

| Intent ID | Level | What it enforces |
|---|---|---|
| `eda.invariants.event-ordering` | HardBlock | A topic with `RequiresOrdering=true` cannot have `ConsumerConcurrency > 1` per partition |
| `eda.invariants.schema-monotonic` | HardBlock | `SchemaVersion` for any `MessageType` must monotonically increase; downgrades refused |
| `eda.invariants.schema-additive-only-on-minor` | SoftBlock | A minor-version bump on an event must be additive (no field removal/rename) |
| `eda.invariants.retry-bounds` | HardBlock | `MaxAttempts ∈ [1, 20]`, `BaseDelay ∈ [1s, 60s]`, `MaxDelay ≤ 1h` |
| `eda.invariants.outbox-cotransactional` | HardBlock | `IOutboxStore` registration must declare ambient-UoW participation |
| `eda.invariants.no-direct-publish-in-prod` | HardBlock | In `Environment=Production`, direct `IEventPublisher` calls outside the dispatcher are refused |
| `eda.invariants.dlq-purge-quorum` | SoftBlock | Bulk DLQ purge requires ≥ 2 distinct human approver tokens |
| `eda.invariants.consumer-concurrency-bounded` | SoftBlock | New `Concurrency` value must be within ±50% of current within a single change |
| `eda.invariants.deprecation-grace` | HardBlock | Cannot remove a `[Obsolete]` symbol before its `RemovalTargetUtc` |
| `eda.invariants.cross-bus-isolation` | HardBlock | A consumer registered on bus X cannot subscribe to topics on bus Y |
| `eda.invariants.tenant-isolation` | HardBlock | Multi-tenant deployments: principal cannot operate on resources outside its tenant |
| `eda.invariants.poison-loop-cap` | HardBlock | A message cannot be replayed from DLQ more than `MaxReplayAttempts` (default 3) |

#### 20.3.5 Worked Examples

**Example A — Schema downgrade refused**:

```
Skill:           eda.declare-event
Input:           { messageType: "urn:dsr:orders:order-placed", schemaVersion: 1 }
Snapshot says:   current schemaVersion for that messageType = 3

Engine evaluates `eda.invariants.schema-monotonic`:
  Violated = true
  Level = HardBlock
  Reason = "Schema downgrade refused: 3 → 1"
  RemediationHint = "Use eda.codegen.event-evolve --kind additive to extend v3"
```

Result: `SkillExecutionStatus.InvariantViolated`. No execution.
No override possible (HardBlock).

**Example B — Bulk DLQ purge requires quorum**:

```
Skill:    eda.dlq.purge
Input:    { topic: "dsr.orders.order-placed.dlq", olderThanUtc: "..." }
Mutation Guard: T3-Reject would normally fire on >1000 messages.

Operator override path:
1. Operator A calls `eda.dlq.purge` with their override token (ack).
2. Engine sees `eda.invariants.dlq-purge-quorum` (SoftBlock) requires 2 acks.
3. Returns Violated with OverrideTokenAcceptable = "quorum:1-of-2".
4. Operator B reviews and adds second token.
5. Re-invocation succeeds.
```

#### 20.3.6 Invariant Lifecycle

| Lifecycle | Mechanism |
|---|---|
| Add new invariant | `eda.invariant.declare` skill (`RestrictedAdmin`); requires human ACK |
| Tighten level (Advisory → SoftBlock) | Same skill; advisor notes pre-existing violations require remediation |
| Loosen level (HardBlock → SoftBlock) | Forbidden by mutation guard; treated as wire-contract change (T3) |
| Deprecate | `eda.invariant.deprecate`; intent stays in registry tagged `Deprecated`, evaluated for telemetry only |

---

### 20.4 Resource & Cost Governance

#### 20.4.1 Cost Model

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Cost;

public sealed record SkillCost(
    CostUnit Unit,
    double EstimatedValue,
    double MaxValue,                    // worst-case bound
    CostConfidence Confidence,
    string Source);                     // "static", "regression-baseline", "live-history"

public enum CostUnit
{
    ComputeMs,                  // CPU time (µs precision)
    BytesIngress,               // network in
    BytesEgress,                // network out
    BrokerOperations,           // produce + consume + commit
    OutboxRows,                 // inserted/updated rows
    DlqOperations,              // reads + writes + deletes against DLQ
    TraceSpans,                 // OTEL span volume
    LogVolume,                  // bytes of log output
    StorageBytes,               // durable storage delta
    DollarsCents                // estimated cloud-cost projection (scaled)
}

public enum CostConfidence { High, Medium, Low }

public interface ISkillCostEstimator
{
    IReadOnlyList<SkillCost> Estimate(
        SkillDescriptor skill,
        SkillInvocation invocation,
        DecisionSnapshot snapshot);

    Task RecordActualAsync(
        string skillId,
        SkillInvocation invocation,
        IReadOnlyList<SkillCost> estimated,
        IReadOnlyList<SkillCost> actual,
        CancellationToken ct);     // feeds the regression model
}
```

**Estimator implementation tiers**:

1. **Static** — declared on the skill via `[CostHint(...)]` attribute.
   Lower bound for unknown skills.
2. **Regression** — built from historical actual costs. Refined per
   release.
3. **Live** — for slow-moving aggregates (DLQ size, outbox depth),
   read at decision time.

#### 20.4.2 Budgets

```csharp
public sealed record CostBudget(
    string BudgetId,                    // "principal:agent:claude-code:hour"
    BudgetScope Scope,
    Period Period,
    IReadOnlyDictionary<CostUnit, double> Limits,
    BudgetEnforcement Enforcement,
    BudgetRollover Rollover);

public sealed record BudgetScope(
    string? PrincipalId,                // null = any
    string? Bus,
    string? SkillIdPrefix);             // e.g. "eda.dlq.*"

public enum Period { Minute, Hour, Day, Week, Month }
public enum BudgetEnforcement { Track, Throttle, Reject }
public enum BudgetRollover { None, NextPeriod_Capped, NextPeriod_Full }

public interface IBudgetEnforcer
{
    Task<BudgetDecision> CheckAsync(
        SkillContext context,
        SkillDescriptor skill,
        IReadOnlyList<SkillCost> estimated,
        CancellationToken ct);

    Task ChargeAsync(
        SkillContext context,
        SkillDescriptor skill,
        IReadOnlyList<SkillCost> actual,
        CancellationToken ct);
}

public sealed record BudgetDecision(
    BudgetVerdict Verdict,
    TimeSpan? RetryAfter,
    IReadOnlyDictionary<CostUnit, BudgetGauge> Gauges,
    string? AlternativeSkillHint);

public enum BudgetVerdict { Allow, Throttle, Reject }

public sealed record BudgetGauge(
    double Limit,
    double Consumed,
    double EstimatedAfter,
    double RemainingAfter);
```

#### 20.4.3 Default Budgets (ship with v1)

| Scope | Period | Compute | BrokerOps | DLQOps | Enforcement |
|---|---|---|---|---|---|
| `principal:agent:*` | Hour | 60_000 ms | 10_000 | 200 | Reject |
| `principal:agent:*` | Day | 1_200_000 ms | 200_000 | 5_000 | Reject |
| `principal:user:*` | Hour | unlimited | unlimited | unlimited | Track |
| `bus:*:topic:*:dlq` | Hour | — | — | 1_000 | Throttle |
| `principal:agent:*:eda.dlq.purge` | Day | — | — | 10_000 | Reject |
| `global:eda.config.update` | Hour | — | — | — | Track + alert above 10/h |

These are defaults; operators tune via configuration.

#### 20.4.4 Throttling Strategies

| Strategy | Applies to | Mechanism |
|---|---|---|
| **Token bucket per principal** | All agent skills | Refill at `Limit / Period` rate; deny when empty |
| **Cost-weighted bucket** | Skills with `CostUnit.DollarsCents` declared | Each invocation deducts proportional weight |
| **Adaptive backoff** | High-cost skills approaching budget | Inject `Task.Delay(jitter)` before execution; agent's perspective: looks like throttling |
| **Alternative-skill hint** | Where defined | Reject heavy skill, suggest lighter (`eda.dlq.replay --selector` → suggest `eda.dlq.replay --message-id` per-id loop) |
| **Quiet-hours rejection** | Operator-policy | Reject mutations during freeze windows |

#### 20.4.5 Rejection Rules (deterministic ordering)

When multiple budgets apply, evaluate in this fixed order; first
`Reject` wins; otherwise the strictest non-reject verdict applies:

```
1. global:* (BudgetEnforcement = Reject)
2. principal:user:*  → almost always Track
3. principal:agent:*
4. principal:agent:*:<skillIdPrefix>
5. bus:* / topic:*
6. resource-specific (e.g. DLQ ops)
```

Result: an AI agent that has burned its hourly DLQ budget cannot work
around it by changing buses; the global rule applies first.

#### 20.4.6 Telemetry

| Instrument | Tags |
|---|---|
| `dsr.eda.skill.cost.estimated` (Histogram, per `CostUnit`) | `skill_id`, `principal`, `bus` |
| `dsr.eda.skill.cost.actual` (Histogram) | same |
| `dsr.eda.skill.cost.estimation_error` (Histogram, ratio) | same — feeds regression model |
| `dsr.eda.budget.consumed` (UpDownCounter) | `budget_id`, `unit` |
| `dsr.eda.budget.rejection` (Counter) | `budget_id`, `skill_id`, `principal` |
| `dsr.eda.budget.throttle.duration` (Histogram) | `budget_id`, `skill_id` |

---

### 20.5 AI Decision Provenance

#### 20.5.1 The Explainability Promise

Every action — autonomous or human-initiated — answers all of:

1. **Who** decided (principal)?
2. **Why** (anomaly, request, scheduled flow)?
3. **What** did they consider (alternatives evaluated)?
4. **Against what state** (snapshot)?
5. **Under what gates** (precondition, lock, invariant, budget)?
6. **What happened** (execution result)?
7. **Linked to what observability** (traces, metrics, signals)?

#### 20.5.2 DecisionRecord Contract

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Provenance;

public sealed record DecisionRecord(
    string DecisionId,                  // ULID
    DateTime DecidedAtUtc,
    string PrincipalId,
    string SkillId,
    SemanticVersion SkillVersion,
    string CorrelationId,
    DecisionTrigger Trigger,
    string SnapshotId,                  // §20.1
    StateVersion ObservedVersion,       // §20.1
    ImmutableArray<ReasoningStep> Reasoning,
    ImmutableArray<AlternativeConsidered> Alternatives,
    string ChosenRationale,
    GateOutcome[] GateOutcomes,         // ordered: precondition, lock, invariant, budget
    string? LeaseId,                    // §20.2
    string? IdempotencyKey,             // §20.2
    SkillExecutionResult? ExecutionResult,
    ImmutableArray<string> RelatedTraceIds,
    ImmutableArray<string> RelatedSignalIds,
    ImmutableArray<string> RelatedDecisionIds,    // builds the decision graph
    string? PolicyVersionHash);         // hash of all applicable §20.3 intents at decision time

public sealed record DecisionTrigger(
    DecisionTriggerKind Kind,
    string? SignalId,                   // if Anomaly
    string? RequestId,                  // if HumanRequest
    string? FlowId,                     // if Lifecycle/ScheduledFlow
    string? ParentDecisionId);          // if cascade

public enum DecisionTriggerKind
{
    Anomaly,
    HumanRequest,
    ScheduledFlow,
    LifecycleStep,
    Cascade,                            // produced by another decision's verification or rollback
    Recovery
}

public sealed record ReasoningStep(
    int StepNumber,
    string Operation,                   // "observe", "compare", "infer", "select", "verify"
    string Subject,
    JsonDocument Evidence,
    string Conclusion);

public sealed record AlternativeConsidered(
    string SkillId,
    JsonDocument Input,
    string RejectionReason);

public sealed record GateOutcome(
    string GateName,                    // "precondition", "lock", "invariant", "budget"
    bool Passed,
    JsonDocument Evidence);
```

#### 20.5.3 Provenance Store

```csharp
public interface IDecisionProvenanceStore
{
    Task AppendAsync(DecisionRecord record, CancellationToken ct);
    Task<DecisionRecord?> GetAsync(string decisionId, CancellationToken ct);
    IAsyncEnumerable<DecisionRecord> QueryAsync(DecisionQuery query, CancellationToken ct);
    Task<DecisionGraph> BuildGraphAsync(string rootDecisionId, GraphOptions options, CancellationToken ct);
    Task<DecisionExplanation> ExplainAsync(string decisionId, ExplanationFormat format, CancellationToken ct);
}

public sealed record DecisionQuery(
    string? PrincipalId = null,
    string? SkillId = null,
    string? CorrelationId = null,
    string? SignalId = null,
    DateTime? Since = null,
    DateTime? Until = null,
    DecisionTriggerKind? Trigger = null);

public sealed record DecisionGraph(
    string RootDecisionId,
    ImmutableArray<DecisionRecord> Nodes,
    ImmutableArray<DecisionEdge> Edges);

public sealed record DecisionEdge(
    string FromDecisionId,
    string ToDecisionId,
    DecisionEdgeKind Kind);

public enum DecisionEdgeKind
{
    Caused,                             // child decision triggered by parent
    Verified,                           // child verified parent's effect
    RolledBack,                         // child reverted parent
    Conflicted,                         // child detected conflict with parent
    Superseded                          // child replaced parent
}

public sealed record DecisionExplanation(
    string DecisionId,
    string HumanReadableNarrative,      // 2-3 paragraph summary
    string MachineSummary,              // structured JSON for AI consumers
    ImmutableArray<Uri> EvidenceLinks); // OTEL trace UI, anomaly UI, file links

public enum ExplanationFormat { Markdown, Json, Html }
```

#### 20.5.4 Provenance ↔ Observability Linkage

| Provenance field | Joins with |
|---|---|
| `RelatedTraceIds` | OTEL traces (§4.1 spans) |
| `RelatedSignalIds` | `IAnomalyDetector` signals (§19.5.1) |
| `LeaseId` | `ISkillLockManager` lease history (§20.2) |
| `SnapshotId` | `ISnapshotProvider` (§20.1.3) |
| `PolicyVersionHash` | `IIntentRegistry` history (§20.3.3) |
| `IdempotencyKey` | `ISkillIdempotencyStore` (§20.2.4) |

This makes any decision **fully reconstructible**: an investigator
can pull the record, replay the snapshot, re-evaluate the invariants
of the day, and see exactly why the AI did what it did.

#### 20.5.5 Default Sinks

| Sink | Purpose | Default? |
|---|---|---|
| `OpenTelemetryProvenanceSink` | Emit as OTEL log records on `dsr.eda.decisions` logger | Yes |
| `EfProvenanceSink` | Persist to RDBMS for query | Opt-in |
| `MongoProvenanceSink` | Persist to Mongo | Opt-in |
| `ImmutableLedgerSink` | Append to immutable WORM store (S3 Object Lock, etc.) for compliance | Opt-in |

#### 20.5.6 Skill: `eda.provenance.explain`

```
dotnet eda eda.provenance.explain --decision-id <id> --format markdown
```

Returns the `DecisionExplanation`. AI agents can recursively explain
their own past decisions. Operators can audit. Compliance can prove.

---

### 20.6 System Evolution Contracts

#### 20.6.1 Skill Versioning

Every `SkillDescriptor` already carries `SemanticVersion` (§19.2.1).
§20.6 makes it operationally enforced.

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Evolution;

public interface ISkillVersionResolver
{
    SkillDescriptor Resolve(
        string skillId,
        SemanticVersion? requiredMinimum,
        SemanticVersion? requiredMaximum,
        string? callerToolingVersion);

    IReadOnlyList<SkillDescriptor> AllVersions(string skillId);

    SkillCompatibilityReport Compare(
        SkillDescriptor older,
        SkillDescriptor newer);
}

public sealed record SkillCompatibilityReport(
    bool IsBackwardCompatible,
    bool IsForwardCompatible,
    ImmutableArray<EvolutionChange> Changes,
    string? ShimAvailable);
```

**Resolution policy** (deterministic):

1. If caller specifies exact version (`eda.publish@1.0.0`) and it
   exists, return it.
2. If caller specifies a range, return the **highest in-range** that is
   not deprecated.
3. If caller specifies no version, return the **highest non-deprecated
   stable** (Major.Minor.Patch with no pre-release tag).
4. If only deprecated versions match, return them with
   `SkillExecutionResult.Diagnostics.Warnings` flagged.

#### 20.6.2 Evolution Changes

```csharp
public sealed record SkillEvolution(
    string SkillId,
    SemanticVersion FromVersion,
    SemanticVersion ToVersion,
    EvolutionKind Kind,
    ImmutableArray<EvolutionChange> Changes,
    DateTime AnnouncedAtUtc,
    DateTime? RemovalTargetUtc,
    string MigrationGuide);

public enum EvolutionKind { Patch, Minor, Major }

public sealed record EvolutionChange(
    ChangeKind Kind,
    string Subject,                     // field name, related skill, etc.
    string Description,
    string? ReplacementPath,            // dot-notation pointer to replacement
    string? AutoMigrationShim);         // ISkillMigrationShim ID

public enum ChangeKind
{
    InputFieldAdded,                    // Patch (if optional) / Minor (if required)
    InputFieldRemoved,                  // Major
    InputFieldRenamed,                  // Major (with shim → Minor)
    InputFieldRequiredness,             // Major if tightened, Minor if loosened
    InputFieldTypeChanged,              // Major
    OutputFieldAdded,                   // Minor
    OutputFieldRemoved,                 // Major
    OutputFieldTypeChanged,             // Major
    SafetyTierTightened,                // Minor (consumer impact: more friction)
    SafetyTierRelaxed,                  // Major (consumer impact: more risk)
    RequiredCapabilityAdded,            // Major (consumer impact: new auth needed)
    SkillRenamed,                       // Major (with alias shim → Minor)
    SkillRemoved,                       // Major
    SkillIntroduced                     // Minor on parent package
}
```

#### 20.6.3 Compatibility Rules (binding)

| Rule | Statement |
|---|---|
| **N–2 stability** | A skill version published in `Major.X` MUST remain callable through `Major.X+2` (two minor versions of grace). |
| **Deprecation pipeline** | Deprecation requires entry in `DEPRECATIONS.md`, `[Obsolete(error: false)]` for ≥ 1 minor, then `error: true` for ≥ 1 minor, then removal. |
| **Wire-contract immutability** | `EnvelopeHeaders`, `IIntegrationEvent`, `MessageType` URN of an existing event: no change permitted (only additive sub-fields under `Extensions`). |
| **Skill-shape immutability within Major** | Within a single `Major.*`, a skill's required input fields cannot grow, output fields cannot shrink, `SafetyTier` cannot relax, `RequiredCapabilities` cannot grow. |
| **Auto-shim default** | If a `SkillRenamed` ships a `AutoMigrationShim`, the old skill ID resolves to the new one transparently for ≥ 2 minors. |
| **Telemetry on deprecated use** | `dsr.eda.skill.deprecated.invoked{skill_id, version, principal}` counter; advisor flags principals approaching removal. |
| **No silent semantic change** | Behavior changes within a single skill version are forbidden; bump version. (Mirrors CLAUDE.md §B / §E.1.) |

#### 20.6.4 Compatibility Shims

```csharp
public interface ISkillMigrationShim
{
    string ShimId;
    string FromSkillId;
    SemanticVersion FromVersion;
    string ToSkillId;
    SemanticVersion ToVersion;

    SkillInvocation Forward(SkillInvocation oldInput);
    SkillExecutionResult Backward(SkillExecutionResult newOutput);
}

public interface IShimRegistry
{
    bool TryGet(string fromSkillId, SemanticVersion fromVersion, out ISkillMigrationShim shim);
    void Register(ISkillMigrationShim shim);
    IReadOnlyList<ISkillMigrationShim> All { get; }
}
```

Shims are **one-way** by default (`Forward`). `Backward` is implemented
only when output schemas are compatible. The registry is consulted by
`ISkillVersionResolver` when callers reference a removed skill version.

#### 20.6.5 Policy Versioning

§20.3 invariants and §20.4 budgets are themselves versioned:

```csharp
public interface IPolicyVersionStore
{
    PolicyVersion Current { get; }
    Task<PolicyVersion> GetAsync(string versionHash, CancellationToken ct);
    IObservable<PolicyVersion> Stream { get; }
}

public sealed record PolicyVersion(
    string Hash,                        // SHA-256 of (intents + budgets + capability map)
    DateTime EffectiveFromUtc,
    string AuthorPrincipalId,
    string Rationale,
    JsonDocument Diff);                 // delta from previous
```

`DecisionRecord.PolicyVersionHash` (§20.5.2) pins each decision to the
exact policy that was in effect. Operators can audit: "Why was this
allowed in March but rejected in May?" → `git diff` between policy
versions.

#### 20.6.6 Generated Evolution Artefacts

| Artefact | Generated by | Purpose |
|---|---|---|
| `skill-evolution.json` | Source generator from `[Skill]` history + `git log` | Full per-skill version history |
| `skill-deprecations.json` | Source generator from `[Obsolete]` annotations | Active deprecations + removal targets |
| `policy-history.json` | `IPolicyVersionStore` snapshot | All policy versions ever effective |
| `compatibility-matrix.json` | Computed at build from `ISkillVersionResolver` | Caller-tooling-version → skill-version map |

These artefacts are part of the published NuGet package and queryable
via the Control Plane.

#### 20.6.7 Evolution Lifecycle Skill

```
eda.evolution.plan
  Inputs:  skillId, targetChange (e.g. "rename input field x to y")
  Output:  EvolutionPlan { newVersion, isBreaking, requiredShim,
                          deprecationWindow, migrationSteps }
  Tier:    ReadOnly (planning only)

eda.evolution.apply
  Inputs:  evolutionPlanId, confirmationToken
  Output:  applied evolution, generated shim ID, deprecation entry
  Tier:    IrreversibleMutation; T3 if breaking, T2 if minor; gated by §20.6.3 rules
```

These skills are **the only sanctioned path** to evolve a skill's
public surface. Bypassing them is rejected by the analyzer
`EDAAI006: Skill surface change requires eda.evolution.apply provenance`.

#### 20.6.8 Long-Horizon Stability Guarantees

| Horizon | Guarantee |
|---|---|
| Within a `Patch` release | Zero behavior change for any caller |
| Within a `Minor` release | All callers of previous Patch versions continue to work; new optional inputs only |
| Within `Major.X` series | Old minor versions remain callable for ≥ 2 minors after deprecation |
| Across `Major` boundary | All deprecated symbols listed in `DEPRECATIONS.md` are removed; migration guide published; auto-shims may bridge selected paths |
| Across **5 years** | The `SkillId` namespace is stable: `eda.publish` will *always* mean "publish a single integration event" — even if its implementation, owner, or signature evolves |

The 5-year guarantee is the operational analogue of CLAUDE.md §C.3
("public surface is a wire protocol"), extended to the skill registry.

---

### 20.7 Conformance Extensions (extends §17 + §19.9)

The §17/§19.9 conformance checklist gains the following items for any
PR touching `EDA.AI.*`:

#### Temporal (§20.1)
- [ ] Every mutation skill declares `[RequiresPrecondition(...)]` for
      the relevant generation kinds (config / topology / deployment)
- [ ] `IPreconditionValidator` returns `PartialExecute` or
      `AbortAndEscalate` — never silently skips
- [ ] DLQ-touching skills assert against current DLQ membership at
      execute time, not just at decision time
- [ ] Worked example in §20.1.6 is covered by an integration test

#### Coordination (§20.2)
- [ ] Every mutation skill declares `[RequiresLock(...)]`
- [ ] Every backend write path goes through an `IFenceableStore`
- [ ] Every skill invocation produces a deterministic `IdempotencyKey`
- [ ] Concurrent-scenario tests (`A`, `B`, `C` from §20.2.6) green

#### Semantic (§20.3)
- [ ] All built-in invariants from §20.3.4 registered at startup
- [ ] `IIntentRegistry.Register` requires `RestrictedAdmin` capability
- [ ] Loosening an invariant level is rejected by mutation guard
- [ ] Test: schema downgrade refused; schema upgrade accepted; bulk
      DLQ purge requires quorum

#### Cost (§20.4)
- [ ] Every skill has either `[CostHint]` or a regression baseline in
      `cost-baselines.json`
- [ ] Default budgets from §20.4.3 registered at startup
- [ ] Budget rejection emits `dsr.eda.budget.rejection` counter
- [ ] Estimation-error metric is monitored; mean error < 25 % per skill

#### Provenance (§20.5)
- [ ] Every skill invocation produces exactly one `DecisionRecord`
- [ ] Decision graph is reconstructible (every edge resolves)
- [ ] `RelatedTraceIds` covers ≥ 1 OTEL trace per decision
- [ ] `eda.provenance.explain` returns non-empty markdown for any
      sample decision

#### Evolution (§20.6)
- [ ] `skill-evolution.json` regenerated and committed
- [ ] Any field removal carries `[Obsolete]` and `DEPRECATIONS.md` entry
- [ ] Compatibility shim added when `ChangeKind = SkillRenamed | InputFieldRenamed`
- [ ] `compatibility-matrix.json` lists at least the two prior minors
- [ ] N–2 stability test asserts callers from 2 minors back still succeed

---

### 20.8 Defining Promise of the Autonomous Safety Layer

§18's promise was readability. §19.10's promise was operability. §20
adds the third and final promise:

> **An AI agent operating this framework — even one of many concurrent
> agents, even months or years after the code it was trained on shipped
> — can never produce a state that is unexplainable, irreversible
> beyond intent, semantically inconsistent, or unbounded in cost.**
>
> Every action is taken against a versioned snapshot, under an
> exclusive lease with a fencing token, after passing temporal,
> semantic, cost, and provenance gates, and is reconstructible from
> immutable decision records linked to immutable observability signals.
>
> Skills evolve under a binding compatibility contract: the meaning of
> `eda.publish` is a 5-year promise, not an implementation detail. The
> framework can refactor, rewrite, or replace the body — but the skill
> remains.
>
> The AI is no longer just a first-class operator. It is a
> **first-class operator that the system can trust at scale, over time,
> with many siblings, under uncertainty, and within budget**.
>
> Anything that makes that promise harder to keep is — by construction
> — the wrong change.

---

## 21. System Stability & Adaptive Control Layer (NEW — CRITICAL)

> **Purpose.** §19 made the framework operable by AI. §20 made AI
> operations safe, multi-agent resilient, and evolution-proof. **§21
> ensures that the system itself remains stable under continuous,
> autonomous, AI-driven change** — even when many feedback loops
> interact, even when remediations themselves cause new anomalies,
> even when no human is available to intervene.
>
> The framework is no longer just a passive substrate that AI agents
> act upon. It is a **closed-loop control system** that:
>
> - **Knows its own operating envelope** (§21.1)
> - **Detects when its own actions amplify the very signals they were
>   meant to dampen** (§21.2)
> - **Throttles itself adaptively** when the envelope tightens (§21.3)
> - **Adjusts continuous parameters with PID-style controllers** rather
>   than discrete proposals (§21.4)
> - **Refuses any action whose stability cannot be proven** (§21.5)
> - **Brakes itself — and rolls back recent changes — when the envelope
>   is breached** (§21.6)
>
> **Build-on, not redesign.** §21 inserts two new gates inside the
> §19.1 / §20.0 contract (stability proof + brake check) and adds one
> new background subsystem (the control loops). It changes nothing
> about §19 or §20 contracts; it only widens what "validate" and
> "guard" mean.

### 21.0 Layer Topology and Integration

```mermaid
graph TB
    subgraph S19["§19 AI Operability Core"]
        REG[ISkillRegistry]
        ADV[IRemediationAdvisor]
        DET19[IAnomalyDetector]
    end

    subgraph S20["§20 Autonomy Safety Core"]
        SNAP[ISnapshotProvider]
        PRE[IPreconditionValidator]
        SEM[ISemanticInvariantEngine]
        BUDG[IBudgetEnforcer]
        PROV[IDecisionProvenanceStore]
        CONF[IConflictDetector]
    end

    subgraph S21["§21 Stability & Adaptive Control (NEW)"]
        ENV[IStabilityEnvelopeRegistry §21.1]
        ZONE[IZoneEvaluator §21.1]
        FBD[IFeedbackLoopDetector §21.2]
        THR[IAdaptiveThrottler §21.3]
        CTRL[IControlLoop &lt;T&gt; §21.4]
        VAL[IStabilityValidationEngine §21.5]
        BRAKE[IEmergencyBrakeController §21.6]
    end

    DET19 --> ENV
    PROV --> FBD
    FBD --> BRAKE
    ZONE --> THR
    ZONE --> VAL
    ZONE --> BRAKE
    ADV --> VAL
    REG -->|step 5.3 stability check| VAL
    REG -->|step 5.0 brake check| BRAKE
    THR --> BUDG
    CTRL --> REG
    BRAKE -->|invalidates| SNAP
    SEM --> ENV
```

**Where §21 hooks into the §19.1 / §20.0 contract**: §21 inserts a
**brake check at step 5.0a** (the very first thing checked, before
even snapshot validation) and a **stability proof at step 5.3a**
(immediately after budget enforcement, immediately before the original
§19 execution body):

```
Step 1.    Resolve                                    (§19, unchanged)
Step 2.    Validate input                             (§19, unchanged)
Step 3.    Mutation guard                             (§19/§19.6, unchanged)
Step 4.    Authorize                                  (§19, unchanged)
Step 5.    Execute:
   5.0a Emergency brake check                         (§21.6, NEW)
   5.0  Snapshot + precondition validate              (§20.1, unchanged)
   5.1  Acquire lease + idempotency check             (§20.2, unchanged)
   5.2  Semantic invariant check                      (§20.3, unchanged)
   5.3  Cost estimate + budget enforcement            (§20.4, unchanged)
   5.3a Stability validation engine                   (§21.5, NEW)
   5.4  [original §19 execution]                      (unchanged)
   5.5  Append decision record                        (§20.5, unchanged)
   5.5a Adaptive throttler observation feedback       (§21.3, NEW)
   5.6  Release lease                                 (§20.2, unchanged)
   5.7  [original §19 audit append]                   (unchanged)
```

**New `SkillExecutionStatus` values added additively** (extending
§19.2.1 / §20.1.4):

```csharp
public enum SkillExecutionStatus
{
    // ... existing values from §19.2.1 + §20.1.4 ...
    StabilityViolationPredicted,   // NEW (§21.5)
    EmergencyBrakeEngaged,         // NEW (§21.6)
    AdaptivelyThrottled            // NEW (§21.3) — distinct from §20.4 BudgetExceeded
}
```

**The control loops themselves are skills.** `IControlLoop<T>`
implementations register through the existing `ISkillRegistry` (§19.2)
as `eda.control.<loop>.tick`. They obey every gate in §19 + §20 + §21.
This is the recursive guarantee: **the stabilizer is itself
stabilized**.

**Package**: `Dsr.Architecture.Infrastructure.EDA.AI.Stability`. New
NuGet package. References `EDA.AI` only.

---

### 21.1 Stability Envelope Model

#### 21.1.1 The Envelope Concept

A **stability envelope** is a multi-dimensional region in metric
space that defines the bounds within which the system is considered
operating normally. Every dimension has three nested zones:

```
   |    Red (Critical)    |   Yellow (Caution)   |   Green (Stable)   |   Yellow (Caution)   |    Red (Critical)    |
   ↑                      ↑                      ↑                    ↑                      ↑                      ↑
  RedMin               YellowMin              GreenMin             GreenMax             YellowMax              RedMax
```

The envelope is **declarative** (data, not code) and **versioned**
(per §20.6.5). Operators can adjust it; AI agents can propose
adjustments via a tier-T2 skill.

#### 21.1.2 Envelope Contracts

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Stability;

public sealed record StabilityEnvelope(
    string EnvelopeId,                  // "envelope:bus:orders"
    string Subject,                     // "bus:orders" | "topic:X" | "consumer:Y" | "global"
    SemanticVersion Version,
    DateTime EffectiveFromUtc,
    string AuthorPrincipalId,
    ImmutableArray<MetricDimension> Dimensions,
    EnvelopeReactivity Reactivity);

public sealed record MetricDimension(
    string MetricName,                  // OTEL instrument name
    string Aggregation,                 // "p95", "p99", "rate_5m", "ratio_1m"
    double Nominal,                     // expected baseline
    double GreenMin,
    double GreenMax,
    double YellowMin,
    double YellowMax,
    double RedMin,
    double RedMax,
    StabilityComparator Comparator,     // HigherIsWorse | LowerIsWorse | TwoSided
    DimensionWeight Weight);

public sealed record DimensionWeight(
    double GreenToYellow,               // contribution to overall envelope zone
    double YellowToRed);

public enum StabilityComparator { HigherIsWorse, LowerIsWorse, TwoSided }
public enum EnvelopeReactivity { Slow, Normal, Fast }   // hysteresis profile

public enum StabilityZone { Green, Yellow, Red, Unknown }
```

#### 21.1.3 Default Envelope Dimensions (ship with v1)

| Metric | Aggregation | Comparator | Green | Yellow | Red |
|---|---|---|---|---|---|
| `dsr.eda.consumed` (rate) | rate_1m | TwoSided | ±25% nominal | ±50% | ±100% |
| `dsr.eda.handle.duration` | p95 | HigherIsWorse | ≤ SLO | ≤ 2× SLO | > 2× SLO |
| `dsr.eda.handle.duration` | p99 | HigherIsWorse | ≤ 2× SLO | ≤ 4× SLO | > 4× SLO |
| `dsr.eda.retries` / `consumed` | ratio_1m | HigherIsWorse | ≤ 2% | ≤ 10% | > 10% |
| `dsr.eda.deadletters` / `published` | ratio_5m | HigherIsWorse | ≤ 0.1% | ≤ 1% | > 1% |
| `dsr.eda.consumer.lag` | p95 | HigherIsWorse | ≤ SLO | ≤ 3× SLO | > 3× SLO |
| `dsr.eda.outbox.depth` | gauge | HigherIsWorse | ≤ 1k | ≤ 10k | > 10k |
| `dsr.eda.outbox.lag` | p95 | HigherIsWorse | ≤ 5s | ≤ 60s | > 60s |
| `dsr.eda.publish.duration` | p95 | HigherIsWorse | ≤ 50ms | ≤ 250ms | > 250ms |
| `dsr.eda.skill.cost.estimation_error` | mean | TwoSided | ≤ 25% | ≤ 100% | > 100% |

SLO values come from `EdaOptions.SloDefaults` per consumer/topic.

#### 21.1.4 Zone Evaluator

```csharp
public interface IZoneEvaluator
{
    StabilityZone EvaluateOverall(
        StabilityEnvelope envelope,
        DecisionSnapshot snapshot);

    IReadOnlyList<DimensionZoneResult> EvaluateDimensions(
        StabilityEnvelope envelope,
        DecisionSnapshot snapshot);

    Task<EnvelopeTrace> StreamAsync(
        StabilityEnvelope envelope,
        TimeSpan windowSize,
        CancellationToken ct);
}

public sealed record DimensionZoneResult(
    string MetricName,
    StabilityZone Zone,
    double ObservedValue,
    double DistanceToYellow,            // signed distance to next-worse zone
    double DistanceToRed,
    DimensionTrend Trend);              // Improving | Steady | Worsening

public sealed record EnvelopeTrace(
    string EnvelopeId,
    DateTime FromUtc,
    DateTime ToUtc,
    ImmutableArray<EnvelopeSample> Samples,
    StabilityZone CurrentZone,
    TimeSpan TimeInCurrentZone,
    int ZoneTransitions);
```

**Aggregation rule** (deterministic, weighted):

```
overall_zone = max_zone over all dimensions where:
  - if any dimension Red → overall = Red
  - else if (sum of Yellow weights ≥ 1.0) → overall = Yellow
  - else if (any Yellow) → overall = Green-with-warning
  - else → overall = Green
```

The weights make the rule tunable: a single dimension going yellow
might be tolerable; two correlated dimensions going yellow simultaneously
might not be.

#### 21.1.5 Envelope Registry

```csharp
public interface IStabilityEnvelopeRegistry
{
    StabilityEnvelope GetForSubject(string subject);
    IReadOnlyCollection<StabilityEnvelope> All { get; }
    Task<StabilityEnvelope> ProposeChangeAsync(
        StabilityEnvelope newEnvelope,
        string rationale,
        CancellationToken ct);          // tier T2 skill: eda.envelope.propose
    Task DeprecateAsync(string envelopeId, string reason, CancellationToken ct);
}
```

Registration mirrors §20.3.3 (intents): built-in envelopes,
generated envelopes from `[StabilityEnvelope]` attributes on
consumers, and operator-declared envelopes via skill.

#### 21.1.6 Worked Example — Reading an Envelope Status

```
Subject:        consumer:SendOrderConfirmation
Snapshot:       T = 14:00:00 UTC

Observed:
  consumed rate           = 80 msg/s    (nominal 100, ±25% green) → Green
  handle.duration p95     = 90 ms       (SLO 100ms) → Green
  handle.duration p99     = 380 ms      (≤ 2×SLO=200ms violated; ≤ 4×SLO=400ms ok) → Yellow
  retries/consumed        = 0.04        (≤ 2% violated; ≤ 10% ok) → Yellow
  consumer.lag p95        = 12s         (SLO 5s; ≤ 15s ok) → Yellow
  outbox.depth            = 800         → Green

Weights (Yellow contribution):
  p99 latency: 0.4
  retries:     0.5
  lag:         0.3
  Sum:         1.2  → ≥ 1.0 trigger → overall = Yellow

CurrentZone = Yellow
TimeInZone  = 12 minutes (rising)
Trend       = Worsening (lag direction)
```

This single observation is the substrate for §21.2 (loop detection),
§21.3 (throttling decisions), §21.4 (controller updates), §21.5
(stability proofs), and §21.6 (brake checks).

---

### 21.2 Feedback Loop Detection

#### 21.2.1 The Self-Amplification Problem

An AI remediation can create the same anomaly it was meant to fix:

- **Retry storm**: a transient broker hiccup → retries spike → load
  on broker increases → more failures → more retries → broker
  collapses.
- **Replay amplification**: DLQ replay produces new failures (e.g.
  schema still wrong) → larger DLQ → larger replay → larger DLQ.
- **Scale hysteresis**: lag triggers concurrency increase → consumer
  contention → handler latency rises → lag rises → more concurrency.
- **Config oscillation**: two competing controllers (or competing
  agents per §20.2) push BatchSize up and down repeatedly.
- **DLQ loop**: handler always nacks → broker requeues → DLQ → replay
  → handler always nacks.

§21.2 detects these loops by walking the decision graph (§20.5) and
correlating with envelope traces (§21.1).

#### 21.2.2 Detector Contracts

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Stability;

public interface IFeedbackLoopDetector
{
    IAsyncEnumerable<FeedbackLoopReport> StreamAsync(CancellationToken ct);
    Task<IReadOnlyList<FeedbackLoopReport>> SnapshotAsync(
        TimeSpan window,
        CancellationToken ct);
}

public sealed record FeedbackLoopReport(
    string LoopId,                      // stable hash of (kind, subject, member-set)
    LoopKind Kind,
    FeedbackPolarity Polarity,          // Positive (amplifying) | Negative (damping)
    LoopSeverity Severity,
    string Subject,                     // bus / topic / consumer
    DateTime DetectedAtUtc,
    DateTime FirstObservedAtUtc,
    int CycleCount,                     // observed iterations
    double GainEstimate,                // amplification per cycle (>1 = positive feedback)
    double PeriodSeconds,               // observed loop period
    ImmutableArray<string> InvolvedSignalIds,
    ImmutableArray<string> InvolvedDecisionIds,
    ImmutableArray<string> InvolvedSkillIds,
    string Summary,                     // ≤ 200 chars
    LoopRemediationHint Remediation);

public enum LoopKind
{
    RetryStorm,
    ReplayAmplification,
    ScaleHysteresis,
    ConfigOscillation,
    DlqLoop,
    BrakeFlap,                          // brake engages/releases repeatedly
    AdvisorThrash                       // advisor proposes-and-rolls-back same fix
}

public enum FeedbackPolarity { Positive, Negative }
public enum LoopSeverity { Informational, Warning, Critical }

public sealed record LoopRemediationHint(
    LoopRemediationKind Kind,
    string? SkillIdToInvoke,
    JsonDocument? PrefilledInput,
    string Rationale);

public enum LoopRemediationKind
{
    EngageDamping,                      // turn down adaptive throttler
    InvokeBrake,                        // §21.6
    SuspendAdvisor,                     // freeze a specific RemediationAdvisor
    SuspendController,                  // freeze a specific ControlLoop
    EscalateToHuman                     // last resort
}
```

#### 21.2.3 Detection Algorithms (deterministic)

| Loop kind | Algorithm |
|---|---|
| `RetryStorm` | Cross-correlation between `dsr.eda.retries` rate and `dsr.eda.handle.duration` p95 over 5 windows; positive correlation > 0.7 + both rising → loop. Gain = (current retry rate) / (retry rate one period ago). |
| `ReplayAmplification` | Track per-replay outcome; if `(failed_replays_in_window / total_replays_in_window) > 0.3` and `dlq_size_after_replay > dlq_size_before_replay` → loop. Gain = ratio of DLQ size delta. |
| `ScaleHysteresis` | Walk decision graph; find sequence `eda.config.update(Concurrency, +)` → lag-still-high → `eda.config.update(Concurrency, +)`; if 3+ such steps in window → loop. |
| `ConfigOscillation` | Same key in `eda.config.update` history reverses direction ≥ 3 times in 30 min → loop. |
| `DlqLoop` | A given `MessageId` appears in `eda.dlq.replay` history ≥ 3 times in 1h → loop. |
| `BrakeFlap` | Brake transitions Engaged↔Released ≥ 2 times in 1h → loop. |
| `AdvisorThrash` | Same `IRemediationAdvisor` produces a proposal whose execution is then rolled back, and repeats ≥ 3 times → loop. |

#### 21.2.4 Detector Telemetry

| Instrument | Tags |
|---|---|
| `dsr.eda.feedback.detected` (Counter) | `loop_kind`, `subject`, `severity` |
| `dsr.eda.feedback.gain` (Histogram) | `loop_kind`, `subject` |
| `dsr.eda.feedback.cycles` (Histogram) | `loop_kind`, `subject` |
| `dsr.eda.feedback.active` (UpDownCounter) | `loop_kind` (number of loops currently active) |

#### 21.2.5 Worked Example — Replay Amplification

```
Window:    13:00–14:00 UTC, topic dsr.orders.order-placed.dlq

Observations from DecisionGraph (§20.5):
  D-1 13:05  eda.dlq.replay {selector:since=12:00, maxCount:200}
              ExecutionResult: replayed=200, failed_post_replay=120
  D-2 13:25  eda.dlq.replay {selector:since=13:05, maxCount:300}
              ExecutionResult: replayed=300, failed_post_replay=210
  D-3 13:50  eda.dlq.replay {selector:since=13:25, maxCount:400}
              ExecutionResult: replayed=400, failed_post_replay=290

Computed:
  failure_ratio: 60% → 70% → 72.5%   (rising, > 30% threshold)
  DLQ size delta: +120, +210, +290   (positive, accelerating)
  cycle_count: 3
  gain_estimate: (290/210) ≈ 1.38    (positive feedback, > 1.0)

Report:
  LoopKind = ReplayAmplification
  Polarity = Positive
  Severity = Critical (gain > 1.3 + 3 cycles)
  Subject  = "topic:dsr.orders.order-placed"
  Remediation = EngageDamping
                + SuspendAdvisor (the one issuing replays)
                + invoke eda.brake.engage(Soft) if next cycle re-occurs
```

The report is fed to §21.3 (throttling), §21.6 (brake), and to the
proposal queue (§19.5.3) for visibility.

---

### 21.3 Adaptive Throttling

#### 21.3.1 Beyond Static Budgets

§20.4 budgets are **static caps**: rejected when exhausted, irrelevant
otherwise. §21.3 layers a **dynamic dampener** on top: the effective
rate limit moves with the envelope status. Yellow → reduce rates;
Red → reduce sharply; loops detected → reduce more.

The throttler does **not** replace §20.4. It composes: §21.3 produces
an `EffectiveRateLimit ≤ NominalRateLimit`; §20.4 enforces caps within
that effective limit; the strictest of the two wins.

#### 21.3.2 Throttler Contracts

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Stability;

public interface IAdaptiveThrottler
{
    Task<ThrottleDecision> EvaluateAsync(
        string subject,                 // bus / topic / consumer / global
        SkillDescriptor skill,
        SkillContext context,
        CancellationToken ct);

    Task ObserveAsync(
        string subject,
        StabilityZone observedZone,
        IReadOnlyList<FeedbackLoopReport> activeLoops,
        CancellationToken ct);

    ThrottleProfile GetProfile(string subject);
}

public sealed record ThrottleDecision(
    ThrottleVerdict Verdict,
    double NominalRateLimit,            // skills/sec at green
    double EffectiveRateLimit,          // current limit (effective ≤ nominal)
    double DampingFactor,               // 1.0 = no damping; 0.0 = total stop
    TimeSpan? RetryAfter,
    string Rationale);

public enum ThrottleVerdict { Allow, Throttle, Reject }

public sealed record ThrottleProfile(
    string Subject,
    double GreenDamping,                // typically 1.0 (no damping)
    double YellowDamping,               // typically 0.5
    double RedDamping,                  // typically 0.1
    double LoopDamping,                 // additional multiplier when feedback loop active
    TimeSpan StepDuration,              // how fast the dampener changes
    DampingProfile Curve);

public enum DampingProfile { Linear, Exponential, Sigmoid }
```

#### 21.3.3 Damping Function

```
EffectiveRate = NominalRate
              × ZoneDamping(currentZone)
              × LoopDamping ^ (countActiveLoops involving this subject)
              × QuietHoursMultiplier
```

`ZoneDamping` interpolates between `Green/Yellow/RedDamping` along the
selected `DampingProfile`. The default profile is **Sigmoid** (smooth
transitions; avoids the brake-flap loop kind from §21.2).

#### 21.3.4 Per-Skill Damping Sensitivity

Different skills tolerate damping differently. Declared via attribute:

```csharp
[Skill(Id = "eda.dlq.replay", ...)]
[ThrottleSensitivity(
    GreenDamping = 1.0,
    YellowDamping = 0.3,        // replay is dangerous in Yellow → strong damping
    RedDamping = 0.0,            // replay is forbidden in Red
    LoopDamping = 0.5)]
public Task<Result> ReplayAsync(...) { ... }

[Skill(Id = "eda.publish", ...)]
[ThrottleSensitivity(
    GreenDamping = 1.0,
    YellowDamping = 0.9,        // publish is mostly safe — light damping
    RedDamping = 0.5,
    LoopDamping = 1.0)]          // loops don't directly affect publish
public Task<Result> PublishAsync(...) { ... }
```

The source generator (§19.2.2) extracts these and wires the throttler
without per-skill code.

#### 21.3.5 Default Damping Matrix

| Skill category | Green | Yellow | Red | Loop multiplier |
|---|---|---|---|---|
| `Diagnostics` (read) | 1.0 | 1.0 | 1.0 | 1.0 |
| `Topology` (read) | 1.0 | 1.0 | 1.0 | 1.0 |
| `Publish` (single) | 1.0 | 0.9 | 0.5 | 1.0 |
| `Publish` (batch) | 1.0 | 0.7 | 0.3 | 0.7 |
| `Mutation` (config) | 1.0 | 0.5 | 0.1 | 0.3 |
| `Mutation` (DLQ replay single) | 1.0 | 0.5 | 0.0 | 0.5 |
| `Mutation` (DLQ replay bulk) | 1.0 | 0.3 | 0.0 | 0.3 |
| `Mutation` (DLQ purge) | 1.0 | 0.1 | 0.0 | 0.1 |
| `Lifecycle` (codegen) | 1.0 | 0.5 | 0.0 | 0.5 |
| `Admin` (env / brake) | 1.0 | 1.0 | 1.0 | 1.0 |

`Admin` is intentionally never damped — the operator/agent must always
be able to engage the brake (§21.6) or recover.

#### 21.3.6 System-Wide Dampening

Beyond per-subject damping, a **global damping multiplier** `G ∈ [0, 1]`
applies on top of every other multiplier. Triggered by:

- More than `N` active feedback loops anywhere → `G = 0.5`
- Brake at `Soft` → `G = 0.3`
- Brake at `Hard` → `G = 0.0` (only Admin skills allowed)
- Brake at `TotalLockdown` → `G = 0.0` (only `eda.brake.release`)

Defaults: `N = 3`. Tunable via `EdaOptions.AdaptiveThrottling`.

---

### 21.4 Control Theory Integration

#### 21.4.1 Discrete vs Continuous Adjustment

§19.5 advisors propose **discrete** changes (e.g. "increase concurrency
4 → 8"). Discrete jumps cause overshoot, undershoot, and the
hysteresis loop kind from §21.2. Continuous parameters need
**continuous controllers**.

§21.4 adds three named PID-style controllers, each tuning one
continuous parameter against one envelope dimension.

#### 21.4.2 Controller Contracts

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Stability;

public interface IControlLoop<TParameter>
{
    string LoopId { get; }
    string Subject { get; }
    string SetPointMetric { get; }
    TParameter CurrentParameter { get; }
    TParameter LastObservedParameter { get; }
    ControlLoopState State { get; }

    Task<ControlStep<TParameter>> StepAsync(
        ControlObservation observation,
        CancellationToken ct);
}

public sealed record ControlObservation(
    DateTime AtUtc,
    double SetPoint,
    double ProcessVariable,
    double Error,                       // setPoint - processVariable, signed
    StabilityZone CurrentZone,
    JsonDocument Context);

public sealed record ControlStep<TParameter>(
    TParameter ProposedParameter,
    TParameter PreviousParameter,
    double DeltaMagnitude,
    double Confidence,                  // 0..1
    string Skill,                       // skill to invoke to apply (e.g. "eda.config.update")
    JsonDocument SkillInput,
    bool ShouldApply,                   // controller-internal decision
    ControlGuardCheck GuardCheck,
    string Rationale);

public sealed record ControlGuardCheck(
    bool WithinSafeRange,
    bool MovesTowardSetPoint,
    bool WithinPerStepLimit,
    bool ConsistentWithRecentSteps);

public enum ControlLoopState { Active, Paused, Saturated, Inhibited }

public sealed record PidGains(
    double Kp,                          // proportional
    double Ki,                          // integral
    double Kd);                         // derivative

public sealed record PidConfig(
    PidGains Gains,
    double IntegralWindupLimit,
    double OutputMin,
    double OutputMax,
    double MaxStepDelta,                // anti-jump: |Δ| ≤ this per tick
    SmoothingFilter Filter);            // moving-avg N | EMA alpha | Kalman

public enum SmoothingFilter { None, MovingAverage5, MovingAverage15, EmaShort, EmaLong, Kalman }
```

#### 21.4.3 The Three Built-In Controllers

| Controller | Tunes | Setpoint | Default `(Kp, Ki, Kd)` | Output range | Per-step limit |
|---|---|---|---|---|---|
| **`eda.control.retry-delay.tick`** | `RetryPolicyOptions.BaseDelaySeconds` | Retry/consumed ratio = 0.02 | `(40, 4, 8)` | `[1, 60]` s | ±25% per tick |
| **`eda.control.concurrency.tick`** | `ConsumerOptions.Concurrency` | Consumer lag p95 = 5 s | `(2, 0.5, 0.1)` | `[1, 64]` | ±50% per tick |
| **`eda.control.replay-rate.tick`** | DLQ replay budget (msg/sec) | Replay-induced failure ratio = 0.05 | `(20, 2, 5)` | `[0, 100]` /s | ±50% per tick |

Tick interval defaults: `15s` for `retry-delay`, `30s` for
`concurrency`, `60s` for `replay-rate`. Configurable per subject.

#### 21.4.4 PID Step Algorithm (canonical)

```
error(t)        = setPoint - processVariable(t)
integral(t)     = clamp(integral(t-1) + error(t)·Δt, -windup, +windup)
derivative(t)   = (error(t) - error(t-1)) / Δt

raw_output(t)   = Kp·error(t) + Ki·integral(t) + Kd·derivative(t)
filtered(t)     = SmoothingFilter.Apply(raw_output(t))
clamped(t)      = clamp(filtered(t), OutputMin, OutputMax)

next_param      = previous_param + clamp(clamped(t) - previous_param, -MaxStepDelta, +MaxStepDelta)
```

The output of `StepAsync` is a **proposed parameter**, not an applied
parameter. Application goes through the **same skill registry** path
as any other change (§19.1 + §20.0 + §21.0 contract). This is
critical: the controller cannot bypass any safety gate.

#### 21.4.5 Controller Guard Checks

Before `ShouldApply` returns true, the controller verifies:

| Check | Pass condition |
|---|---|
| `WithinSafeRange` | `OutputMin ≤ ProposedParameter ≤ OutputMax` |
| `MovesTowardSetPoint` | `|new error|` ≤ `|previous error|` (or controller is in damping mode) |
| `WithinPerStepLimit` | `|ProposedParameter − PreviousParameter|` ≤ `MaxStepDelta` |
| `ConsistentWithRecentSteps` | The proposed direction does not reverse the last 2 ticks (anti-oscillation) |

If any check fails, the controller returns `ShouldApply = false`,
emits telemetry, and waits for the next tick. **Repeated guard
failures** trigger the `ConfigOscillation` loop detector (§21.2.3).

#### 21.4.6 Saturation and Inhibition

| State | Trigger | Behavior |
|---|---|---|
| `Saturated` | Output pinned at `OutputMin` or `OutputMax` for ≥ 5 ticks while error remains | Emit `eda.control.saturated` event; escalate to advisor (consider topology change, not just parameter change) |
| `Inhibited` | Brake active (§21.6) at `Hard` or above; or detector reports `ConfigOscillation` involving this loop | Skip ticks; resume when condition clears |
| `Paused` | Operator-invoked pause (skill `eda.control.pause`) | Skip ticks until resumed |

#### 21.4.7 Worked Example — Concurrency Controller

```
Initial:    Concurrency = 4
SetPoint:   lag p95 = 5 s
PV (t=0):   lag p95 = 30 s        →  error = -25 s   (lag too high)

Tick 1 (Δt = 30 s, Kp=2, Ki=0.5, Kd=0.1):
  integral(1)   = -25 · 30 = -750  → clamped at windup limit -300
  derivative(1) = (-25 - 0) / 30 = -0.83
  raw           = 2·(-25) + 0.5·(-300) + 0.1·(-0.83) = -50 - 150 - 0.08 ≈ -200
  Negative output means: increase Concurrency (sign convention: negative error → positive concurrency change)
  filtered      = -200
  clamped       = -200  (within [OutputMin=-64, OutputMax=64] for delta)
  Δparameter    = +(min(|−200|, MaxStepDelta=2) ) = +2  (50% of 4)
  proposed      = 4 + 2 = 6
  guard checks: all pass
  ShouldApply   = true
  Skill         = eda.config.update
  SkillInput    = { key: "Eda:orders:Consumer:SendOrderConfirmation:Concurrency", value: 6 }

Registry path: eda.config.update goes through ALL gates of §19+§20+§21:
  - mutation guard: T2, requires confirmation token (controller pre-fetches via dry-run)
  - precondition: ConfigGen unchanged since observation
  - lock: bus:orders:consumer:SendOrderConfirmation Exclusive
  - invariant: consumer-concurrency-bounded → +50% within ±50% rule, ok
  - budget: ok
  - stability proof (§21.5): predicted lag drops to ~12s (Yellow), still improving → ProvedStable
  - executes
  - decision record links to the controller tick

Tick 2 (after 30 s):
  PV(2)  = 12 s          →  error = -7 s
  ... (controller continues, smaller step)

Tick 3:
  PV(3)  = 6 s           →  error = -1 s
  ... (controller approaches setpoint, integral starts unwinding)

Tick 6:
  PV(6)  = 5.2 s         →  error ≈ 0
  Δparameter ≈ 0 → No skill invocation. Controller sleeps.
```

The controller smoothly approaches the setpoint with bounded steps,
no overshoot (because of derivative term), no oscillation (because of
guard checks and anti-windup), and full audit (every tick produces a
decision record per §20.5).

---

### 21.5 Stability Validation Engine

#### 21.5.1 The Predicate of Every Action

Every mutation skill — whether human-initiated, advisor-proposed, or
controller-emitted — must answer:

> **"If I apply this change, will the system remain in (or move
> toward) the Green zone of its stability envelope?"**

§21.5 inserts this proof at step **5.3a** of the §19.1 / §20.0 / §21.0
contract. No proof = no execution.

#### 21.5.2 Validator Contracts

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Stability;

public interface IStabilityValidationEngine
{
    Task<StabilityProof> ProveAsync(
        SkillDescriptor skill,
        SkillInvocation invocation,
        DecisionSnapshot snapshot,
        StabilityEnvelope envelope,
        CancellationToken ct);
}

public sealed record StabilityProof(
    bool ProvedStable,
    StabilityZone PredictedZone,
    StabilityZone ObservedZone,
    ImmutableArray<MetricPrediction> PredictedDimensions,
    ProofMethod Method,
    double ConfidenceScore,             // 0..1
    string Rationale,
    ImmutableArray<string> Caveats,
    StabilityProofVerdict Verdict,
    string? OverrideTokenAcceptable);

public sealed record MetricPrediction(
    string MetricName,
    double Predicted,
    double ConfidenceMin,
    double ConfidenceMax,
    StabilityZone PredictedZone,
    string SourceModel);

public enum ProofMethod
{
    NoOpReadOnly,                       // ReadOnly skills are trivially stable
    HistoricalAblation,                 // find similar past changes; project deltas
    ModelBased,                         // a fitted model (regression, exponential)
    MonteCarlo,                         // random perturbations within bounds
    ConservativeBoundsOnly,             // worst-case-from-cost-estimate
    EnvelopeArithmetic                  // direct envelope math for known transformations
}

public enum StabilityProofVerdict
{
    Approved,                           // proved stable; auto-allowed
    ApprovedWithCaution,                // confidence < threshold but still green/yellow
    RejectedUnstable,                   // predicted Red
    RejectedLowConfidence,              // confidence below floor and prediction is yellow/red
    InsufficientData,                   // cannot prove either way
    Inhibited                           // brake or saturation
}
```

#### 21.5.3 Verdict Routing

| Verdict | Default routing | Override |
|---|---|---|
| `Approved` | Proceed to step 5.4 | n/a |
| `ApprovedWithCaution` | Proceed; add `Diagnostics.Warnings` flag; recorded as ApprovedWithCaution in decision record | n/a |
| `RejectedUnstable` | `SkillExecutionStatus.StabilityViolationPredicted`; route to advisor for alternative proposals | Operator override token (single-use, signed, audited) |
| `RejectedLowConfidence` | Same as RejectedUnstable | Same |
| `InsufficientData` | Reject **only if** `SafetyTier ≥ IrreversibleMutation`; otherwise allow with caveat | Default tunable per skill |
| `Inhibited` | `SkillExecutionStatus.EmergencyBrakeEngaged` | Only `eda.brake.release` |

**No skill bypasses the engine.** ReadOnly skills receive
`NoOpReadOnly` proof in O(1) — but they still pass through.

#### 21.5.4 Confidence Floor

| Skill safety tier | Required confidence floor |
|---|---|
| `ReadOnly` | n/a |
| `ReversibleMutation` | 0.5 |
| `IrreversibleMutation` | 0.75 |
| `RestrictedAdmin` | 0.85 |

Confidence below floor → `RejectedLowConfidence`. The override path
exists but requires escalation per §19.6.

#### 21.5.5 Worked Examples

**Example A — Concurrency change 4 → 8 (controller-emitted)**:

```
Method: HistoricalAblation
Find: 14 past changes of similar shape (same consumer, ±100% scale, lag-driven)
Project deltas with weighted average:
  Throughput     100 → 180 msg/s     (Green; ±25% nominal still satisfied via re-baseline)
  Latency p95    90 → 95 ms          (Green)
  Latency p99    380 → 410 ms        (Yellow → Yellow, no zone change)
  Retries/cons   0.04 → 0.045        (Yellow → Yellow)
  Lag p95        12 s → 6 s          (Yellow → Green, primary objective)

Confidence: 0.81 (high; clean historical match)
Verdict:    Approved
Rationale:  "Predicted to move lag from Yellow to Green; other dimensions stable or improving."
```

**Example B — Concurrency change 4 → 64 (advisor-proposed, large jump)**:

```
Method: HistoricalAblation
Find: 0 past changes within ±20% of this magnitude on this consumer
Fall-through: ConservativeBoundsOnly
Project (worst case from cost estimate):
  Throughput     100 → 1500+ msg/s   (Yellow exceeded broker partition cap)
  Latency p95    90 → 220 ms         (Yellow)
  Latency p99    380 → 1200 ms       (Red)
  Retries/cons   0.04 → 0.20         (Red)
  Lag            12 s → unknown
  Outbox depth   800 → spikes        (Yellow)

Confidence: 0.42 (no comparable history; bounds-only is pessimistic)
Verdict:    RejectedUnstable
Rationale:  "Predicted Red zone on retries and p99 latency; no historical precedent for jump magnitude."
Caveats:    ["jump-magnitude-out-of-band", "no-historical-comparator"]
OverrideTokenAcceptable: "single-step-size:ack"  (operator may override)
```

The advisor receives `RejectedUnstable` and **automatically generates
a counter-proposal**: stepwise application 4 → 8 → 16 → 32 → 64 across
multiple ticks, each individually approved by §21.5. This is the
self-healing pattern: rejection is not failure, it is feedback.

#### 21.5.6 Engine Implementation Notes

- **Embedded models** ship in `EDA.AI.Stability` for the canonical
  metrics. Regression coefficients are versioned per §20.6.5 and
  retrained from history nightly.
- **No ML on the hot path.** Prediction is a closed-form arithmetic
  evaluation against pre-fitted models. Latency budget for
  `ProveAsync`: ≤ 5 ms p99.
- **Telemetry**: every prediction emits actual-vs-predicted error to
  `dsr.eda.stability.prediction.error` (Histogram, tagged by
  `metric_name`, `method`); used to refit models and to detect model
  drift via §21.2 detectors.

---

### 21.6 Emergency Brake System

#### 21.6.1 The Last Gate

When envelopes are breached, loops amplify, and remediations cascade,
the system must **stop itself**. The emergency brake is the
non-bypassable hard stop on AI activity. It is the **first** check at
step 5.0a of the contract — it precedes even snapshot validation.

#### 21.6.2 Brake Levels

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.AI.Stability;

public enum BrakeLevel
{
    None,                               // normal operation
    Soft,                               // pause autonomous (advisor + controller); humans allowed
    Hard,                               // pause all mutations except brake controls
    TotalLockdown                       // also pause publishers; broker-side stop
}
```

**Allowed-skill matrix per brake level**:

| Skill category | None | Soft | Hard | TotalLockdown |
|---|---|---|---|---|
| `Diagnostics` (read) | ✓ | ✓ | ✓ | ✓ |
| `Topology` (read) | ✓ | ✓ | ✓ | ✓ |
| `Publish` | ✓ | ✓ | ✗ | ✗ |
| `Consume` | ✓ | ✓ | ✗ | ✗ |
| `Mutation` (controller) | ✓ | ✗ | ✗ | ✗ |
| `Mutation` (advisor) | ✓ | ✗ | ✗ | ✗ |
| `Mutation` (human) | ✓ | ✓ | ✗ | ✗ |
| `Lifecycle` (codegen) | ✓ | ✗ | ✗ | ✗ |
| `Admin` — `eda.brake.engage` | ✓ | ✓ | ✓ | ✓ |
| `Admin` — `eda.brake.release` | ✓ | ✓ | ✓ | ✓ |
| `Admin` — `eda.diagnose-message` | ✓ | ✓ | ✓ | ✓ |

#### 21.6.3 Brake Contracts

```csharp
public interface IEmergencyBrakeController
{
    BrakeStatus Status { get; }
    IObservable<BrakeStatus> Stream { get; }

    Task<BrakeEngagement> EngageAsync(
        BrakeLevel level,
        BrakeReason reason,
        CancellationToken ct);

    Task<BrakeRelease> ReleaseAsync(
        string brakeId,
        ReleaseAuthorization authorization,
        CancellationToken ct);

    bool IsAllowed(SkillDescriptor skill, SkillContext context);
}

public sealed record BrakeStatus(
    BrakeLevel Level,
    string? CurrentBrakeId,
    DateTime? EngagedAtUtc,
    string? EngagedByPrincipalId,
    BrakeReason? Reason,
    ImmutableArray<string> SuspendedSkillCategories,
    DateTime? AutoReleaseProbeAtUtc);

public sealed record BrakeReason(
    BrakeReasonKind Kind,
    string Detail,
    ImmutableArray<string> TriggeringSignalIds,
    ImmutableArray<string> TriggeringLoopIds);

public enum BrakeReasonKind
{
    StabilityCriticalZone,              // envelope Red, sustained
    FeedbackLoopAmplification,          // §21.2 positive loop with gain > threshold
    RemediationFailureCascade,          // ≥ N failed remediations in window
    BudgetCatastrophicOverrun,          // §20.4 budget breached by > X×
    UnresolvableInvariantViolation,     // §20.3 HardBlock fired multiple times in sequence
    ControllerSaturationCascade,        // §21.4 multiple controllers saturated together
    OperatorInvoked,                    // explicit human engagement
    BrakeFlapDetected                   // §21.2 detected — escalate to higher level
}

public sealed record BrakeEngagement(
    string BrakeId,
    BrakeLevel Level,
    DateTime EngagedAtUtc,
    string EngagedByPrincipalId);

public sealed record BrakeRelease(
    bool Released,
    string? ReleaseId,
    DateTime? ReleasedAtUtc,
    string? Rationale);

public sealed record ReleaseAuthorization(
    ReleaseAuthorizationKind Kind,
    string? OperatorTokenId,
    StabilityProof? AutoProbe);

public enum ReleaseAuthorizationKind
{
    AutoProbeProvedGreen,               // brake auto-released after probe passed
    OperatorOverride,                   // human ACK
    PolicyScheduledRelease              // scheduled brake (e.g. freeze window) expired
}
```

#### 21.6.4 Engagement Triggers (deterministic)

| Trigger | Brake level | Source |
|---|---|---|
| Envelope `Red` for ≥ 3 consecutive observations (over ≥ 3 min) | `Soft` | §21.1 + §21.2 |
| Envelope `Red` for ≥ 6 consecutive observations | `Hard` | same |
| `FeedbackLoopReport(Critical, Positive)` with `GainEstimate ≥ 1.5` | `Soft` | §21.2 |
| Same loop persists across 3 detector windows after `Soft` | `Hard` | §21.2 |
| `RemediationFailureCascade` ≥ 5 failures in 10 min | `Soft` | §19.5 + §20.5 graph |
| Cascade ≥ 10 failures in 10 min | `Hard` | same |
| Budget overrun > 5× any rejected limit | `Hard` | §20.4 |
| `ControllerSaturationCascade` (≥ 2 controllers saturated > 5 ticks) | `Soft` | §21.4 |
| `BrakeFlapDetected` (Soft↔None ≥ 3 times in 1 h) | `Hard` (escalation) | §21.2 |
| Provider health critical on ≥ 50% of buses | `TotalLockdown` | §4 health checks |
| `eda.brake.engage --level <X>` skill invoked | `<X>` | operator |

#### 21.6.5 Auto-Rollback on Engagement

Brake engagement triggers a **deterministic, bounded rollback** of
recent decisions:

```csharp
public interface IBrakeRollbackPolicy
{
    Task<RollbackPlan> PlanAsync(
        BrakeEngagement engagement,
        CancellationToken ct);

    Task<RollbackResult> ExecuteAsync(
        RollbackPlan plan,
        CancellationToken ct);
}

public sealed record RollbackPlan(
    string PlanId,
    string BrakeId,
    ImmutableArray<RollbackStep> Steps,
    TimeSpan EstimatedDuration);

public sealed record RollbackStep(
    int Order,
    string TargetDecisionId,            // §20.5 record being rolled back
    string RollbackSkillId,
    JsonDocument RollbackInput,
    SkillSafetyTier StepSafetyTier);
```

**Rollback selection algorithm**:

```
1. Walk DecisionGraph (§20.5) backwards from now.
2. Select decisions where:
   - DecidedAtUtc within last K minutes (default K = 30)
   - Trigger.Kind ∈ { Anomaly, Cascade, LifecycleStep } (autonomous origin)
   - SkillSafetyTier ≤ ReversibleMutation
   - RollbackSkillId is non-null
   - The decision references a signal/loop in the brake reason's
     TriggeringSignalIds / TriggeringLoopIds set
3. Order by reverse causal dependency (children before parents).
4. Execute as a single atomic batch through the registry (each step
   still passes §19+§20 gates, but ALWAYS allowed during brake by
   the rollback policy).
5. Each rollback step writes a decision record with
   Trigger.Kind = Recovery and RelatedDecisionIds linking to the
   original decision.
```

**Rollback bounds**: an active brake will roll back **at most**
`MaxRollbackDecisions` (default 50) before pausing for human review.
This caps "catastrophic unwinding" in a degenerate scenario.

#### 21.6.6 Auto-Release Probe

```csharp
public interface IBrakeAutoReleaseProbe
{
    Task<AutoReleaseDecision> ProbeAsync(
        BrakeStatus status,
        CancellationToken ct);
}

public sealed record AutoReleaseDecision(
    bool ShouldRelease,
    StabilityProof? StabilityCheck,
    TimeSpan NextProbeIn,
    string Rationale);
```

**Probe schedule** (deterministic):

| Brake level | First probe | Probe interval | Required green duration |
|---|---|---|---|
| `Soft` | 2 min after engage | 1 min | 3 consecutive green observations |
| `Hard` | 5 min after engage | 2 min | 5 consecutive green observations |
| `TotalLockdown` | never (manual release only) | n/a | n/a |

The probe runs `IZoneEvaluator.EvaluateOverall` against the brake's
subject. Auto-release also requires:

- No active feedback loops (`§21.2.2 IFeedbackLoopDetector`)
- No saturated controllers (`§21.4.6`)
- No active rollback in progress

Auto-release writes a decision record with
`Trigger.Kind = Recovery` and a `StabilityProof` attached, so the
release itself is fully audited and reconstructible.

#### 21.6.7 Brake Skills (registered through §19.2)

| Skill ID | Tier | Allowed during any brake level | Purpose |
|---|---|---|---|
| `eda.brake.status` | ReadOnly | ✓ | Current `BrakeStatus` |
| `eda.brake.engage` | RestrictedAdmin | ✓ | Manually engage at given level |
| `eda.brake.release` | RestrictedAdmin | ✓ | Manually release |
| `eda.brake.history` | ReadOnly | ✓ | Past brake events with reasons + rollbacks |
| `eda.brake.simulate` | ReadOnly | ✓ | Dry-run probe + rollback plan without engaging |

Manual `eda.brake.engage` requires **two-operator confirmation** for
`Hard` and `TotalLockdown` (mirrors §20.3.4 quorum invariant).

#### 21.6.8 Worked Example — Replay Amplification → Soft Brake → Auto-Recovery

```
T=13:00  System green. Outbox + DLQ stable.

T=13:05  An advisor proposes eda.dlq.replay (200 msgs). Approved.
         Failure ratio post-replay: 60%.
         §21.2 detector starts tracking.

T=13:25  Second replay (300 msgs). Failure ratio: 70%.
         §21.2 detector: cycle_count=2, gain≈1.5.

T=13:50  Third replay (400 msgs). Failure ratio: 72.5%.
         §21.2 detector: ReplayAmplification, Polarity=Positive,
         GainEstimate=1.38, Severity=Critical.
         → Triggers BrakeReasonKind.FeedbackLoopAmplification (§21.6.4)
         → BrakeLevel.Soft engaged at 13:50:05 by principal "system".

T=13:50:06 IBrakeRollbackPolicy plans rollback:
         - D-3 (replay 400) → eda.dlq.replay rollback (move replayed back to DLQ)
         - D-2 (replay 300) → same
         - D-1 (replay 200) → same
         (Total: 3 decisions, well under MaxRollbackDecisions=50.)
         Executes atomically. Each step writes a Recovery decision record.

T=13:50:30 Rollback complete. Advisor that issued replays is also suspended
         per FeedbackLoopReport.Remediation (LoopRemediationKind.SuspendAdvisor).

T=13:52:00 First auto-release probe.
         Envelope status: Yellow (DLQ depth elevated but not Red).
         No active feedback loops.
         → ShouldRelease = false. NextProbeIn = 1 min.

T=13:55:00 Probe 4. Envelope: Green. No loops. No saturated controllers.
         3rd consecutive green observation.
         → ShouldRelease = true.
         StabilityProof.PredictedZone = Green, Confidence = 0.84.
         Brake released. Recovery decision record links to brake event.

T=13:55:01 Suspended advisor remains suspended for an additional cooldown
         (default 30 min) before being re-eligible to propose. Operator
         can re-enable earlier via skill eda.advisor.resume.
```

**Result**: a positive-feedback loop was detected, contained, and
unwound — with full provenance, no human in the loop, and no
permanent state change. The replay-amplification cycle is broken.

---

### 21.7 Conformance Extensions (extends §17 + §19.9 + §20.7)

The following items extend the §17 / §19.9 / §20.7 checklist for any
PR touching `EDA.AI.Stability.*`:

#### Envelope (§21.1)
- [ ] Every consumer / topic / bus has a `StabilityEnvelope` registered
- [ ] All 10 default dimensions from §21.1.3 are present (or
      explicitly opted out with rationale)
- [ ] Envelope changes go through `eda.envelope.propose` (T2)
- [ ] `IZoneEvaluator` returns `Unknown` for missing data, never
      assumes Green by default
- [ ] Worked example §21.1.6 reproduced as integration test

#### Loop Detection (§21.2)
- [ ] All 7 `LoopKind` algorithms from §21.2.3 implemented
- [ ] Loop detection runs in a hosted service with its own
      cancellation discipline
- [ ] `dsr.eda.feedback.detected` counter wired
- [ ] Worked example §21.2.5 reproduced as integration test
- [ ] Loop detector itself is not subject to itself (no recursion)

#### Adaptive Throttling (§21.3)
- [ ] `[ThrottleSensitivity]` declared on all mutation skills
- [ ] Default damping matrix from §21.3.5 honored
- [ ] System-wide multiplier `G` engages on ≥ N loops or any brake
- [ ] `Admin` skills are never damped (asserted by analyzer
      `EDAAI007: Admin skills must not declare ThrottleSensitivity`)

#### Controllers (§21.4)
- [ ] All three default controllers registered
- [ ] PID configs match §21.4.3
- [ ] Each controller emits a decision record per tick (even no-ops)
- [ ] Each controller's parameter application goes through the full
      §19+§20+§21 contract (verified by integration test)
- [ ] Saturation transitions to `Saturated` state and emits telemetry

#### Stability Validation (§21.5)
- [ ] `IStabilityValidationEngine.ProveAsync` is invoked for every
      mutation skill — `ReadOnly` may use `NoOpReadOnly`
- [ ] Confidence floor matrix from §21.5.4 enforced
- [ ] Predicted-vs-actual error metric (`dsr.eda.stability.prediction.error`)
      monitored; mean absolute error < 30% per metric
- [ ] Worked examples §21.5.5 reproduced as integration tests
- [ ] `ProveAsync` p99 latency ≤ 5 ms

#### Emergency Brake (§21.6)
- [ ] Brake controller is registered and invoked at step 5.0a
- [ ] All triggers in §21.6.4 fire deterministically in unit tests
- [ ] Auto-rollback policy never exceeds `MaxRollbackDecisions`
- [ ] Auto-release probe runs on a hosted service with its own
      cancellation
- [ ] Manual `eda.brake.engage --level Hard` requires 2-operator quorum
- [ ] Worked example §21.6.8 reproduced as integration test
- [ ] `BrakeFlapDetected` triggers escalation, not retry of the same level

---

### 21.8 Defining Promise of the Stability Layer

§18's promise was readability. §19.10's promise was operability.
§20.8's promise was safety, multi-agent resilience, and evolution.
§21 closes the loop with the fourth and final promise:

> **The framework is a self-stabilizing closed-loop control system.
> No matter how many AI agents act on it, no matter how many feedback
> loops their actions create, no matter how their remediations cascade
> — the system knows its operating envelope, detects when its own
> actions push it out, throttles itself adaptively, smooths discrete
> changes through bounded continuous controllers, refuses any change
> whose stability cannot be proven, and brakes itself with deterministic
> rollback when the envelope is breached.**
>
> No human is required for stabilization. Humans are required only for
> the catastrophic edge cases where the brake itself escalates to
> `TotalLockdown`. Everything below that line is autonomous.
>
> The four promises compose:
>
> - **§18**: anyone can read the system.
> - **§19**: any AI can operate the system.
> - **§20**: every operation is safe, concurrent, evolution-proof.
> - **§21**: every operation keeps the system stable — and the system
>   stabilizes itself when it isn't.
>
> Together they make the framework what no purely human-operated
> framework can ever be: **a system that improves under autonomous
> change without trending toward decay**. The default trajectory is
> stable. Drift is detected, contained, and undone before it becomes
> failure.
>
> Anything that makes that promise harder to keep is — by construction
> — the wrong change.

---

**End of Blueprint.**
