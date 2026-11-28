# Dsr.Architecture.Infrastructure.EDA — Execution Blueprint

> **Status:** Multi-agent execution log + consolidated implementation-ready
> architecture for the Event-Driven Architecture (EDA) subsystem.
> **Source blueprint:** `docs/Refactors/EDA/EDABlueprint.md` (v1, 5775 lines).
> **Authority:** Principal Architect on duty under CLAUDE.md (Cardinal Rules
> §C, Tier model §B / §D.1, Skill governance §J).
> **Date:** 2026-04-16.
> **Audience:** Framework maintainers, Staff+ engineers, AI agents.

This document is the deliverable produced by executing the multi-agent
protocol declared in the originating prompt. It is organized as:

1. **Part I — Execution Log.** One section per phase, per agent. Records
   Planning → Execution → Consolidation → Review → EDA Impact.
2. **Part II — Consolidated Architecture Package.** Single, coherent,
   implementation-ready specification. References Part I where decisions
   were made.
3. **Part III — Final Validation.** End-to-end proofs that Kafka and
   RabbitMQ providers can be implemented directly from this output.
4. **Part IV — Implementation Plan.** Phased build sequence, per-package
   acceptance criteria, deprecation pipeline.

The **EDA-FIRST GLOBAL RULE** governed every decision: every artefact
below answers *"How does this enable `Dsr.Architecture.Infrastructure.EDA`?"*
Discarded options are noted as DROP entries in the relevant agent's
EXECUTION block.

---

# Part I — Multi-Agent Execution Log

## Agent Topology in Force

| Agent | Owns | Veto power |
|---|---|---|
| 🏛 ARCHITECT_AGENT | Boundaries, layers, EDA topology, trade-offs | Constitutional |
| ⚙️ INFRASTRUCTURE_AGENT | EventBus, providers, outbox/inbox, serialization, delivery | On transport, serialization |
| 🧩 DOMAIN_AGENT | Domain events, modeling rules, consistency boundaries | On domain coupling |
| 🔄 APPLICATION_AGENT | Orchestration, transformation, integration vs domain events | On pipeline shape |
| 🤖 AI_AGENT | Skills, observability hooks, replay/DLQ tooling | On AI surface |
| 🛡 SAFETY_AGENT | Schema evolution, idempotency, invariants | Cardinal Rule veto |
| 📈 STABILITY_AGENT | Backpressure, retry storms, throughput | On hot-path defaults |
| 🔍 REVIEW_AGENT | Cross-phase validation | Final gate |

## Pre-Execution Grounding (Repo Survey Results)

A comprehensive survey of `src/` was completed before any phase ran.
Findings used by every agent:

- **Domain events:** `IDomainEvent` (`Dsr.Architecture.Domain.Events.IDomainEvent`)
  with `EventId/OccurredOnUtc/EventType/Version/Metadata`. `EventMetadata`
  carries `CorrelationId/CausationId/UserId/Source` — direct mapping
  surface for `EnvelopeHeaders`.
- **Aggregates:** `AggregateRoot<TId>` exposes
  `AddDomainEvent / ClearDomainEvents / Version / IncrementVersion`,
  `Validator (ValidationCollector)`. Constraint `TId : IEquatable<TId>, IComparable<TId>`.
- **Application:** MediatR v14.0.0. Behavior order from
  `Application/DependencyInjection.cs`:
  Validation → Authorization → Logging → Metrics → ExceptionHandling
  → Idempotency → Transaction → Handler.
  `TransactionBehavior` confirmed at `Application/Behaviors/TransactionBehavior.cs:15`.
  `ApplicationPipelineOptions` toggles (default `true`):
  `UseValidation/UseAuthorization/UseLogging/UseMetrics/UseIdempotency/UseTransaction`.
  `ExceptionHandlingBehavior` is **always** applied.
- **Persistence:** `IUnitOfWork.SaveChangesAsync(CancellationToken)`,
  `IRepository<TId,TAggregate>` (16 methods, surface closed),
  `IReadRepository`, `IWriteRepository`. All `Result<T>` returns.
- **Existing outbox:** `Persistence.Mongo.Outbox.IOutboxRepository`
  uses `ObjectId`, optional `IClientSessionHandle` for co-tx,
  states `Pending/InProgress/Completed/Failed/DeadLetter`. Dispatcher
  is a `BackgroundService` with `OutboxDispatcherOptions`.
- **EventSourcing:** `IEventStore`, `ISnapshotStore<T>`, `IEventUpcaster`
  (**non-generic** — divergence vs blueprint flagged below).
- **Result:** factories include `Success/Created/Error/Invalid/NotFound/`
  `Forbidden/Unauthorized/Conflict/CriticalError/Unavailable/NoContent`.
  **No `IsPoison` flag** (gap vs blueprint §5.5; resolved by design below).
- **Caching:** `Dsr.Architecture.Caching` ActivitySource convention,
  `IMemoryCacheService`, `ICacheInvalidationBus`, multi-layer L1/L2 with
  `InvalidationCoordinator` hosted service. Pattern reusable for inbox.
- **Specifications:** `ISpecification<TId,TAggregate>` with `Where/Add Include/`
  `OrderBy[Descending]/Paging[PerPages]/AsNoTracking/AsSplitQuery/Cardinality`.
  `ParameterRebinder`. EDA does not extend.
- **Tests:** `tests/Dsr.Architecture.Eda.Tests/` already has skeleton folders
  `EventualConsistency/`, `Idempotency/`, `Retry/`, `Infrastructure/`.
  Mongo tests use `Testcontainers.MongoDb` v4.4.0 with replica-set
  fixture for transaction tests.
- **Build:** `src/Directory.Build.props` enforces `Nullable=enable`,
  `ImplicitUsings=enable`, `AnalysisLevel=latest-recommended`, **CA2007 as error**
  (mandatory `ConfigureAwait(false)` in framework code).
- **TFM drift:** Domain.Specifications and EventSourcing target `net9.0`;
  Application/Domain/Caching/Provider target `net10.0`. **EDA targets `net10.0`**
  (parity with Application).
- **No `Directory.Packages.props`** (centralized package versioning
  remains backlog item; not addressed by EDA work).

---

## PHASE 1 — Architectural Boundaries (ARCHITECT_AGENT, DOMAIN_AGENT, APPLICATION_AGENT)

### 1.1 PLANNING

**To produce:**
- Confirmed module layering, package boundaries, dependency direction
  matrix.
- Domain event vs integration event split — concrete rule.
- Application's role in the publish path — concrete rule.
- Choice on shared infrastructure: in-process bus vs EDA bus.

**Dependencies:** Repo survey (done). CLAUDE.md §C, §E.4, §E.5.

### 1.2 EXECUTION

#### ARCHITECT_AGENT — Module Topology

**Decision A1.** Six new NuGet packages comprise EDA v1.0.0 baseline:

```
Dsr.Architecture.Infrastructure.EDA.Abstractions   (zero broker deps; public wire contract)
Dsr.Architecture.Infrastructure.EDA                (transport-agnostic core)
Dsr.Architecture.Infrastructure.EDA.InMemory       (testing publisher + host)
Dsr.Architecture.Infrastructure.EDA.Outbox.Mongo   (port of Persistence.Mongo.Outbox)
Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework
Dsr.Architecture.Infrastructure.EDA.Inbox.EntityFramework
```

**v1.1 follow-on packages (separate PRs):**

```
Dsr.Architecture.Infrastructure.EDA.Kafka
Dsr.Architecture.Infrastructure.EDA.RabbitMQ
Dsr.Architecture.Infrastructure.EDA.Outbox.Dapper
Dsr.Architecture.Infrastructure.EDA.Inbox.Mongo
Dsr.Architecture.Infrastructure.EDA.Inbox.Redis
Dsr.Architecture.Infrastructure.EDA.Serialization.Avro
Dsr.Architecture.Infrastructure.EDA.Serialization.Protobuf
Dsr.Architecture.Infrastructure.EDA.AzureServiceBus
```

**v1.2 AI Operability split (separate PRs, Phase B):**

```
Dsr.Architecture.Infrastructure.EDA.AI               (skill registry, mutation guard, audit)
Dsr.Architecture.Infrastructure.EDA.AI.Mcp           (MCP stdio + Streamable HTTP)
Dsr.Architecture.Infrastructure.EDA.AI.Cli           (dotnet eda global tool)
Dsr.Architecture.Infrastructure.EDA.AI.Http          (ASP.NET Core control plane)
Dsr.Architecture.Infrastructure.EDA.AI.Stability     (envelopes, controllers, brake)
Dsr.Architecture.Infrastructure.EDA.AI.Analyzers     (Roslyn analyzers EDAAI001..007)
Dsr.Architecture.Infrastructure.EDA.AI.SourceGenerators (skill-manifest generator)
```

**Rationale.** Splitting AI Operability + Stability from the core EDA
package keeps consumers who need only outbox-grade messaging from
shipping a 6-MB AI runtime they will never invoke. Each `AI*` package is
opt-in via composition root.

**DROP D-A1.** "Single `EDA` package containing everything" — rejected
on Cardinal Rule 1: it would force `AI.Mcp` (which needs ASP.NET Core
adapters) into every Persistence consumer's transitive graph.

**Decision A2.** Dependency direction matrix (enforced by
`governance/dependency-direction-enforcer`):

| Project | May reference | May NOT reference |
|---|---|---|
| `EDA.Abstractions` | `Dsr.Architecture.Domain` (only `.Events.*`), `Dsr.Architecture.Result` | Application, Persistence.*, EventSourcing |
| `EDA` (core) | `EDA.Abstractions`, `Application`, `Persistence.Abstractions`, `Result`, Microsoft.Extensions.* | Provider packages, AI packages |
| `EDA.<Provider>` (Kafka/RabbitMQ/InMemory) | `EDA.Abstractions`, Microsoft.Extensions.*, broker SDK | EDA core, other providers, AI |
| `EDA.Outbox.<Persistence>` | `EDA.Abstractions`, `Persistence.Abstractions`, target `Persistence.<X>`, Microsoft.Extensions.* | EDA core, providers, AI |
| `EDA.Inbox.<Persistence>` | `EDA.Abstractions`, target `Persistence.<X>` or `Caching`, Microsoft.Extensions.* | EDA core, providers, AI |
| `EDA.Serialization.<Format>` | `EDA.Abstractions`, format SDK | Anything else |
| `EDA.AI` | `EDA.Abstractions`, `EDA` (core), Microsoft.Extensions.*, System.Text.Json | Adapters (Mcp/Cli/Http), Stability |
| `EDA.AI.Stability` | `EDA.AI` only | Adapters |
| `EDA.AI.Mcp` / `Cli` / `Http` | `EDA.AI`, transport SDK | Each other, Stability |
| `EDA.AI.Analyzers` | Microsoft.CodeAnalysis | Anything project-level |

**Cardinal Rule 1 satisfied.** Dependencies flow strictly inward toward
`EDA.Abstractions` → `Domain`. **Application/Domain never reference EDA.**

**Decision A3.** Phase-2 outbox (consistency-only, no broker) is a
valid terminal state. The composition root must compile and run with
**only** `EDA.Abstractions + EDA + EDA.Outbox.<X> + EDA.InMemory`.
Broker providers are pure additions.

#### DOMAIN_AGENT — Domain ↔ Integration Event Boundary

**Decision D1.** **`IIntegrationEvent` does NOT extend `IDomainEvent`.**

Rationale (Cardinal Rule 1, blueprint §14.1 / A4):
- `IDomainEvent` lives in `Dsr.Architecture.Domain.Events`, has no
  serialization or routing concerns, has internal `Version` semantics.
- `IIntegrationEvent` is a wire contract with `MessageType` URN,
  `SchemaVersion`, mandatory serialization. Conflating them would
  import `MessageType` URN concerns into Domain — **rejected**.

The two are **structurally similar** (both have id/time) but **semantically
disjoint** (refactor-safe vs ApiCompat-gated). They share **only**
`EventMetadata` as the common transport for causality.

**Decision D2.** `EventMetadata` is the **canonical causality carrier**.
EDA's `EnvelopeHeaders` extends (does not replace) it via one-way mapping
`EventMetadata → EnvelopeHeaders`. Domain remains unchanged.

**Decision D3.** Aggregates raise **only** `IDomainEvent`. The
Application layer (use case handlers) **maps** them to `IIntegrationEvent`
when cross-process delivery is required. This mapping is **explicit**:

```csharp
// In Application — outbound mapping rule:
public sealed record OrderPlaced : IntegrationEvent
{
    public override string MessageType => "urn:dsr:orders:order-placed";
    public required Guid OrderId { get; init; }
    public required decimal Total { get; init; }

    public static OrderPlaced From(Order order, EventMetadata metadata)
        => new() { OrderId = order.Id.Value, Total = order.Total.Amount,
                   /* MessageId, OccurredAtUtc inherited */ };
}
```

**No reflective mapping.** The `From` factory is hand-written or
generated by an opt-in source generator (v1.1, see §11 source-gen plan).

**DROP D-D1.** "Auto-map all domain events to integration events via
reflection" — rejected on AI-hostility (C1 anti-pattern: hidden
behavior; LLM cannot enumerate published events).

**Decision D4.** Existing `IDomainEventDispatcher` remains the
**in-process** dispatcher and is **untouched**. EDA registers as one of
its handlers when an aggregate's `IDomainEvent` should also produce an
integration event. The mapping is a one-line registration:

```csharp
services.AddDomainEventToIntegrationMapping<OrderPlacedDomainEvent, OrderPlaced>(
    map: (de, meta) => OrderPlaced.From(de, meta));
```

This is the **only** integration point between Domain and EDA, and it
lives in `Application` (not Domain), satisfying the dependency direction.

#### APPLICATION_AGENT — Publish Path Integration

**Decision App1.** `IEventBus` is the **only** publish API consumers
touch. It is registered alongside MediatR handlers and injected by
constructor into command handlers.

```csharp
public sealed class PlaceOrderHandler(
    IRepository<OrderId, Order> repo,
    IEventBus bus,
    IEventContextAccessor ctx)
    : IRequestHandler<PlaceOrderCommand, Result>     // MediatR
{
    public async Task<Result> Handle(PlaceOrderCommand cmd, CancellationToken ct)
    {
        var order = Order.New(cmd.CustomerId, cmd.Items, ctx.GetCurrent());
        var addResult = await repo.AddAsync(order, ct);
        if (!addResult.IsSuccess) return addResult;

        return await bus.PublishAsync(
            OrderPlaced.From(order, ctx.GetCurrent()),
            cancellationToken: ct);
    }
}
```

**Decision App2.** EDA does **not** add a second `TransactionBehavior`.
The existing `Application.Behaviors.TransactionBehavior` (line 15)
already invokes `IUnitOfWork.SaveChangesAsync()` after the handler
succeeds. EDA's outbox `EnqueueAsync` enlists in the same UoW; the
existing behavior commits both atomically. **Zero new MediatR behaviors
on the publish side.**

**Decision App3.** EDA introduces a **parallel consumer pipeline** with
the same shape and option-binding as `ApplicationPipelineOptions`,
named `EdaConsumerPipelineOptions`. Toggle parity:

| `ApplicationPipelineOptions` | `EdaConsumerPipelineOptions` |
|---|---|
| `UseValidation` | `UseValidation` |
| `UseAuthorization` (n/a for events) | (omitted; events have no caller) |
| `UseLogging` | `UseLogging` |
| `UseMetrics` | `UseMetrics` |
| `UseIdempotency` | `UseInboxIdempotency` |
| `UseTransaction` (n/a for events) | (omitted; consumers have their own UoW) |
| `ExceptionHandlingBehavior` always on | `ExceptionHandlingMiddleware` always on |
| n/a | `UseTraceContext` (always on; W3C trace propagation) |
| n/a | `UseRetryClassifier` (always on; ack/nack/DLQ decision) |

**Decision App4.** Consumer pipeline does **not** use MediatR.
Reason: MediatR is request/response (`IRequest<T>`); a consumer is a
delegate chain over an envelope. Reusing MediatR here would force every
consumer to be `IRequest<Result>` — anti-pattern. Instead, EDA defines
`IConsumerMiddleware` with the same compositional shape as MediatR
behaviors but specialized for `EventEnvelope<T>`.

**DROP D-App1.** "Reuse MediatR for consumers" — rejected (above).

**DROP D-App2.** "Add EDA outbox commit to a NEW MediatR behavior" —
rejected on simplicity. The existing `TransactionBehavior` already does
exactly this work; adding a new behavior would create two coexisting
commit paths (CLAUDE.md §H removal-bias violation).

### 1.3 CONSOLIDATION

The three agents converge on the following shared deliverables:

1. **Six baseline packages**, three v1.1 categories, two v1.2 AI groups.
2. **Strict inward dependency direction** with explicit allow-list.
3. **`IIntegrationEvent` is structurally separate from `IDomainEvent`**;
   shared only via `EventMetadata`.
4. **Publish path:** Aggregate → Domain event → Application maps to
   integration event → `IEventBus.PublishAsync` → outbox `EnqueueAsync`
   (enlisted in ambient UoW) → existing `TransactionBehavior` commits.
5. **Consume path:** new pipeline (not MediatR) with toggle parity to
   `ApplicationPipelineOptions`.

### 1.4 REVIEW (REVIEW_AGENT)

| Check | Status | Notes |
|---|---|---|
| Cardinal Rule 1 (deps inward) | PASS | Matrix in §1.2 A2 |
| Cardinal Rule 2 (no provider in abstractions) | PASS | Matrix isolates broker SDK to provider packages |
| Cardinal Rule 3 (wire protocol) | PASS | Versioning gate added in §5 below; surface enumerated in §2 |
| Cardinal Rule 4 (parity) | PASS | Provider checklist mandates conformance suite per §7 |
| Cardinal Rule 5 (deprecation pipeline) | PASS | `Persistence.Mongo.Outbox` shim plan in §11 |
| Removal bias | PASS | One outbox abstraction (`IOutboxStore`); existing prototype becomes provider, not coexisting API |
| Coupling: EDA does not modify Domain | PASS | `IDomainEvent`, `EventMetadata`, `AggregateRoot` untouched |
| Coupling: EDA does not modify Application behaviors | PASS | Reuses existing `TransactionBehavior` |

### 1.5 EDA IMPACT

- **Enables.** The complete publish/consume topology with strict
  layering. Consumers can stop at outbox-only (Phase 2) or add brokers
  (Phase 4) without API churn.
- **Depends on this.** Every subsequent phase. If layering is wrong,
  no `IEventBus` redesign rescues it.
- **Breaks if incorrect.** Cardinal Rule 1 violation would let a future
  contributor leak `IConfluentProducer` into `EDA.Abstractions` and the
  framework loses its wire-protocol promise.

---

## PHASE 2 — Core Wire Contracts (DOMAIN_AGENT, INFRASTRUCTURE_AGENT, SAFETY_AGENT)

### 2.1 PLANNING

**To produce:** ApiCompat-gated public types in `EDA.Abstractions`:
`IIntegrationEvent`, `IntegrationEvent`, `EventEnvelope<T>`,
`EnvelopeHeaders`, `IEventBus`, `IEventPublisher`, `IEventConsumer<T>`,
`ConsumerContext`, `IConsumerHost`, `IOutboxStore`, `IInboxStore`,
`OutboxRecord`, `IEventSerializer`, `IEventSerializerRegistry`,
`ITopicResolver`, `TopicAttribute`, `IEventUpcaster<TEvent>`,
`PublishOptions`, `IRetryPolicy`, `RetryDecision`, `IPoisonClassifier`.

### 2.2 EXECUTION

#### DOMAIN_AGENT — `IIntegrationEvent` and `IntegrationEvent`

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

/// <summary>
/// Marker for events crossing a bounded-context boundary. Implementers
/// MUST be immutable records and SHOULD live in a dedicated *.Contracts
/// package shared with consumers.
/// </summary>
public interface IIntegrationEvent
{
    Guid MessageId { get; }              // UUIDv7 preferred (Q1 RESOLVED below)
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

**Decision Dom-Q1 (resolved blueprint §15.2 Q1).** Use `Guid.CreateVersion7()`
as default. Rationale: outbox indices benefit from time-ordered keys;
`Guid.CreateVersion7` is BCL-native in .NET 9+; project already targets net10.
**Caveat:** consumers that need legacy `Guid.NewGuid()` may override `MessageId`
in their record initializer.

**Decision Dom-Q4 (resolved blueprint §15.2 Q4).** `EventEnvelope<T>` is
a `record`, not `struct`. Rationale: heap allocation is negligible vs broker
I/O; immutability + value equality matter for testability and idempotency
keys; struct-based envelopes would force passing-by-ref everywhere.

#### INFRASTRUCTURE_AGENT — `EventEnvelope<T>` and `EnvelopeHeaders`

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

public sealed record EventEnvelope<TEvent>(
    TEvent Body,
    EnvelopeHeaders Headers)
    where TEvent : IIntegrationEvent;

public sealed record EnvelopeHeaders
{
    // ── Identity (mirrors IIntegrationEvent for routing without payload deserialization)
    public required Guid MessageId { get; init; }
    public required string MessageType { get; init; }
    public required int SchemaVersion { get; init; }

    // ── Causality (extends Domain.Events.EventMetadata)
    public required Guid CorrelationId { get; init; }
    public Guid? CausationId { get; init; }
    public string? UserId { get; init; }
    public string? TenantId { get; init; }
    public string? Source { get; init; }                  // "urn:dsr:orders"

    // ── Tracing (W3C Trace Context)
    public string? TraceParent { get; init; }             // 00-<traceid>-<spanid>-<flags>
    public string? TraceState { get; init; }
    public string? Baggage { get; init; }

    // ── Routing
    public required string Topic { get; init; }
    public string? PartitionKey { get; init; }            // ordering hint
    public string? Subject { get; init; }                 // sub-topic / aggregate id

    // ── Wire protocol
    public required string ContentType { get; init; }     // "application/json"
    public string? ContentEncoding { get; init; }         // "gzip", "br", null

    // ── Time
    public required DateTime OccurredAtUtc { get; init; }
    public DateTime? EnqueuedAtUtc { get; init; }
    public DateTime? ExpiresAtUtc { get; init; }

    // ── Delivery
    public int DeliveryAttempt { get; init; } = 1;
    public string? IdempotencyKey { get; init; }

    // ── Provider-controlled metadata (opaque pass-through)
    public IReadOnlyDictionary<string, string> Extensions { get; init; }
        = ReadOnlyDictionary<string, string>.Empty;

    /// <summary>
    /// Maps an existing Domain.Events.EventMetadata into the causality
    /// fields. Caller fills routing/wire/time fields separately.
    /// </summary>
    public static EnvelopeHeaders FromMetadata(
        Dsr.Architecture.Domain.Events.EventMetadata metadata,
        Guid messageId,
        string messageType,
        int schemaVersion,
        string topic,
        string contentType,
        DateTime occurredAtUtc) => new()
        {
            MessageId = messageId,
            MessageType = messageType,
            SchemaVersion = schemaVersion,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
            UserId = metadata.UserId,
            Source = metadata.Source,
            Topic = topic,
            ContentType = contentType,
            OccurredAtUtc = occurredAtUtc,
        };
}
```

**Decision Inf-Q2 (resolved blueprint §15.2 Q2).** **CloudEvents binary
mode** by default. Rationale: aligns with broker-native headers (no
double-wrapping); preserves payload boundaries for streaming consumers;
`EnvelopeHeaders` already maps 1:1 to CloudEvents core attributes
(`id, source, type, specversion, time`). Structured-mode serialization
ships in v1.2 via `EDA.Serialization.CloudEventsStructured` opt-in.

#### INFRASTRUCTURE_AGENT — `IEventBus` / `IEventPublisher` Split

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;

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
    string? Topic = null,
    string? PartitionKey = null,
    DateTime? ScheduledAtUtc = null,
    TimeSpan? TimeToLive = null,
    string? IdempotencyKey = null);

public interface IEventPublisher
{
    Task<Result> PublishAsync(
        EventEnvelope<IIntegrationEvent> envelope,
        CancellationToken cancellationToken = default);

    Task<Result> PublishBatchAsync(
        IReadOnlyCollection<EventEnvelope<IIntegrationEvent>> envelopes,
        CancellationToken cancellationToken = default);
}

public interface IEventBusFactory
{
    IEventBus Get(string busName);                  // throws if unknown
    bool TryGet(string busName, out IEventBus bus);
    IReadOnlyCollection<string> Names { get; }
}
```

**Q3 RESOLVED (blueprint §15.2).** `IEventBusFactory` ships in v1.0
backed by .NET 8+ keyed services. Single-bus consumers register via
`AddEda("default", b => ...)` and inject `IEventBus` directly (factory
indirection optional but harmless).

#### INFRASTRUCTURE_AGENT — `IEventConsumer<T>` and `IConsumerHost`

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;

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
    string BusName,
    int DeliveryAttempt,
    DateTime DequeuedAtUtc,
    System.Diagnostics.Activity? Activity);

public interface IConsumerHost
{
    string ProviderName { get; }                         // "kafka", "rabbitmq", "inmemory"
    string BusName { get; }
    Task StartAsync(CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
}
```

#### INFRASTRUCTURE_AGENT — `IOutboxStore` and `IInboxStore`

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;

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

public sealed record OutboxRecord(
    Guid MessageId,
    EventEnvelope<IIntegrationEvent> Envelope,
    int DeliveryAttempt,
    DateTime CreatedAtUtc,
    DateTime? LastAttemptAtUtc,
    string? LastError);

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Inbox;

public interface IInboxStore
{
    Task<Result<bool>> TryRecordProcessedAsync(
        Guid messageId,
        string consumerName,
        CancellationToken cancellationToken = default);

    Task<Result<int>> PurgeOlderThanAsync(
        DateTime olderThanUtc,
        CancellationToken cancellationToken = default);
}
```

**Critical contract.** `EnqueueAsync` MUST NOT open its own transaction.
The Mongo prototype enforces this via optional `IClientSessionHandle`
parameter; the abstraction generalizes by delegating session
participation to the implementation (each provider documents its
ambient mechanism).

#### INFRASTRUCTURE_AGENT — Serialization, Topic Resolution, Versioning, Reliability

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Serialization;

public interface IEventSerializer
{
    string ContentType { get; }                          // "application/json", etc.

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

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Routing;

public interface ITopicResolver
{
    string Resolve(Type eventType);
    string Resolve(IIntegrationEvent @event);
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class TopicAttribute(string topic) : Attribute
{
    public string Topic { get; } = topic;
}

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Versioning;

public interface IEventUpcaster<TEvent>
    where TEvent : IIntegrationEvent
{
    int FromVersion { get; }
    int ToVersion { get; }
    TEvent Upcast(TEvent oldEvent, EnvelopeHeaders headers);
}

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability;

public interface IRetryPolicy
{
    RetryDecision Evaluate(int attempt, Exception? exception, Result? result);
}

public sealed record RetryDecision(
    RetryAction Action,
    TimeSpan Delay,
    string? Reason);

public enum RetryAction { Retry, DeadLetter, Drop }

public interface IPoisonClassifier
{
    PoisonVerdict Classify(EventEnvelope<IIntegrationEvent> envelope, Exception? exception, Result? result);
}

public sealed record PoisonVerdict(bool IsPoison, string? Reason);
```

#### SAFETY_AGENT — Schema Evolution Decisions

**Decision Saf1 (divergence from EventSourcing).**
`EDA.Abstractions.IEventUpcaster<TEvent>` is **generic** (typed on
event); EventSourcing's `IEventUpcaster` is non-generic
(`IDomainEvent → IDomainEvent`). The two types **coexist** because:

- EventSourcing upcasters operate on stored *domain* events of arbitrary
  type loaded from a single store — a non-generic interface is correct
  there (caller knows the runtime type).
- EDA upcasters are registered per-`MessageType` URN in a typed registry
  walked at deserialization — a typed interface gives compile-time
  guarantees that the chain `v1 → v2 → v3` returns the right CLR type.

Both interfaces are kept to preserve naming/conceptual symmetry per
blueprint §8.1, but EDA's typing is intentional and documented.

**Decision Saf2 (Result poison classification).** The `Result` type does
not have an `IsPoison` flag, and **adding one is T3** (CLAUDE.md §B,
public API change to `Dsr.Architecture.Result`). EDA does NOT request
that change. Instead, the `IPoisonClassifier` (above) maps
`(envelope, exception, result)` to a verdict using:

| Source | Default poison rule |
|---|---|
| `result.Status == ResultStatus.Conflict` and `Errors[0].Reason starts with "POISON:"` prefix | poison |
| `result.Status == ResultStatus.Invalid` | poison (validation failures don't recover via retry) |
| `result.Status == ResultStatus.NotFound` for an event-driven write | poison |
| `result.Status == ResultStatus.Unavailable` | retryable |
| `exception is JsonException or InvalidCastException or NotSupportedException` | poison |
| `exception is TimeoutException or HttpRequestException or TransientException` | retryable |
| Default | retryable (fail-closed per §5.6 of blueprint) |

The `"POISON:"` prefix on `Error.Reason` is the documented opt-in
contract for handlers to declare poison without changing the `Result`
public surface. This is a **convention**, enforced by the default
`IPoisonClassifier` and overridable per-bus.

**Decision Saf3 (event invariants — built-in v1).**

| Invariant | Mechanism |
|---|---|
| `IIntegrationEvent` records are immutable | Compile-time: only `init`-only properties allowed (Roslyn analyzer EDAAI008 ships in v1) |
| `MessageType` URN format `^urn:[a-z0-9-]+(:[a-z0-9-]+)+$` | Startup validation in `IValidateOptions<EdaOptions>` |
| `SchemaVersion` is monotonic per `MessageType` | Enforced by registration + dual-publish helper (v1) |
| One `IEventConsumer<T>` per `(busName, eventType, consumerGroup)` | Startup validation; fail-fast |
| Outbox enqueue MUST be co-transactional | Implementation contract; `IOutboxStore.EnqueueAsync` MUST not open its own tx |

### 2.3 CONSOLIDATION

**Wire-protocol surface inventory (v1.0.0, ApiCompat-gated):**

| Type | Kind | Wire stability |
|---|---|---|
| `IIntegrationEvent` | Interface | **Wire** |
| `IntegrationEvent` | Abstract record | Stable |
| `EventEnvelope<T>` | Record | **Wire** |
| `EnvelopeHeaders` | Record | **Wire** |
| `IEventBus` | Interface | Stable |
| `IEventBusFactory` | Interface | Stable |
| `PublishOptions` | Record | Stable |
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
| `TopicAttribute` | Attribute | Stable |
| `IEventUpcaster<T>` | Interface | Stable |
| `IRetryPolicy` | Interface | Stable |
| `RetryDecision` | Record | Stable |
| `RetryAction` | Enum | **Wire** (additive only) |
| `IPoisonClassifier` | Interface | Stable |
| `PoisonVerdict` | Record | Stable |

### 2.4 REVIEW (REVIEW_AGENT)

| Check | Status | Notes |
|---|---|---|
| No provider type leaks into Abstractions | PASS | Only `Domain.Events`, `Result`, `System.*` referenced |
| Each interface ≤ 8 members (cognitive-load budget) | PASS | `IOutboxStore` has 6, `IEventBus` has 2 |
| All async methods return `Task<Result>` / `Task<Result<T>>` | PASS | No `void`, no naked exceptions on public surface |
| All records are immutable | PASS | `init`-only properties; analyzer enforces |
| No `dynamic`, no `Newtonsoft.Json`, no boolean parameters | PASS | `PublishOptions` uses optional record fields |
| `IEventConsumer<T>` is generic on event type (one type, one handler) | PASS | AI-discovery affordance |
| `MessageType` URN convention documented | PASS | Pattern enforced at startup |
| `Result` not modified | PASS | Poison classification via convention + `IPoisonClassifier` |

### 2.5 EDA IMPACT

- **Enables.** Every downstream phase. The wire contract is the spine.
- **Depends on this.** Providers, outbox/inbox implementations, AI
  skill manifest, conformance suite.
- **Breaks if incorrect.** Field rename or removal post-v1 would force
  all consumers to rebuild → wire-contract violation. The §8 deprecation
  pipeline is the only sanctioned way to evolve these.

---

## PHASE 3 — Execution Pipeline (INFRASTRUCTURE_AGENT, APPLICATION_AGENT)

### 3.1 PLANNING

**To produce:** Publish flow contract, consume flow contract, middleware
ordering and types, partitioning rules, concurrency model, ack/nack/DLQ
state machine.

### 3.2 EXECUTION

#### Publish Path State Machine

```
[Caller invokes IEventBus.PublishAsync]
        │
        ▼
[Validate event (FluentValidation, if registered)]
        │ failure → Result.Invalid
        ▼
[Resolve topic via ITopicResolver]
        │
        ▼
[Build EnvelopeHeaders]
   - copy from current Activity (TraceParent/TraceState/Baggage)
   - copy from EventMetadata (Correlation/Causation/User/Source)
   - resolve ContentType from current serializer
        │
        ▼
[Run Enricher chain (extension point: ITenantEnricher, etc.)]
        │
        ▼
[IOutboxStore.EnqueueAsync(envelope)]
   - enlists in ambient UoW
        │ failure → Result.Error
        ▼
[Return Result.Ok]

═══════════════════════════════════════════
[Application's existing TransactionBehavior commits UoW]
   - Aggregate row + outbox row commit ATOMICALLY
═══════════════════════════════════════════

╔═══════════════════════════════════════════╗
║ Asynchronous, separate process / loop    ║
╠═══════════════════════════════════════════╣
║ [OutboxDispatcher (BackgroundService)]   ║
║         │                                 ║
║         ▼                                 ║
║ [LeasePendingAsync(batchSize, lease)]    ║
║         │                                 ║
║         ▼                                 ║
║ for each record:                          ║
║   [IEventPublisher.PublishAsync(env)]    ║
║         │                                 ║
║   ┌─────┴─────┐                           ║
║   │success    │transient   │exhausted    ║
║   ▼           ▼            ▼              ║
║ [MarkSent]  [MarkFailed   [MoveToDLQ]    ║
║              + nextAttempt]               ║
╚═══════════════════════════════════════════╝
```

#### Consume Path State Machine

```
[Provider host receives raw broker message]
        │
        ▼
[Read 'dsr.message-type' header]
        │
        ▼
[Look up CLR Type via type registry]
        │ unknown → DLQ (poison)
        ▼
[IEventSerializer.Deserialize(body, type)]
        │ exception → DLQ (poison)
        ▼
[Walk IEventUpcaster<T> chain if SchemaVersion < current]
        │ no chain → DLQ (poison)
        ▼
[Build EventEnvelope<T> from headers + body]
        │
        ▼
[ConsumerRouter.RouteAsync(envelope)]
        │
        ▼
[Pre-built middleware chain:
    1. TraceContextMiddleware     (start activity from traceparent)
    2. ValidationMiddleware       (optional)
    3. LoggingMiddleware          (optional)
    4. MetricsMiddleware          (optional)
    5. ExceptionHandlingMiddleware (mandatory; exceptions → Result)
    6. InboxIdempotencyMiddleware (optional but on-by-default)
    7. RetryClassifierMiddleware  (mandatory; ack/nack/DLQ from Result)
]
        │
        ▼
[InboxIdempotencyMiddleware → IInboxStore.TryRecordProcessedAsync]
        │
   ┌────┴─────┐
   │newly     │already
   │recorded  │processed
   ▼          ▼
[invoke    [skip handler;
 handler]   ack to broker]
        │
        ▼
[IEventConsumer<T>.HandleAsync → Result]
        │
   ┌────┼─────────────┬────────────┐
   ▼    ▼             ▼            ▼
[Ok]   [retryable]   [poison]      [unknown]
  │     │             │              │
[ack]  [nack+      [nack+         [retry then
        requeue]   DLQ via         escalate to DLQ]
                   admin client]
```

#### Middleware Ordering Rationale

The pipeline mirrors `Application` behaviors deliberately. Same order of
operations means the same mental model for cross-cutting concerns:

| Step | Application behavior | EDA consumer middleware |
|---|---|---|
| 1 | (none — caller authoritative) | TraceContext (W3C) |
| 2 | Validation | Validation |
| 3 | Authorization | (n/a — events have no caller principal) |
| 4 | Logging | Logging |
| 5 | Metrics | Metrics |
| 6 | ExceptionHandling | ExceptionHandling |
| 7 | Idempotency | InboxIdempotency |
| 8 | Transaction | (n/a — consumers manage their own UoW) |
| 9 | Handler | RetryClassifier → Handler |

#### Concurrency Model (Decision Inf-C)

- **Per-consumer parallelism** is a single integer
  `ConsumerOptions.Concurrency` (default `Environment.ProcessorCount`).
- **Per-partition parallelism = 1** is invariant for ordered consumers.
  Providers that cannot guarantee per-partition serialization MUST fail
  registration when the consumer declares `RequiresOrdering = true`.
- **Backpressure** is **upstream-driven**: the host pulls from the broker
  only when the pipeline has capacity. No unbounded buffering. Channel-based
  capacity = `Concurrency × 2`.

#### Pre-Built Middleware Chain

```csharp
// Built once at startup; closed-over delegate; no LINQ on hot path.
ConsumerDelegate built = handler;
foreach (var middleware in middlewares.Reverse())
{
    var next = built;
    built = (env, ctx, ct) => middleware.InvokeAsync(env, ctx, next, ct);
}
```

This is the same pattern as ASP.NET Core's `RequestDelegate` builder.
**No reflection on hot path.**

### 3.3 CONSOLIDATION

The publish path is one synchronous call returning `Result.Ok` once the
outbox row is enlisted; the dispatcher does the eventual broker send.
The consume path is a **closed-over delegate chain** invoked per
message, with one `IInboxStore` write before the handler runs.

### 3.4 REVIEW (REVIEW_AGENT)

| Check | Status | Notes |
|---|---|---|
| Application code stays infra-free | PASS | Handler injects `IEventBus`; no broker types visible |
| `IEventPublisher` not callable from app code | CONDITIONAL | Roslyn analyzer EDAAI009 added: `Direct IEventPublisher use outside Dispatch/InMemory namespaces is an error` (ships v1) |
| Ack/nack semantics deterministic from `Result` | PASS | RetryClassifierMiddleware contract |
| Middleware order matches Application's | PASS | Table above |
| No reflection on hot path | PASS | Pre-built chain; type registry is `Dictionary<string, Type>` |

### 3.5 EDA IMPACT

- **Enables.** Predictable end-to-end latency (single chain), provider-agnostic
  semantics.
- **Depends on this.** Reliability (§5), observability (§4) — both are
  middleware.
- **Breaks if incorrect.** Wrong middleware order would cause exceptions
  to be logged but not metric-tagged, or inbox writes to happen before
  validation (correctness leak).

---

## PHASE 4 — Observability (AI_AGENT, INFRASTRUCTURE_AGENT)

### 4.1 PLANNING

**To produce:** ActivitySource and Meter names, mandatory attributes,
canonical instrument names, log schema, health checks.

### 4.2 EXECUTION

#### Telemetry Singletons

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Telemetry;

public static class EdaActivitySource
{
    public const string Name = "Dsr.Architecture.Infrastructure.EDA";
    public const string Version = "1.0.0";
    public static readonly ActivitySource Source = new(Name, Version);
}

public static class EdaMeters
{
    public const string Name = "Dsr.Architecture.Infrastructure.EDA";
    public const string Version = "1.0.0";
    public static readonly Meter Meter = new(Name, Version);

    public static readonly Counter<long> Published =
        Meter.CreateCounter<long>("dsr.eda.published", unit: "{message}");
    public static readonly Counter<long> Consumed =
        Meter.CreateCounter<long>("dsr.eda.consumed", unit: "{message}");
    public static readonly Histogram<double> PublishDuration =
        Meter.CreateHistogram<double>("dsr.eda.publish.duration", unit: "s");
    public static readonly Histogram<double> HandleDuration =
        Meter.CreateHistogram<double>("dsr.eda.handle.duration", unit: "s");
    public static readonly UpDownCounter<long> OutboxDepth =
        Meter.CreateUpDownCounter<long>("dsr.eda.outbox.depth", unit: "{message}");
    public static readonly Histogram<double> OutboxLag =
        Meter.CreateHistogram<double>("dsr.eda.outbox.lag", unit: "s");
    public static readonly Histogram<double> ConsumerLag =
        Meter.CreateHistogram<double>("dsr.eda.consumer.lag", unit: "s");
    public static readonly Counter<long> Retries =
        Meter.CreateCounter<long>("dsr.eda.retries", unit: "{retry}");
    public static readonly Counter<long> DeadLetters =
        Meter.CreateCounter<long>("dsr.eda.deadletters", unit: "{message}");
}
```

**Convention parity:** Caching uses `"Dsr.Architecture.Caching"`; EDA
uses the full assembly name — slight divergence but matches blueprint
§4.1 explicit convention. Caching's pattern remains untouched.

#### Mandatory Span Attributes

Per OTEL Messaging Semantic Conventions:

| Attribute | Source | Span |
|---|---|---|
| `messaging.system` | provider name (kafka/rabbitmq/azureservicebus) | Both |
| `messaging.destination.name` | `EnvelopeHeaders.Topic` | Both |
| `messaging.operation` | `publish` / `process` | Both |
| `messaging.message.id` | `EnvelopeHeaders.MessageId` | Both |
| `messaging.message.conversation_id` | `EnvelopeHeaders.CorrelationId` | Both |
| `messaging.kafka.partition` | (Kafka) partition number | Provider-specific |
| `dsr.message.type` | `EnvelopeHeaders.MessageType` (URN) | Both |
| `dsr.message.schema_version` | `EnvelopeHeaders.SchemaVersion` | Both |
| `dsr.message.delivery_attempt` | `EnvelopeHeaders.DeliveryAttempt` | Process span only |

**Cardinality budget:** `message_type` is bounded (closed set known at
deploy); `consumer` and `topic` are bounded. **NO `userId`/`tenantId`
on metrics tags.** Trace attributes carry those.

#### Log Schema (canonical structured fields)

Every middleware emits `ILogger<>` entries with:

| Field | Source |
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

#### Log Levels (canonical)

| Event | Level |
|---|---|
| Publish enqueue | Debug |
| Publish dispatch success | Debug |
| Publish dispatch failure (will retry) | Warning |
| Publish dispatch failure (DLQ) | Error |
| Consume start / stop | Information |
| Handler success | Debug |
| Handler failure (will retry) | Warning |
| Handler failure (DLQ) | Error |
| Duplicate suppressed | Debug |
| Pipeline misconfiguration (startup) | Critical |

#### Health Checks (registered per provider)

| Check name | Purpose |
|---|---|
| `eda.broker.<provider>` | Broker reachable + auth OK |
| `eda.outbox.<store>` | `LeasePendingAsync` succeeds; depth < threshold |
| `eda.consumer.<consumerName>` | Host running; lag < SLO |

### 4.3 CONSOLIDATION

Observability is **enforced by design**: the `Published`/`Consumed`
counters live on `EdaMeters` singleton and are emitted by the `EventBus`
and `ConsumerRouter` directly — they are NOT in optional middleware.
Disabling `MetricsMiddleware` removes only the per-handler histograms.

### 4.4 REVIEW (REVIEW_AGENT)

| Check | Status | Notes |
|---|---|---|
| OTEL semconv (messaging.*) attributes | PASS | Pinned to spec v1.27 (Q3 RESOLVED) |
| Cardinality bounded | PASS | No userId/tenantId on metric tags |
| Mandatory signals not optional | PASS | Counters live on `EdaMeters`; middleware adds histograms only |
| Log schema documented | PASS | Table above |

### 4.5 EDA IMPACT

- **Enables.** Distributed tracing end-to-end (publisher → broker → consumer);
  AI Operability §19 anomaly detectors (§19.5) read these metrics directly.
- **Depends on this.** Stability layer §21 — every controller and detector
  reads these meters.
- **Breaks if incorrect.** Missing trace propagation would break end-to-end
  diagnostics; cardinality explosion would break the metric backend.

---

## PHASE 5 — Reliability & Resilience (SAFETY_AGENT, STABILITY_AGENT)

### 5.1 PLANNING

**To produce:** Delivery guarantees, retry policy, DLQ contract,
idempotency layers, poison handling, failure-mode matrix.

### 5.2 EXECUTION

#### Delivery Guarantees

| Guarantee | EDA default | Achieved via |
|---|---|---|
| At-most-once | No | Direct `IEventPublisher` w/o outbox (test only) |
| **At-least-once** | **Yes** | Outbox + dispatcher + broker ack |
| Exactly-once (effective) | Opt-in | At-least-once + `IInboxStore` dedup |
| Exactly-once (transactional, e.g. Kafka EOS) | Opt-in | Provider-specific; documented per provider |

**Default = at-least-once + inbox = effective exactly-once.** Handlers
are required to be idempotent regardless (race window between TX commit
and inbox write).

#### Retry Policy

```csharp
public sealed class ExponentialBackoffRetryPolicy(
    IOptions<RetryPolicyOptions> options,
    TimeProvider timeProvider) : IRetryPolicy
{
    public RetryDecision Evaluate(int attempt, Exception? ex, Result? result)
    {
        var opts = options.Value;
        if (attempt > opts.MaxAttempts)
            return new(RetryAction.DeadLetter, TimeSpan.Zero,
                       $"MaxAttempts ({opts.MaxAttempts}) exceeded");

        // Poison classifier → DLQ
        // (delegated to IPoisonClassifier composed in middleware)

        var baseMs = opts.BaseDelay.TotalMilliseconds * Math.Pow(2, attempt - 1);
        var jittered = baseMs * (1 + (Random.Shared.NextDouble() - 0.5) / 2);
        var delay = TimeSpan.FromMilliseconds(Math.Min(jittered, opts.MaxDelay.TotalMilliseconds));
        return new(RetryAction.Retry, delay, $"Attempt {attempt} of {opts.MaxAttempts}");
    }
}

public sealed class RetryPolicyOptions
{
    public int MaxAttempts { get; set; } = 5;
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromSeconds(2);
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromMinutes(5);
}
```

Default schedule (BaseDelay=2s, jitter ±25%):

| Attempt | Delay |
|---|---|
| 1 | 0 |
| 2 | 2–3s |
| 3 | 4–6s |
| 4 | 8–12s |
| 5 | 16–24s |
| 6+ | DLQ |

**Q5 RESOLVED (blueprint §15.2).** In-process retry (dispatcher loops)
is the v1 default. Broker-native retry topics (Kafka) ship as opt-in in
v1.2 via `EDA.Kafka.RetryTopics` sub-package.

#### DLQ Contract

| Trigger | Action |
|---|---|
| Retry attempts exhausted | `MoveToDeadLetterAsync` |
| Deserialization failure | DLQ immediately (poison) |
| Schema version unknown after upcasting | DLQ |
| `IPoisonClassifier.Classify(...).IsPoison == true` | DLQ |

**DLQ topology:** per-topic DLQ. Naming: `<topic>.dlq`. **Re-drive is an
operator action** (CLI/admin tooling), never automatic. Anti-pattern
D1 from blueprint §14.4.

#### Three Idempotency Layers (Composed)

1. **Outbox idempotency key** — prevents duplicate enqueues of the same
   logical event (e.g. command retried by API).
2. **Broker dedup** — Kafka producer idempotency, RabbitMQ publisher
   confirms; provider-specific opt-in.
3. **Inbox dedup** — receiver-side, enforced by `IInboxStore`. The
   only one EDA *guarantees*; the others reduce duplicate volume.

`MessageId` (UUIDv7) is the dedup key across all three layers.

#### Failure Mode Matrix

| Failure | Pre-commit | Post-commit, pre-dispatch | Post-dispatch, pre-ack | Post-ack |
|---|---|---|---|---|
| Process crash | Aggregate write rolled back; no enqueue | Outbox row exists; dispatcher retries on restart | Broker may have received; idempotent producer dedupes | Already delivered; safe |
| Broker down | (N/A — outbox absorbs) | Dispatcher retries with backoff | Same | Same |
| Inbox down | (N/A) | (N/A) | (N/A) | Consumer cannot dedup → fail-closed (nack + retry) |
| Slow consumer | (N/A) | Outbox depth grows → alert | Broker lag grows → alert | (N/A) |

**Fail-closed default.** If any infrastructure is uncertain, retry.
Never silently drop a message.

### 5.3 CONSOLIDATION

Reliability is the composition of: durable outbox + retrying dispatcher
+ inbox dedup + poison classifier + retry policy. All five components
are independently registered, tested, and observable.

### 5.4 REVIEW (REVIEW_AGENT)

| Check | Status | Notes |
|---|---|---|
| At-least-once is default and reachable | PASS | Outbox required for production; analyzer EDAAI009 |
| DLQ never auto-drained | PASS | Re-drive is CLI-only (`eda.dlq.replay`) |
| Inbox-down → fail-closed | PASS | RetryClassifierMiddleware nacks on inbox failure |
| Poison classifier is replaceable | PASS | `IPoisonClassifier` interface; default implementation provided |

### 5.5 EDA IMPACT

- **Enables.** Production-grade messaging without bespoke retry code in
  every consumer.
- **Depends on this.** AI feedback loop (§19.5) — anomaly signals
  derive from these telemetry surfaces.
- **Breaks if incorrect.** Inbox dedup race windows would cause
  duplicate side effects in payment/billing handlers.

---

## PHASE 6 — Configuration & Composition Root (APPLICATION_AGENT, AI_AGENT)

### 6.1 PLANNING

**To produce:** Fluent registration API, multi-bus support, options
binding, startup validation.

### 6.2 EXECUTION

#### Composition Root API

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Configuration;

public static class EdaServiceCollectionExtensions
{
    /// <summary>Register a logical EDA bus.</summary>
    public static IServiceCollection AddEda(
        this IServiceCollection services,
        string busName,
        Action<IEdaBuilder> configure);

    /// <summary>Convenience: register the "default" bus.</summary>
    public static IServiceCollection AddEda(
        this IServiceCollection services,
        Action<IEdaBuilder> configure)
        => AddEda(services, "default", configure);
}

public interface IEdaBuilder
{
    string BusName { get; }
    IServiceCollection Services { get; }

    IEdaBuilder UseSerializer<TSerializer>()
        where TSerializer : class, IEventSerializer;

    IEdaBuilder UseTopicResolver<TResolver>()
        where TResolver : class, ITopicResolver;

    IEdaBuilder ConfigureConsumerPipeline(Action<EdaConsumerPipelineOptions> configure);
    IEdaBuilder ConfigureRetry(Action<RetryPolicyOptions> configure);
    IEdaBuilder ConfigureOutboxDispatcher(Action<OutboxDispatcherOptions> configure);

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

public abstract class EdaTransportBuilder
{
    public abstract string ProviderName { get; }
    internal abstract void Build(IEdaBuilder edaBuilder);
}

public sealed class EventMappingBuilder<TEvent> where TEvent : IIntegrationEvent
{
    public EventMappingBuilder<TEvent> WithTopic(string topic);
    public EventMappingBuilder<TEvent> WithSchemaVersion(int version);
    public EventMappingBuilder<TEvent> AddUpcaster<TUpcaster>()
        where TUpcaster : class, IEventUpcaster<TEvent>;
    public EventMappingBuilder<TEvent> PublishAlsoAs<TOther>(Func<TEvent, TOther> map)
        where TOther : IIntegrationEvent;       // dual-publish helper for breaking changes
}

public sealed class ConsumerMappingBuilder
{
    public ConsumerMappingBuilder WithName(string consumerName);
    public ConsumerMappingBuilder WithGroup(string consumerGroup);
    public ConsumerMappingBuilder WithConcurrency(int concurrency);
    public ConsumerMappingBuilder RequiresOrdering(bool required = true);
}
```

**Fluent grammar discipline (matches ASP.NET Core convention):**

| Verb | Meaning |
|---|---|
| `Use*` | Singletons (one per bus) |
| `Add*` | Collections (multiple allowed) |
| `Map*` | Declarations (event ↔ topic, event ↔ consumer) |
| `Configure*` | Option mutation |

#### `EdaConsumerPipelineOptions`

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Configuration;

public sealed class EdaConsumerPipelineOptions
{
    public bool UseValidation { get; set; } = true;
    public bool UseLogging { get; set; } = true;
    public bool UseMetrics { get; set; } = true;
    public bool UseInboxIdempotency { get; set; } = true;
    // TraceContext, ExceptionHandling, RetryClassifier are mandatory.
}
```

#### `EdaOptions` (per bus)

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

Bound from configuration via `IConfiguration` section path
`Dsr:Eda:<BusName>`.

#### Startup Validation (`IValidateOptions<EdaOptions>`)

| Misconfiguration | Detected at | Action |
|---|---|---|
| Event mapped to no topic | Startup | Fail fast |
| Two consumers for same `(busName, eventType, group)` | Startup | Fail fast |
| Outbox configured but no persistence outbox provider registered | Startup | Fail fast |
| Inbox configured but no store registered | Startup | Fail fast |
| Provider declares `RequiresOrdering` but cannot guarantee | Startup | Fail fast |
| `MessageType` URN does not match `^urn:[a-z0-9-]+(:[a-z0-9-]+)+$` | Startup | Fail fast |
| Two events declare the same `MessageType` URN | Startup | Fail fast |
| Serializer mismatch between publisher and consumer | First message | DLQ + alert |
| Schema version unknown after upcasting | First message | DLQ + alert |

#### Multi-Bus Resolution (.NET Keyed Services)

```csharp
services.AddEda("orders", b => b.AddTransport<KafkaTransportBuilder>(...) /* ... */);
services.AddEda("billing", b => b.AddTransport<RabbitMqTransportBuilder>(...) /* ... */);

// Inject directly:
public sealed class Foo([FromKeyedServices("orders")] IEventBus ordersBus) { }

// Or via factory:
public sealed class Bar(IEventBusFactory factory)
{
    private readonly IEventBus _orders = factory.Get("orders");
}
```

### 6.3 CONSOLIDATION

Composition is **fluent, AI-discoverable, and validated at startup**. A
single `AddEda(name, b => ...)` call wires everything; misconfiguration
fails fast with actionable error messages.

### 6.4 REVIEW (REVIEW_AGENT)

| Check | Status | Notes |
|---|---|---|
| One method to register, AI-discoverable | PASS | `AddEda(...)` is the only entry point |
| No assembly scanning for handlers | PASS | Explicit `MapConsumer<TEvent, TConsumer>()` |
| No boolean parameters in public API | PASS | Options records / fluent builders |
| Multi-bus first-class | PASS | Keyed services + factory |
| Validation surfaces misconfig at startup | PASS | `IValidateOptions<EdaOptions>` table above |

### 6.5 EDA IMPACT

- **Enables.** Single discovery target for "how do I register EDA?";
  prevents the "buried-conventions" anti-pattern.
- **Depends on this.** Provider packages — they all extend
  `IEdaBuilder.AddTransport<...>`.
- **Breaks if incorrect.** Multiple competing registration extension
  methods would lead to "two correct answers" (C3 anti-pattern).

---

## PHASE 7 — Provider Model (INFRASTRUCTURE_AGENT, REVIEW_AGENT)

### 7.1 PLANNING

**To produce:** Provider plugin contract, conformance checklist, ACL
discipline, v1 provider list.

### 7.2 EXECUTION

#### Provider Plugin Contract

A provider is **one NuGet package** that:

1. References **only** `EDA.Abstractions` + Microsoft.Extensions.* + the
   broker SDK. Never EDA core, never another provider.
2. Implements `IEventPublisher` and `IConsumerHost`.
3. Provides a `<Name>TransportBuilder : EdaTransportBuilder` for fluent
   registration.
4. Exposes one extension method on `IEdaBuilder`:
   `AddXxxTransport(this IEdaBuilder, Action<XxxOptions>)`.
5. Ships a **conformance test fixture** consuming the shared
   `EDA.Conformance` xUnit collection.
6. Registers a health check `eda.broker.<provider>`.

#### Provider Contract Checklist (every cell MUST be ✓ to ship)

| # | Requirement | Verified by |
|---|---|---|
| 1 | Translate `EnvelopeHeaders` ↔ broker headers without loss | Round-trip conformance test |
| 2 | Honor `PartitionKey` (or fail registration if unsupported) | Conformance ordering test |
| 3 | At-least-once delivery semantics | Conformance failure-injection test |
| 4 | W3C trace context propagation | Conformance distributed-trace test |
| 5 | Health check `eda.broker.<provider>` registered | Conformance health-endpoint test |
| 6 | Provider exceptions mapped → `Result` (no exceptions on `IEventPublisher`) | Conformance test |
| 7 | Broker-reported lag exposed via `dsr.eda.consumer.lag` (when broker provides it) | Conformance metric assertion |
| 8 | Document semantic gaps in provider README | Manual review (REVIEW_AGENT gate) |

A provider failing any item is **not certified** and may not ship.

#### Anti-Corruption Layer Discipline

```
Broker SDK type  ←→  Provider-internal adapter (sealed, internal)  ←→  EventEnvelope<T>
   (private)             (private)                                       (public abstraction)
```

**Provider-specific types** (`Confluent.Kafka.ConsumeResult<TKey,TValue>`,
`RabbitMQ.Client.BasicDeliverEventArgs`, etc.) **MUST NOT** appear in any
signature visible to EDA core or other providers.
`governance/abstraction-leakage-detector` enforces.

#### Header Mapping (Wire Convention)

| `EnvelopeHeaders` field | Wire header (every provider) |
|---|---|
| `MessageId` | `dsr.message-id` |
| `MessageType` | `dsr.message-type` |
| `SchemaVersion` | `dsr.schema-version` |
| `CorrelationId` | `dsr.correlation-id` |
| `CausationId` | `dsr.causation-id` |
| `UserId` | `dsr.user-id` |
| `TenantId` | `dsr.tenant-id` |
| `Source` | `dsr.source` |
| `TraceParent` | `traceparent` (W3C) |
| `TraceState` | `tracestate` (W3C) |
| `Baggage` | `baggage` (W3C) |
| `ContentType` | `content-type` |
| `ContentEncoding` | `content-encoding` |
| `OccurredAtUtc` | `dsr.occurred-at` (RFC 3339) |
| `EnqueuedAtUtc` | `dsr.enqueued-at` |
| `ExpiresAtUtc` | `dsr.expires-at` |
| `DeliveryAttempt` | `dsr.delivery-attempt` |
| `IdempotencyKey` | `dsr.idempotency-key` |
| `Subject` | `dsr.subject` |
| `PartitionKey` | (broker-native: Kafka key, RMQ x-partition-key, ASB session) |
| `Extensions[*]` | `dsr.ext.<key>` |

This mapping is the **wire contract** subject to ApiCompat.

#### v1 Providers

| Provider | Package | Status | Conformance |
|---|---|---|---|
| Kafka (Confluent.Kafka) | `Dsr.Architecture.Infrastructure.EDA.Kafka` | v1.0 | Required |
| RabbitMQ (RabbitMQ.Client) | `Dsr.Architecture.Infrastructure.EDA.RabbitMQ` | v1.0 | Required |
| In-Memory (testing only) | `Dsr.Architecture.Infrastructure.EDA.InMemory` | v1.0 | Required |
| Azure Service Bus | `Dsr.Architecture.Infrastructure.EDA.AzureServiceBus` | v1.1 | Required |
| AWS SNS/SQS | `Dsr.Architecture.Infrastructure.EDA.Aws` | v1.2 | Required |

#### Outbox Providers v1

| Persistence | Package | Strategy |
|---|---|---|
| EF Core | `EDA.Outbox.EntityFramework` | `OutboxMessage` entity; UoW participation |
| MongoDB | `EDA.Outbox.Mongo` | Existing `outbox` collection; session participation |
| Dapper | `EDA.Outbox.Dapper` (v1.1) | `outbox` table per supported dialect |

The existing `Persistence.Mongo.Outbox.*` types are **deprecated** in
favor of these. Deprecation pipeline in §11 below.

### 7.3 CONSOLIDATION

Providers are **truly pluggable**: a new provider is a new csproj that
implements two interfaces and ships one fluent registration method. The
conformance suite runs against any provider unmodified.

### 7.4 REVIEW (REVIEW_AGENT)

| Check | Status | Notes |
|---|---|---|
| No provider type in `EDA.Abstractions` | PASS | Wire-header map uses strings; no SDK types |
| Conformance suite is shared, not per-provider | PASS | `EDA.Conformance` xUnit collection |
| Two providers cannot reference each other | PASS | Dependency matrix in §1.2 A2 |
| Provider exceptions never escape | PASS | Item #6 of checklist |

### 7.5 EDA IMPACT

- **Enables.** Multi-broker support; new providers without changes to
  `EDA.Abstractions` or core; consistent wire format across brokers.
- **Depends on this.** End-to-end trace propagation, multi-bus tenant
  topologies, hybrid deployments.
- **Breaks if incorrect.** A provider leaking SDK types would cascade
  into every consumer's transitive graph (anti-pattern A1 from
  blueprint §14.1).

---

## PHASE 8 — Versioning & Schema Evolution (SAFETY_AGENT, INFRASTRUCTURE_AGENT)

### 8.1 PLANNING

**To produce:** Schema versioning rules, upcaster chain, dual-publish
helper, deprecation pipeline.

### 8.2 EXECUTION

#### Two-Layer Versioning

**Layer 1 — `SchemaVersion` integer.** Coarse-grained; bumped on any
non-additive change. Carried in `EnvelopeHeaders.SchemaVersion`.

**Layer 2 — Upcasters.** Fine-grained, per-version.

```csharp
public sealed class OrderPlacedV1ToV2Upcaster : IEventUpcaster<OrderPlacedV1>
{
    public int FromVersion => 1;
    public int ToVersion => 2;
    public OrderPlacedV1 Upcast(OrderPlacedV1 oldEvent, EnvelopeHeaders headers)
    {
        // Pure transformation; no I/O
        return /* derive V1 with v2 fields backfilled */;
    }
}
```

Registered via:
```csharp
b.MapEvent<OrderPlaced>(c => c
    .AddUpcaster<OrderPlacedV1ToV2Upcaster>()
    .AddUpcaster<OrderPlacedV2ToV3Upcaster>());
```

The runtime walks `v1 → v2 → v3` on deserialization. Failure to find a
chain → DLQ as poison.

#### Compatibility Tiers

| Change | Tier | Mechanism |
|---|---|---|
| Add optional field | Backward-compatible | Bump `SchemaVersion` minor (no consumer change required) |
| Remove field | **Breaking** | Dual-publish `vN` and `vN+1`, deprecate `vN`, remove after grace period |
| Rename field | **Breaking** | Same as remove-then-add |
| Change field type | **Breaking** | Same |
| Change `MessageType` URN | **Breaking** | Treated as a brand-new event (old continues) |

#### Dual Publishing Helper

```csharp
b.MapEvent<OrderPlacedV1>(c =>
    c.PublishAlsoAs<OrderPlacedV2>(MapV1ToV2));
```

The producer publishes both during the migration window (one outbox
row per target topic). Consumers migrate independently. The v1 topic
is deprecated and removed per the deprecation pipeline.

#### Deprecation Pipeline (Mandatory per CLAUDE.md §C.5)

Every removed event/topic/header field requires:

1. `[Obsolete("...", error: false)]` with replacement and removal version
2. Entry in `DEPRECATIONS.md` with `RemovalTargetUtc`
3. Dual-publish window of ≥ 1 minor version
4. Telemetry counter `dsr.eda.deprecated.published` to detect lingering use
5. Removal only after counter ≈ 0 for ≥ 1 minor

### 8.3 CONSOLIDATION

Schema evolution is **explicit, audited, and reversible until removal**.
Additive changes are zero-friction. Breaking changes go through a
documented dual-publish window.

### 8.4 REVIEW (REVIEW_AGENT)

| Check | Status | Notes |
|---|---|---|
| Field rename treated as remove + add | PASS | Documented |
| `MessageType` URN immutable | PASS | Renaming creates new event |
| Upcaster chain failure → DLQ | PASS | Poison handling §5.5 |
| `[Obsolete]` requires `DEPRECATIONS.md` entry | PASS | CLAUDE.md §C.5; analyzer enforces |

### 8.5 EDA IMPACT

- **Enables.** Long-term consumer compatibility; safe schema evolution
  without ad-hoc migrations.
- **Depends on this.** AI Operability flow F3 (§19.7.3) — schema migration.
- **Breaks if incorrect.** Removing an in-flight schema version would
  poison every consumer not updated yet.

---

## PHASE 9 — Performance & Hot Path (STABILITY_AGENT, INFRASTRUCTURE_AGENT)

### 9.1 PLANNING

**To produce:** Hot-path enumeration, allocation strategy, batching,
serialization, throughput targets, compiled-path stability.

### 9.2 EXECUTION

#### Hot Paths

1. **Publish enqueue** — O(serialize + 1 row insert)
2. **Outbox lease** — O(N rows fetched)
3. **Dispatch publish** — O(send + ack)
4. **Consumer deserialize + dedup + handle** — O(handler)

#### Allocation Strategy

| Type | Strategy |
|---|---|
| `EventEnvelope<T>` | Record (heap), one per message — accepted |
| `EnvelopeHeaders` | Record (heap), constructed once — accepted |
| Serialized bytes | `ReadOnlyMemory<byte>` — `ArrayPool<byte>` for ≥ 16 KB |
| Pipeline middleware chain | Pre-built per consumer at startup; closed-over delegates; **no LINQ on hot path** |
| Logging scopes | `ILogger.BeginScope` with struct dict; **no string concat** |

#### Batching

| Surface | Knob | Default |
|---|---|---|
| `IEventBus.PublishBatchAsync` | API | n/a |
| Outbox dispatch batch | `OutboxDispatcherOptions.BatchSize` | 100 |
| Provider-native producer batch | Provider option | varies |

Batching is **not implicit**. App code calling `PublishAsync` in a loop
gets one outbox row per call. Use `PublishBatchAsync` to coalesce.

#### Serialization Cost

- `System.Text.Json` source generators: required for high-throughput.
  Documented but not enabled by default (developer-experience trade-off).
- Avro / Protobuf: smaller payloads, schema resolution cost amortized.

#### Throughput Targets (non-binding reference baseline)

| Scenario | Target |
|---|---|
| Outbox enqueue (in-process) | < 1 ms p99 |
| Outbox dispatch publish (Kafka, batched 100) | > 10k msg/s per dispatcher |
| Consumer pipeline overhead (excl. handler) | < 0.5 ms p99 |
| Inbox dedup (Redis-backed) | < 1 ms p99 |

**Enforcement.** BenchmarkDotNet baselines per release (CLAUDE.md
K.3.5). Performance regressions are T1 reject-default.

### 9.3 CONSOLIDATION

The hot path is **closed-over delegate chains** built once at startup.
There is **no reflection, no LINQ, no string concat** between message
arrival and handler invocation.

### 9.4 REVIEW (REVIEW_AGENT)

| Check | Status | Notes |
|---|---|---|
| No reflection on hot path | PASS | Type registry is `Dictionary<string, Type>` lookup |
| Pipeline pre-built | PASS | `PipelineBuilder` at startup |
| ArrayPool used for large payloads | PASS | Threshold 16 KB |
| Targets documented (not binding) | PASS | Table above |

### 9.5 EDA IMPACT

- **Enables.** Production throughput on commodity hardware; predictable
  latency for SLO setting.
- **Depends on this.** Stability layer §21 controllers — they read these
  metrics.
- **Breaks if incorrect.** Allocations on the hot path would fail the
  blueprint's throughput targets and fight the stability controllers.

---

## PHASE 10 — Developer Experience (APPLICATION_AGENT, AI_AGENT)

### 10.1 PLANNING

**To produce:** Canonical publish/consume code, debugging tools,
testability, guardrails.

### 10.2 EXECUTION

#### Canonical Publish (Application Layer)

```csharp
public sealed class PlaceOrderHandler(
    IRepository<OrderId, Order> repo,
    IEventBus bus,
    IEventContextAccessor ctx)
    : IRequestHandler<PlaceOrderCommand, Result>
{
    public async Task<Result> Handle(PlaceOrderCommand cmd, CancellationToken ct)
    {
        var order = Order.New(cmd.CustomerId, cmd.Items, ctx.GetCurrent());
        var addResult = await repo.AddAsync(order, ct).ConfigureAwait(false);
        if (!addResult.IsSuccess) return addResult;

        return await bus.PublishAsync(
            OrderPlaced.From(order, ctx.GetCurrent()),
            cancellationToken: ct).ConfigureAwait(false);
    }
}
```

Guarantees from the framework:

- Existing `TransactionBehavior` commits aggregate + outbox row atomically.
- Outbox dispatcher publishes to broker eventually.
- Tracing/logging/metrics emitted automatically.
- Retries handled automatically.

The handler does **no infrastructure work**. This is the entire DX goal.

#### Canonical Consume

```csharp
public sealed class SendOrderConfirmation(IEmailService email)
    : IEventConsumer<OrderPlaced>
{
    public async Task<Result> HandleAsync(
        EventEnvelope<OrderPlaced> envelope,
        ConsumerContext context,
        CancellationToken ct)
    {
        await email.SendAsync(envelope.Body.CustomerEmail, ct).ConfigureAwait(false);
        return Result.Success();
    }
}
```

Registration:

```csharp
services.AddEda("orders", b => b
    .AddTransport<KafkaTransportBuilder>(k => k.BootstrapServers = "localhost:9092")
    .AddOutbox<EfOutboxStore>()
    .AddInbox<EfInboxStore>()
    .MapEvent<OrderPlaced>()
    .MapConsumer<OrderPlaced, SendOrderConfirmation>(c => c
        .WithName("send-order-confirmation")
        .WithGroup("notifications")
        .WithConcurrency(8)));
```

#### Five Canonical Flows (one correct answer each)

| Flow | Steps |
|---|---|
| **A — New event** | Create record extending `IntegrationEvent`; override `MessageType`; `b.MapEvent<NewEvent>()`; (opt.) `[Topic("...")]`. **Done.** |
| **B — New handler** | Class implements `IEventConsumer<TheEvent>`; inject deps; return `Result`; `b.MapConsumer<TheEvent, MyHandler>()`. **Done.** |
| **C — New transport** | New csproj refs `EDA.Abstractions`; implement `IEventPublisher`+`IConsumerHost`; add `<Name>TransportBuilder`; add extension; inherit `EdaConformanceTests`. **Done.** |
| **D — Additive schema change** | Add nullable field; bump `SchemaVersion`. **Done.** |
| **E — Breaking schema change** | Define `EventNameV2`; `IEventUpcaster<V1>` returning `V2`; `b.MapEvent<V1>(c => c.PublishAlsoAs<V2>(map))`; add `DEPRECATIONS.md` entry; after grace + zero deprecated counter, remove `V1`. **Done.** |

#### Debugging Tools (v1.0)

| Need | Tool |
|---|---|
| Trace a message end-to-end | OTEL distributed trace; `MessageId` is the join key |
| Inspect outbox depth | Health check + metric `dsr.eda.outbox.depth` |
| See last 100 published events | OTEL traces (no in-memory buffer; PII safety) |

**v1.1 admin CLI:**

| Need | Tool |
|---|---|
| Replay a DLQ message | `dotnet eda eda.dlq.replay --topic X --message-id ...` |
| Verify a consumer is registered | `dotnet eda eda.consumers.list` |

#### Testability

| Test type | Mechanism |
|---|---|
| Handler unit test | Construct handler, invoke `HandleAsync` — no infra needed |
| Pipeline test | `EDA.Testing` provides `TestEventBus` + `TestConsumerHost` |
| Conformance test | Shared `EDA.Conformance` xUnit collection |
| Integration test | Testcontainers per provider (Kafka/RMQ/etc.) |

**Forbidden in tests** (CLAUDE.md K.5): `Thread.Sleep`,
`DateTime.UtcNow` (use `TimeProvider`), `Environment.SetEnvironmentVariable`,
hardcoded connection strings, `new Random()` w/o seed, `async void`.

### 10.3 CONSOLIDATION

DX is governed by **one correct answer per task**. Five flows cover the
full lifecycle. Every misconfiguration produces a startup-time error.

### 10.4 REVIEW (REVIEW_AGENT)

| Check | Status | Notes |
|---|---|---|
| Handler is infra-agnostic | PASS | Only DI services injected |
| Five flows ≤ 10 steps each | PASS | All ≤ 5 steps |
| Test infra forbids `Thread.Sleep` | PASS | CLAUDE.md K.5 inherited |

### 10.5 EDA IMPACT

- **Enables.** Single mental model; LLMs and humans get it right first try.
- **Depends on this.** AI Operability §19 — flows are MCP `prompts/list`
  templates.
- **Breaks if incorrect.** "Two correct answers" undermines the AI-native
  promise.

---

## PHASE 11 — AI-Friendly Design (AI_AGENT, REVIEW_AGENT)

### 11.1 PLANNING

**To produce:** AI-comprehensible structure, skill manifest contract,
machine-readable artefacts, anti-ambiguity rules, LLM safety tests.

### 11.2 EXECUTION

#### AI-Comprehensible Structure (rules enforced)

| Rule | Enforced by |
|---|---|
| One concept per type, one type per file | Convention; PR review |
| Public types only in expected namespaces | Convention; analyzer EDAAI010 |
| Verb-prefixed builder methods (`Use`, `Add`, `Map`, `Configure`) | Convention; tested in `EDA.LlmSafety.Tests` |
| URN-based message types | Startup validation regex |
| File-scoped namespaces | `Directory.Build.props` |
| Hierarchies depth ≤ 2 | Convention; `cognitive-load-budget` skill |
| Every public method has XML doc summary ≤ 200 chars | `EDA.LlmSafety.Tests.DocSummaryLengthTest` |
| Every interface ≤ 8 members | `cognitive-load-budget` skill |
| No two types differ by ≤ 1 character | `EDA.LlmSafety.Tests.NameUniquenessTest` |

#### Skill Manifest (v1.0 ships with publish/consume/register subset)

The full §19/§20/§21 AI Operability layer is **v1.2** (separate PRs).
**v1.0 ships only:**

- `eda-skills.yaml` (hand-maintained for v1.0; source-generated v1.1+)
- `eda-events.json` JSON Schema catalog (source-generated v1.1+)
- `[Skill]` attribute available but not yet wired to a runtime registry
  (registry ships v1.2 in `EDA.AI` package)

This phasing is intentional: it lets v1.0 ship the messaging core with
no AI-runtime dependency while preserving the metadata so v1.2 can
wire it without code changes.

**v1.0 `eda-skills.yaml` (hand-maintained):**

```yaml
package: Dsr.Architecture.Infrastructure.EDA.Abstractions
version: 1.0.0
skills:
  - id: eda.publish
    surface: Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus.IEventBus.PublishAsync
    purpose: Publish a single integration event via the outbox.
    inputs:
      - { name: event,   type: IIntegrationEvent, required: true }
      - { name: options, type: PublishOptions,    required: false }
    outputs: [{ type: Result }]
    failure_modes: [validation_failed, serialization_failed, outbox_unavailable]
  - id: eda.publish-batch
    surface: Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus.IEventBus.PublishBatchAsync
    purpose: Publish a batch of integration events atomically into the outbox.
    inputs:
      - { name: events,  type: "IReadOnlyCollection<IIntegrationEvent>", required: true }
      - { name: options, type: PublishOptions, required: false }
    outputs: [{ type: Result }]
  - id: eda.declare-event
    surface: Dsr.Architecture.Infrastructure.EDA.Configuration.IEdaBuilder.MapEvent
    purpose: Register an integration event with topic mapping.
    inputs:
      - { name: TEvent, type: Type, required: true }
    outputs: [{ type: IEdaBuilder }]
  - id: eda.register-consumer
    surface: Dsr.Architecture.Infrastructure.EDA.Configuration.IEdaBuilder.MapConsumer
    purpose: Register a typed consumer for an integration event.
    inputs:
      - { name: TEvent,    type: Type, required: true }
      - { name: TConsumer, type: Type, required: true }
    outputs: [{ type: IEdaBuilder }]
  - id: eda.add-transport
    surface: Dsr.Architecture.Infrastructure.EDA.Configuration.IEdaBuilder.AddTransport
    purpose: Wire a broker transport provider package into a bus.
    inputs:
      - { name: TTransport, type: Type, required: true }
    outputs: [{ type: IEdaBuilder }]
  - id: eda.add-outbox
    surface: Dsr.Architecture.Infrastructure.EDA.Configuration.IEdaBuilder.AddOutbox
    purpose: Wire an outbox store implementation.
    inputs:
      - { name: TOutboxStore, type: Type, required: true }
    outputs: [{ type: IEdaBuilder }]
  - id: eda.add-inbox
    surface: Dsr.Architecture.Infrastructure.EDA.Configuration.IEdaBuilder.AddInbox
    purpose: Wire an inbox store implementation.
    inputs:
      - { name: TInboxStore, type: Type, required: true }
    outputs: [{ type: IEdaBuilder }]
  - id: eda.upcast-event
    surface: Dsr.Architecture.Infrastructure.EDA.Abstractions.Versioning.IEventUpcaster
    purpose: Transform an old integration event version to the current schema.
    inputs:
      - { name: oldEvent, type: IIntegrationEvent, required: true }
      - { name: headers,  type: EnvelopeHeaders,   required: true }
    outputs: [{ type: IIntegrationEvent }]
  - id: eda.diagnose-message
    surface: telemetry-only
    purpose: Look up a message's end-to-end lifecycle from MessageId.
    inputs:
      - { name: messageId, type: Guid, required: true }
    outputs: [{ type: DiagnosisReport }]
```

#### Anti-Ambiguity Rules (rejected patterns)

| Anti-pattern | Why rejected | What we do instead |
|---|---|---|
| Convention-only topic naming | LLM cannot predict actual topic | Convention with explicit `[Topic]` override; `eda-events.json` emits topology |
| Implicit handler discovery via assembly scan | LLM cannot enumerate registered consumers | Explicit `MapConsumer<T, C>()` |
| Method overloading on shape only | LLM picks wrong overload | Distinct names (`PublishAsync`/`PublishBatchAsync`) |
| Boolean parameters in public APIs | Unreadable | Options records |
| `dynamic` parameters | Defeats type-driven reasoning | Generic constraints |
| Reflection-based registration | Hidden runtime behavior | Source-generator + explicit registration |
| Side-effecting getters | Caller can't know without reading impl | Pure properties only |
| Exceptions as control flow | Hidden non-local exits | `Result` everywhere |
| Magic strings for topics in handler code | Refactor-unsafe | Topics derived from `MessageType` URN; resolved by `ITopicResolver` |
| Service locator | Hidden dependencies | Constructor injection only |

#### LLM Sanity-Check Tests (`EDA.LlmSafety.Tests`)

| Test | Asserts |
|---|---|
| `DocSummaryLengthTest` | Every public method's XML doc summary ≤ 200 chars |
| `InterfaceMemberCountTest` | Every interface has ≤ 8 members |
| `NameUniquenessTest` | No two public types differ by ≤ 1 char in name |
| `BuilderVerbConventionTest` | Methods on `IEdaBuilder` use only `Use*`/`Add*`/`Map*`/`Configure*` |
| `SkillManifestCoverageTest` | `eda-skills.yaml` covers every public method on `IEventBus`, `IEdaBuilder`, `IEventConsumer<T>` |
| `MessageTypeUrnPatternTest` | Every `IIntegrationEvent` `MessageType` matches `^urn:[a-z0-9-]+(:[a-z0-9-]+)+$` |

These run on every PR. Failures block merge.

### 11.3 CONSOLIDATION

The framework is **AI-comprehensible**: predictable naming, flat
hierarchies, explicit registration, machine-readable manifests. v1.0
ships the metadata; v1.2 ships the runtime registry that makes it
operable.

### 11.4 REVIEW (REVIEW_AGENT)

| Check | Status | Notes |
|---|---|---|
| One correct answer per skill | PASS | Skill manifest contract |
| No duplicate skills (same surface, different name) | PASS | Skill IDs are unique |
| Every skill maps to exactly one method | PASS | Manifest entry shape |

### 11.5 EDA IMPACT

- **Enables.** AI agents can publish/consume/register events without
  reading implementation; v1.2 AI Operability layer plugs in cleanly.
- **Depends on this.** All §19/§20/§21 layers (deferred to v1.2).
- **Breaks if incorrect.** Hidden conventions would force agents to
  read source — defeats the entire AI-native premise.

---

## PHASE 12 — AI Operability Layer (AI_AGENT, SAFETY_AGENT, STABILITY_AGENT) — v1.2 Plan

This phase covers the §19/§20/§21 layers from the source blueprint.
**v1.0 ships only the metadata seams** (Phase 11) so this layer can be
added later without changing the messaging core. The full design from
the source blueprint is reproduced as the v1.2 specification — it is
**ratified here unchanged**, with only the following execution
adjustments:

### 12.1 Adjustments from Source Blueprint

| § | Adjustment | Rationale |
|---|---|---|
| §19.1 | Five-step contract is **already the implementation plan** for `ISkillRegistry` | No change needed |
| §19.2 | `[Skill]` attribute ships in **v1.0** (in `EDA.Abstractions`); generator + registry in **v1.2** (`EDA.AI` + `EDA.AI.SourceGenerators`) | Splits attribute from runtime; allows v1.0 messaging without AI runtime |
| §19.4 | CLI / HTTP / MCP adapters all in **v1.2** | Each is a separate package; ship together but registered independently |
| §20.0 | §20.1–§20.6 ship in **v1.2** alongside §19.x | Composes with the registry; no value shipping separately |
| §21.0 | §21.1–§21.6 ship in **v1.3** | Requires §20.5 provenance store + ≥ 1 release of metric history for envelope baselines |

### 12.2 v1.2 Package Composition

```
EDA.Abstractions (v1.0+)            ←  unchanged; [Skill] attribute already present
    │
    ▼
EDA (v1.0+)                          ←  unchanged; emits OTEL
    │
    ▼
EDA.AI (v1.2)                        ←  NEW: ISkillRegistry, IMutationGuard, IDecisionProvenanceStore,
    │                                       ISnapshotProvider, ISkillLockManager, ISemanticInvariantEngine,
    │                                       ISkillCostEstimator, IBudgetEnforcer, ISkillVersionResolver,
    │                                       IShimRegistry, IPolicyVersionStore, IFenceableStore,
    │                                       ISkillIdempotencyStore, IConflictDetector
    ├──────────────┬────────────────┬──────────────┐
    ▼              ▼                ▼              ▼
EDA.AI.Mcp     EDA.AI.Cli      EDA.AI.Http    EDA.AI.Stability (v1.3)
                                                ├─  IStabilityEnvelopeRegistry, IZoneEvaluator
                                                ├─  IFeedbackLoopDetector, IAdaptiveThrottler
                                                ├─  IControlLoop<T>, PidController
                                                ├─  IStabilityValidationEngine
                                                └─  IEmergencyBrakeController, IBrakeRollbackPolicy

EDA.AI.SourceGenerators (v1.2)       ←  Roslyn generator → GeneratedSkillManifest.g.cs
EDA.AI.Analyzers (v1.0)              ←  EDAAI001..010 analyzers (some ship in v1.0; v1.2 adds skill-related)
```

### 12.3 v1.2 Five-Step Contract (ratified verbatim from blueprint §19.1)

```
Step 1. Resolve            (ISkillRegistry; from generated manifest)
Step 2. Validate input     (JSON Schema 2020-12)
Step 3. Mutation guard     (IMutationGuard; T0..T4 mapped per CLAUDE.md §B)
Step 4. Authorize          (IAuthorizationGate; capability claims)
Step 5. Execute:
   5.0a Brake check        (§21.6 in v1.3)
   5.0  Snapshot validate  (§20.1 in v1.2)
   5.1  Lease + idempotency (§20.2 in v1.2)
   5.2  Semantic invariant  (§20.3 in v1.2)
   5.3  Budget              (§20.4 in v1.2)
   5.3a Stability proof     (§21.5 in v1.3)
   5.4  [skill body — calls existing EDA API]
   5.5  Decision record     (§20.5 in v1.2)
   5.5a Throttler feedback  (§21.3 in v1.3)
   5.6  Release lease       (§20.2 in v1.2)
   5.7  Audit append        (§19 ISkillAuditLog)
```

### 12.4 v1.2 Execution Notes (per agent)

#### AI_AGENT — Manifest Generation Strategy

The source generator (v1.2) produces `GeneratedSkillManifest.g.cs` with:

- `ImmutableArray<SkillDescriptor> Skills` — sorted by `SkillId`
- `ImmutableDictionary<string, SkillDelegate> Dispatch` — static lookup
- Embedded JSON schemas (input/output) per skill
- `SkillTraceability` populated from Roslyn `Location` info
- `ThisAssembly.GitCommitSha` injected via MSBuild target

**Roslyn analyzer rules** (RS0001–RS0007 ship with the generator):

| Rule | Enforces |
|---|---|
| RS0001 | `[Skill]` only on public methods of public types |
| RS0002 | `SkillRegistry` body must not use `System.Reflection` |
| RS0003 | `[Skill]` `SafetyTier ≥ IrreversibleMutation` requires `RequiresConfirmation = true` |
| RS0004 | `[Skill]` `IsIdempotent = true` requires `IdempotencyKey` parameter or deterministic derivation |
| RS0005 | New types in `EDA.Abstractions` may not declare `SafetyTier > ReadOnly` |
| RS0006 | Skill ID matches `eda.<category>.<verb>` or `eda.<verb>` |
| RS0007 | (v1.3) `Admin` skills must not declare `[ThrottleSensitivity]` |

#### SAFETY_AGENT — Built-in Invariants v1.2

All 12 invariants from blueprint §20.3.4 ship in `EDA.AI` v1.2:

```
eda.invariants.event-ordering           HardBlock
eda.invariants.schema-monotonic         HardBlock
eda.invariants.schema-additive-only-on-minor  SoftBlock
eda.invariants.retry-bounds             HardBlock
eda.invariants.outbox-cotransactional   HardBlock
eda.invariants.no-direct-publish-in-prod HardBlock
eda.invariants.dlq-purge-quorum         SoftBlock
eda.invariants.consumer-concurrency-bounded SoftBlock
eda.invariants.deprecation-grace        HardBlock
eda.invariants.cross-bus-isolation      HardBlock
eda.invariants.tenant-isolation         HardBlock
eda.invariants.poison-loop-cap          HardBlock
```

#### STABILITY_AGENT — Default Envelopes v1.3

All 10 default envelope dimensions from blueprint §21.1.3 ship in
`EDA.AI.Stability` v1.3. Three built-in PID controllers from §21.4.3:

```
eda.control.retry-delay.tick      tunes RetryPolicyOptions.BaseDelaySeconds
eda.control.concurrency.tick      tunes ConsumerOptions.Concurrency
eda.control.replay-rate.tick      tunes DLQ replay budget
```

### 12.5 v1.2 / v1.3 Dependencies on v1.0

The v1.2 / v1.3 layers depend on the following v1.0 types being **stable
and available**:

| v1.0 surface | v1.2 / v1.3 use |
|---|---|
| `IEventBus.PublishAsync` | `eda.publish` skill body |
| `IEdaBuilder.MapEvent` / `MapConsumer` | `eda.declare-event` / `eda.register-consumer` skill bodies |
| `IOutboxStore.LeasePendingAsync` | `eda.outbox.lease` skill body |
| `EdaActivitySource` / `EdaMeters` | Anomaly detectors, controllers |
| `EdaConsumerPipelineOptions` | Live reconfig path (`eda.config.update`) |
| `EnvelopeHeaders.Topic` / `MessageId` | Diagnostics, DLQ skills |
| `IRetryPolicy` / `RetryPolicyOptions` | `eda.control.retry-delay.tick` controller |

This forces v1.0 to be **complete enough** that v1.2 needs no v1.0 API
changes.

### 12.6 REVIEW (REVIEW_AGENT)

| Check | Status | Notes |
|---|---|---|
| v1.2 / v1.3 plans require zero v1.0 API change | PASS | Mapping table above |
| `[Skill]` attribute available in v1.0 (preserves metadata) | PASS | Ships in `EDA.Abstractions` v1.0 |
| Five-step contract preserves §19 promise | PASS | Verbatim from blueprint §19.1 |
| Cardinal Rule 3 (wire protocol) preserved | PASS | `EnvelopeHeaders` field changes refused by `IMutationGuard` Tier T3 |

### 12.7 EDA IMPACT

- **Enables.** Full AI Operability + Autonomous Safety + Stability per
  blueprint §19–§21 promises, **without** forcing v1.0 consumers into
  an AI-runtime dependency.
- **Depends on this.** Source-generator-driven manifest; OTEL emission
  from v1.0; deterministic retry/poison classification.
- **Breaks if incorrect.** A v1.0 surface change post-ship would
  invalidate generated `skill-index.json` artifacts shipped in v1.2.

---

# Part II — Consolidated Architecture Package

## A. Solution Layout (v1.0 baseline)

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
│   │   ├── IEventBusFactory.cs
│   │   ├── IEventPublisher.cs
│   │   └── PublishOptions.cs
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
│   │   ├── RetryAction.cs
│   │   ├── IPoisonClassifier.cs
│   │   └── PoisonVerdict.cs
│   ├── AI/
│   │   ├── SkillAttribute.cs              (metadata only — no runtime in v1.0)
│   │   ├── SkillCategory.cs
│   │   ├── SkillSafetyTier.cs
│   │   └── SideEffectKind.cs
│   ├── eda-skills.yaml                    (hand-maintained v1.0; generated v1.1+)
│   ├── README.md
│   └── Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj
│
├── Dsr.Architecture.Infrastructure.EDA/
│   ├── Bus/
│   │   ├── EventBus.cs                    (internal sealed; implements IEventBus)
│   │   ├── EventBusFactory.cs             (internal sealed)
│   │   └── DefaultEventBus.cs             (the single per-bus implementation)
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
│   │   ├── OutboxDispatcher.cs            (BackgroundService)
│   │   └── OutboxDispatcherOptions.cs
│   ├── Routing/
│   │   ├── DefaultTopicResolver.cs
│   │   ├── ConsumerRouter.cs
│   │   └── EventTypeRegistry.cs
│   ├── Serialization/
│   │   ├── SystemTextJsonEventSerializer.cs
│   │   └── EventSerializerRegistry.cs
│   ├── Reliability/
│   │   ├── ExponentialBackoffRetryPolicy.cs
│   │   ├── RetryPolicyOptions.cs
│   │   └── DefaultPoisonClassifier.cs
│   ├── Configuration/
│   │   ├── EdaServiceCollectionExtensions.cs
│   │   ├── IEdaBuilder.cs
│   │   ├── EdaBuilder.cs                  (internal sealed)
│   │   ├── EdaTransportBuilder.cs         (abstract)
│   │   ├── EventMappingBuilder.cs
│   │   ├── ConsumerMappingBuilder.cs
│   │   ├── EdaOptions.cs
│   │   ├── EdaConsumerPipelineOptions.cs
│   │   └── EdaOptionsValidator.cs         (IValidateOptions<EdaOptions>)
│   ├── Telemetry/
│   │   ├── EdaActivitySource.cs
│   │   └── EdaMeters.cs
│   ├── HealthChecks/
│   │   └── OutboxHealthCheck.cs
│   ├── README.md
│   └── Dsr.Architecture.Infrastructure.EDA.csproj
│
├── Dsr.Architecture.Infrastructure.EDA.InMemory/
│   ├── InMemoryPublisher.cs
│   ├── InMemoryConsumerHost.cs
│   ├── InMemoryTransportBuilder.cs
│   └── Dsr.Architecture.Infrastructure.EDA.InMemory.csproj
│
├── Dsr.Architecture.Infrastructure.EDA.Outbox.Mongo/
│   ├── MongoOutboxStore.cs                (port of MongoOutboxRepository)
│   ├── MongoOutboxOptions.cs
│   ├── MongoOutboxIndexes.cs
│   └── Dsr.Architecture.Infrastructure.EDA.Outbox.Mongo.csproj
│
├── Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/
│   ├── EfOutboxStore.cs
│   ├── OutboxMessageEntity.cs
│   ├── OutboxModelConfiguration.cs
│   └── Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework.csproj
│
├── Dsr.Architecture.Infrastructure.EDA.Inbox.EntityFramework/
│   ├── EfInboxStore.cs
│   ├── InboxRecordEntity.cs
│   └── Dsr.Architecture.Infrastructure.EDA.Inbox.EntityFramework.csproj

tests/
├── Dsr.Architecture.Eda.Tests/                           (existing skeleton — extend)
│   ├── EventualConsistency/
│   ├── Idempotency/
│   ├── Retry/
│   └── Infrastructure/
├── Dsr.Architecture.Infrastructure.EDA.Abstractions.Tests/
├── Dsr.Architecture.Infrastructure.EDA.Tests/
├── Dsr.Architecture.Infrastructure.EDA.Conformance/      (xUnit collection — shared)
├── Dsr.Architecture.Infrastructure.EDA.InMemory.Tests/
├── Dsr.Architecture.Infrastructure.EDA.Outbox.Mongo.Tests/   (Testcontainers replica-set)
├── Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework.Tests/  (Testcontainers SQL Server)
├── Dsr.Architecture.Infrastructure.EDA.Inbox.EntityFramework.Tests/
└── Dsr.Architecture.Infrastructure.EDA.LlmSafety.Tests/
```

## B. Project Reference Graph (v1.0)

```
EDA.Abstractions
    └─ Dsr.Architecture.Domain (Events only)
    └─ Dsr.Architecture.Result

EDA
    └─ EDA.Abstractions
    └─ Dsr.Architecture.Application
    └─ Dsr.Architecture.Persistence.Abstractions
    └─ Microsoft.Extensions.{Logging,Options,DependencyInjection,Hosting}.Abstractions

EDA.InMemory
    └─ EDA.Abstractions

EDA.Outbox.Mongo
    └─ EDA.Abstractions
    └─ Dsr.Architecture.Infrastructure.Persistence.Mongo
    └─ Dsr.Architecture.TryCatch (for AddAsync resilience parity with existing)

EDA.Outbox.EntityFramework
    └─ EDA.Abstractions
    └─ Dsr.Architecture.Infrastructure.Persistence.EntityFramework

EDA.Inbox.EntityFramework
    └─ EDA.Abstractions
    └─ Dsr.Architecture.Infrastructure.Persistence.EntityFramework
```

**Forbidden references (enforced by `governance/dependency-direction-enforcer`):**

- `Dsr.Architecture.Domain → EDA.*` (any)
- `Dsr.Architecture.Application → EDA.*` (any) — Application uses
  `IEventBus` from EDA.Abstractions only via DI; no compile-time reference.
- `EDA.Abstractions → Application | Persistence.* | EventSourcing | EDA.*` (any)
- `EDA.<Provider> → EDA (core) | EDA.<other-Provider> | EDA.AI.*`

## C. csproj Templates

### C.1 EDA.Abstractions.csproj

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Authors>Jonathan Jimenez</Authors>
    <Company>Jonathan Jimenez</Company>
    <Description>
      Wire-contract abstractions for Dsr.Architecture.Infrastructure.EDA.
      Zero broker dependencies. Defines IIntegrationEvent, EventEnvelope,
      IEventBus, IEventConsumer, IOutboxStore, IInboxStore, and the AI
      Skill metadata attributes.
    </Description>
    <PackageTags>eda;event-driven;outbox;inbox;abstractions;wire-protocol;dsr-architecture</PackageTags>
    <Copyright>Copyright (c) 2026 Jonathan Jimenez</Copyright>
    <PackageLicenseExpression>MIT</PackageLicenseExpression>
    <PackageProjectUrl>https://github.com/RockerInt/DSR.Architecture</PackageProjectUrl>
    <PackageReadmeFile>README.md</PackageReadmeFile>
    <Version>1.0.0</Version>
  </PropertyGroup>

  <ItemGroup>
    <None Include="README.md"        Pack="true" PackagePath="" />
    <None Include="eda-skills.yaml"  Pack="true" PackagePath="content\" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\Dsr.Architecture.Domain\Dsr.Architecture.Domain.csproj" />
    <ProjectReference Include="..\Dsr.Architecture.Result\Dsr.Architecture.Result.csproj" />
  </ItemGroup>

</Project>
```

### C.2 EDA.csproj (core, replaces existing empty placeholder)

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Authors>Jonathan Jimenez</Authors>
    <Company>Jonathan Jimenez</Company>
    <Description>
      Transport-agnostic core for Dsr.Architecture.Infrastructure.EDA:
      EventBus implementation, consumer pipeline, outbox dispatcher,
      serialization registry, telemetry, and DI composition root.
    </Description>
    <PackageTags>eda;event-driven;outbox;dispatcher;pipeline;dsr-architecture</PackageTags>
    <Copyright>Copyright (c) 2026 Jonathan Jimenez</Copyright>
    <PackageLicenseExpression>MIT</PackageLicenseExpression>
    <PackageProjectUrl>https://github.com/RockerInt/DSR.Architecture</PackageProjectUrl>
    <PackageReadmeFile>README.md</PackageReadmeFile>
    <Version>1.0.0</Version>
  </PropertyGroup>

  <ItemGroup>
    <None Include="README.md" Pack="true" PackagePath="" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\Dsr.Architecture.Infrastructure.EDA.Abstractions\Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj" />
    <ProjectReference Include="..\Dsr.Architecture.Application\Dsr.Architecture.Application.csproj" />
    <ProjectReference Include="..\Dsr.Architecture.Persistence.Abstractions\Dsr.Architecture.Persistence.Abstractions.csproj" />
    <PackageReference Include="Microsoft.Extensions.Hosting.Abstractions" Version="10.0.*" />
    <PackageReference Include="Microsoft.Extensions.Diagnostics.HealthChecks.Abstractions" Version="10.0.*" />
    <PackageReference Include="FluentValidation" Version="12.*" />
    <PackageReference Include="OpenTelemetry.Api" Version="1.*" />
  </ItemGroup>

</Project>
```

## D. End-to-End Flow Walkthrough (canonical)

### D.1 Phase 1 — Domain Layer (no infra)

```csharp
public sealed class Order : AggregateRoot<OrderId>
{
    public Money Total { get; private set; }

    private Order(OrderId id) : base(id) { }

    public static Order New(CustomerId customer, IReadOnlyList<LineItem> items, EventMetadata metadata)
    {
        var order = new Order(OrderId.New());
        order.Total = Money.Sum(items.Select(i => i.Price));
        order.Validator.Against(order.Total.Amount, m => m > 0, "Total must be > 0");
        if (!order.Validate().IsSuccess) /* throw or return */;
        order.AddDomainEvent(new OrderPlacedDomainEvent(order.Id, order.Total, metadata));
        order.IncrementVersion();
        return order;
    }
}

public sealed record OrderPlacedDomainEvent(
    OrderId AggregateId,
    Money Total,
    EventMetadata Metadata)
    : DomainEvent(Metadata);
```

`OrderPlacedDomainEvent` is **internal**. Other modules in the same
process can subscribe via `IDomainEventDispatcher`. Cross-process
delivery requires the integration event below.

### D.2 Phase 2 — Application Layer (use case)

```csharp
public sealed record OrderPlaced : IntegrationEvent
{
    public override string MessageType => "urn:dsr:orders:order-placed";
    public required Guid OrderId { get; init; }
    public required decimal TotalAmount { get; init; }
    public required string TotalCurrency { get; init; }

    public static OrderPlaced From(Order order, EventMetadata metadata) => new()
    {
        OrderId = order.Id.Value,
        TotalAmount = order.Total.Amount,
        TotalCurrency = order.Total.Currency,
    };
}

public sealed class PlaceOrderHandler(
    IRepository<OrderId, Order> repo,
    IEventBus bus,
    IEventContextAccessor ctx)
    : IRequestHandler<PlaceOrderCommand, Result>
{
    public async Task<Result> Handle(PlaceOrderCommand cmd, CancellationToken ct)
    {
        var order = Order.New(cmd.CustomerId, cmd.Items, ctx.GetCurrent());
        var addResult = await repo.AddAsync(order, ct).ConfigureAwait(false);
        if (!addResult.IsSuccess) return addResult;

        return await bus.PublishAsync(
            OrderPlaced.From(order, ctx.GetCurrent()),
            cancellationToken: ct).ConfigureAwait(false);
    }
}
```

### D.3 Phase 3 — EDA Bus (envelope construction)

`IEventBus.PublishAsync` does **synchronously, in order**:

1. Resolve topic via `ITopicResolver` (URN → `dsr.orders.order-placed`)
2. Build `EnvelopeHeaders` from current `Activity` + `EventMetadata` +
   `IEventContextAccessor`
3. Validate event via FluentValidation (if registered)
4. Serialize body via `IEventSerializer` (default: `System.Text.Json`)
5. Call `IOutboxStore.EnqueueAsync(envelope)` — enlists in ambient UoW

No broker contact yet. Returns `Result.Success()` if enqueue succeeds.

### D.4 Phase 4 — Outbox Dispatcher (eventual)

```csharp
internal sealed class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<OutboxDispatcherOptions> options,
    ILogger<OutboxDispatcher> logger,
    TimeProvider timeProvider) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var opts = options.CurrentValue;
            await ProcessBatchAsync(opts, stoppingToken).ConfigureAwait(false);
            await Task.Delay(opts.PollInterval, timeProvider, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task ProcessBatchAsync(OutboxDispatcherOptions opts, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
        var publisher = scope.ServiceProvider.GetRequiredService<IEventPublisher>();
        var retry = scope.ServiceProvider.GetRequiredService<IRetryPolicy>();

        var leaseResult = await store.LeasePendingAsync(opts.BatchSize, opts.LeaseDuration, ct).ConfigureAwait(false);
        if (!leaseResult.IsSuccess) { /* log + continue */ return; }

        foreach (var record in leaseResult.Value!)
        {
            using var activity = EdaActivitySource.Source.StartActivity(
                $"{record.Envelope.Headers.Topic} publish",
                ActivityKind.Producer);
            activity?.SetTag("messaging.system", publisher.GetType().Name);
            activity?.SetTag("messaging.destination.name", record.Envelope.Headers.Topic);
            activity?.SetTag("messaging.message.id", record.MessageId);

            var publishResult = await publisher.PublishAsync(record.Envelope, ct).ConfigureAwait(false);

            if (publishResult.IsSuccess)
            {
                await store.MarkSentAsync(record.MessageId, ct).ConfigureAwait(false);
                EdaMeters.Published.Add(1, new("topic", record.Envelope.Headers.Topic),
                                            new("result", "ok"));
            }
            else
            {
                var decision = retry.Evaluate(record.DeliveryAttempt, exception: null, publishResult);
                if (decision.Action == RetryAction.DeadLetter)
                {
                    await store.MoveToDeadLetterAsync(record.MessageId,
                        decision.Reason ?? "exhausted", ct).ConfigureAwait(false);
                    EdaMeters.DeadLetters.Add(1, new("topic", record.Envelope.Headers.Topic),
                                                  new("reason", decision.Reason ?? "exhausted"));
                }
                else
                {
                    var nextAttempt = timeProvider.GetUtcNow().UtcDateTime + decision.Delay;
                    await store.MarkFailedAsync(record.MessageId,
                        publishResult.ErrorMessages.FirstOrDefault() ?? "unknown",
                        nextAttempt, ct).ConfigureAwait(false);
                    EdaMeters.Retries.Add(1, new("topic", record.Envelope.Headers.Topic));
                }
            }
        }
    }
}
```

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

### D.5 Phase 5 — Consumer (downstream service)

```csharp
public sealed class SendOrderConfirmation(IEmailService email)
    : IEventConsumer<OrderPlaced>
{
    public async Task<Result> HandleAsync(
        EventEnvelope<OrderPlaced> envelope,
        ConsumerContext context,
        CancellationToken ct)
    {
        // Idempotency: handler may be re-invoked under rare races even after inbox.
        var alreadySent = await email.WasAlreadySentAsync(envelope.Headers.MessageId, ct).ConfigureAwait(false);
        if (alreadySent) return Result.Success();

        var sendResult = await email.SendOrderConfirmationAsync(envelope.Body.OrderId, ct).ConfigureAwait(false);
        return sendResult.IsSuccess ? Result.Success() : sendResult;
    }
}
```

Runtime flow:

1. `KafkaConsumerHost` polls Kafka.
2. Reads `dsr.message-type` header → looks up CLR `Type` from
   `EventTypeRegistry`.
3. Calls `IEventSerializer.Deserialize(body, eventType)`.
4. Walks `IEventUpcaster<T>` chain if `dsr.schema-version < current`.
5. Builds `EventEnvelope<OrderPlaced>` from headers + body.
6. Hands to `ConsumerRouter.RouteAsync(envelope)`.
7. Router invokes pre-built middleware chain → handler.
8. Pipeline maps `Result` to ack/nack/DLQ.

### D.6 OTEL Trace Visualization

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

## E. Failure Handling Reference

### E.1 Retry Policies

Default `ExponentialBackoffRetryPolicy`:

```
Delay(attempt, base=2s) = min(base * 2^(attempt-1) * (1 + jitter), maxDelay)
jitter ∈ [-0.25, +0.25]
maxAttempts = 5  →  attempt 6 = DeadLetter
maxDelay    = 5 minutes
```

### E.2 DLQ Routing

| Trigger | Path |
|---|---|
| Retry exhausted | `IOutboxStore.MoveToDeadLetterAsync` (publish path) / `RetryClassifierMiddleware` (consume path) |
| Deserialization fail | DLQ immediately |
| Schema unknown after upcasting | DLQ (poison) |
| `IPoisonClassifier.Classify(...).IsPoison == true` | DLQ |

### E.3 Poison Message Handling

`DefaultPoisonClassifier` rules (in order):

```
if exception is JsonException or InvalidCastException or NotSupportedException → POISON
if exception is TimeoutException or HttpRequestException                       → RETRYABLE
if result.Status == ResultStatus.Invalid                                       → POISON
if result.Status == ResultStatus.NotFound                                      → POISON
if result.Status == ResultStatus.Conflict and Errors[0].Reason starts "POISON:" → POISON
if result.Status == ResultStatus.Unavailable                                   → RETRYABLE
default                                                                        → RETRYABLE (fail-closed)
```

## F. AI Operability Reference (v1.0 metadata; v1.2/v1.3 runtime)

### F.1 v1.0 Metadata Surfaces

- `eda-skills.yaml` — hand-maintained YAML, packed as content file
- `[Skill]` attribute — present on `IEventBus.PublishAsync` /
  `PublishBatchAsync`, on `IEdaBuilder.MapEvent` / `MapConsumer` /
  `AddTransport` / `AddOutbox` / `AddInbox`, and on
  `IEventUpcaster<T>.Upcast`. Attribute body unchanged at runtime in v1.0;
  reserved for the v1.2 source generator.

### F.2 v1.0 Skill Inventory (10 entries; matches `eda-skills.yaml`)

| Skill | API surface | Side-effect class | v1.2 SafetyTier |
|---|---|---|---|
| `eda.publish` | `IEventBus.PublishAsync` | `Publish (eventual)` | ReversibleMutation |
| `eda.publish-batch` | `IEventBus.PublishBatchAsync` | `Publish (eventual)` | ReversibleMutation |
| `eda.declare-event` | `IEdaBuilder.MapEvent<T>` | `ConfigChange (process restart)` | ReversibleMutation |
| `eda.register-consumer` | `IEdaBuilder.MapConsumer<T,C>` | `ConfigChange (process restart)` | ReversibleMutation |
| `eda.add-transport` | `IEdaBuilder.AddTransport<TBuilder>` | `ConfigChange (process restart)` | ReversibleMutation |
| `eda.add-outbox` | `IEdaBuilder.AddOutbox<TStore>` | `ConfigChange (process restart)` | ReversibleMutation |
| `eda.add-inbox` | `IEdaBuilder.AddInbox<TStore>` | `ConfigChange (process restart)` | ReversibleMutation |
| `eda.upcast-event` | `IEventUpcaster<T>` impl | `ConfigChange (process restart)` | ReversibleMutation |
| `eda.diagnose-message` | OTEL trace + outbox/inbox state read | `Read` | ReadOnly |
| `eda.topology.inspect` | (v1.2: generated `eda-topology.json`) | `Read` | ReadOnly |

The v1.2 layer adds **22 more skills** (DLQ, config, consumer lifecycle,
provenance, brake, controllers) per blueprint §19/§20/§21.

## G. Conformance Checklist (v1.0)

### Public Surface
- [ ] Every public type appears in `eda-skills.yaml` (if API-bearing)
- [ ] Every public method has XML doc summary ≤ 200 chars
- [ ] No public type has > 8 members
- [ ] Every public method returns `Result` / `Result<T>` / `Task<...>`
- [ ] No `dynamic`, no `Newtonsoft.Json`, no sync-over-async, no boolean parameters

### Architecture
- [ ] Provider concepts isolated to provider packages
- [ ] No reverse dependency (Application/Domain → EDA)
- [ ] All new abstractions justify against `Remove → Merge → Reuse → Add`
- [ ] `EDA.Abstractions` references only `Domain.Events` + `Result`

### Wire Protocol
- [ ] `EnvelopeHeaders` field changes documented as breaking
- [ ] `MessageType` URN unchanged (or treated as new event)
- [ ] `SchemaVersion` bumped per change rules
- [ ] Wire-header convention (table in §7.2) honored by every provider

### Reliability
- [ ] All publish paths route through outbox in production code
  (analyzer EDAAI009 enforces)
- [ ] Inbox dedup enabled by default for new consumers
- [ ] Retry / DLQ behavior documented per consumer

### Observability
- [ ] OTEL spans emit mandatory attributes (§4.2 table)
- [ ] Metrics use canonical instrument names from `EdaMeters`
- [ ] Logging uses canonical structured fields
- [ ] Per-tenant / per-user tags excluded from metric labels

### Testing
- [ ] New abstractions covered in `EDA.Abstractions.Tests`
- [ ] New providers extend `EdaConformanceTests`
- [ ] Integration tests use Testcontainers, not in-memory brokers
- [ ] No `Thread.Sleep`, no `DateTime.UtcNow`, seeded randomness
  (CLAUDE.md K.5)

### AI Usability
- [ ] New skills added to `eda-skills.yaml`
- [ ] (v1.1+) Generated `eda-events.json` reflects new events
- [ ] LlmSafety tests pass

---

# Part III — Final Validation

## V.1 Kafka Provider — Implementation Walk-Through

A v1.1 PR adds `Dsr.Architecture.Infrastructure.EDA.Kafka`. The
implementation is **mechanical** from the design above:

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Kafka;

public sealed class KafkaTransportBuilder : EdaTransportBuilder
{
    public override string ProviderName => "kafka";
    public string BootstrapServers { get; set; } = "";
    public string? SchemaRegistryUrl { get; set; }
    public bool EnableIdempotentProducer { get; set; } = true;
    public int? Acks { get; set; } = -1;     // all in-sync replicas
    public Dictionary<string, string> AdditionalConfig { get; } = [];

    internal override void Build(IEdaBuilder eda)
    {
        eda.Services.AddSingleton<IEventPublisher>(sp =>
            new KafkaPublisher(this, sp.GetRequiredService<IEventSerializerRegistry>(),
                               sp.GetRequiredService<ILogger<KafkaPublisher>>()));
        eda.Services.AddSingleton<IConsumerHost>(sp =>
            new KafkaConsumerHost(this, /* router, deserializer, etc. */));
        eda.Services.AddHostedService(sp => sp.GetRequiredService<IConsumerHost>() as IHostedService
                                          ?? throw new InvalidOperationException());
        eda.Services.AddHealthChecks().AddCheck<KafkaHealthCheck>("eda.broker.kafka");
    }
}

public static class KafkaEdaBuilderExtensions
{
    public static IEdaBuilder AddKafkaTransport(
        this IEdaBuilder builder,
        Action<KafkaTransportBuilder> configure)
        => builder.AddTransport<KafkaTransportBuilder>(configure);
}

internal sealed class KafkaPublisher(
    KafkaTransportBuilder options,
    IEventSerializerRegistry serializers,
    ILogger<KafkaPublisher> logger) : IEventPublisher
{
    public async Task<Result> PublishAsync(
        EventEnvelope<IIntegrationEvent> envelope, CancellationToken ct)
    {
        // 1. Map EnvelopeHeaders → Confluent.Kafka.Headers (per §7.2 table).
        // 2. Serialize via serializers.ForContentType(envelope.Headers.ContentType).
        // 3. ProduceAsync(topic, key=PartitionKey ?? null, value=bytes, headers).
        // 4. Translate exceptions → Result.Error / Result.Unavailable.
    }

    public Task<Result> PublishBatchAsync(...) { /* batch loop with internal flush */ }
}

internal sealed class KafkaConsumerHost : IConsumerHost, IHostedService
{
    public string ProviderName => "kafka";
    public string BusName { get; }

    public Task StartAsync(CancellationToken ct)
    {
        // 1. Subscribe to mapped topics for this bus.
        // 2. Spawn N=ConsumerOptions.Concurrency workers.
        // 3. Each worker: Consume → deserialize → ConsumerRouter.RouteAsync → ack/nack.
    }

    public Task StopAsync(CancellationToken ct)
    {
        // Graceful: signal workers, await drain, Close().
    }
}
```

**Conformance verified by `EDA.Conformance` xUnit collection** (8
items in §7.2 checklist). No EDA core change required.

## V.2 RabbitMQ Provider — Implementation Walk-Through

Symmetrical to Kafka. The differences are confined to the publisher
and host implementations:

- Headers → `IBasicProperties.Headers` (`Dictionary<string, object?>`)
- Partition key → `x-partition-key` header on a consistent-hash exchange
- Confirmations → `BasicAcks` / `BasicNacks` callbacks
- Health check → `eda.broker.rabbitmq` runs `IConnection.IsOpen` + a
  passive `QueueDeclare` against the management API

The conformance suite catches drift: ordering, header round-trip, trace
propagation, retry-then-DLQ all covered.

## V.3 End-to-End Flow Executable

The flow defined in §D is **directly executable**:

1. `Dsr.Architecture.Application` references `IEventBus` from
   `EDA.Abstractions` (transitively via `Microsoft.Extensions.DependencyInjection.Abstractions`
   — no compile-time `EDA.Abstractions` reference required because
   handlers receive `IEventBus` via constructor injection from the
   composition root).
2. The composition root wires:
   ```csharp
   services.AddApplicationServices(opts => { /* defaults */ });
   services.AddPersistenceEf(/* ... */);
   services.AddEda("orders", b => b
       .AddTransport<KafkaTransportBuilder>(k => k.BootstrapServers = "...")
       .AddOutbox<EfOutboxStore>()
       .AddInbox<EfInboxStore>()
       .MapEvent<OrderPlaced>()
       .MapConsumer<OrderPlaced, SendOrderConfirmation>(c => c
           .WithName("send-order-confirmation").WithGroup("notifications")));
   ```
3. A `PlaceOrderCommand` flows through the existing MediatR pipeline:
   Validation → Authorization → Logging → Metrics → ExceptionHandling
   → Idempotency → **Transaction (commits aggregate + outbox)** → Handler.
4. The outbox dispatcher publishes to Kafka.
5. The downstream `SendOrderConfirmation` consumer receives via Kafka,
   passes through TraceContext → Validation → Logging → Metrics →
   ExceptionHandling → InboxIdempotency → RetryClassifier → handler.

## V.4 Stability Under Load

| Scenario | Behavior |
|---|---|
| 10× publish burst | Outbox fills; dispatcher batches at `BatchSize=100`; broker queues; metric `dsr.eda.outbox.depth` rises but bounded by storage |
| Slow consumer | `dsr.eda.consumer.lag` rises; (v1.3) controller `eda.control.concurrency.tick` proposes scale; (v1.0) operator alert via lag SLO breach |
| Broker partition outage | Dispatcher retries with backoff; outbox depth grows; health check `eda.broker.kafka` flips Unhealthy; consumer host stops pulling on inhibit |
| Process crash mid-batch | Lease expires; next dispatcher reclaims; idempotent producer prevents broker-side duplicates; inbox dedup catches consumer-side dups |
| DLQ accumulation | (v1.0) operator alerted via metric; (v1.1) `eda.dlq.list/inspect/replay` CLI; (v1.3) feedback loop detector + brake |

**No architectural gaps identified for v1.0.** The §19/§20/§21 layers
defer additional safety guarantees to v1.2/v1.3 without changing v1.0's
contract.

---

# Part IV — Implementation Plan

## IV.1 Phased Build Sequence

| Phase | Deliverable | Packages |
|---|---|---|
| **Phase 0 — Hygiene** | Add `Directory.Build.targets` for SourceLink + GitVersion (centralized package versioning remains separate backlog item) | (none) |
| **Phase 1 — Abstractions** | Ship `EDA.Abstractions` with all wire types, `IPoisonClassifier`, `[Skill]` attribute | `EDA.Abstractions` |
| **Phase 2 — Core** | Ship `EDA` with `EventBus`, pipeline, `OutboxDispatcher`, telemetry, DI extensions | `EDA` |
| **Phase 3 — InMemory** | Ship `EDA.InMemory` for testing | `EDA.InMemory` |
| **Phase 4 — Outbox.Mongo (port)** | Port existing `Persistence.Mongo.Outbox` to `EDA.Outbox.Mongo`; mark old types `[Obsolete]` | `EDA.Outbox.Mongo` |
| **Phase 5 — Outbox.EF** | New EF Core outbox store | `EDA.Outbox.EntityFramework` |
| **Phase 6 — Inbox.EF** | EF Core inbox store | `EDA.Inbox.EntityFramework` |
| **Phase 7 — Conformance suite** | `EDA.Conformance` xUnit collection (Testcontainers) | `tests/EDA.Conformance` |
| **Phase 8 — LlmSafety tests** | Static-analysis tests | `tests/EDA.LlmSafety.Tests` |
| **Phase 9 — Documentation** | README per package, `eda-skills.yaml`, migration guide for `Persistence.Mongo.Outbox` consumers | per-package docs |
| **(v1.1) Phase A — Brokers** | Kafka + RabbitMQ providers; `EDA.Outbox.Dapper`; `EDA.Inbox.{Mongo,Redis}` | `EDA.Kafka`, `EDA.RabbitMQ`, `EDA.Outbox.Dapper`, `EDA.Inbox.Mongo`, `EDA.Inbox.Redis` |
| **(v1.1) Phase B — Source generators** | `EDA.AI.SourceGenerators` for `eda-events.json` + manifest; `EDA.Serialization.{Avro,Protobuf}` | `EDA.AI.SourceGenerators`, serialization sub-pkgs |
| **(v1.1) Phase C — Admin CLI** | Basic `dotnet eda` global tool (no skill registry yet) | `EDA.AI.Cli` (lightweight first cut) |
| **(v1.2) Phase D — AI Operability core** | `EDA.AI` package: `ISkillRegistry`, `IMutationGuard`, `IDecisionProvenanceStore`, `ISnapshotProvider`, lock manager, semantic engine, cost/budget, version resolver | `EDA.AI`, `EDA.AI.Mcp`, `EDA.AI.Http`, `EDA.AI.Analyzers` (rest) |
| **(v1.3) Phase E — Stability** | `EDA.AI.Stability`: envelopes, controllers, validator, brake | `EDA.AI.Stability` |

## IV.2 Per-Package Acceptance Criteria

| Package | Acceptance criteria |
|---|---|
| `EDA.Abstractions` | All types in §C.1; XML docs ≤ 200 chars; LlmSafety tests green; ApiCompat baseline captured; `eda-skills.yaml` matches surface |
| `EDA` | All types in §A; pipeline pre-builds at startup; `IValidateOptions<EdaOptions>` failures produce actionable messages; analyzer EDAAI008..010 ship |
| `EDA.InMemory` | Conformance suite passes; in-process FIFO ordering; no Testcontainers required |
| `EDA.Outbox.Mongo` | Conformance suite passes (Testcontainers replica-set); Mongo prototype deprecation pipeline initiated; migration guide complete |
| `EDA.Outbox.EntityFramework` | Conformance suite passes (Testcontainers SQL Server); UoW participation tested under concurrent load |
| `EDA.Inbox.EntityFramework` | Idempotency conformance: 2× delivery → 1× side effect; PurgeOlderThan tested |
| `EDA.Conformance` | 8-item provider checklist; round-trip header tests; failure-injection tests; trace-propagation tests |
| `EDA.LlmSafety.Tests` | All 6 tests in §11.2 green |

## IV.3 Deprecation Pipeline — `Persistence.Mongo.Outbox.*`

Per CLAUDE.md §C.5:

| Step | Target version |
|---|---|
| 1. Mark `IOutboxRepository`, `OutboxMessage`, `OutboxDispatcher`, `MongoOutboxRepository` `[Obsolete("Use Dsr.Architecture.Infrastructure.EDA.Outbox.Mongo equivalents", error: false)]` | First minor after EDA v1.0 |
| 2. Add `DEPRECATIONS.md` entry with `RemovalTargetUtc` (≥ 6 months) | Same release |
| 3. Provide migration guide doc `docs/Migrations/PersistenceMongoOutboxToEda.md` | Same release |
| 4. Add `dsr.eda.deprecated.outbox.invoked` counter (instrumented in shim) | Same release |
| 5. Promote to `[Obsolete(..., error: true)]` | Following minor |
| 6. Remove from source | Next major |

**Shim** (during deprecation): `Persistence.Mongo.Outbox.IOutboxRepository.AddAsync`
internally adapts to `EDA.Outbox.Mongo.MongoOutboxStore.EnqueueAsync`,
preserving `IClientSessionHandle` participation. Existing consumers
work unchanged during the grace window.

## IV.4 Risk Register & Mitigations (deltas from blueprint §15.1)

| # | Risk | Mitigation |
|---|---|---|
| R1 | Outbox extraction breaks existing Mongo consumers | Shim above; ≥ 1 minor grace window; migration guide |
| R2 | Domain ↔ integration event mapping boilerplate | Hand-written `From()` v1.0; opt-in source generator v1.1 |
| R3 | OTEL semconv churn | Pin to v1.27 for v1.0; revisit per release cycle |
| R4 | Provider parity drift | Conformance test gates; per-provider capability matrix in README |
| R5 | Schema registry coupling for Avro/Protobuf | Optional sub-package; not in core |
| R6 | Outbox dispatcher single-point throughput | Multi-instance dispatcher + lease-based partitioning (v1.1) |
| R7 | LLM-generated handlers forget idempotency | `InboxIdempotencyMiddleware` ON by default; doc + test pattern in `EDA.Testing` |
| R8 | `Result.IsPoison` not in framework Result | Convention `"POISON:"` prefix on `Error.Reason`; default classifier handles; avoids T3 framework change |
| R9 | net9.0 ↔ net10.0 TFM drift | EDA targets net10.0; Domain.Specifications/EventSourcing remain net9.0 (unchanged); EDA Abstractions only references types compatible across both |

## IV.5 Open Questions Resolved

| # | Question | Resolution |
|---|---|---|
| Q1 (blueprint §15.2) | UUIDv7 vs `Guid.NewGuid()` | UUIDv7 (`Guid.CreateVersion7`) |
| Q2 | CloudEvents binary vs structured | Binary mode (broker-native headers) |
| Q3 | `IEventBusFactory` worth the indirection? | Yes — multi-bus is cheap to support |
| Q4 | `EventEnvelope<T>` struct or record | Record (immutability + equality) |
| Q5 | Retries in-process or broker-native | In-process for v1; broker-native opt-in v1.2 |
| Q6 | Owning team for `EDA.Conformance` | Framework team; provider teams contribute fixtures |
| Q7 | Outbox `PurgeProcessedAsync` BackgroundService or operator | Operator-driven (admin CLI / cron) |

---

## V. ARCHITECTURE_BACKLOG.md Entries (proposed)

If this blueprint is accepted, add to `ARCHITECTURE_BACKLOG.md`:

```
EDA-001  Promote IOutboxStore to EDA.Abstractions
- Priority: High
- Category: Unification
- Removes: Persistence.Mongo.Outbox.IOutboxRepository (deprecated path)
- Adds: EDA.Abstractions.IOutboxStore + EDA.Outbox.Mongo
- Target: v2.0 (next major)

EDA-002  Promote IInboxStore to EDA.Abstractions
- Priority: High
- Category: New capability (no existing surface)
- Adds: EDA.Abstractions.IInboxStore + EDA.Inbox.{EF, Mongo, Redis}

EDA-003  Define EventEnvelope<T> + EnvelopeHeaders as wire protocol
- Priority: Critical
- Category: New public surface
- ApiCompat: Wire-protocol stability gate from v1.0

EDA-004  Ship Kafka and RabbitMQ providers with conformance suite
- Priority: High (v1.1)
- Category: Provider parity
- Conformance: shared xUnit collection in EDA.Conformance

EDA-005  Generate eda-skills.yaml + eda-events.json via source generator
- Priority: Medium (v1.1)
- Category: AI usability
- Mandatory in EDA.LlmSafety.Tests

EDA-006  Add IPoisonClassifier and DefaultPoisonClassifier
- Priority: High
- Category: Reliability
- Convention: "POISON:" prefix on Error.Reason; avoids Result T3 change

EDA-007  Roslyn analyzers EDAAI008..010 (immutability, namespace, direct-publish)
- Priority: High
- Category: Governance enforcement

EDA-008  AI Operability Core (EDA.AI + adapters)
- Priority: Medium (v1.2)
- Category: New capability
- Per blueprint §19/§20

EDA-009  Stability & Adaptive Control Layer (EDA.AI.Stability)
- Priority: Medium (v1.3)
- Category: New capability
- Per blueprint §21
```

---

## VI. Defining Promise (consolidated)

The four promises from blueprint §18, §19.10, §20.8, §21.8 are
preserved in execution staging:

> **§18 — Readability (v1.0).** Anyone (human or AI) can read
> `EDA.Abstractions` + `eda-skills.yaml` and understand how to publish,
> consume, and reason about every integration event without reading
> the implementation.
>
> **§19 — Operability (v1.2).** Any AI can operate the system through
> `ISkillRegistry`, with deterministic five-step contract, full audit,
> tier-gated mutation guard, and Cardinal-Rule preservation.
>
> **§20 — Safety (v1.2).** Every operation is multi-agent safe,
> evolution-proof, semantically invariant, cost-bounded, and provenance-
> recorded.
>
> **§21 — Stability (v1.3).** The system is a self-stabilizing closed-loop
> control system: knows its envelope, detects feedback amplification,
> throttles adaptively, smooths discrete changes via PID controllers,
> refuses unprovable changes, and brakes itself with deterministic rollback.

**End of ExecutionBlueprint.**
