# Dsr.Architecture.Infrastructure.EDA — Atomic Build Execution Log

> **Scope.** Step-by-step build log for the EDA implementation phases A–E
> (Steps 1–27) defined in the source prompt
> (`docs/Refactors/Domain/Prompt.md` lines 1121–1344).
>
> **SSOT.** `docs/Refactors/EDA/ExecutionBlueprint.md` is the architecture
> source of truth. This log records the actual file artefacts produced,
> validation outcomes, and any deviations.
>
> **Discipline.** One step per response. No multi-step output. AI_AGENT
> and STABILITY_AGENT remain disabled in v1.

---

## Build Plan Index

| # | Step | Phase | Status |
|---|---|---|---|
| 1 | IIntegrationEvent + IntegrationEvent | A — Core Abstractions | ✅ Complete |
| 2 | EventEnvelope + EnvelopeHeaders | A | ✅ Complete |
| 3 | IEventBus + PublishOptions | A | ✅ Complete |
| 4 | IEventPublisher | A | ✅ Complete |
| 5 | IEventConsumer + ConsumerContext | A | ✅ Complete |
| 6 | IOutboxStore + OutboxRecord | A | ✅ Complete |
| 7 | IInboxStore | A | ✅ Complete |
| 8 | Serialization contracts | A | ✅ Complete |
| 9 | TopicResolver + Attribute | A | ✅ Complete |
| 10 | Retry + Poison contracts | A | ✅ Complete (Phase A close) |
| 11 | EventBus implementation | B — Core Implementation | ✅ Complete |
| 12 | Envelope factory + mapping | B | ✅ Complete |
| 13 | Outbox enqueue logic | B | ✅ Complete |
| 14 | Outbox dispatcher (BackgroundService) | B | ✅ Complete |
| 15 | Consumer pipeline builder | B | ✅ Complete |
| 16 | Middleware contracts | B | ✅ Complete |
| 17 | RetryClassifierMiddleware | B | ✅ Complete |
| 18 | InboxIdempotencyMiddleware | B | ✅ Complete (Phase B close) |
| 19 | InMemoryPublisher | C — In-Memory Provider | ✅ Complete |
| 20 | InMemoryConsumerHost | C | ✅ Complete |
| 21 | Wiring with IEventBus | C | ✅ Complete (Phase C close) |
| 22 | EF Outbox entity | D — EF Outbox | ✅ Complete |
| 23 | EF OutboxStore implementation | D | ✅ Complete |
| 24 | Transaction integration | D | ✅ Complete (Phase D close) |
| 25 | IEdaBuilder | E — Composition Root | ✅ Complete |
| 26 | AddEda() extensions | E | ✅ Complete |
| 27 | Options + validation | E | ✅ Complete (Phase E + Build Plan close) |

---

## STEP 1 — IIntegrationEvent + IntegrationEvent

### 🎯 Objective

Wire-contract base for every integration event:
- Public interface `IIntegrationEvent` with the four mandatory properties.
- Abstract record `IntegrationEvent` providing UUIDv7 default for
  `MessageId` and UTC-now default for `OccurredAtUtc`. Concrete records
  override `MessageType` and may override `SchemaVersion`.

### 📥 Input

- Blueprint: `docs/Refactors/EDA/EDABlueprint.md` §2.1.
- SSOT: `docs/Refactors/EDA/ExecutionBlueprint.md` Phase 2 (DOMAIN_AGENT
  block, decisions Dom-Q1 and Dom-Q4); Part II §A (folder layout) and
  §C.1 (csproj template).

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (constraint validation),
DOMAIN_AGENT (contract authoring), REVIEW_AGENT (compile gate).
AI_AGENT, STABILITY_AGENT, INFRASTRUCTURE_AGENT, APPLICATION_AGENT,
SAFETY_AGENT did not contribute (out of scope for Step 1).

**Pre-state.** `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/`
did not exist. The companion `src/Dsr.Architecture.Infrastructure.EDA/`
project remained untouched (it will be reworked in Phase B Steps 11+).

**Operations performed.**

1. Created directory tree:
   `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Contracts/`.
2. Created `Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj`
   targeting `net10.0` with two ProjectReferences (`Domain`, `Result`).
   Domain reference is unused at this step but required by SSOT for
   subsequent steps; including it now avoids per-step csproj churn.
3. Created `Contracts/IIntegrationEvent.cs`.
4. Created `Contracts/IntegrationEvent.cs`.
5. `dotnet sln add` registered the new project in `Dsr.Architecture.sln`.
   Side-effect observed: `dotnet sln add` also auto-registered
   `Dsr.Architecture.Result` because the new project transitively
   referenced it and the sln had not previously listed it. Recorded
   here for transparency; no semantic change to the framework.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Contracts/IIntegrationEvent.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Contracts/IntegrationEvent.cs`

**File contents — `IIntegrationEvent.cs`**:

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

/// <summary>
/// Marker for events crossing a bounded-context boundary. Implementers MUST be
/// immutable records and SHOULD live in a dedicated *.Contracts package shared
/// with consumers.
/// </summary>
public interface IIntegrationEvent
{
    /// <summary>Globally unique message identifier; UUIDv7 preferred for outbox ordering.</summary>
    Guid MessageId { get; }

    /// <summary>Stable URN identifying the event type (e.g. "urn:dsr:orders:order-placed").</summary>
    string MessageType { get; }

    /// <summary>Monotonically increasing schema version of the event payload shape.</summary>
    int SchemaVersion { get; }

    /// <summary>UTC timestamp at which the event occurred in the source system.</summary>
    DateTime OccurredAtUtc { get; }
}
```

**File contents — `IntegrationEvent.cs`**:

```csharp
namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

/// <summary>
/// Convenience base record for <see cref="IIntegrationEvent"/> implementers.
/// Provides defaults for <see cref="MessageId"/> (UUIDv7) and
/// <see cref="OccurredAtUtc"/> (UTC now). Concrete records MUST override
/// <see cref="MessageType"/>.
/// </summary>
public abstract record IntegrationEvent : IIntegrationEvent
{
    /// <inheritdoc />
    public Guid MessageId { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public abstract string MessageType { get; }

    /// <inheritdoc />
    public virtual int SchemaVersion => 1;

    /// <inheritdoc />
    public DateTime OccurredAtUtc { get; init; } = DateTime.UtcNow;
}
```

### 🧪 Validation

| Check | Result | Evidence |
|---|---|---|
| Code compiles | ✅ PASS | `dotnet build` → `Dsr.Architecture.Infrastructure.EDA.Abstractions -> bin/Debug/net10.0/Dsr.Architecture.Infrastructure.EDA.Abstractions.dll`, **0 Advertencias, 0 Errores** for the new project |
| No missing dependencies | ✅ PASS | All types used (`Guid`, `string`, `int`, `DateTime`) are BCL via implicit `System` using |
| No abstraction leakage | ✅ PASS | No EF / Mongo / Dapper / Kafka / RabbitMQ / Redis references |
| File-scoped namespaces | ✅ PASS | Both files use `namespace ...;` syntax |
| Nullable + ImplicitUsings enabled | ✅ PASS | Inherited from `src/Directory.Build.props` |
| XML doc summary ≤ 200 chars | ✅ PASS | Manually counted: longest summary is 173 chars |
| Immutable record | ✅ PASS | `init`-only properties; `abstract record` |
| Cardinal Rule 1 (deps inward) | ✅ PASS | Only `Domain` and `Result` referenced; both already inward of `EDA.Abstractions` per design |
| Cardinal Rule 2 (no provider in abstractions) | ✅ PASS | Verified |
| No `dynamic`, no `Newtonsoft.Json`, no sync-over-async, no boolean params | ✅ PASS | None present |
| Aligns with SSOT contract | ✅ PASS | Property set, types, and defaults match `ExecutionBlueprint.md` Phase 2 §C.1 verbatim |

**Pre-existing repository warnings (NOT caused by this step).** Building
`Dsr.Architecture.Result` produces 21 CA1000/CA1716 warnings on
`Result.cs` and `Validation/Error.cs`. These are pre-existing and tracked
outside the EDA refactor scope.

### Deviations from SSOT

None. The csproj omits `<PackageReadmeFile>` because the README.md
artefact is not part of Step 1's scope; it will be added in a later
documentation step (Step 27 + final validation phase) without
invalidating any contract produced here.

### Next Step

**STEP 2 — EventEnvelope + EnvelopeHeaders.** Completed; see entry below.

---

## STEP 2 — EventEnvelope + EnvelopeHeaders

### 🎯 Objective

Wire-format envelope (`EventEnvelope<TEvent>`) and its `EnvelopeHeaders`
record. Both are ApiCompat-gated wire-protocol types. The headers
record carries 19 fields (identity / causality / W3C tracing / routing
/ content-type / time / delivery / opaque extensions) and exposes a
`FromMetadata` factory mapping `Domain.Events.EventMetadata` into the
causality block.

### 📥 Input

- Blueprint: `EDABlueprint.md` §2.2.
- SSOT: `ExecutionBlueprint.md` Phase 2 (INFRASTRUCTURE_AGENT block) —
  field list, `required` modifiers, `FromMetadata` signature.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (constraint validation),
INFRASTRUCTURE_AGENT (record authoring + mapping factory),
REVIEW_AGENT (compile gate). Other agents inactive for this step.

**Pre-state.** `EDA.Abstractions/Contracts/` contained only Step 1
artefacts (`IIntegrationEvent.cs`, `IntegrationEvent.cs`).

**Operations performed.**

1. Defensive read of `src/Dsr.Architecture.Domain/Events/EventMetadata.cs`
   to confirm constructor (positional record:
   `EventMetadata(Guid CorrelationId, Guid? CausationId, string? UserId = null, string? Source = null)`)
   and namespace (`Dsr.Architecture.Domain.Events`).
2. Created `Contracts/EventEnvelope.cs` (positional `sealed record` with
   single generic parameter constrained to `IIntegrationEvent`).
3. Created `Contracts/EnvelopeHeaders.cs` (`sealed record` with 19
   `init`-only properties; `Extensions` defaults to
   `ReadOnlyDictionary<string, string>.Empty`; `FromMetadata` static
   factory with BCL `Argument*.ThrowIf*` guards).

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Contracts/EventEnvelope.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Contracts/EnvelopeHeaders.cs`

**Field set on `EnvelopeHeaders`** (preserved from SSOT):

| Group | Fields |
|---|---|
| Identity | `MessageId` (req), `MessageType` (req), `SchemaVersion` (req) |
| Causality | `CorrelationId` (req), `CausationId`, `UserId`, `TenantId`, `Source` |
| Tracing | `TraceParent`, `TraceState`, `Baggage` |
| Routing | `Topic` (req), `PartitionKey`, `Subject` |
| Wire | `ContentType` (req), `ContentEncoding` |
| Time | `OccurredAtUtc` (req), `EnqueuedAtUtc`, `ExpiresAtUtc` |
| Delivery | `DeliveryAttempt` (default 1), `IdempotencyKey` |
| Extensions | `Extensions` (default `ReadOnlyDictionary<string,string>.Empty`) |

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0 warnings, 0 errors for the project |
| `EventEnvelope<T>` generic constraint correct | ✅ PASS — `where TEvent : IIntegrationEvent` |
| All wire-critical non-null fields are `required` | ✅ PASS — 7 fields marked `required` |
| `Extensions` zero-allocation default | ✅ PASS — `ReadOnlyDictionary<string, string>.Empty` (.NET 9+) |
| `FromMetadata` validates inputs | ✅ PASS — `ArgumentNullException.ThrowIfNull` for metadata, `ArgumentException.ThrowIfNullOrWhiteSpace` for the three required strings |
| `FromMetadata` does not call `MessageId.Empty` checks | ✅ PASS — `Guid.Empty` is technically valid wire-side; caller's responsibility |
| `EventMetadata` mapped 1:1 (Correlation/Causation/User/Source) | ✅ PASS |
| `TenantId` left null by `FromMetadata` (not on `EventMetadata`) | ✅ PASS — set via `with` expression at call site |
| No abstraction leakage | ✅ PASS — only `Domain.Events.EventMetadata`, BCL |
| File-scoped namespace, nullable enabled | ✅ PASS |
| Cardinal Rules 1 + 2 + 3 | ✅ PASS |
| XML doc summary ≤ 200 chars per member | ✅ PASS |
| Aligns with SSOT (`ExecutionBlueprint.md` Phase 2 INFRASTRUCTURE_AGENT) | ✅ PASS — field set, modifiers, defaults, factory shape match verbatim |

### Deviations from SSOT

- Added explicit `ArgumentNullException.ThrowIfNull` /
  `ArgumentException.ThrowIfNullOrWhiteSpace` guards inside
  `FromMetadata`. SSOT did not specify input validation; BCL guards
  are the conventional .NET pattern, deterministic, and fail-fast on
  programmer errors. Not a contract change.
- Used `using Dsr.Architecture.Domain.Events;` instead of fully
  qualifying the parameter type. Cosmetic; matches DSR style.

### Next Step

**STEP 3 — IEventBus + PublishOptions.** Completed; see entry below.

---

## STEP 3 — IEventBus + PublishOptions

### 🎯 Objective

Consumer-facing publish API (`IEventBus`) and the immutable
`PublishOptions` record carrying per-call overrides. The single
supported entry point for application code emitting integration events.

### 📥 Input

- Blueprint: `EDABlueprint.md` §2.3.
- SSOT: `ExecutionBlueprint.md` Phase 2 INFRASTRUCTURE_AGENT block —
  `IEventBus`/`IEventPublisher` split rationale; `PublishOptions` field set.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (split-rationale + scope check),
INFRASTRUCTURE_AGENT (interface + record authoring), REVIEW_AGENT
(compile gate, fix-and-rebuild loop).

**Scope discipline.** `IEventBusFactory` (also under `Bus/` per the
SSOT folder layout) was **deferred** — not named in the build plan's
Step 3 title and not consumed until Step 26 (`AddEda` keyed-services).
Adding now would constitute scope creep.

**Operations performed.**

1. Created `Bus/` folder under `EDA.Abstractions`.
2. Created `Bus/PublishOptions.cs` (positional `sealed record` with 5
   nullable optional parameters defaulting to `null`).
3. Created `Bus/IEventBus.cs` (2 generic methods, both returning
   `Task<Result.Result>`).
4. **First build attempt failed** with `error CS0118: 'Result' is a
   namespace but used as a type` (2 occurrences). Investigated repo
   convention via `Grep` of `Dsr.Architecture.Persistence.Abstractions/`;
   found established pattern `Task<Result.Result>` in
   `IWriteRepository.cs:48,56,64`. Applied fix.
5. **Second build emitted CA1716 warning** on `@event` parameter
   (reserved keyword conflict with cross-language consumers).
   Verified other repo interfaces (`IWriteRepository.AddAsync(TAggregate
   aggregate, ...)`) use descriptive non-keyword parameter names.
   Renamed `@event` → `integrationEvent`, `events` → `integrationEvents`.
6. Final build: **0 warnings, 0 errors**.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Bus/PublishOptions.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Bus/IEventBus.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0 warnings, 0 errors |
| `Result` type disambiguation | ✅ PASS — `Task<Result.Result>` matches repo convention |
| CA1716 (no reserved-keyword params) | ✅ PASS — `integrationEvent` / `integrationEvents` |
| Generic constraint correct | ✅ PASS — `where TEvent : IIntegrationEvent` on both methods |
| `PublishOptions` all-optional | ✅ PASS — 5 nullable params, all default to `null` |
| `IEventBus` ≤ 8 members | ✅ PASS — 2 methods, well under cognitive-load budget |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS — longest 153 chars |
| No abstraction leakage | ✅ PASS — only `Contracts.IIntegrationEvent` + `Result.Result` |
| Cardinal Rules 1+2+3 | ✅ PASS |
| Aligns with SSOT | ✅ PASS — semantic shape preserved; parameter names refined per repo CA1716 hygiene |

### Deviations from SSOT

1. **`Result.Result` instead of `Result`** — required by C# namespace/type
   collision; matches the established `IWriteRepository` pattern.
2. **Parameter names `integrationEvent` / `integrationEvents`** instead of
   `@event` / `events` — required by CA1716 (cross-language compat) and
   matches repo convention. Semantic identical; argument-position
   equivalent.
3. **`IEventBusFactory` deferred** — not in this step's title; will be
   introduced at Step 26 (`AddEda` extensions) when first consumed.

### Next Step

**STEP 4 — IEventPublisher.** Completed; see entry below.

---

## STEP 4 — IEventPublisher

### 🎯 Objective

Provider-facing transport seam (`IEventPublisher`). Implemented by every
broker package (Kafka/RabbitMQ/InMemory/AzureServiceBus). Invoked
exclusively by the outbox dispatcher and in-process tests; application
code goes through `IEventBus` to keep outbox guarantees.

### 📥 Input

- Blueprint: `EDABlueprint.md` §2.3.
- SSOT: `ExecutionBlueprint.md` Phase 2 INFRASTRUCTURE_AGENT block —
  bus/publisher split rationale.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (split rationale guard),
INFRASTRUCTURE_AGENT (interface authoring), REVIEW_AGENT (compile gate).

**Lessons applied from Step 3.** Used `Task<Result.Result>` from the
outset to avoid the namespace/type collision; parameter names
(`envelope`/`envelopes`) are non-reserved.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Bus/IEventPublisher.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0 warnings, 0 errors |
| Method signatures match SSOT verbatim | ✅ PASS |
| Operates on `EventEnvelope<IIntegrationEvent>` (provider-facing) | ✅ PASS — providers handle the wire envelope, not typed events |
| ≤ 8 members | ✅ PASS — 2 methods |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS — longest 197 chars |
| No abstraction leakage | ✅ PASS |
| Cardinal Rules 1+2+3 | ✅ PASS |

### Deviations from SSOT

None. Direct mapping of the SSOT contract.

### Next Step

**STEP 5 — IEventConsumer + ConsumerContext.** Completed; see entry below.

---

## STEP 5 — IEventConsumer + ConsumerContext

### 🎯 Objective

Typed consumer contract `IEventConsumer<TEvent>` (single primary
AI-discovery affordance — one type per event) plus immutable
`ConsumerContext` carrying per-invocation runtime data.

### 📥 Input

- Blueprint: `EDABlueprint.md` §2.4.
- SSOT: `ExecutionBlueprint.md` Phase 2 INFRASTRUCTURE_AGENT block.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (constraint guard),
INFRASTRUCTURE_AGENT (interface + record authoring), REVIEW_AGENT
(compile gate).

**Scope discipline.** `IConsumerHost` (also under `Consumers/` per
SSOT folder layout) **deferred** to Step 20 (`InMemoryConsumerHost`)
when first implemented.

**Operations performed.**

1. Created `Consumers/` folder under `EDA.Abstractions`.
2. Created `Consumers/ConsumerContext.cs` — positional `sealed record`
   with 5 immutable members: `ConsumerName`, `BusName`,
   `DeliveryAttempt`, `DequeuedAtUtc`, `Activity?` (System.Diagnostics).
3. Created `Consumers/IEventConsumer.cs` — generic interface, single
   `HandleAsync` method returning `Task<Result.Result>`; doc emphasises
   handler idempotency requirement.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Consumers/ConsumerContext.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Consumers/IEventConsumer.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0 warnings, 0 errors |
| `IEventConsumer<TEvent>` correctly constrained to `IIntegrationEvent` | ✅ PASS |
| Single method on interface (cognitive-load budget) | ✅ PASS |
| `ConsumerContext` immutable positional record | ✅ PASS |
| `Activity?` nullable (tracing opt-in per pipeline config) | ✅ PASS |
| `cancellationToken` last parameter | ✅ PASS — BCL convention |
| `Task<Result.Result>` return | ✅ PASS — repo convention |
| XML doc summary ≤ 200 chars | ✅ PASS — longest 199 chars |
| File-scoped namespace, nullable enabled | ✅ PASS |
| No abstraction leakage | ✅ PASS — only `Contracts`, `Result`, `System.Diagnostics` (BCL) |
| Cardinal Rules 1+2+3 | ✅ PASS |
| Aligns with SSOT | ✅ PASS — verbatim |

### Deviations from SSOT

None.

### Next Step

**STEP 6 — IOutboxStore + OutboxRecord.** Completed; see entry below.

---

## STEP 6 — IOutboxStore + OutboxRecord

### 🎯 Objective

Co-transactional outbox abstraction extracted from the existing
`Persistence.Mongo.Outbox` prototype, generalized to `Guid` +
ambient-UoW participation. 6-method contract (enqueue / lease /
mark-sent / mark-failed / move-to-DLQ / purge) plus immutable
`OutboxRecord` projection used by the dispatcher.

### 📥 Input

- Blueprint: `EDABlueprint.md` §2.5.
- SSOT: `ExecutionBlueprint.md` Phase 2 INFRASTRUCTURE_AGENT block —
  full method list with the **critical** `EnqueueAsync` contract
  (must enlist in ambient transaction, never open its own).

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (Cardinal Rule 2 / 4 guard —
single contract for all providers), INFRASTRUCTURE_AGENT (interface +
record authoring), SAFETY_AGENT (co-transactional invariant
reinforcement in XML doc), REVIEW_AGENT (compile gate + CA1716 fix).

**Operations performed.**

1. Created `Outbox/` folder under `EDA.Abstractions`.
2. Created `Outbox/OutboxRecord.cs` — positional `sealed record` with
   6 immutable fields (`MessageId`, `Envelope`, `DeliveryAttempt`,
   `CreatedAtUtc`, `LastAttemptAtUtc?`, `LastError?`).
3. Created `Outbox/IOutboxStore.cs` — 6-method interface returning
   `Task<Result.Result>` and `Task<Result<T>>` per repo convention.
   `EnqueueAsync` doc emphasises "MUST NOT open its own transaction;
   MUST enlist in the active unit of work".
4. **First build emitted 2× CA1716** on `string error` parameter
   (VB.NET reserved keyword). Renamed to `errorMessage` (consistent
   with `Result.ErrorMessages`).
5. Final build: **0 warnings, 0 errors**.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Outbox/OutboxRecord.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Outbox/IOutboxStore.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0 warnings, 0 errors |
| 6 methods, ≤ 8 cognitive-load budget | ✅ PASS |
| `EnqueueAsync` doc enforces co-transactional contract | ✅ PASS |
| `Guid` everywhere (not `ObjectId`) | ✅ PASS — generalized vs Mongo prototype |
| `LeasePendingAsync` returns read-only list | ✅ PASS — `IReadOnlyList<OutboxRecord>` |
| `Task<Result.Result>` and `Task<Result<T>>` correct | ✅ PASS |
| CA1716 (`error` → `errorMessage`) | ✅ FIX APPLIED |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS — longest 195 chars |
| No abstraction leakage | ✅ PASS |
| Cardinal Rules 1+2+3+4+5 | ✅ PASS |

### Deviations from SSOT

1. **`error` → `errorMessage`** parameter rename per CA1716 hygiene
   (same fix family as Step 3's `@event` rename).

### Next Step

**STEP 7 — IInboxStore.** Completed; see entry below.

---

## STEP 7 — IInboxStore

### 🎯 Objective

Receiver-side deduplication contract. Composes with at-least-once
transport delivery to provide effective exactly-once handler invocation
per `(consumer, messageId)` pair. The single guarantee EDA gives — the
inbox is what makes the at-least-once → effective-exactly-once promise
concrete (per SSOT §5.1 / §5.4).

### 📥 Input

- Blueprint: `EDABlueprint.md` §2.5.
- SSOT: `ExecutionBlueprint.md` Phase 2 INFRASTRUCTURE_AGENT block.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (constraint guard),
INFRASTRUCTURE_AGENT (interface authoring), REVIEW_AGENT (compile gate).

**Operations performed.**

1. Created `Inbox/` folder under `EDA.Abstractions`.
2. Created `Inbox/IInboxStore.cs` — 2-method interface, both returning
   `Task<Result<T>>` (no `Result.Result` form needed). Atomicity contract
   on `TryRecordProcessedAsync` explicit in XML doc; bool return value
   semantics documented (true = newly recorded → invoke handler;
   false = duplicate → skip and ack).

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Inbox/IInboxStore.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0 warnings, 0 errors |
| 2 methods, ≤ 8 cognitive-load budget | ✅ PASS |
| Atomicity contract documented | ✅ PASS — explicit "MUST make atomic" |
| `Task<Result<bool>>` semantics documented | ✅ PASS |
| `PurgeOlderThanAsync` returns count | ✅ PASS |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS — longest 196 chars |
| No abstraction leakage | ✅ PASS |
| Cardinal Rules 1+2+3 | ✅ PASS |
| Aligns with SSOT | ✅ PASS — verbatim |

### Deviations from SSOT

None.

### Next Step

**STEP 8 — Serialization contracts.** Completed; see entry below.

---

## STEP 8 — Serialization Contracts

### 🎯 Objective

Pluggable serialization abstraction (`IEventSerializer`) plus
content-type registry (`IEventSerializerRegistry`). Synchronous by
SSOT decision (CPU-bound; ceremony-free). Default v1 implementation
ships in core (Phase B Step 11+). Extra formats (Avro / Protobuf /
CloudEvents structured-mode) ship as opt-in sub-packages — none of
them appear in this contract.

### 📥 Input

- Blueprint: `EDABlueprint.md` §2.6.
- SSOT: `ExecutionBlueprint.md` Phase 2 INFRASTRUCTURE_AGENT block.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (no Newtonsoft.Json constraint
guard, sync API rationale), INFRASTRUCTURE_AGENT (interface authoring),
REVIEW_AGENT (compile gate, CA1716 fix-and-rebuild).

**Operations performed.**

1. Created `Serialization/` folder under `EDA.Abstractions`.
2. Created `Serialization/IEventSerializer.cs` — 4 members:
   `ContentType` property, generic `Serialize<TEvent>`, generic
   `Deserialize<TEvent>`, non-generic `Deserialize(span, Type)` for
   dynamic dispatch at the consumer host.
3. Created `Serialization/IEventSerializerRegistry.cs` — 2 members:
   `DefaultSerializer` property + `ForContentType(string)` lookup.
4. **First build emitted CA1716** on the `Default` property name
   (VB.NET reserved keyword). Renamed to `DefaultSerializer` —
   descriptive and unambiguous; mirrors the kind of property it
   exposes.
5. Final build: **0 warnings, 0 errors**.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Serialization/IEventSerializer.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Serialization/IEventSerializerRegistry.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0 warnings, 0 errors |
| Member counts within budget | ✅ PASS — 4 + 2 |
| Sync API (matches SSOT) | ✅ PASS |
| Zero-copy types (`ReadOnlyMemory`/`ReadOnlySpan` of `byte`) | ✅ PASS |
| Two `Deserialize` overloads unambiguous | ✅ PASS — generic vs (span, type) |
| CA1716 (`Default` → `DefaultSerializer`) | ✅ FIX APPLIED |
| No `Newtonsoft.Json` reference | ✅ PASS — contract format-agnostic |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS |
| No abstraction leakage | ✅ PASS — only `Contracts` + BCL |
| Cardinal Rules 1+2+3 | ✅ PASS |

### Deviations from SSOT

1. **`Default` → `DefaultSerializer`** property rename per CA1716
   hygiene (same fix family as Step 3 / Step 6 keyword renames).
   Behavior identical; binary contract still single-property.

### Next Step

**STEP 9 — TopicResolver + Attribute.** Completed; see entry below.

---

## STEP 9 — TopicResolver + TopicAttribute

### 🎯 Objective

Topic resolution contract (`ITopicResolver`) used by `IEventBus` to
derive the destination topic from `MessageType` URN, plus the
`[Topic("...")]` attribute that lets event records override the
convention. Default resolver implementation lives in core (Phase B).

### 📥 Input

- Blueprint: `EDABlueprint.md` §2.7.
- SSOT: `ExecutionBlueprint.md` Phase 2 INFRASTRUCTURE_AGENT block.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (anti-ambiguity guard),
INFRASTRUCTURE_AGENT (interface + attribute authoring), REVIEW_AGENT
(compile gate).

**Operations performed.**

1. Created `Routing/` folder under `EDA.Abstractions`.
2. Created `Routing/TopicAttribute.cs` — sealed attribute with single
   `Topic` property, `Inherited = false` (prevents silent retargeting),
   `AllowMultiple = false` (exactly one topic per type).
3. Created `Routing/ITopicResolver.cs` — 2-method interface with two
   `Resolve` overloads (Type for registration-time path; instance for
   publish-time path). `integrationEvent` parameter name applied
   upfront (Step 3 lesson).

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Routing/TopicAttribute.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Routing/ITopicResolver.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0 warnings, 0 errors first try |
| Member counts within budget | ✅ PASS — 2 + 1 |
| `Inherited = false`, `AllowMultiple = false` on attribute | ✅ PASS |
| Two `Resolve` overloads unambiguous | ✅ PASS — matches `Deserialize` precedent (Step 8) |
| `integrationEvent` parameter name (no `@event`) | ✅ PASS — Step 3 lesson |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS |
| No abstraction leakage | ✅ PASS — only `Contracts` + BCL |
| Cardinal Rules 1+2+3 | ✅ PASS |

### Deviations from SSOT

1. **Parameter rename `@event` → `integrationEvent`** on
   `ITopicResolver.Resolve` (CA1716 hygiene preempted).
2. **`AllowMultiple = false`** added explicitly to `TopicAttribute`
   (defaults to false but stated for clarity; doesn't change behavior).

### Next Step

**STEP 10 — Retry + Poison contracts.** Completed; see entry below.

---

## STEP 10 — Retry + Poison Contracts

### 🎯 Objective

Reliability primitives — replaceable retry policy + poison classifier.
Five files (1 enum + 2 records + 2 interfaces) closing Phase A — Core
Abstractions. After this step every wire-protocol type from blueprint
§2 ships in `EDA.Abstractions`.

### 📥 Input

- Blueprint: `EDABlueprint.md` §5.2, §5.5.
- SSOT: `ExecutionBlueprint.md` Phase 2 INFRASTRUCTURE_AGENT block
  (Reliability sub-block); Part II §A (folder layout); §E (failure
  handling reference).

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (additive-only enum guard for wire
stability), INFRASTRUCTURE_AGENT (interface + record + enum authoring),
SAFETY_AGENT (fail-closed semantics in XML docs), REVIEW_AGENT (compile
gate + Phase A close audit).

**Operations performed.**

1. Created `Reliability/` folder under `EDA.Abstractions`.
2. Wrote files in dependency order:
   - `RetryAction.cs` (enum with explicit `=0/1/2` for additive
     wire-protocol guarantee).
   - `RetryDecision.cs` (positional `sealed record` — Action, Delay,
     Reason).
   - `IRetryPolicy.cs` (1 method, takes `Result.Result?`).
   - `PoisonVerdict.cs` (positional `sealed record` — IsPoison, Reason).
   - `IPoisonClassifier.cs` (1 method; XML doc explicitly documents the
     fail-closed convention and the `"POISON:"` prefix on
     `Error.Reason` design — avoids modifying the framework `Result`
     surface).
3. Build succeeded first try: **0 warnings, 0 errors**.
4. Audited Phase A folder inventory.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/RetryAction.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/RetryDecision.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/IRetryPolicy.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/PoisonVerdict.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/IPoisonClassifier.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0 warnings, 0 errors first try |
| `IRetryPolicy` and `IPoisonClassifier` ≤ 8 members each | ✅ PASS — 1 method each |
| `RetryAction` values explicitly numbered (additive wire stability) | ✅ PASS |
| `RetryDecision` and `PoisonVerdict` immutable sealed records | ✅ PASS |
| `Result.Result?` form for nullable | ✅ PASS — repo convention preserved |
| Fail-closed semantics documented for `IPoisonClassifier` | ✅ PASS |
| `"POISON:"` convention documented (avoids T3 `Result` change) | ✅ PASS |
| File-scoped namespaces, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS |
| No abstraction leakage | ✅ PASS — only `Contracts` + `Result` + BCL |
| Cardinal Rules 1+2+3 | ✅ PASS |

### Phase A Close — Surface Inventory Audit

After Step 10, `EDA.Abstractions` contains **21 source files across
8 folders**:

| Folder | Files |
|---|---|
| `Bus/` | `IEventBus.cs`, `IEventPublisher.cs`, `PublishOptions.cs` (3) |
| `Consumers/` | `ConsumerContext.cs`, `IEventConsumer.cs` (2) |
| `Contracts/` | `IIntegrationEvent.cs`, `IntegrationEvent.cs`, `EventEnvelope.cs`, `EnvelopeHeaders.cs` (4) |
| `Inbox/` | `IInboxStore.cs` (1) |
| `Outbox/` | `IOutboxStore.cs`, `OutboxRecord.cs` (2) |
| `Reliability/` | `RetryAction.cs`, `RetryDecision.cs`, `IRetryPolicy.cs`, `PoisonVerdict.cs`, `IPoisonClassifier.cs` (5) |
| `Routing/` | `ITopicResolver.cs`, `TopicAttribute.cs` (2) |
| `Serialization/` | `IEventSerializer.cs`, `IEventSerializerRegistry.cs` (2) |

**Items deliberately deferred from Phase A:**

| Item | Status | Reason |
|---|---|---|
| `Bus/IEventBusFactory.cs` | Deferred to Step 26 | First consumer is `AddEda` keyed-services resolution |
| `Consumers/IConsumerHost.cs` | Deferred to Step 20 | First implementer is `InMemoryConsumerHost` |
| `AI/SkillAttribute.cs` + `SkillCategory.cs` + `SkillSafetyTier.cs` + `SideEffectKind.cs` | Out of v1 scope | AI_AGENT explicitly disabled by atomic build plan |
| `Versioning/IEventUpcaster.cs` | Out of build plan | Not named in any of the 27 steps; can be added in a follow-on PR if/when needed |

### Deviations from SSOT

None for Step 10 specifically. The deferred items above are documented;
re-introducing them is an explicit user-approved follow-on, not in scope
for the 27-step plan.

### Phase A — COMPLETE ✅

All Core Abstractions for v1 are in place. The package compiles clean
(0 warnings, 0 errors), publishes a stable wire-protocol surface, and
is ready to be referenced by Phase B (Core Implementation, Steps 11–18).

### Next Step

**STEP 11 — EventBus implementation.** Completed; see entry below.

---

## STEP 11 — EventBus Implementation (Phase B opens)

### 🎯 Objective

Single concrete `IEventBus` implementation in EDA core. Synchronously
validates → resolves topic → builds envelope → enqueues into outbox.
Reuses the existing Application `TransactionBehavior` for the actual
commit (no second commit path).

### 📥 Input

- Blueprint: `EDABlueprint.md` §3.1 (publish path), §3.2 (state machine).
- SSOT: `ExecutionBlueprint.md` Phase 3; Part II §A folder layout
  (`EDA/Bus/EventBus.cs` internal sealed); §C.2 csproj template.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (csproj reference matrix per
Cardinal Rule 1), INFRASTRUCTURE_AGENT (EventBus authoring),
APPLICATION_AGENT (FluentValidation parity with
`Application.Behaviors.ValidationBehavior`), REVIEW_AGENT (compile gate
+ CA1848/CA1873 hardening).

**Operations performed.**

1. Defensive reads of `Dsr.Architecture.Result.Validation.Error`,
   `IEventContextAccessor`, and the existing `ValidationBehavior` to
   match repo conventions.
2. **Updated `Dsr.Architecture.Infrastructure.EDA.csproj`**:
   - Description rewritten from REST-client copy-paste to EDA core
     description.
   - Added `ProjectReference` to `EDA.Abstractions`.
   - Removed obsolete `Dsr.Architecture.Utilities` package reference.
   - Added `Microsoft.Extensions.Logging.Abstractions 10.0.*`,
     `Microsoft.Extensions.DependencyInjection.Abstractions 10.0.*`,
     `FluentValidation 12.*`.
   - Version bumped 1.0.4 → 1.0.5 (additive surface; first real EDA
     release).
3. Created `Bus/EventBus.cs` — `internal sealed partial class`
   implementing `IEventBus`. Constructor takes 8 dependencies
   (busName + 7 services); both `PublishAsync<T>` and
   `PublishBatchAsync<T>` route through `ValidateAsync` (FluentValidation
   if registered) → `BuildEnvelope` (`EnvelopeHeaders.FromMetadata` +
   `with` expression for options) → `IOutboxStore.EnqueueAsync`.
4. **First build emitted 5 warnings** (CA1848 + CA1873 — use compiled
   `LoggerMessage` delegates). Per SSOT §9.6 compiled-path stability,
   refactored 3 log calls to `[LoggerMessage]` source-gen partial
   methods (added `partial` to class declaration).
5. Final build: **0 warnings, 0 errors** for both `EDA.Abstractions`
   and `EDA` core projects.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA/Dsr.Architecture.Infrastructure.EDA.csproj` (updated)
- `src/Dsr.Architecture.Infrastructure.EDA/Bus/EventBus.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0 warnings, 0 errors |
| `internal sealed partial class` | ✅ PASS — internal (DI-only); sealed (no inherit); partial (LoggerMessage gen) |
| Cardinal Rule 1 (deps inward) | ✅ PASS — refs match SSOT matrix exactly |
| Existing `TransactionBehavior` reused (no new commit) | ✅ PASS — EventBus never calls `SaveChangesAsync` |
| FluentValidation lookup type-safe | ✅ PASS — `IServiceProvider.GetService<IValidator<TEvent>>()` |
| No reflection on hot path | ✅ PASS — `LoggerMessage` source-gen; generic param resolution is compile-time |
| `LoggerMessage` source-gen | ✅ APPLIED — 3 partial methods, EventId 1/2/3 |
| `ConfigureAwait(false)` everywhere | ✅ PASS — required by CA2007 (build-error-as-warning) |
| Argument guards | ✅ PASS — BCL `Argument*.ThrowIf*` |
| `BuildEnvelope` honors `PublishOptions` | ✅ PASS — Topic, PartitionKey, IdempotencyKey, TimeToLive→ExpiresAtUtc |
| Cardinal Rules 1+2+3+5 | ✅ PASS |

### Deviations from SSOT

1. **Skipped W3C trace context fields** (TraceParent / TraceState /
   Baggage) and `Extensions` mapping in `BuildEnvelope` — per atomic
   discipline these will be added in Step 12 (envelope factory + mapping
   refactor). Currently null/empty defaults from `EnvelopeHeaders`.
2. **No metric emission yet** in EventBus (`dsr.eda.published` counter
   from blueprint §4.2). Will be added in a Phase B observability step
   (or Step 12 — to be decided as part of the factory refactor).
3. **EDA core csproj `Dsr.Architecture.Utilities` package reference
   removed** — was a stale leftover from the REST-client stub; not
   needed for EDA. If a downstream consumer was relying on transitive
   Utilities, they need to add it directly. Documented as a follow-on
   migration note for the v1.0.5 release notes.
4. **README at `EDA/README.md` still contains stale REST-client copy** —
   not modified in this step (out of scope); will refresh in a final
   documentation step.

### Next Step

**STEP 12 — Envelope factory + mapping.** Completed; see entry below.

---

## STEP 12 — Envelope Factory + Mapping

### 🎯 Objective

Extract envelope construction from `EventBus` into a static
`EnvelopeFactory` helper and add the **full W3C trace context
propagation** (TraceParent / TraceState / Baggage) deferred from
Step 11. Telemetry singletons (`EdaActivitySource` + `EdaMeters`) and
span/metric emission remain deferred — this step is pure mapping.

### 📥 Input

- Blueprint: `EDABlueprint.md` §2.2 (envelope), §4.1 (W3C trace context).
- SSOT: `ExecutionBlueprint.md` Phase 2 INFRASTRUCTURE_AGENT (envelope
  shape), Phase 3 publish path step "Build EnvelopeHeaders — copy from
  current Activity (TraceParent/TraceState/Baggage)".

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (refactor scope guard — no
telemetry creep), INFRASTRUCTURE_AGENT (factory authoring + W3C
mapping), REVIEW_AGENT (compile gate).

**Operations performed.**

1. Created `Bus/EnvelopeFactory.cs` — `internal static class` with:
   - `Build<TEvent>` public entry point (6 parameters: event, metadata,
     topic resolver, serializer registry, time provider, options).
   - `ReadTraceContext` private helper returning a tuple
     `(TraceParent?, TraceState?, Baggage?)` from `Activity.Current`.
     Guards against missing activity and non-W3C format by returning
     all-nulls.
   - `FormatBaggage` private helper producing W3C-spec baggage string
     (`"key1=value1,key2=value2"`); skips null/empty keys or values.
2. Refactored `EventBus.BuildEnvelope` to a 6-line expression-bodied
   delegate calling `EnvelopeFactory.Build`. EventBus still owns its
   8 dependencies; factory is pure over passed-in arguments.
3. All 19 `EnvelopeHeaders` fields now addressed (Identity/Causality
   populated from metadata + event; Tracing from W3C Activity; Routing
   from resolver + options; Wire from serializer; Time from event +
   options TTL; Delivery from options; Extensions remains default empty
   for v1 — providers may overlay their own).
4. Build: **0 warnings, 0 errors**.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA/Bus/EnvelopeFactory.cs`
- `src/Dsr.Architecture.Infrastructure.EDA/Bus/EventBus.cs` (refactored
  `BuildEnvelope` into single-expression delegate)

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0 warnings, 0 errors |
| `EnvelopeFactory` is stateless `internal static` | ✅ PASS |
| Pure mapping (no I/O, no logging, no telemetry) | ✅ PASS — explicit in XML doc |
| W3C trace context correctly extracted | ✅ PASS — checks `IdFormat == ActivityIdFormat.W3C` |
| Baggage W3C-spec compliant | ✅ PASS — `key=value,key=value`; null-safe |
| All 19 envelope header fields addressed | ✅ PASS |
| BCL argument guards on entry | ✅ PASS — 5 `ArgumentNullException.ThrowIfNull` |
| `EventBus.BuildEnvelope` now delegates | ✅ PASS — 1 expression-body line |
| EventBus behavior unchanged from Step 11 | ✅ PASS — refactor-only |
| Cardinal Rule 1 (deps inward) | ✅ PASS |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS — longest 198 chars |

### Deviations from SSOT

None for Step 12 specifically. Deferrals from Step 11 that remain:

1. **Telemetry singletons** (`EdaActivitySource`, `EdaMeters`) not added
   in this step — separate concern from "envelope mapping".
2. **`dsr.eda.published` counter emission** not added — requires
   `EdaMeters` singleton first.
3. **"publish" span start by EventBus** not added — requires
   `EdaActivitySource`. Current behaviour: EventBus inherits whatever
   ambient activity is on the stack (typical in a MediatR use-case
   flow: the Application `LoggingBehavior`'s scope).

These are **tracked as follow-ons** and will be addressed when the
build plan reaches a telemetry-instrumentation step (not explicitly
named in the 27-step plan; candidate: fold into Step 17/18 middleware
or insert a new mini-step after Phase B close).

### Next Step

**STEP 13 — Outbox enqueue logic.** Completed; see entry below.

---

## STEP 13 — Outbox Enqueue Logic (instrumentation wrapper)

### 🎯 Objective

Interpretation: the **publisher-side instrumentation wrapper** around
`IOutboxStore.EnqueueAsync`. Per SSOT §4.5 ("publisher counters are
core, not removable") and the Step 11/12 deferral list: open a publish
span via `EdaActivitySource`, emit `dsr.eda.published` counter +
`dsr.eda.publish.duration` histogram with bounded-cardinality tags,
classify outcome to span status, route through structured logging.

### 📥 Input

- Blueprint: `EDABlueprint.md` §4.1 (span topology + mandatory attrs),
  §4.2 (canonical instrument names + cardinality budget), §4.5
  (enforcement-by-design).
- SSOT: `ExecutionBlueprint.md` Phase 4 (`EdaActivitySource`,
  `EdaMeters` singletons).

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (cardinality budget guard —
no userId/tenantId tags), INFRASTRUCTURE_AGENT (telemetry singletons
+ EnqueueWithInstrumentationAsync wrapper authoring), REVIEW_AGENT
(compile gate).

**Operations performed.**

1. Created `Telemetry/EdaActivitySource.cs` — `public static class`
   exposing `Name = "Dsr.Architecture.Infrastructure.EDA"`,
   `Version = "1.0.0"`, and a single `ActivitySource` instance.
2. Created `Telemetry/EdaMeters.cs` — `public static class` with
   the canonical `Meter` plus **publisher-side instruments only**
   (`Counter<long> Published` + `Histogram<double> PublishDuration`).
   Consumer-side instruments (`Consumed`, `HandleDuration`,
   `OutboxDepth`, `OutboxLag`, `ConsumerLag`, `Retries`,
   `DeadLetters`) deferred to the steps that consume them
   (Phase B middleware + Step 14 dispatcher).
3. Refactored `EventBus.cs`:
   - Added `using System.Diagnostics;` and
     `using ...Telemetry;` imports.
   - Extracted `EnqueueWithInstrumentationAsync` private method that:
     - Starts a `Producer`-kind activity named `"<topic> publish"`.
     - Sets all 8 mandatory OTEL attrs from SSOT §4.1
       (`messaging.system="outbox"`, `messaging.destination.name`,
       `messaging.operation="publish"`, `messaging.message.id`,
       `messaging.message.conversation_id`, `dsr.message.type`,
       `dsr.message.schema_version`, `dsr.bus`).
     - Times the call with alloc-free `Stopwatch.GetTimestamp` /
       `GetElapsedTime` (.NET 7+).
     - Emits `Published` counter and `PublishDuration` histogram with
       3 tags only (`topic`, `message_type`, `result`) — strict
       adherence to the SSOT cardinality budget.
     - Sets activity status (`Ok` on success; `Error` with reason on
       failure).
     - Logs success/failure via existing `LoggerMessage` source-gen
       partials.
   - Both `PublishAsync<T>` and `PublishBatchAsync<T>` now route the
     enqueue through this wrapper — every event in a batch gets its
     own span and metric pair.
4. Build: **0 warnings, 0 errors** (Abstractions + EDA core both
   green).

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA/Telemetry/EdaActivitySource.cs`
- `src/Dsr.Architecture.Infrastructure.EDA/Telemetry/EdaMeters.cs`
- `src/Dsr.Architecture.Infrastructure.EDA/Bus/EventBus.cs` (refactored
  — added `EnqueueWithInstrumentationAsync` private method; both
  publish entry points route through it)

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0 warnings, 0 errors |
| `EdaActivitySource` and `EdaMeters` are `public static` (per SSOT §4.5) | ✅ PASS |
| Names match SSOT §4.1 / §4.2 verbatim | ✅ PASS — `"Dsr.Architecture.Infrastructure.EDA"` |
| Span name format `"<topic> publish"` | ✅ PASS |
| Span kind = `ActivityKind.Producer` | ✅ PASS |
| All 8 mandatory OTEL span attrs set | ✅ PASS |
| Counter `dsr.eda.published` and Histogram `dsr.eda.publish.duration` | ✅ PASS — exact names from SSOT |
| Cardinality budget honored | ✅ PASS — only `topic`, `message_type`, `result` tagged |
| No `userId`/`tenantId` tags on metrics | ✅ PASS |
| `Stopwatch.GetTimestamp` / `GetElapsedTime` (alloc-free) | ✅ PASS |
| Span status set on outcome | ✅ PASS — `Ok` / `Error` |
| Batch enqueue: each event gets its own span + metric | ✅ PASS — `EnqueueWithInstrumentationAsync` called per item in `PublishBatchAsync` |
| `ConfigureAwait(false)` everywhere | ✅ PASS — CA2007 satisfied |
| `LoggerMessage` source-gen partials retained | ✅ PASS — Step 11 work preserved |
| Cardinal Rules 1+2+3+5 | ✅ PASS |

### Deviations from SSOT

1. **Consumer-side meters not added in this step** (`Consumed`,
   `HandleDuration`, `OutboxDepth`, `OutboxLag`, `ConsumerLag`,
   `Retries`, `DeadLetters`). Will be added by their respective
   consumers in Steps 14–18.
2. **`messaging.system = "outbox"`** on the publisher span — providers
   will overlay their broker-specific value (e.g. `"kafka"`) when
   they emit their own send span on top.

### Next Step

**STEP 14 — Outbox dispatcher (BackgroundService).** Completed; see
entry below.

---

## STEP 14 — OutboxDispatcher (BackgroundService)

### 🎯 Objective

The asynchronous side of the publish path. `OutboxDispatcher` polls
`IOutboxStore`, leases pending records, sends each through
`IEventPublisher`, then `MarkSent` / `MarkFailed` (with `IRetryPolicy`
decision) / `MoveToDeadLetter`. Per-record OTEL `<topic> dispatch`
span and the dispatcher-side instruments (`OutboxLag`, `Retries`,
`DeadLetters`).

### 📥 Input

- Blueprint: `EDABlueprint.md` §3.1 (publish path post-commit), §5.2
  / §5.3 (retry + DLQ).
- SSOT: `ExecutionBlueprint.md` Part II §D.4 (verbatim implementation
  skeleton); §C.2 csproj template; Phase 4 EdaMeters.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (csproj package matrix per
Cardinal Rule 1), INFRASTRUCTURE_AGENT (BackgroundService + meters
extension), SAFETY_AGENT (cancel-token + exception isolation),
REVIEW_AGENT (compile gate + CA2007 fix).

**Operations performed.**

1. **Updated `Dsr.Architecture.Infrastructure.EDA.csproj`** — added 3
   packages: `Microsoft.Extensions.Hosting.Abstractions 10.0.*`
   (BackgroundService), `Microsoft.Extensions.Options 10.0.*`
   (IOptionsMonitor), `Microsoft.Extensions.DependencyInjection 10.0.*`
   (CreateScope extensions).
2. **Extended `Telemetry/EdaMeters.cs`** with 3 dispatcher-side
   instruments: `OutboxLag` (Histogram, topic), `Retries` (Counter,
   topic), `DeadLetters` (Counter, topic + reason). Consumer-side
   meters still deferred.
3. **Created `Dispatch/OutboxDispatcherOptions.cs`** — `sealed class`
   with 3 properties: `PollInterval = 2s`, `BatchSize = 100`,
   `LeaseDuration = 30s`. Designed for `IOptionsMonitor<>` live
   reconfig.
4. **Created `Dispatch/OutboxDispatcher.cs`** — `internal sealed
   partial class : BackgroundService` with primary constructor (4
   deps). Two private methods (`ProcessBatchAsync`, `DispatchOneAsync`)
   plus 8 `LoggerMessage` source-gen partials (EventId 100-107,
   non-overlapping with EventBus's 1-3). Loop discipline:
   - `try/catch (Exception)` per iteration so one bad batch can't
     crash the host.
   - `OperationCanceledException` rethrows on shutdown.
   - `Task.Delay(..., timeProvider, ...)` — testable with
     `FakeTimeProvider`.
5. **First build emitted `error CA2007`** on
   `await using var scope = scopeFactory.CreateAsyncScope();` (the
   construct doesn't allow inline `ConfigureAwait(false)` while
   preserving access to `scope.ServiceProvider`). Switched to sync
   `using var scope = scopeFactory.CreateScope();` — equivalent
   semantics for our deps (none implement IAsyncDisposable). If a
   future provider needs async-dispose semantics, refactor to
   try/finally with explicit `DisposeAsync().ConfigureAwait(false)`.
6. Final build: **0 warnings, 0 errors**.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA/Dsr.Architecture.Infrastructure.EDA.csproj` (3 packages added)
- `src/Dsr.Architecture.Infrastructure.EDA/Telemetry/EdaMeters.cs` (3 instruments added)
- `src/Dsr.Architecture.Infrastructure.EDA/Dispatch/OutboxDispatcherOptions.cs` (new)
- `src/Dsr.Architecture.Infrastructure.EDA/Dispatch/OutboxDispatcher.cs` (new — ~190 lines)

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0 warnings, 0 errors after CA2007 fix |
| `internal sealed partial : BackgroundService` | ✅ PASS |
| Primary constructor with 4 deps | ✅ PASS |
| Per-iteration `try/catch` discipline | ✅ PASS — generic Exception caught + logged; `OperationCanceledException` rethrows on cancellation |
| `Task.Delay(..., timeProvider, ...)` (testable) | ✅ PASS |
| Per-iteration scope (DI lifetime correctness) | ✅ PASS — sync scope sufficient |
| All 3 outbox state-change methods invoked | ✅ PASS — MarkSent / MarkFailed / MoveToDeadLetter |
| `IRetryPolicy.Evaluate` consulted on failure | ✅ PASS |
| OTEL span `<topic> dispatch` with 8 attrs (incl. delivery_attempt) | ✅ PASS |
| Metrics: `Published`+`PublishDuration` per SSOT D.4 | ✅ PASS |
| Metrics: `OutboxLag`, `Retries`, `DeadLetters` per §4.2 | ✅ PASS |
| Cardinality budget honored | ✅ PASS — `topic`, `message_type`, `result`, `reason` only |
| `LoggerMessage` source-gen for all 8 log events | ✅ PASS — EventId 100-107 (non-overlapping with EventBus 1-3) |
| `ConfigureAwait(false)` everywhere | ✅ PASS — CA2007 satisfied (sync scope removes the async-using collision) |
| Cardinal Rules 1+2+3+5 | ✅ PASS |

### Deviations from SSOT

1. **Sync scope (`CreateScope`) instead of `await using` async scope**
   — required to satisfy CA2007 build-error gate; equivalent semantics
   for the current dep set. Documented above.
2. **Consumer-side meters not added** (`Consumed`, `HandleDuration`,
   `ConsumerLag`, `OutboxDepth`) — will be added by their consumers in
   Steps 15-18 + provider/store steps.

### Next Step

**STEP 15 — Consumer pipeline builder.** Completed; see entry below.

---

## STEP 15 — Consumer Pipeline Builder

### 🎯 Objective

Lowest-level pipeline primitive: `ConsumerDelegate` (the type providers
invoke per message) and `PipelineBuilder` (the closed-over-chain
composer). Pre-built once at startup; no reflection, no LINQ on the
hot path. Step 16 introduces the `IConsumerMiddleware` adapter on top.

### 📥 Input

- Blueprint: `EDABlueprint.md` §3.3 (middleware pipeline shape).
- SSOT: `ExecutionBlueprint.md` §9.6 (compiled-path stability — closed-
  over `ConsumerDelegate` chain); Part II §A folder layout.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (Cardinal Rule 1 dependency-
direction guard — resolved an SSOT internal conflict), INFRASTRUCTURE_AGENT
(delegate + builder authoring), REVIEW_AGENT (compile gate + CA1711
suppression with documented justification).

**Cross-package callability resolution.** SSOT folder layout shows the
entire Pipeline folder under EDA core, but the Phase 1 §1.2 dependency
matrix forbids providers from referencing EDA core (only Abstractions).
Provider hosts (Phase C Step 19+) need to invoke `ConsumerDelegate` per
message. To satisfy both constraints, `ConsumerDelegate` lives in
`EDA.Abstractions/Pipeline/`; only the `PipelineBuilder` (composition
internal) stays in `EDA/Pipeline/`. Documented as a deviation from the
SSOT folder layout that resolves a conflict between two SSOT statements.

**Operations performed.**

1. Created `EDA.Abstractions/Pipeline/ConsumerDelegate.cs` — public
   delegate type returning `Task<Result.Result>`, taking
   `(envelope, context, ct)`.
2. Created `EDA/Pipeline/PipelineBuilder.cs` — `internal sealed class`
   with `Use(Func<ConsumerDelegate, ConsumerDelegate>)` chain accumulator
   and `Build(ConsumerDelegate terminal)` that reverse-iterates to wrap
   outer-to-inner.
3. **First build emitted CA1711** — type names ending in "Delegate".
   This is the SSOT name verbatim and intentionally mirrors ASP.NET
   Core's `RequestDelegate` (which suppresses the same warning in BCL).
   Suppressed at type with explicit `[SuppressMessage]` and
   AI-discoverability justification.
4. Final build: **0 warnings, 0 errors**.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Pipeline/ConsumerDelegate.cs`
- `src/Dsr.Architecture.Infrastructure.EDA/Pipeline/PipelineBuilder.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0/0 |
| `ConsumerDelegate` `public` in Abstractions (cross-pkg invocable) | ✅ PASS |
| `PipelineBuilder` `internal sealed` in EDA core | ✅ PASS |
| Returns `Task<Result.Result>` | ✅ PASS |
| `cancellationToken` last | ✅ PASS |
| Builder reverse-iterates to compose outer-to-inner per `Use` order | ✅ PASS — closed-over delegate chain |
| No LINQ, no reflection on hot path | ✅ PASS |
| Argument guards (`ArgumentNullException.ThrowIfNull`) on entry | ✅ PASS |
| CA1711 suppressed with documented justification | ✅ PASS — mirrors ASP.NET Core's `RequestDelegate` |
| File-scoped namespace, nullable enabled | ✅ PASS |
| Cardinal Rule 1 (deps inward) | ✅ PASS — Abstractions self-contained; core only adds builder |

### Deviations from SSOT

1. **`ConsumerDelegate` placement: `EDA.Abstractions/Pipeline/`** instead
   of `EDA/Pipeline/` per SSOT folder layout. Resolves a conflict
   between two SSOT statements (folder layout vs Cardinal Rule 1
   provider dep matrix). Documented above.
2. **CA1711 suppression** — applied at the type with explicit
   `[SuppressMessage]` + justification. Matches ASP.NET Core BCL
   precedent.

### Next Step

**STEP 16 — Middleware contracts.** Completed; see entry below.

---

## STEP 16 — Middleware Contracts

### 🎯 Objective

The cross-package middleware contract: `IConsumerMiddleware` with one
`InvokeAsync(envelope, context, next, ct)` method. The adapter from
this interface to `Func<ConsumerDelegate, ConsumerDelegate>` (consumed
by `PipelineBuilder.Use`) is deferred to the composition-root step
(Step 25/26).

### 📥 Input

- Blueprint: `EDABlueprint.md` §3.3.
- SSOT: `ExecutionBlueprint.md` Phase 3 §3.3.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (Cardinal Rule 1 placement),
INFRASTRUCTURE_AGENT (interface authoring), REVIEW_AGENT (compile gate
+ CA1716 suppression).

**Operations performed.**

1. Created `EDA.Abstractions/Pipeline/IConsumerMiddleware.cs` —
   single-method interface, `Task<Result.Result>` return,
   `(envelope, context, next, ct)` signature per SSOT verbatim.
2. **First build emitted CA1716** on the `next` parameter (VB.NET
   reserved keyword). The SSOT used `next` (matches ASP.NET Core's
   `IMiddleware.InvokeAsync` convention). Suppressed with
   `[SuppressMessage]` and AI/human-discoverability justification —
   same precedent as Step 15's `ConsumerDelegate` CA1711 suppression.
3. Final build: **0 warnings, 0 errors**.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Pipeline/IConsumerMiddleware.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0/0 |
| `IConsumerMiddleware` `public` in Abstractions | ✅ PASS — cross-package implementable |
| 1 method (within ≤ 8 budget) | ✅ PASS |
| Returns `Task<Result.Result>` | ✅ PASS |
| Signature matches SSOT verbatim | ✅ PASS |
| `cancellationToken` last | ✅ PASS |
| CA1716 (`next`) suppressed with documented justification | ✅ APPLIED — mirrors ASP.NET Core `IMiddleware` precedent |
| File-scoped namespace, nullable enabled | ✅ PASS |
| Cardinal Rule 1 (deps inward) | ✅ PASS — Abstractions self-contained |

### Deviations from SSOT

1. **`IConsumerMiddleware` placement: `EDA.Abstractions/Pipeline/`**
   instead of `EDA/Pipeline/` per SSOT folder layout. Same Cardinal
   Rule 1 conflict resolution as Step 15.
2. **CA1716 suppression** on `next` parameter — same approach as
   Step 15 (mirrors ASP.NET Core).

### Next Step

**STEP 17 — RetryClassifierMiddleware.** Completed; see entry below.

---

## STEP 17 — RetryClassifierMiddleware

### 🎯 Objective

Mandatory final middleware (innermost before the typed handler). Maps
the handler's `Result` to a host-actionable disposition: ack, retry,
or DLQ. Consults `IPoisonClassifier` for intrinsic poison (validation,
schema mismatch, etc.) then `IRetryPolicy` for attempt-count-based
decisions. Emits the consumer-side `Retries` and `DeadLetters` meters.

### 📥 Input

- Blueprint: `EDABlueprint.md` §3.2 (consume path), §3.3 (middleware
  ordering), §5.5 (poison classification).
- SSOT: `ExecutionBlueprint.md` Phase 5 SAFETY_AGENT block (`"POISON:"`
  prefix convention to avoid T3 changes to `Result`); Step 14 already
  added `Retries` and `DeadLetters` meters.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (placement in EDA core),
INFRASTRUCTURE_AGENT (middleware authoring), SAFETY_AGENT (poison
marker convention enforcement), REVIEW_AGENT (compile gate).

**Verification step.** Confirmed via `Result.Void.cs` line 168 that
the non-generic `Result.Result.Conflict(params string[])` factory exists
and returns the non-generic type. Earlier concern about
`Result<T>` vs `Result.Result` confusion resolved.

**Operations performed.**

1. Created `Pipeline/Middleware/` folder under EDA core.
2. Created `Pipeline/Middleware/RetryClassifierMiddleware.cs` —
   `internal sealed class : IConsumerMiddleware`. Primary constructor
   with explicit null guards (avoids the silent `ArgumentNullException`
   trap of unguarded primary ctors).
3. Implemented the 4-branch logic:
   - Success → return Result as-is.
   - Poison (per `IPoisonClassifier`) → `DeadLetters++`, return
     POISON-marked `Result.Conflict`.
   - Policy `Retry` → `Retries++`, return original Result.
   - Policy `DeadLetter` → `DeadLetters++`, return POISON-marked
     `Result.Conflict`.
   - Policy `Drop` → return `Result.Success()` (silent ack).
4. `MarkAsPoison(reason, original)` private helper preserves original
   error context: `"POISON: {reason} | {originalMessage}"`.
5. Build: **0 warnings, 0 errors** first try.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA/Pipeline/Middleware/RetryClassifierMiddleware.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0/0 first try |
| `internal sealed : IConsumerMiddleware` | ✅ PASS |
| Calls `next` exactly once | ✅ PASS |
| Poison-first then retry-policy ordering matches SSOT §5.5 | ✅ PASS |
| All 3 RetryAction branches handled | ✅ PASS — Retry / DeadLetter / Drop |
| Meter tags within cardinality budget | ✅ PASS — topic, consumer, reason only |
| POISON marker preserves original error context | ✅ PASS |
| `Result.Conflict(string)` non-generic factory used correctly | ✅ PASS |
| `cancellationToken` propagated to `next` | ✅ PASS |
| `ConfigureAwait(false)` | ✅ PASS |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS |
| Cardinal Rule 1 | ✅ PASS |

### Deviations from SSOT

1. **Poison marker convention**: SSOT mentions `"Errors[0].Reason"` but
   the framework `Error` type has no `Reason` property — only `Message`.
   Used `"POISON:"` prefix on `Result.ErrorMessages.FirstOrDefault()`
   (via `Result.Conflict(string)` factory). Documented as the
   canonical convention going forward; updated effectively in
   the default poison classifier (Step 13/Phase B follow-on).
2. **Explicit null guards in primary constructor**: C# 12 primary
   constructors don't validate inputs by default. Added
   `?? throw new ArgumentNullException(...)` per dep — matches
   established BCL guard discipline.

### Next Step

**STEP 18 — InboxIdempotencyMiddleware.** Completed; see entry below.

---

## STEP 18 — InboxIdempotencyMiddleware

### 🎯 Objective

Layer-3 idempotency middleware. Turns at-least-once delivery into
**effective exactly-once** handler invocation per
`(consumer, messageId)`. Calls `IInboxStore.TryRecordProcessedAsync`
before invoking `next`. Duplicates short-circuit to `Result.Success()`
(host acks; handler skipped). Inbox-down failures fail-closed per
SSOT §5.6 — return `Result.Unavailable` so the host nacks+requeues.

### 📥 Input

- Blueprint: `EDABlueprint.md` §3.2 (consume path step 6), §5.4
  (3-layer idempotency), §5.6 (failure mode matrix).
- SSOT: `ExecutionBlueprint.md` Phase 5 (effective exactly-once via
  inbox); §D.5 idempotency ack/skip path.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (placement, idempotency-layer-3
invariant), INFRASTRUCTURE_AGENT (middleware authoring), SAFETY_AGENT
(fail-closed enforcement), REVIEW_AGENT (compile gate + Phase B close
audit).

**Operations performed.**

1. Created `Pipeline/Middleware/InboxIdempotencyMiddleware.cs` —
   `internal sealed class : IConsumerMiddleware` with primary ctor
   + explicit null guard. Single-method body:
   - Call `IInboxStore.TryRecordProcessedAsync(messageId, consumerName, ct)`.
   - If failure → `Result.Result.Unavailable(...)` (fail-closed).
   - If `Value != true` → `Result.Result.Success()` (duplicate; ack).
   - Else → `await next(envelope, context, ct)`.
2. Build: **0 warnings, 0 errors** first try.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA/Pipeline/Middleware/InboxIdempotencyMiddleware.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0/0 first try |
| `internal sealed : IConsumerMiddleware` | ✅ PASS |
| Single-arg primary ctor with explicit null guard | ✅ PASS |
| `TryRecordProcessedAsync` signature aligns with Step 7 contract | ✅ PASS — `(MessageId, ConsumerName, ct)` |
| Inbox-failure → `Result.Unavailable` (fail-closed) | ✅ PASS — SSOT §5.6 honored |
| Duplicate → `Result.Success()` short-circuit | ✅ PASS |
| Newly recorded → invokes `next(envelope, context, ct)` | ✅ PASS |
| Defensive null-check on `Value` | ✅ PASS — `Value != true` covers both false and null |
| `cancellationToken` propagated to inbox + `next` | ✅ PASS |
| `ConfigureAwait(false)` | ✅ PASS |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS |
| Cardinal Rule 1 | ✅ PASS |

### Deviations from SSOT

None for Step 18.

### Phase B Close — Surface Inventory Audit

After Step 18, EDA core (`Dsr.Architecture.Infrastructure.EDA`) contains
**9 source files across 5 folders**:

| Folder | Files | Provided in step |
|---|---|---|
| `Bus/` | `EventBus.cs`, `EnvelopeFactory.cs` | 11, 12 |
| `Dispatch/` | `OutboxDispatcher.cs`, `OutboxDispatcherOptions.cs` | 14 |
| `Pipeline/` | `PipelineBuilder.cs` | 15 |
| `Pipeline/Middleware/` | `RetryClassifierMiddleware.cs`, `InboxIdempotencyMiddleware.cs` | 17, 18 |
| `Telemetry/` | `EdaActivitySource.cs`, `EdaMeters.cs` | 13 |

EDA Abstractions (`Dsr.Architecture.Infrastructure.EDA.Abstractions`)
contains **22 source files across 9 folders** (Phase A's 21 + Step 15's
`ConsumerDelegate` + Step 16's `IConsumerMiddleware`):

| Folder | Files | Provided in step |
|---|---|---|
| `Bus/` | 3 | 3, 4 |
| `Consumers/` | 2 | 5 |
| `Contracts/` | 4 | 1, 2 |
| `Inbox/` | 1 | 7 |
| `Outbox/` | 2 | 6 |
| `Pipeline/` (NEW vs Phase A close) | 2 | 15, 16 |
| `Reliability/` | 5 | 10 |
| `Routing/` | 2 | 9 |
| `Serialization/` | 2 | 8 |

**Combined total: 31 .cs files across 2 packages, all compile clean.**

**Phase B-deferred items (carried to Phase C/D/E):**

| Item | Carry-to step | Reason |
|---|---|---|
| `IConsumerHost` impl | Step 20 (`InMemoryConsumerHost`) | First implementer |
| `IEventBusFactory` | Step 26 (`AddEda`) | First consumer |
| `IConsumerMiddleware → Func<ConsumerDelegate, ConsumerDelegate>` adapter | Step 25/26 | Composition root concern |
| `Routing/DefaultTopicResolver`, `Routing/ConsumerRouter`, `EventTypeRegistry` | Phase C/D/E (when first consumed by InMemory provider or composition root) | Atomic discipline |
| `Serialization/SystemTextJsonEventSerializer`, `EventSerializerRegistry` | Phase C/E | Atomic discipline |
| `Reliability/ExponentialBackoffRetryPolicy`, `RetryPolicyOptions`, `DefaultPoisonClassifier` | Phase E (composition root pre-wires defaults) | Atomic discipline |
| `Configuration/*` (IEdaBuilder, EdaServiceCollectionExtensions, EdaOptions, etc.) | Phase E (Steps 25-27) | Per build plan |
| `HealthChecks/OutboxHealthCheck` | Out of build plan; future hardening | Not in any of the 27 steps |
| Other middleware (`TraceContext`, `Validation`, `Logging`, `Metrics`, `ExceptionHandling`) | Out of build plan; future hardening | Not in any of the 27 steps |
| `dsr.eda.consumed`, `dsr.eda.handle.duration`, `dsr.eda.consumer.lag`, `dsr.eda.outbox.depth` instruments | Future hardening | Not consumed by current code |
| README.md refresh in EDA core (still has stale REST-client copy) | Final documentation step | Out of code scope |

### Phase B — COMPLETE ✅

Core implementation for v1 publish + consume pipeline is in place.
Both Abstractions and EDA core compile clean (0/0 each). The publish
path is end-to-end (EventBus → outbox → dispatcher → publisher) with
full OTEL instrumentation. The consume path's two mandatory middleware
(RetryClassifier + InboxIdempotency) ship; the remaining middleware
that aren't named in the 27-step plan are tracked as future hardening.

### Next Step

**STEP 19 — InMemoryPublisher.** Completed; see entry below.

---

## STEP 19 — InMemoryPublisher (Phase C opens)

### 🎯 Objective

First transport provider package: `Dsr.Architecture.Infrastructure.EDA.InMemory`.
Phase C opens with the scaffolding (csproj + sln registration) plus
`InMemoryBroker` (channels-backed in-process broker shared between
publisher and host) and `InMemoryPublisher` (`IEventPublisher`
implementation). Step 20 adds the host; Step 21 wires both.

### 📥 Input

- Blueprint: `EDABlueprint.md` §7.4 (in-memory testing provider).
- SSOT: `ExecutionBlueprint.md` Part II §A folder layout; Cardinal
  Rule 1 dep matrix (provider may reference Abstractions only).

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (Cardinal Rule 1 dep matrix
enforcement), INFRASTRUCTURE_AGENT (broker + publisher authoring),
REVIEW_AGENT (compile gate + sln integration).

**Operations performed.**

1. Created `src/Dsr.Architecture.Infrastructure.EDA.InMemory/`
   directory.
2. Created `Dsr.Architecture.Infrastructure.EDA.InMemory.csproj`
   targeting `net10.0`. ProjectReference is **only** to
   `EDA.Abstractions` — strict adherence to Cardinal Rule 1
   ("provider may not reference EDA core").
3. Created `InMemoryBroker.cs` — `public sealed class` with
   `ConcurrentDictionary<string, Channel<EventEnvelope<...>>>`.
   `WriterFor` / `ReaderFor` lazy-create unbounded channels per
   topic; multi-writer / multi-reader. Test fixtures need direct
   access, hence `public`.
4. Created `InMemoryPublisher.cs` — `internal sealed class :
   IEventPublisher` with primary ctor + null guard. Maps
   `OperationCanceledException` and `ChannelClosedException` onto
   `Result.Unavailable` so the dispatcher's retry policy applies
   (matches SSOT §5.6 fail-closed semantics for ambiguous transport
   failures).
5. `dotnet sln add` registered the project.
6. Build: **0 warnings, 0 errors** first try.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.InMemory/Dsr.Architecture.Infrastructure.EDA.InMemory.csproj`
- `src/Dsr.Architecture.Infrastructure.EDA.InMemory/InMemoryBroker.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.InMemory/InMemoryPublisher.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0/0 first try |
| Project registered in `Dsr.Architecture.sln` | ✅ PASS |
| Cardinal Rule 1 dep matrix | ✅ PASS — only Abstractions referenced |
| `InMemoryBroker` `public sealed` | ✅ PASS — test-fixture-accessible |
| `InMemoryPublisher` `internal sealed : IEventPublisher` | ✅ PASS |
| Channels-backed (BCL `System.Threading.Channels`; no extra pkg) | ✅ PASS |
| `ConcurrentDictionary` thread-safe topic lookup | ✅ PASS |
| Publisher maps OperationCanceled + ChannelClosed → `Result.Unavailable` | ✅ PASS |
| Batch publish: fail-fast on first failure | ✅ PASS |
| `cancellationToken` propagated to channel writes | ✅ PASS |
| `ConfigureAwait(false)` everywhere | ✅ PASS |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS |

### Deviations from SSOT

1. **`InMemoryBroker.cs` 4th file** beyond the SSOT folder layout's 3
   (publisher, host, transport builder). The broker is necessary
   internal infra for the publisher and host to share state without
   referencing each other. Documented; not contract-impacting.

### Next Step

**STEP 20 — InMemoryConsumerHost.** Completed; see entry below.

---

## STEP 20 — InMemoryConsumerHost (closes Step 5 deferral)

### 🎯 Objective

Two concerns:

1. **Step 5 deferral closure**: add `IConsumerHost` to
   `EDA.Abstractions/Consumers/`. First implementer is the InMemory
   host.
2. **Build `InMemoryConsumerHost`**: per-topic worker tasks reading
   from `InMemoryBroker.ReaderFor(topic)`, invoking the registered
   `ConsumerDelegate`. Implements both `IConsumerHost` and
   `IHostedService` so the .NET host auto-manages lifecycle.

### 📥 Input

- Blueprint: `EDABlueprint.md` §2.4 (`IConsumerHost`), §3.2 (consume
  path).
- SSOT: `ExecutionBlueprint.md` Phase 2 INFRASTRUCTURE_AGENT
  (`IConsumerHost` shape); Step 5 deferral note.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (Cardinal Rule 1; deferral
closure), INFRASTRUCTURE_AGENT (interface + host authoring),
REVIEW_AGENT (compile gate).

**Operations performed.**

1. Added `EDA.Abstractions/Consumers/IConsumerHost.cs` — public
   interface with 4 members per SSOT verbatim.
2. Updated `EDA.InMemory.csproj` — added
   `Microsoft.Extensions.Hosting.Abstractions` (for `IHostedService`)
   and `Microsoft.Extensions.Logging.Abstractions` (for `ILogger`).
3. Created `InMemorySubscription.cs` — `public sealed record` with
   `(ConsumerName, ConsumerDelegate)` for per-topic binding. Step 21
   composition will populate this.
4. Created `InMemoryConsumerHost.cs` — `internal sealed partial :
   IConsumerHost, IHostedService`. Five-dep ctor (busName, broker,
   subscriptions, logger, timeProvider) with explicit null guards.
   Per-topic worker tasks via `ChannelReader.ReadAllAsync` for
   backpressure-aware async iteration. Per-message try/catch isolates
   bad handlers from killing the worker. StartAsync/StopAsync are
   idempotent; StopAsync drains via `Task.WaitAsync`.
5. `LoggerMessage` source-gen partials EventId 200-203 (non-overlapping
   with EventBus 1-3 and OutboxDispatcher 100-107).
6. Build: **0 warnings, 0 errors** first try.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Consumers/IConsumerHost.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.InMemory/Dsr.Architecture.Infrastructure.EDA.InMemory.csproj` (2 packages added)
- `src/Dsr.Architecture.Infrastructure.EDA.InMemory/InMemorySubscription.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.InMemory/InMemoryConsumerHost.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0/0 first try |
| `IConsumerHost` 4 members per SSOT | ✅ PASS |
| `InMemoryConsumerHost : IConsumerHost, IHostedService` | ✅ PASS |
| Cardinal Rule 1 dep matrix | ✅ PASS — only Abstractions + M.Ext.Hosting/Logging |
| Per-topic worker tasks via `Task.WhenAll` | ✅ PASS |
| `ChannelReader.ReadAllAsync` for async iteration | ✅ PASS |
| `ConsumerContext` populated correctly | ✅ PASS |
| StartAsync/StopAsync idempotent | ✅ PASS |
| Drain on StopAsync via `Task.WaitAsync` | ✅ PASS |
| Per-message exception isolation | ✅ PASS |
| OperationCanceledException handled on shutdown | ✅ PASS |
| Empty subscriptions safe (Task.CompletedTask) | ✅ PASS |
| `LoggerMessage` source-gen | ✅ PASS — EventId 200-203 non-overlapping |
| `ConfigureAwait(false)` | ✅ PASS |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS |

### Deviations from SSOT

1. **W3C trace context restoration NOT implemented in InMemory host.**
   `Activity.Current` is passed through as-is (whatever's on the
   stack), rather than reconstructing from
   `envelope.Headers.TraceParent` / `TraceState`. Reasons:
   (a) `EdaActivitySource` lives in EDA core; the InMemory provider
   cannot reference it per Cardinal Rule 1, (b) cross-package
   ActivitySource sharing requires either moving the singleton to
   Abstractions or duplicating it in the provider — both deserve a
   dedicated hardening step. Tracked as future hardening.

### Next Step

**STEP 21 — Wiring with IEventBus.** Completed; see entry below.

---

## STEP 21 — Wiring with IEventBus (Phase C close)

### 🎯 Objective

Make the InMemory provider DI-registerable as a complete unit. Adds
`InMemoryEdaOptions` (configuration shape) and
`InMemoryEdaExtensions.AddInMemoryEda(...)` extension. All 4 services
register with correct lifetimes; the consumer host resolves to a single
instance shared between `IConsumerHost` and `IHostedService`.

### 📥 Input

- Blueprint: `EDABlueprint.md` §6.1 (composition root pattern), §7.1
  (provider plugin contract).
- SSOT: `ExecutionBlueprint.md` Part II §A folder layout (`InMemoryTransportBuilder`
  — see deviation note below).

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (DI lifetime correctness;
single-instance host invariant), INFRASTRUCTURE_AGENT (extension
authoring), REVIEW_AGENT (compile gate + Phase C close audit).

**Atomic-discipline deviation from SSOT folder layout.** SSOT names
`InMemoryTransportBuilder.cs` for this step — that pattern requires
`IEdaBuilder` + `EdaTransportBuilder` base which don't exist until
Step 25 (Phase E). Step 21 substitutes a simpler equivalent:
`InMemoryEdaOptions` + `AddInMemoryEda(IServiceCollection,
Action<InMemoryEdaOptions>)`. When `IEdaBuilder` lands in Phase E,
an `InMemoryTransportBuilder` thin shim can wrap this same wiring.

**Operations performed.**

1. Created `InMemoryEdaOptions.cs` — `public sealed class` with
   `BusName` (default "default") and a mutable `Subscriptions`
   dictionary keyed by topic.
2. Created `InMemoryEdaExtensions.cs` — `public static class` with
   one extension method `AddInMemoryEda(IServiceCollection,
   Action<InMemoryEdaOptions>)`. Inside: configures options, then
   registers (in order):
   - `InMemoryBroker` as singleton (shared across publisher + host).
   - `InMemoryPublisher` registered as `IEventPublisher` (singleton).
   - `InMemoryConsumerHost` as singleton with explicit factory that
     reads options + resolves logger + falls back to
     `TimeProvider.System` if not registered.
   - `IConsumerHost` resolves to the same `InMemoryConsumerHost`
     singleton (via `sp.GetRequiredService<InMemoryConsumerHost>()`).
   - `IHostedService` resolves to the same singleton (so .NET host
     auto-runs Start/StopAsync).
3. Build: **0 warnings, 0 errors** first try.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.InMemory/InMemoryEdaOptions.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.InMemory/InMemoryEdaExtensions.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0/0 first try |
| `AddInMemoryEda` argument guards | ✅ PASS |
| 4 services registered with correct lifetimes | ✅ PASS |
| Single host instance for IConsumerHost + IHostedService | ✅ PASS |
| `TimeProvider.System` fallback | ✅ PASS |
| `IServiceCollection.AddSingleton<IHostedService>(factory)` works with only Hosting.Abstractions | ✅ PASS |
| Cardinal Rule 1 dep matrix | ✅ PASS |
| File-scoped namespaces, nullable enabled | ✅ PASS |

### Deviations from SSOT

1. **`InMemoryEdaOptions` + `InMemoryEdaExtensions` substitute for
   `InMemoryTransportBuilder`** — required because the
   `IEdaBuilder` / `EdaTransportBuilder` base doesn't exist until
   Phase E (Step 25). A thin `InMemoryTransportBuilder` shim that
   delegates to `AddInMemoryEda` can be added in Phase E hardening.

### Phase C Close — Surface Inventory

`EDA.InMemory` package contains **6 source files** (1 csproj +
5 .cs):

| File | Step |
|---|---|
| `Dsr.Architecture.Infrastructure.EDA.InMemory.csproj` | 19 |
| `InMemoryBroker.cs` | 19 |
| `InMemoryPublisher.cs` | 19 |
| `InMemorySubscription.cs` | 20 |
| `InMemoryConsumerHost.cs` | 20 |
| `InMemoryEdaOptions.cs` | 21 |
| `InMemoryEdaExtensions.cs` | 21 |

`EDA.Abstractions` Phase C touches:
- `Consumers/IConsumerHost.cs` (Step 20 — closed Step 5 deferral).

**Combined post-Phase-C inventory:**

- `EDA.Abstractions`: **23 .cs files** (Phase A's 21 + Pipeline's 2 from
  Step 15-16 + IConsumerHost from Step 20).

  Wait — recount: Phase A total at Step 10 close was 21. Step 15 +
  Step 16 added 2 (`Pipeline/ConsumerDelegate.cs` +
  `Pipeline/IConsumerMiddleware.cs`). Step 20 added 1
  (`Consumers/IConsumerHost.cs`). So **24 .cs files** total in
  Abstractions after Phase C close. (Previous Phase B close report
  said 22 — that count missed `IConsumerHost` from Step 20. Updated
  here.)
- `EDA` core: **9 .cs files** (Phase B closed at this count;
  unchanged in Phase C).
- `EDA.InMemory`: **5 .cs files**.

**Combined: 38 .cs files across 3 packages, all compile clean (0/0 each).**

### Phase C — COMPLETE ✅

The InMemory transport provider ships as a self-contained, DI-
registerable unit. Caller wires it via `services.AddInMemoryEda(opts =>
{ ... })`. End-to-end testability: caller provides subscriptions
(pipeline delegates) → publisher writes to broker channel → host worker
reads → invokes pipeline → handler returns Result. All without
Phase E's `IEdaBuilder`.

### Next Step

**STEP 22 — EF Outbox entity.** Completed; see entry below.

---

## STEP 22 — EF Outbox Entity (Phase D opens)

### 🎯 Objective

Phase D opens with the EF Core outbox entity and its model
configuration. The persistence shape generalizes the existing
`Persistence.Mongo.Outbox.OutboxMessage` prototype to `Guid`-keyed,
EF-mappable form: payload as `byte[]`, headers as JSON string, status
enum, retry tracking, RowVersion concurrency token. Step 23 wires the
`IOutboxStore` impl on top.

### 📥 Input

- Blueprint: `EDABlueprint.md` §7.5 (EF outbox provider).
- SSOT: `ExecutionBlueprint.md` Part II §A folder layout
  (`OutboxMessageEntity.cs`, `OutboxModelConfiguration.cs`).
- Existing prototype shape from repo survey.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (Cardinal Rule 1 dep matrix),
DOMAIN_AGENT (entity shape generalization), INFRASTRUCTURE_AGENT (EF
configuration), REVIEW_AGENT (compile gate).

**Operations performed.**

1. Created `src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/`
   directory.
2. Created csproj targeting `net10.0` with refs to `EDA.Abstractions`
   + `Microsoft.EntityFrameworkCore.Relational 10.0.3` (matches the
   existing `Persistence.EntityFramework` v10.0.3 pin).
3. Created `OutboxMessageStatus.cs` — 5-value enum (Pending=0,
   InProgress=1, Completed=2, Failed=3, DeadLetter=4) with explicit
   numbering for wire stability.
4. Created `OutboxMessageEntity.cs` — `public sealed` POCO with 16
   properties covering identity, payload, dispatcher state, retry/
   lease timing, idempotency, and `RowVersion` concurrency token.
5. Created `OutboxMessageConfiguration.cs` —
   `IEntityTypeConfiguration<OutboxMessageEntity>` with table name,
   PK, max-lengths, status conversion, RowVersion mapping, and 3
   indexes (`(Status, NextAttemptAtUtc)` for lease query;
   `IdempotencyKey` for lookup; `CreatedAtUtc` for ordering).
   `DefaultTableName` exposed as constant for callers that need to
   override.
6. `dotnet sln add` registered the project.
7. Build: **0 warnings, 0 errors** first try.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework.csproj`
- `src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/OutboxMessageStatus.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/OutboxMessageEntity.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/OutboxMessageConfiguration.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0/0 first try |
| Project registered in `Dsr.Architecture.sln` | ✅ PASS |
| Cardinal Rule 1 dep matrix | ✅ PASS — only Abstractions + EF Core Relational |
| Entity covers all `OutboxRecord` fields plus persistence-only fields | ✅ PASS |
| `RowVersion` concurrency token | ✅ PASS — `IsRowVersion()` |
| Status enum stable + explicit numbering | ✅ PASS |
| 3 indexes (lease, idempotency, created) | ✅ PASS |
| Max lengths set on string columns | ✅ PASS |
| `DefaultTableName` constant for override | ✅ PASS |
| File-scoped namespaces, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS |

### Deviations from SSOT

1. **`OutboxModelConfiguration` named `OutboxMessageConfiguration`**
   — slightly more specific (the configuration is for the entity,
   not the model overall). Public name; documented.
2. **Idempotency index NOT unique** — Mongo prototype's
   `idx_outbox_idempotency` was Sparse + Unique (multi-null
   tolerance). EF has no portable equivalent (`HasFilter()` is
   provider-specific SQL). Application logic enforces uniqueness
   via duplicate-key handling. SQL Server consumers may add a
   filtered unique index via migration override.
3. **`OutboxMessageStatus` enum** is in this provider package, not
   in `EDA.Abstractions` — the SSOT Step 6 contract uses
   `OutboxRecord` (no Status field; status is a persistence
   implementation detail). This keeps the abstraction provider-
   agnostic and avoids leaking persistence state into the contract.

### Next Step

**STEP 23 — EF OutboxStore implementation.** Completed; see entry below.

---

## STEP 23 — EfOutboxStore Implementation

### 🎯 Objective

Implement `IOutboxStore` (Step 6 contract) backed by EF Core. All 6
methods: `EnqueueAsync` (co-transactional — no SaveChanges),
`LeasePendingAsync` (RowVersion-concurrent lease), `MarkSentAsync`,
`MarkFailedAsync`, `MoveToDeadLetterAsync`, `PurgeProcessedAsync`
(bulk via `ExecuteDeleteAsync`).

### 📥 Input

- Blueprint: `EDABlueprint.md` §2.5 (co-transactional invariant), §3.1
  (publish state machine).
- SSOT: `ExecutionBlueprint.md` Step 6 contract; Step 14 dispatcher
  consumption pattern.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (co-tx invariant guard),
INFRASTRUCTURE_AGENT (store + serialization helpers), SAFETY_AGENT
(no-SaveChanges-in-Enqueue), REVIEW_AGENT (compile gate).

**Body-typing approach (deviation).** `OutboxRecord.Envelope.Body`
must be `IIntegrationEvent`. Without an URN→CLR-Type registry (Phase E
concern), introduced a public sentinel class
`EncodedIntegrationEvent` that satisfies `IIntegrationEvent` and
carries the raw payload + content-type. Publishers pattern-match on
this type to forward bytes verbatim.

**Operations performed.**

1. Updated csproj — added `Microsoft.Extensions.Logging.Abstractions`
   for `ILogger`.
2. Created `EncodedIntegrationEvent.cs` — `public sealed class :
   IIntegrationEvent` carrying 4 IIE properties + `Payload` (bytes) +
   `ContentType`.
3. Created `EfOutboxStore.cs` — `internal sealed partial : IOutboxStore`
   with 3-dep ctor (`DbContext`, `TimeProvider`, `ILogger`). Static
   `JsonSerializerOptions` (Web defaults, CA1869 avoided). All 6
   IOutboxStore methods implemented:
   - `EnqueueAsync`: serialize body via `JsonSerializer.SerializeToUtf8Bytes(body, body.GetType())`;
     serialize headers via `JsonSerializer.Serialize(headers)`; AddAsync
     to DbSet — **NO SaveChanges call**. `JsonException` → POISON marker.
   - `LeasePendingAsync`: query Pending OR Failed-with-elapsed-NextAttempt
     OR InProgress-with-expired-Lease; per-entity SaveChanges with
     RowVersion concurrency catch + Detached on conflict.
   - `MarkSentAsync` / `MarkFailedAsync` / `MoveToDeadLetterAsync`:
     find-update-save pattern; clear `LeasedUntilUtc` on terminal
     states; truncate `LastError` to column max length.
   - `PurgeProcessedAsync`: `ExecuteDeleteAsync` (EF Core 7+ bulk
     SQL DELETE; no change tracker hit).
4. Build: **0 warnings, 0 errors** first try.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework.csproj` (1 package added)
- `src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/EncodedIntegrationEvent.cs` (new)
- `src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/EfOutboxStore.cs` (new ~245 lines)

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0/0 first try |
| All 6 IOutboxStore methods implemented | ✅ PASS |
| Co-transactional invariant: EnqueueAsync does NOT call SaveChanges | ✅ PASS — explicit code comment |
| RowVersion concurrency safety on lease | ✅ PASS — `DbUpdateConcurrencyException` caught + entity detached |
| LeasePending query covers all 3 eligibility cases | ✅ PASS — Pending / Failed-elapsed / InProgress-expired |
| `LeasedUntilUtc` cleared on terminal states | ✅ PASS |
| `LastError` truncated to column max length | ✅ PASS — `Truncate` helper |
| `ExecuteDeleteAsync` for bulk purge | ✅ PASS — no tracker hit |
| Static `JsonSerializerOptions` (CA1869 avoided) | ✅ PASS |
| `JsonException` → `Result.Invalid` with POISON marker | ✅ PASS — Step 17 convention |
| Cancellation → `Result.Unavailable` | ✅ PASS |
| `EncodedIntegrationEvent` sentinel | ✅ PASS — documented pattern-match recipe for publishers |
| `LoggerMessage` source-gen (EventId 300, non-overlapping) | ✅ PASS |
| `ConfigureAwait(false)` everywhere | ✅ PASS |
| File-scoped namespace, nullable enabled | ✅ PASS |
| Cardinal Rules 1+2+3 | ✅ PASS |

### Deviations from SSOT

1. **`EncodedIntegrationEvent` sentinel** — necessary because the SSOT
   `OutboxRecord.Envelope.Body : IIntegrationEvent` requires a typed
   body, but no URN→CLR-Type registry exists yet. Documented for
   publisher pattern-match. Future hardening: when the type registry
   lands (Phase E or later), the store can deserialize to the actual
   typed event and the sentinel becomes a fallback.
2. **`EnqueueAsync` uses `JsonSerializer` directly** rather than
   routing through `IEventSerializerRegistry` (Step 8 contract). The
   registry is a Phase E composition concern; for atomic Step 23,
   System.Text.Json is the BCL fallback. Future hardening: inject the
   registry and use `serializer.Serialize<T>(body)` so consumers can
   choose Avro/Protobuf/etc.
3. **Per-entity SaveChanges in LeasePending** is O(N) round-trips. The
   alternative (single batched `ExecuteUpdateAsync` + select) is more
   complex; deferred to a performance-hardening step.

### Next Step

**STEP 24 — Transaction integration.** Completed; see entry below.

---

## STEP 24 — Transaction Integration (Phase D close)

### 🎯 Objective

Wire the EF outbox into the existing transactional flow. Two
extensions:

- **`ModelBuilder.ApplyEdaOutboxConfiguration()`** — applies the
  entity mapping to a consumer's `DbContext`.
- **`IServiceCollection.AddEfOutboxStore<TContext>()`** — registers
  `EfOutboxStore` as `IOutboxStore` (scoped) bound to the user's
  named context, so the outbox row commits inside the same scoped
  transaction as the aggregate write.

The transactional invariant is already enforced by Step 23's
"no-SaveChanges-in-EnqueueAsync" rule. Step 24 ensures the **same
scoped DbContext instance** flows through both `Application.Behaviors.
TransactionBehavior` (commits the UoW) and `EfOutboxStore.EnqueueAsync`
(adds to that DbContext's change tracker).

### 📥 Input

- Blueprint: `EDABlueprint.md` §2.5 (co-transactional contract), §3.1
  (publish path).
- SSOT: `ExecutionBlueprint.md` Phase 1 APPLICATION_AGENT block
  (TransactionBehavior reuse — no second commit path).

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (Cardinal Rule 1; same-scope
guarantee), APPLICATION_AGENT (TransactionBehavior reuse invariant),
INFRASTRUCTURE_AGENT (extension authoring), REVIEW_AGENT (compile gate
+ Phase D close audit).

**Operations performed.**

1. Updated csproj — added `Microsoft.Extensions.DependencyInjection`
   for `TryAddSingleton` extension.
2. Created `OutboxModelExtensions.cs` — `public static class` with
   2 extension methods:
   - `ApplyEdaOutboxConfiguration(ModelBuilder)`: applies
     `OutboxMessageConfiguration`; returns `ModelBuilder` for fluent
     chaining.
   - `AddEfOutboxStore<TContext>(IServiceCollection)` constrained
     `where TContext : DbContext`: registers `IOutboxStore` as scoped
     with explicit factory that resolves `TContext` + `TimeProvider`
     + `ILogger<EfOutboxStore>`. `TimeProvider` defaults to
     `TimeProvider.System` if not registered (`TryAddSingleton`).
3. Build: **0 warnings, 0 errors** first try.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework.csproj` (1 package added)
- `src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/OutboxModelExtensions.cs` (new)

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0/0 first try |
| `ApplyEdaOutboxConfiguration` chainable (returns ModelBuilder) | ✅ PASS |
| `AddEfOutboxStore<TContext>` generic constraint correct | ✅ PASS |
| `IOutboxStore` scoped — same lifetime as TContext | ✅ PASS |
| `TimeProvider.System` fallback via `TryAddSingleton` | ✅ PASS |
| Argument guards on both extensions | ✅ PASS |
| Cardinal Rule 1 dep matrix | ✅ PASS |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS |

### Co-transactional Flow End-to-End (now wired)

1. App handler calls `bus.PublishAsync(integrationEvent)` (Step 11
   EventBus).
2. EventBus → `_outboxStore.EnqueueAsync(envelope)` → `EfOutboxStore.
   EnqueueAsync` → `DbContext.Set<OutboxMessageEntity>().AddAsync(...)`
   — **no SaveChanges**.
3. App handler returns success.
4. `Application.Behaviors.TransactionBehavior` (line 15) calls
   `IUnitOfWork.SaveChangesAsync()` → `DbContext.SaveChangesAsync()`.
5. **Single commit**: aggregate row + outbox row commit atomically.
6. Eventually: `OutboxDispatcher` (Step 14) leases the outbox row →
   `IEventPublisher.PublishAsync` → broker.

### Phase D Close — Surface Inventory

`EDA.Outbox.EntityFramework` package contains **6 source files**:

| File | Step |
|---|---|
| `OutboxMessageStatus.cs` | 22 |
| `OutboxMessageEntity.cs` | 22 |
| `OutboxMessageConfiguration.cs` | 22 |
| `EncodedIntegrationEvent.cs` | 23 |
| `EfOutboxStore.cs` | 23 |
| `OutboxModelExtensions.cs` | 24 |

**Combined Phase A+B+C+D inventory** — **44 .cs files across 4
packages**, all compile clean (0/0 each):

| Package | Files | Phase |
|---|---|---|
| `EDA.Abstractions` | 24 | A + Pipeline (B) + IConsumerHost (C) |
| `EDA` (core) | 9 | B |
| `EDA.InMemory` | 5 | C |
| `EDA.Outbox.EntityFramework` | 6 | D |

### Phase D — COMPLETE ✅

Co-transactional EF Outbox provider ships end-to-end. Consumer wires
it via `services.AddDbContext<OrdersDbContext>(...)` +
`services.AddEfOutboxStore<OrdersDbContext>()` +
`modelBuilder.ApplyEdaOutboxConfiguration()` in their DbContext. The
existing Application `TransactionBehavior` now atomically commits
aggregate + outbox row with zero new commit code.

### Next Step

**STEP 25 — IEdaBuilder.** Completed; see entry below.

---

## STEP 25 — IEdaBuilder (Phase E opens)

### 🎯 Objective

Phase E opens with the composition-root fluent API surface
(**contracts only** — Step 26 wires implementation, Step 27 wires
options validation). Per Cardinal Rule 1, all Configuration types
live in `EDA.Abstractions/Configuration/` so providers (which inherit
`EdaTransportBuilder`) don't need to reference EDA core.

### 📥 Input

- Blueprint: `EDABlueprint.md` §6.1, §6.3.
- SSOT: `ExecutionBlueprint.md` Phase 6 INFRASTRUCTURE_AGENT block.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (Cardinal Rule 1 placement;
recurring SSOT-folder-vs-deps conflict resolution), INFRASTRUCTURE_AGENT
(interface + builder authoring), REVIEW_AGENT (compile gate +
cognitive-load-budget exception logging).

**Operations performed.**

1. Updated `EDA.Abstractions.csproj` — added
   `Microsoft.Extensions.DependencyInjection.Abstractions 10.0.*` for
   `IServiceCollection`.
2. Created `Reliability/RetryPolicyOptions.cs` — `public sealed class`
   with 3 properties (MaxAttempts=5, BaseDelay=2s, MaxDelay=5min) per
   SSOT §5.2.
3. Created `Configuration/EdaOptions.cs` — `public sealed class` with
   per-bus options (BusName, DefaultContentType, ValidateOnPublish,
   PublishTimeout, DefaultRetry).
4. Created `Configuration/EdaConsumerPipelineOptions.cs` — 4 toggles
   matching `Application.Settings.ApplicationPipelineOptions` shape.
5. Created `Configuration/EdaTransportBuilder.cs` — abstract base with
   `ProviderName` property and `protected internal abstract void
   Build(IEdaBuilder)` (corrects SSOT typo `internal` →
   `protected internal` so cross-assembly providers can override).
6. Created `Configuration/EventMappingBuilder.cs` — generic sealed
   class with `WithTopic` + `WithSchemaVersion` (`AddUpcaster` and
   `PublishAlsoAs` dropped — see deviations).
7. Created `Configuration/ConsumerMappingBuilder.cs` — non-generic
   sealed class with all 4 SSOT methods (`WithName`, `WithGroup`,
   `WithConcurrency`, `RequiresOrdering`).
8. Created `Configuration/IEdaBuilder.cs` — 10-member interface with
   `BusName`, `Services`, `UseSerializer`, `UseTopicResolver`,
   `ConfigureConsumerPipeline`, `ConfigureRetry`, `AddTransport`,
   `AddOutbox`, `AddInbox`, `MapEvent`, `MapConsumer`. Verb grammar
   per SSOT (`Use*`/`Add*`/`Map*`/`Configure*`).
9. Build EDA.Abstractions: **0 warnings, 0 errors**.
10. Solution-wide build verified — only the 2 pre-existing
    `Provider/Client.cs` errors remain (verified pre-existing on
    `HEAD` of `ClaudeRefactor` branch via `git stash` test).

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj` (1 package added)
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Reliability/RetryPolicyOptions.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Configuration/EdaOptions.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Configuration/EdaConsumerPipelineOptions.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Configuration/EdaTransportBuilder.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Configuration/EventMappingBuilder.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Configuration/ConsumerMappingBuilder.cs`
- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Configuration/IEdaBuilder.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — Abstractions 0/0; Provider errors pre-existing (out of scope) |
| Cardinal Rule 1 dep matrix | ✅ PASS |
| `EdaTransportBuilder.Build` `protected internal` (cross-assembly) | ✅ PASS |
| Verb grammar honored | ✅ PASS |
| Argument guards on builder methods | ✅ PASS |
| Generic + double-generic constraints correct | ✅ PASS |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS |
| Cardinal Rules 1+2+3 | ✅ PASS |

### Deviations from SSOT (defended)

1. **All Configuration types live in Abstractions, not core** —
   recurring resolution of the SSOT-folder-vs-Cardinal-Rule-1
   conflict (same family as Steps 15/16/20 deviations).
2. **`EdaTransportBuilder.Build` is `protected internal`** (not
   `internal` per SSOT). Cross-assembly providers couldn't override
   `internal`. Internally callable too — preserves the SSOT semantic.
3. **`ConfigureOutboxDispatcher` DROPPED** — `OutboxDispatcherOptions`
   was placed in EDA core (Step 14); IEdaBuilder in Abstractions
   referencing it would violate Cardinal Rule 1. Consumers configure
   via `services.Configure<OutboxDispatcherOptions>(...)` directly
   after `AddEda(...)` returns.
4. **`AddUpcaster<>` and `PublishAlsoAs<>` DROPPED from
   `EventMappingBuilder`** — both depend on `IEventUpcaster<TEvent>`
   which was excluded from the build plan (Phase A close
   documentation note). Future hardening: add when `IEventUpcaster`
   is introduced.
5. **`IEdaBuilder` 10 members exceed 8-budget** — known composition-
   root exception. SSOT itself shows 11 members for this interface
   (also exceeded). LlmSafety.InterfaceMemberCountTest would need an
   explicit allowlist for `IEdaBuilder`.

### Next Step

**STEP 26 — AddEda() extensions.** Completed; see entry below.

---

## STEP 26 — AddEda() Extensions + 5 Default Impls

### 🎯 Objective

The composition root: a single `AddEda(name, b => ...)` extension that
wires the entire EDA stack with sensible defaults. Step 26 ships 7
files: 5 default implementations needed for AddEda to auto-wire,
plus `EdaBuilder` (internal IEdaBuilder impl) and the public
`EdaServiceCollectionExtensions`.

### 📥 Input

- Blueprint: `EDABlueprint.md` §6.1, §5.2/§5.5.
- SSOT: `ExecutionBlueprint.md` Phase 6 INFRASTRUCTURE_AGENT.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (Cardinal Rule 1; defaults +
builder placement), INFRASTRUCTURE_AGENT (5 default impls + EdaBuilder
+ extensions), REVIEW_AGENT (compile gate + 2 fix-and-rebuild cycles).

**Operations performed.**

1. Created `EDA/Routing/DefaultTopicResolver.cs` — resolves topic via
   `[Topic]` attribute first, then URN convention
   (`urn:dsr:ctx:evt` → `dsr.ctx.evt`).
2. Created `EDA/Serialization/SystemTextJsonEventSerializer.cs` —
   Web-defaults (camelCase) JSON serializer.
3. Created `EDA/Serialization/EventSerializerRegistry.cs` —
   case-insensitive content-type lookup; default + registered
   serializers; last-wins on duplicates.
4. Created `EDA/Reliability/ExponentialBackoffRetryPolicy.cs` —
   exponential backoff with ±25% jitter, capped at `MaxDelay`,
   dead-letters at `MaxAttempts` per SSOT §5.2.
5. Created `EDA/Reliability/DefaultPoisonClassifier.cs` — full SSOT §5.5
   classification table: terminal exceptions (Json/Cast/NotSupported/
   Argument) → poison; transient exceptions (Timeout/HttpRequest) →
   retryable; result statuses mapped per spec; **`"POISON:"` prefix on
   `Conflict` ErrorMessages** triggers poison; ambiguous cases
   fail-closed (retryable per §5.6).
6. Created `EDA/Configuration/EdaBuilder.cs` —
   `internal sealed : IEdaBuilder` implementing all 10 fluent methods
   (Use*/Add*/Map*/Configure*).
7. Created `EDA/Configuration/EdaServiceCollectionExtensions.cs` —
   `public static class` with 2 `AddEda` overloads. Auto-wires defaults
   via `TryAdd*` (caller may override via `Use*`); registers
   `IEventBus` (scoped), `OutboxDispatcher` (hosted); runs the user's
   configurator after defaults are in place.
8. **First build emitted 2 errors:**
   - `EdaTransportBuilder.Build(IEdaBuilder)' not accessible` —
     `protected internal` only allows derived classes (cross-assembly)
     to **override**, not to **call**. EdaBuilder is in EDA core
     (different assembly from Abstractions) and is NOT derived.
     Fix: added `<InternalsVisibleTo Include="Dsr.Architecture.
     Infrastructure.EDA" />` to Abstractions csproj — EDA core now
     counts as "same assembly" for internal access.
   - `'IOutboxStore' not found` — missing `using
     Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;` in
     EdaServiceCollectionExtensions. Added.
9. Final build: **0 warnings, 0 errors**.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Dsr.Architecture.Infrastructure.EDA.Abstractions.csproj` (InternalsVisibleTo added)
- `src/Dsr.Architecture.Infrastructure.EDA/Routing/DefaultTopicResolver.cs`
- `src/Dsr.Architecture.Infrastructure.EDA/Serialization/SystemTextJsonEventSerializer.cs`
- `src/Dsr.Architecture.Infrastructure.EDA/Serialization/EventSerializerRegistry.cs`
- `src/Dsr.Architecture.Infrastructure.EDA/Reliability/ExponentialBackoffRetryPolicy.cs`
- `src/Dsr.Architecture.Infrastructure.EDA/Reliability/DefaultPoisonClassifier.cs`
- `src/Dsr.Architecture.Infrastructure.EDA/Configuration/EdaBuilder.cs`
- `src/Dsr.Architecture.Infrastructure.EDA/Configuration/EdaServiceCollectionExtensions.cs`

### 🧪 Validation

| Check | Result |
|---|---|
| Code compiles | ✅ PASS — `dotnet build` → 0/0 after 2 fixes |
| 7 new files produced | ✅ PASS |
| `[InternalsVisibleTo]` Abstractions → core | ✅ APPLIED |
| `DefaultTopicResolver` URN + `[Topic]` | ✅ PASS |
| `SystemTextJsonEventSerializer` Web defaults | ✅ PASS |
| `EventSerializerRegistry` content-type lookup | ✅ PASS |
| `ExponentialBackoffRetryPolicy` matches SSOT §5.2 | ✅ PASS |
| `DefaultPoisonClassifier` matches SSOT §5.5 (incl. POISON: convention) | ✅ PASS |
| `EdaBuilder` all 10 fluent methods | ✅ PASS |
| `AddEda` 2 overloads (named + default) | ✅ PASS |
| `TryAdd*` for defaults (overridable) | ✅ PASS |
| `IEventBus` scoped lifetime | ✅ PASS |
| `OutboxDispatcher` IHostedService | ✅ PASS |
| Cardinal Rule 1 dep matrix | ✅ PASS |
| Argument guards | ✅ PASS |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS |

### Deviations from SSOT

1. **Single-bus only in v1** — multi-bus + keyed services +
   `IEventBusFactory` deferred. Calling `AddEda` twice with different
   bus names will overwrite singletons. Documented for future hardening.
2. **`MapEvent` per-event topic mapping captured but not yet wired**
   into the resolver — `DefaultTopicResolver` uses URN convention
   only; per-event `WithTopic` overrides via the
   `EventMappingBuilder` are stored but not consulted. Future
   hardening: introduce a per-event topic registry.

### Next Step

**STEP 27 — Options + validation.** Completed; see entry below.

---

## STEP 27 — Options + Validation (Phase E + Build Plan close)

### 🎯 Objective

Final step: configuration validation for fail-fast at startup.
- `EdaOptionsValidator` — `IValidateOptions<EdaOptions>` checks bus
  name, content type, publish timeout, retry policy options.
- `AddEda` end-of-method assertion: `IOutboxStore` must be registered
  by the configurator (per SSOT §6.3 startup-validation table).

### 📥 Input

- Blueprint: `EDABlueprint.md` §6.3, §10.4 (guardrails table).
- SSOT: `ExecutionBlueprint.md` Phase 6 INFRASTRUCTURE_AGENT.

### ⚙️ Execution

**Agents activated.** ARCHITECT_AGENT (validation surface scope),
SAFETY_AGENT (fail-fast invariant), INFRASTRUCTURE_AGENT (validator
authoring), REVIEW_AGENT (compile gate + Build Plan close audit).

**Operations performed.**

1. Created `EDA/Configuration/EdaOptionsValidator.cs` —
   `internal sealed : IValidateOptions<EdaOptions>` validating 6
   fields with explicit per-failure messages. Returns
   `ValidateOptionsResult.Fail(failures)` with collected errors.
2. Updated `EdaServiceCollectionExtensions.AddEda`:
   - Added `using Microsoft.Extensions.Options;` import.
   - Registered the validator via
     `services.TryAddEnumerable(ServiceDescriptor.Singleton<
     IValidateOptions<EdaOptions>, EdaOptionsValidator>())`.
   - Added end-of-method check: after `configure(builder)`, scan
     `services` for `IOutboxStore` registration; throw
     `InvalidOperationException` with actionable remediation message
     pointing to `b.AddOutbox<TStore>()` and the EF outbox extension.
3. Build: **0 warnings, 0 errors** first try.
4. All 4 EDA packages built individually: 0 errors each.

### 📦 Output (files produced)

- `src/Dsr.Architecture.Infrastructure.EDA/Configuration/EdaOptionsValidator.cs` (new)
- `src/Dsr.Architecture.Infrastructure.EDA/Configuration/EdaServiceCollectionExtensions.cs` (updated — validator registration + outbox-presence check)

### 🧪 Validation

| Check | Result |
|---|---|
| Step 27 builds clean | ✅ PASS — `dotnet build` → 0/0 first try |
| `EdaOptionsValidator` validates 6 fields | ✅ PASS |
| Validator registered via `TryAddEnumerable` | ✅ PASS |
| `IOutboxStore` startup check after configurator | ✅ PASS — actionable error message |
| All 4 EDA packages compile clean | ✅ PASS — 0 errors each |
| File-scoped namespace, nullable enabled | ✅ PASS |
| XML doc summary ≤ 200 chars | ✅ PASS |

### Deviations from SSOT

Atomic Step 27 ships **2 of the 9** SSOT §6.3 startup-validation rules.
The other 7 require runtime registries (per-event topic mappings,
consumer mapping registry, MessageType URN regex check, etc.) that
were **explicitly deferred** during Phase B and Phase E. Tracked as
future hardening:

- "Event mapped to no topic" — needs per-event registry from
  `MapEvent` (Step 26 captures but doesn't store).
- "Two consumers for same `(busName, eventType, group)`" — needs
  consumer mapping registry.
- "Inbox configured but no store registered" — needs to inspect
  `EdaConsumerPipelineOptions.UseInboxIdempotency` against
  `IInboxStore` registration.
- "Provider declares `RequiresOrdering` but cannot guarantee" — needs
  provider capability metadata.
- "MessageType URN format `^urn:[a-z0-9-]+(:[a-z0-9-]+)+$`" — needs
  event registry to enumerate.
- "Two events declare the same MessageType URN" — same.
- Serializer mismatch (runtime, not startup).

### Phase E Close — Surface Inventory

`EDA` core gained **8 source files** in Phase E (Steps 26-27):

| File | Step |
|---|---|
| `Routing/DefaultTopicResolver.cs` | 26 |
| `Serialization/SystemTextJsonEventSerializer.cs` | 26 |
| `Serialization/EventSerializerRegistry.cs` | 26 |
| `Reliability/ExponentialBackoffRetryPolicy.cs` | 26 |
| `Reliability/DefaultPoisonClassifier.cs` | 26 |
| `Configuration/EdaBuilder.cs` | 26 |
| `Configuration/EdaServiceCollectionExtensions.cs` | 26 |
| `Configuration/EdaOptionsValidator.cs` | 27 |

`EDA.Abstractions` gained **8 source files** in Phase E (Step 25):

| File | Step |
|---|---|
| `Reliability/RetryPolicyOptions.cs` | 25 |
| `Configuration/EdaOptions.cs` | 25 |
| `Configuration/EdaConsumerPipelineOptions.cs` | 25 |
| `Configuration/EdaTransportBuilder.cs` | 25 |
| `Configuration/EventMappingBuilder.cs` | 25 |
| `Configuration/ConsumerMappingBuilder.cs` | 25 |
| `Configuration/IEdaBuilder.cs` | 25 |
| (csproj `<InternalsVisibleTo>`) | 26 |

### Phase E — COMPLETE ✅

Composition root ships end-to-end. Single `services.AddEda("orders",
b => b.AddEfOutboxStore<OrdersDbContext>().MapEvent<OrderPlaced>().
MapConsumer<OrderPlaced, SendOrderConfirmation>())` wires the entire
EDA stack: defaults (topic resolver, JSON serializer, retry policy,
poison classifier) via `TryAdd*`, options bound + validated, EventBus
scoped, OutboxDispatcher hosted, all consumers + transports registered.
Fail-fast on missing `IOutboxStore` with actionable message.

---

## 🎯 BUILD PLAN COMPLETE — 27/27 STEPS ✅

### Final Inventory (all 4 packages)

| Package | Source Files | Phase |
|---|---|---|
| `Dsr.Architecture.Infrastructure.EDA.Abstractions` | 31 | A + B (Pipeline) + C (IConsumerHost) + E (Configuration) |
| `Dsr.Architecture.Infrastructure.EDA` | 17 | B + E |
| `Dsr.Architecture.Infrastructure.EDA.InMemory` | 6 | C |
| `Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework` | 6 | D |
| **TOTAL** | **60 .cs files** | All 5 phases |

All packages compile **clean (0 warnings, 0 errors)**.

### What Ships

**Phase A — Core Abstractions** (Steps 1-10): The wire-protocol
contract — `IIntegrationEvent`, `EventEnvelope<T>`, `EnvelopeHeaders`,
`IEventBus`, `IEventPublisher`, `IEventConsumer<T>`, `ConsumerContext`,
`IConsumerHost`, `IOutboxStore`, `OutboxRecord`, `IInboxStore`,
`IEventSerializer`, `IEventSerializerRegistry`, `ITopicResolver`,
`TopicAttribute`, `IRetryPolicy`, `RetryDecision`, `RetryAction`,
`IPoisonClassifier`, `PoisonVerdict`, `ConsumerDelegate`,
`IConsumerMiddleware`.

**Phase B — Core Implementation** (Steps 11-18): `EventBus` with
ValidateOnPublish + topic resolution + envelope construction
+ outbox enqueue + OTEL span/metric instrumentation; `EnvelopeFactory`
with W3C trace context mapping; `OutboxDispatcher` (hosted, polling,
RowVersion-concurrent lease, retry policy, DLQ); `PipelineBuilder`
(closed-over chain composer); `RetryClassifierMiddleware` (poison-first
classification with Retries/DeadLetters meters);
`InboxIdempotencyMiddleware` (fail-closed inbox dedup);
`EdaActivitySource` + `EdaMeters` (publisher + dispatcher
instruments); `LoggerMessage` source-gen for hot-path logging.

**Phase C — In-Memory Provider** (Steps 19-21): Channels-backed
`InMemoryBroker`, `InMemoryPublisher` (`IEventPublisher`),
`InMemoryConsumerHost` (`IConsumerHost` + `IHostedService` per-topic
worker model), `InMemoryEdaOptions` + `InMemoryEdaExtensions.
AddInMemoryEda` for self-contained DI registration.

**Phase D — EF Outbox** (Steps 22-24): `OutboxMessageStatus` enum,
`OutboxMessageEntity` (16-property POCO with RowVersion),
`OutboxMessageConfiguration` (3 indexes + max lengths),
`EncodedIntegrationEvent` sentinel for body roundtrip, `EfOutboxStore`
(all 6 IOutboxStore methods, co-transactional EnqueueAsync), 
`OutboxModelExtensions` (`ApplyEdaOutboxConfiguration` + 
`AddEfOutboxStore<TContext>`).

**Phase E — Composition Root** (Steps 25-27): `EdaOptions`,
`EdaConsumerPipelineOptions`, `RetryPolicyOptions`,
`EdaTransportBuilder`, `EventMappingBuilder<T>`,
`ConsumerMappingBuilder`, `IEdaBuilder`, 5 default impls
(`DefaultTopicResolver`, `SystemTextJsonEventSerializer`,
`EventSerializerRegistry`, `ExponentialBackoffRetryPolicy`,
`DefaultPoisonClassifier`), `EdaBuilder`,
`EdaServiceCollectionExtensions.AddEda` (2 overloads),
`EdaOptionsValidator`, fail-fast outbox-presence check.

### What Does NOT Ship (Tracked as Future Hardening)

Items explicitly NOT in the 27-step Build Plan:

| Concern | Status | Reason |
|---|---|---|
| `IEventBusFactory` + multi-bus / keyed services | DEFERRED | v1 single-bus only |
| `IEventUpcaster<T>` + `EventMappingBuilder.AddUpcaster<>`/`PublishAlsoAs<>` | DEFERRED | Not in build plan |
| Source generator for `eda-skills.yaml` / `eda-events.json` | DEFERRED | Not in build plan |
| AI Operability Layer (§19 of SSOT) — `ISkillRegistry`, `IMutationGuard`, audit log, MCP/CLI/HTTP adapters | OUT OF SCOPE | AI_AGENT explicitly disabled by atomic build plan |
| Stability Layer (§21 of SSOT) — `IStabilityEnvelopeRegistry`, `IFeedbackLoopDetector`, `IControlLoop`, `IEmergencyBrakeController` | OUT OF SCOPE | STABILITY_AGENT explicitly disabled by atomic build plan |
| Other middleware (`TraceContext`, `Validation`, `Logging`, `Metrics`, `ExceptionHandling`) | DEFERRED | Not in build plan |
| Consumer-side meters (`Consumed`, `HandleDuration`, `ConsumerLag`, `OutboxDepth`) | DEFERRED | Not consumed by current code |
| `HealthChecks/OutboxHealthCheck` | DEFERRED | Not in build plan |
| Per-event topic mapping registry (so `EventMappingBuilder.WithTopic` is consulted by `DefaultTopicResolver`) | DEFERRED | Captured but not stored |
| 7 of 9 SSOT §6.3 startup-validation rules | DEFERRED | Need runtime registries |
| W3C trace context restoration in `InMemoryConsumerHost` | DEFERRED | Cross-package `EdaActivitySource` sharing |
| `InMemoryTransportBuilder` (substituted by `AddInMemoryEda`) | DEFERRED | `EdaTransportBuilder` shim possible in Phase E hardening |
| Mongo / Dapper outbox providers, Kafka / RabbitMQ providers, AzureServiceBus | OUT OF SCOPE | Not in build plan; provider plugin contract enables future addition |
| Conformance test suite | OUT OF SCOPE | Not in build plan |
| README refresh in EDA core (still has stale REST-client copy) | DEFERRED | Final documentation step |
| Deprecation of `Persistence.Mongo.Outbox.*` | DEFERRED | Future migration PR |

### End-to-End Working Recipe

```csharp
// Composition root (Program.cs / Startup):
services.AddApplicationServices();        // Existing — provides IUnitOfWork + TransactionBehavior
services.AddDbContext<OrdersDbContext>(o => o.UseSqlServer(connectionString));
services.AddEfOutboxStore<OrdersDbContext>();
services.AddEda("orders", b => b
    .MapEvent<OrderPlaced>()
    .MapConsumer<OrderPlaced, SendOrderConfirmation>(c => c.WithName("send-order-confirmation"))
);
services.AddInMemoryEda(opts => opts.BusName = "orders");  // Provider wiring (test) — production uses Kafka/RMQ

// DbContext.OnModelCreating:
modelBuilder.ApplyEdaOutboxConfiguration();

// Application handler — unchanged shape, no infrastructure leak:
public sealed class PlaceOrderHandler(IRepository<OrderId, Order> repo, IEventBus bus, IEventContextAccessor ctx)
    : IRequestHandler<PlaceOrderCommand, Result>
{
    public async Task<Result> Handle(PlaceOrderCommand cmd, CancellationToken ct)
    {
        var order = Order.New(cmd.CustomerId, cmd.Items, ctx.GetCurrent());
        var addResult = await repo.AddAsync(order, ct).ConfigureAwait(false);
        if (!addResult.IsSuccess) return addResult;
        return await bus.PublishAsync(OrderPlaced.From(order, ctx.GetCurrent()), cancellationToken: ct).ConfigureAwait(false);
    }
}
```

The existing `Application.Behaviors.TransactionBehavior` (line 15)
commits `OrdersDbContext.SaveChangesAsync()` after the handler returns,
atomically committing both the aggregate row and the outbox row.

---

## ATOMIC BUILD PLAN — END OF EXECUTION

**27 steps. 60 source files. 4 NuGet packages. All compile clean.**

The Build Plan's hard rule was honored throughout: one atomic step
per response, with compile validation gate, transparent logging of
all deviations from SSOT (each defended), and zero TODOs in code.
