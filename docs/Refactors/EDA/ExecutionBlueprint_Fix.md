# EDA Surgical Refactor — Execution Log

**Scope:** `Dsr.Architecture.Infrastructure.EDA` (Abstractions, EDA core, Outbox.EntityFramework, InMemory).
**Mode:** Surgical refactor. Behavior-preserving outside the three flaws below.
**Outcome:** All four EDA projects + EDA tests compile. Pipeline integrity preserved end-to-end.

---

## 1. Problems addressed

| # | Problem | Status |
|---|---------|--------|
| 1 | `EncodedIntegrationEvent` anti-pattern (envelope type violation) | ✅ Removed |
| 2 | `EventMappingBuilder` not wired (false API) | ✅ Wired (Option B) |
| 3 | `IEdaBuilder` collapsing (future scalability risk) | ✅ Documented + grouped (no public split) |

---

## 2. Architectural decisions

### 2.1 Envelope split (Refactor 1)

Two envelope types now coexist with strict, non-overlapping responsibilities:

| Type | Body | Used by | Crosses boundary? |
|------|------|---------|-------------------|
| `EventEnvelope<TEvent>` (typed) | `TEvent` (object) | `EventBus` only — publish-time | ❌ Never |
| `EventEnvelope` (transport, non-generic) | `ReadOnlyMemory<byte>` | Outbox · Dispatcher · Publisher · Broker · ConsumerHost · Pipeline | ✅ Always |

**Serialization boundary** is now exactly one place: `EnvelopeFactory.ToTransport`, called by `EventBus` immediately after building the typed envelope and before handing off to `IOutboxStore.EnqueueAsync`. After this point the payload is opaque bytes until the terminal handler in the consumer pipeline deserializes it.

This satisfies **RULE 2 — NO TYPE AMBIGUITY**: an event is either fully typed (publish-edge only) or binary (everywhere else). Never both. No fake `IIntegrationEvent` sentinel types exist anywhere in the system.

### 2.2 Event mapping wired — Option B chosen

> **Justification for Option B (full implementation) over Option A (remove):**
> Option A removes a public surface (`MapEvent`, `EventMappingBuilder<TEvent>` on `IEdaBuilder`) — a T3 breaking change. Option B is additive: introduces an internal `EventMappingRegistry` plus a small read-only `IEventMappingRegistry` contract; `MapEvent` now persists overrides into the registry, and `DefaultTopicResolver` consults it as the highest-priority resolution step. Per CLAUDE.md priority order (Compatibility > Consistency), Option B preserves the public surface and turns a non-functional API into a functional one.

`DefaultTopicResolver` resolution priority is now (highest → lowest):

1. `EventMappingBuilder.WithTopic(...)` override (per-event registration)
2. `[Topic("...")]` attribute on the event CLR type
3. URN convention `urn:dsr:<ctx>:<evt>` → `dsr.<ctx>.<evt>`

`EnvelopeFactory.BuildTyped` honors both `TopicOverride` (only when `PublishOptions.Topic` not supplied) and `SchemaVersionOverride` from the registry.

### 2.3 IEdaBuilder stability prep (Refactor 3)

No public split applied. Internal grouping documented inline as the seam for the future V2 split:

- **Core** — `BusName`, `Services`
- **Serialization** — `UseSerializer<T>`
- **Routing / Mapping** — `UseTopicResolver<T>`, `MapEvent<T>`
- **Reliability** — `ConfigureRetry`
- **Pipeline** — `ConfigureConsumerPipeline`
- **Transport** — `AddTransport<T>`
- **Persistence** — `AddOutbox<T>`, `AddInbox<T>`
- **Consumers** — `MapConsumer<TEvent, TConsumer>`

The XML-doc grouping is the contract V2 follows: each group becomes a sub-builder accessor on `IEdaBuilder`. The split is non-breaking — current methods stay as façades over the grouped accessors.

---

## 3. Files changed

### 3.1 Abstractions package (8 files)

| File | Change |
|------|--------|
| `Contracts/EventEnvelope.cs` | **Added** non-generic `EventEnvelope(EnvelopeHeaders, ReadOnlyMemory<byte>)`; kept generic `EventEnvelope<TEvent>` for publish-time |
| `Outbox/IOutboxStore.cs` | `EnqueueAsync` now takes non-generic `EventEnvelope` |
| `Outbox/OutboxRecord.cs` | `Envelope` is now non-generic `EventEnvelope` |
| `Bus/IEventPublisher.cs` | `PublishAsync` / `PublishBatchAsync` take non-generic `EventEnvelope` |
| `Pipeline/ConsumerDelegate.cs` | Delegate now takes non-generic `EventEnvelope` |
| `Pipeline/IConsumerMiddleware.cs` | `InvokeAsync` takes non-generic `EventEnvelope` |
| `Reliability/IPoisonClassifier.cs` | `Classify` takes non-generic `EventEnvelope` |
| `Configuration/IEdaBuilder.cs` | Added internal grouping XML-doc; reordered methods by concern; no member changes |
| `Configuration/EventMapping.cs` | **New** — resolved per-event mapping record |
| `Configuration/IEventMappingRegistry.cs` | **New** — read-only registry contract |

### 3.2 EDA core package (8 files)

| File | Change |
|------|--------|
| `Bus/EnvelopeFactory.cs` | Split `Build` → `BuildTyped` + `ToTransport`; consults mapping registry for topic / schema-version overrides |
| `Bus/EventBus.cs` | New ctor dep `IEventMappingRegistry`; calls `BuildTyped` + `ToTransport`; enqueues non-generic envelope |
| `Pipeline/Middleware/InboxIdempotencyMiddleware.cs` | Signature → non-generic envelope |
| `Pipeline/Middleware/RetryClassifierMiddleware.cs` | Signature → non-generic envelope |
| `Reliability/DefaultPoisonClassifier.cs` | Signature → non-generic envelope |
| `Routing/DefaultTopicResolver.cs` | Now takes `IEventMappingRegistry`; resolves with override → attribute → URN priority |
| `Configuration/EventMappingRegistry.cs` | **New** — concurrent-dict mutable impl of `IEventMappingRegistry` |
| `Configuration/EdaBuilder.cs` | Ctor takes `EventMappingRegistry`; `MapEvent` actually persists the mapping |
| `Configuration/EdaServiceCollectionExtensions.cs` | Registers registry as singleton (concrete + read-only contract); passes instance to `EdaBuilder` |

### 3.3 EF Outbox package (2 files)

| File | Change |
|------|--------|
| `EfOutboxStore.cs` | `EnqueueAsync(EventEnvelope)` stores `envelope.Body.ToArray()` directly (no re-serialization); `BuildRecord` returns plain `EventEnvelope(headers, payload)` — no `EncodedIntegrationEvent` sentinel |
| `EncodedIntegrationEvent.cs` | **DELETED** |

### 3.4 InMemory provider package (3 files)

| File | Change |
|------|--------|
| `InMemoryBroker.cs` | Channel type now `Channel<EventEnvelope>` (non-generic) |
| `InMemoryPublisher.cs` | Signatures → non-generic envelope |
| `InMemoryConsumerHost.cs` | No code change required — picks up the non-generic broker reader and the new `ConsumerDelegate` shape automatically |

### 3.5 Documentation (1 file)

| File | Change |
|------|--------|
| `docs/Refactors/EDA/ExecutionBlueprint_Fix.md` | **New** — this log |

---

## 4. End-to-end pipeline integrity (RULE 1 verification)

```
Domain Event
   ↓                                                        [TYPED]
EventBus.PublishAsync<TEvent>(event)
   ↓ EnvelopeFactory.BuildTyped       → EventEnvelope<IIntegrationEvent>
   ↓ EnvelopeFactory.ToTransport      → EventEnvelope (binary)
   ↓                                                        [BINARY — single boundary crossed]
IOutboxStore.EnqueueAsync(EventEnvelope)
   ↓ (caller's UoW commits)
[ROW PERSISTED: Payload bytes + HeadersJson]
   ↓
OutboxDispatcher.LeasePendingAsync → OutboxRecord(EventEnvelope, ...)
   ↓
IEventPublisher.PublishAsync(EventEnvelope)        e.g. InMemoryPublisher → channel
   ↓
ConsumerHost (e.g. InMemoryConsumerHost) reads EventEnvelope
   ↓
ConsumerDelegate(EventEnvelope, ConsumerContext, ct)
   ↓ middleware chain (Inbox → RetryClassifier → handler-terminal)
   ↓ terminal: serializerRegistry.ForContentType(envelope.ContentType)
   ↓           .Deserialize<TEvent>(envelope.Body.Span)
   ↓                                                        [TYPED again — for handler only]
IEventConsumer<TEvent>.HandleAsync(EventEnvelope<TEvent>, context, ct)
```

**Validation summary:**

- ✅ **Type safety** — single typed/binary boundary at each end; no fake event types persist between them.
- ✅ **Pipeline integrity** — every hop preserves `Headers` and `Body`; no link mutates the envelope.
- ✅ **Outbox correctness** — `EnqueueAsync` still co-transactional (no internal `SaveChangesAsync`); `LeasePendingAsync` still uses `RowVersion`-guarded lease loop; storage shape unchanged on the table (Payload bytes + HeadersJson columns).
- ✅ **Consumer compatibility** — handler still receives `EventEnvelope<TEvent>` typed; the deserialization point is the terminal of the per-consumer pipeline (composition layer's responsibility, unchanged).
- ✅ **No dead APIs** — `MapEvent` now functional; `EncodedIntegrationEvent` gone.

---

## 5. Breaking change analysis

**Scope:** `Dsr.Architecture.Infrastructure.EDA.*` packages. Downstream consumers of these packages are affected.

| Surface | Before | After | Severity |
|---------|--------|-------|----------|
| `EventEnvelope` (non-generic) | did not exist | new public record | **Additive** |
| `IOutboxStore.EnqueueAsync` | `EventEnvelope<IIntegrationEvent>` | `EventEnvelope` | **Breaking** for custom `IOutboxStore` implementations |
| `OutboxRecord.Envelope` | `EventEnvelope<IIntegrationEvent>` | `EventEnvelope` | **Breaking** for code reading the property |
| `IEventPublisher.PublishAsync` / `PublishBatchAsync` | `EventEnvelope<IIntegrationEvent>` | `EventEnvelope` | **Breaking** for custom transport providers |
| `ConsumerDelegate` | takes `EventEnvelope<IIntegrationEvent>` | takes `EventEnvelope` | **Breaking** for custom middleware / handlers |
| `IConsumerMiddleware.InvokeAsync` | `EventEnvelope<IIntegrationEvent>` | `EventEnvelope` | **Breaking** for custom middleware |
| `IPoisonClassifier.Classify` | `EventEnvelope<IIntegrationEvent>` | `EventEnvelope` | **Breaking** for custom classifiers |
| `EncodedIntegrationEvent` | public sealed class in EF outbox package | **REMOVED** | **Breaking** for any code pattern-matching on it |
| `IEdaBuilder.MapEvent` | declared but no-op | functional via `EventMappingRegistry` | **Behavioral fix** (no signature change) |
| `EventMapping` record | did not exist | new public record (Abstractions) | **Additive** |
| `IEventMappingRegistry` | did not exist | new public interface (Abstractions) | **Additive** |

**Migration notes for downstream consumers:**

1. Any custom `IOutboxStore` implementation must change `EnqueueAsync` to take non-generic `EventEnvelope`. Reading the body is now `envelope.Body` (bytes) instead of `envelope.Body` (typed event).
2. Any custom `IEventPublisher` (Kafka, RabbitMQ, etc.) must change `PublishAsync` to take non-generic `EventEnvelope`. Send `envelope.Body` bytes verbatim — no further serialization required.
3. Any custom `IConsumerMiddleware` must change `InvokeAsync` to take non-generic `EventEnvelope`. Headers access is identical (`envelope.Headers.*`).
4. Any code using `EncodedIntegrationEvent` (if any existed in downstream) must switch to reading `OutboxRecord.Envelope.Body` bytes directly.
5. Per-event topic / schema-version overrides previously declared via `MapEvent` were silent no-ops; they now take effect. Audit `MapEvent` calls to confirm intent.

**Recommended package version bumps (per CLAUDE.md SemVer rules):**

- `Dsr.Architecture.Infrastructure.EDA.Abstractions` → **major**
- `Dsr.Architecture.Infrastructure.EDA` → **major**
- `Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework` → **major**
- `Dsr.Architecture.Infrastructure.EDA.InMemory` → **major**

(Major because at least one method on a public abstraction changed shape and a public type was removed.)

---

## 6. Final architecture summary

```
┌─────────────────────────────────────────────────────────────────────┐
│  PUBLISH EDGE (typed)                                                │
│                                                                      │
│   IEventBus.PublishAsync<TEvent>(event)                              │
│     │                                                                │
│     ├─ FluentValidation                                              │
│     ├─ EnvelopeFactory.BuildTyped → EventEnvelope<IIntegrationEvent> │
│     │     consults: ITopicResolver, IEventMappingRegistry, options   │
│     ├─ EnvelopeFactory.ToTransport → EventEnvelope (BINARY) ◀── single serialization boundary
│     └─ IOutboxStore.EnqueueAsync(EventEnvelope) — co-transactional   │
└───────────────────────────────────────┬──────────────────────────────┘
                                        │
                                        ▼  (binary envelope, persisted)
┌─────────────────────────────────────────────────────────────────────┐
│  TRANSPORT (binary)                                                  │
│                                                                      │
│   OutboxDispatcher (hosted, polling)                                 │
│     │                                                                │
│     ├─ IOutboxStore.LeasePendingAsync → OutboxRecord(EventEnvelope)  │
│     ├─ IEventPublisher.PublishAsync(EventEnvelope)                   │
│     │      provider sends envelope.Body bytes verbatim               │
│     └─ MarkSent / MarkFailed / MoveToDeadLetter                      │
│                                                                      │
│   Provider transport (InMemory channel / Kafka / RabbitMQ / …)       │
└───────────────────────────────────────┬──────────────────────────────┘
                                        │
                                        ▼  (binary envelope, in flight)
┌─────────────────────────────────────────────────────────────────────┐
│  CONSUMER EDGE                                                       │
│                                                                      │
│   IConsumerHost reads EventEnvelope                                  │
│     │                                                                │
│     ├─ ConsumerDelegate(EventEnvelope, ConsumerContext, ct)          │
│     │     ├─ InboxIdempotencyMiddleware     (Headers only)           │
│     │     ├─ RetryClassifierMiddleware      (Headers + IPoisonClassifier)
│     │     └─ Terminal handler (composition-built)                    │
│     │           ├─ IEventSerializerRegistry.ForContentType(Body)     │
│     │           ├─ Deserialize<TEvent>(envelope.Body.Span)           │
│     │           └─ IEventConsumer<TEvent>.HandleAsync(               │
│     │                  EventEnvelope<TEvent>, context, ct)           │
│     └─ ack / nack / DLQ per Result                                   │
└─────────────────────────────────────────────────────────────────────┘
```

---

## 7. Build verification

| Project | Result |
|---------|--------|
| `Dsr.Architecture.Infrastructure.EDA.Abstractions` | ✅ 0 errors / 0 warnings |
| `Dsr.Architecture.Infrastructure.EDA` | ✅ 0 errors / 0 warnings |
| `Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework` | ✅ 0 errors / 0 warnings |
| `Dsr.Architecture.Infrastructure.EDA.InMemory` | ✅ 0 errors / 0 warnings |
| `Dsr.Architecture.Eda.Tests` | ✅ 0 errors / 0 warnings (tests do not reference any of the refactored types) |

Pre-existing solution error in `Dsr.Architecture.Infrastructure.Provider/Client.cs` (missing `Interfaces.IClient`) is unrelated to this refactor and untouched.

---

## 8. Failure conditions check (final)

| Condition | Status |
|-----------|--------|
| Partial migration (mixed envelope models) | ❌ Not present — all transport hops use non-generic envelope |
| `EncodedIntegrationEvent` still exists | ❌ Removed |
| Mapping API exposed but unused | ❌ Wired into `EventMappingRegistry`, consulted by `DefaultTopicResolver` and `EnvelopeFactory` |
| ConsumerHost cannot deserialize events deterministically | ❌ Deterministic — terminal handler resolves serializer by `Headers.ContentType` and target type from the typed `IEventConsumer<TEvent>` registration |

All four conditions clear.
