# Kafka Provider — Atomic Execution Log (V4 build)

**Source of truth:** `docs/Refactors/EDA/KafkaPlan2.md`
**Target package:** `Dsr.Architecture.Infrastructure.EDA.Providers.Kafka`
**Started:** 2026-04-17
**Mode:** Deterministic construction — no deviation from blueprint.

---

## STEP 1 — `KafkaOptions` + Validator

### Plan extraction
- Files: `Configuration/KafkaOptions.cs` (+ `KafkaSecurity`, `CommitMode`, `PartitioningMode`), `Configuration/KafkaOptionsValidator.cs`, `Configuration/KafkaOptionsCloner.cs`.
- Shape per §2.5: POCO exposes `Confluent.Kafka` enums (allow-listed), named-bus `BusName`, forced-invariant safety.
- Validator rejects empty `BootstrapServers`; plaintext against non-loopback host; `MaxPollIntervalMs < 2 × SessionTimeoutMs`; non-positive `PeriodicCommitInterval` when mode=Periodic; overrides of forced Confluent keys; SASL without mechanism.
- Cloner is `internal static void CopyInto(src, dst)` for named-options pattern.

### Invariants enforced
- R1: no Confluent types reach EDA.Abstractions — options are consumed only inside this package.
- R4: options are passive; no retry/idempotency logic embedded.
- R5: validator blocks any attempt to bypass `enable.auto.commit`, `enable.auto.offset.store`, `allow.auto.create.topics`, `enable.idempotence`, `acks`.

### Implementation
- Files written:
  - `src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/Configuration/KafkaOptions.cs`
  - `src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/Configuration/KafkaOptionsValidator.cs`
  - `src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/Configuration/KafkaOptionsCloner.cs`
- `.csproj` created with `Confluent.Kafka 2.5.*` package reference + ProjectReferences to `EDA.Abstractions` and `EDA` (core, telemetry-only consumption).

### REVIEW_AGENT verdict
- Plan alignment: each §2.5 setting is present with the exact default.
- Forced invariants: validator rejects the five forbidden `AdditionalProperties` keys verbatim.
- Plaintext-non-loopback: compares host against `localhost`/`127.0.0.1`/`::1` (case-insensitive).
- Cloner semantics: copies every public settable; deep-copies `Security` and `AdditionalProperties`; no shared mutable references.

Status: ✅ PASS — continue to Step 2.

---

## STEP 2 — `KafkaMessageMapper` + `KafkaHeaderKeys`

### Plan extraction
- `KafkaHeaderKeys`: const strings for every §4 row (reserved `dsr.eda.*` + W3C standards + content-type/encoding + DLQ augmentation).
- `KafkaMessageMapper`: pure `ToKafkaMessage` / `FromKafkaMessage`.
  - Key = `KafkaPartitionStrategy.Resolve(headers)`.
  - Value = `envelope.Body.ToArray()` verbatim.
  - Headers = §4 mapping; reserved-key collisions in `Extensions` dropped.
  - Timestamp = `(OccurredAtUtc, CreateTime)`.
- Missing `dsr.eda.message.id` → `InvalidOperationException` (caught by host loop → DLQ via resolver).

### Invariants enforced
- R6 reversibility: canonical fields written in the same order on both directions; `Extensions` round-trips 1:1 for non-reserved keys; reserved collisions dropped (canonical field wins).
- R3: operates over `EventEnvelope` (binary) only; no `TEvent`.
- No provider-side retry/classification logic — mapping is pure.

### Files written
- `Serialization/KafkaHeaderKeys.cs`
- `Serialization/KafkaMessageMapper.cs`

### REVIEW_AGENT verdict
- All 21 header rows in §4 are implemented.
- `ReadOnlyMemory<byte> Body` preserved byte-for-byte via `.ToArray()` on write and fresh `ReadOnlyMemory<byte>(cr.Message.Value)` on read.
- ISO-8601 `"O"` with `DateTimeStyles.RoundtripKind | AssumeUniversal` guarantees UTC round-trip.
- `Guid "D"` format used for message/correlation/causation ids.
- `Timestamp` uses `TimestampType.CreateTime`, matching producer-set wall-clock.

Status: ✅ PASS.

---

## STEP 3 — `KafkaPartitionStrategy`

### Plan extraction
Single method `byte[]? Resolve(EnvelopeHeaders)` with three deterministic rules (§2.4):
PartitionKey → Subject → null (driver partitioner).

### Invariants enforced
- R4: never hashes payload; never uses reflection over the body; ordering source is explicit.
- Never throws — null headers yield null key.

### Files written
- `Routing/KafkaPartitionStrategy.cs`

### REVIEW_AGENT verdict
- Rule order matches §2.4 exactly; UTF-8 encoding with no BOM.
- Called from `KafkaMessageMapper.ToKafkaMessage` (single call-site — keeps the strategy a single responsibility).

Status: ✅ PASS.

---

## STEP 4 — `KafkaProducerFactory` + `KafkaConfigBuilder` + `KafkaEventPublisher`

### Plan extraction
- `KafkaConfigBuilder.BuildProducerConfig` / `BuildConsumerConfig` apply forced invariants AFTER `AdditionalProperties` merge (belt-and-braces to the validator).
- `KafkaProducerFactory` per §7.1/§7.2/§7.4: volatile hot path read, lock + double-check cold path, `MarkFaulted` compares by reference, `Dispose` flushes bounded.
- `KafkaEventPublisher` per §2.1/§5.1: `ProduceAsync` for unit publish → `Result` mapping; fire-and-forget `Produce` + `Flush` for batch; delivery handler aggregates per-item results.

### Invariants enforced
- R4: no retry loop, no sleep, no Polly — the publisher returns Result and exits.
- R7 single-owner failure model: fatal → `MarkFaulted` + CriticalError (dispatcher owns rebuild cadence); `MsgSizeTooLarge` → Invalid (dispatcher poison); authz → CriticalError; everything else → Unavailable.
- R3 binary-only at transport boundary.
- Singleton `IProducer` — thread-safe per Confluent guarantee (§7.3).

### Files written
- `Internal/KafkaConfigBuilder.cs`
- `Internal/KafkaProducerFactory.cs`
- `Telemetry/KafkaActivityEnrichment.cs`
- `Bus/KafkaEventPublisher.cs`

### Issue encountered & resolved
- Name collision `Confluent.Kafka.Error` vs `Dsr.Architecture.Result.Validation.Error`.
- Resolved with aliased usings: `ValidationError` / `KafkaError` — no namespace pollution.

### REVIEW_AGENT verdict
- `DeliveryStatus → Result` mapping exhaustive (`Persisted` / `NotPersisted` / `PossiblyPersisted`).
- `MarkFaulted` reference-equality gate prevents stale generations from trampling newer producers.
- `CurrentGeneration` exposed as `int` for §12.6 lifecycle tests.
- Dispose flushes within `ProducerFlushTimeout` then disposes; failures logged, never re-thrown.
- Activity enrichment on producer span includes `messaging.kafka.destination.partition`, `messaging.kafka.message.offset`, `messaging.kafka.client_id`.

Status: ✅ PASS.

---

## STEP 5 — ConsumerFactory + RebalanceCoordinator + DeadLetterWriter + Host

### Plan extraction
- `KafkaRebalanceCoordinator`: per-`TopicPartition` CTS map; `CreateLinkedCts`, `ClearInFlight`, `CancelInFlight`; `OnAssigned/Revoked/Lost` per §6.2/§6.3/§6.4.
- `KafkaConsumerFactory.CreateFor(busName, topics, coordinator)`: force `EnableAutoCommit=false`, `EnableAutoOffsetStore=false`, `AllowAutoCreateTopics=false`; wire three partition handlers.
- `KafkaDeadLetterWriter`: borrows producer from `KafkaProducerFactory` (no separate connection); preserves original key + ALL original headers; adds the six `dsr.eda.deadletter.*` fields; topic = `options.DeadLetterTopic ?? $"{cr.Topic}.dlq"`.
- `KafkaConsumerHost`: ONE poll loop per bus; translates `ConsumerDisposition` to Kafka primitives per §2.2; periodic commit timer when `CommitMode == Periodic`; graceful shutdown = cancel → await poll → `Close` → dispose.

### Invariants enforced
- I1: Ack path stores offset only AFTER pipeline returns — revoke can't Ack into an unowned partition because `OnRevoked` cancels the in-flight CTS and sync-commits before the driver proceeds.
- I2: `OnRevoked` synchronously `consumer.Commit(revokedOffsets)` before returning.
- I3: DLQ failure path retains the offset; Inbox dedup absorbs redeliveries.
- I4: Callbacks are trivial (commit + log + CTS cancel); no pipeline invocation.
- I5: Single-threaded poll loop per bus — no per-partition parallelism above the driver's guarantee.
- Retry disposition: `consumer.Seek(cr.TopicPartitionOffset)` + optional `RetryBackoff`; NEVER commit.
- DeadLetter disposition: DLQ write first; commit only on success; on DLQ failure retain offset + log.
- Missing-required-header from mapper treated as poison drop (commit with warning) — the envelope cannot be routed to any handler.

### Files written
- `Internal/KafkaRebalanceCoordinator.cs`
- `Internal/KafkaConsumerFactory.cs`
- `Bus/KafkaDeadLetterWriter.cs`
- `Consumers/KafkaConsumerHost.cs`

### REVIEW_AGENT verdict
- §6 invariants I1–I5 are each traceable to a specific code path:
  - I1 ↔ `StoreAndMaybeCommit` called only after `pipeline` returns AND after `_coordinator.ClearInFlight`.
  - I2 ↔ `KafkaRebalanceCoordinator.OnRevoked` executes `consumer.Commit(revoked)` before `CancelInFlight`.
  - I3 ↔ DLQ failure branch in `ApplyDispositionAsync` does NOT call `StoreAndMaybeCommit`.
  - I4 ↔ `OnAssigned/Revoked/Lost` are pure commit+log+cancel; no pipeline access.
  - I5 ↔ `Task.Run(() => PollLoop(...))` — single loop per bus.
- Trace continuity: `ActivityContext.TryParse(TraceParent, TraceState)` feeds `StartActivity(..., parentContext: ...)` so consumer span is parented to producer.
- DLQ key preserves partition affinity; headers carry `dsr.eda.deadletter.*` set verbatim per §5.4.
- Periodic commit timer disposed via `DisposeAsync` on StopAsync before closing consumer.

Status: ✅ PASS.

---

## STEP 6 — `KafkaTransportBuilder`

### Plan extraction
- `public sealed class KafkaTransportBuilder : EdaTransportBuilder` with `ProviderName => "kafka"`.
- Named options: `AddOptions<KafkaOptions>(busName).Configure(o => Cloner.CopyInto(Options, o)).Validate(...).ValidateOnStart()`.
- Registrations: `KafkaProducerFactory`, `KafkaConsumerFactory`, `KafkaRebalanceCoordinator`, `KafkaDeadLetterWriter`, `IEventPublisher → KafkaEventPublisher`, `KafkaConsumerHost` + `IConsumerHost` + `IHostedService` (same singleton).

### Issue encountered & resolved
- CS0507: Override accessibility — `protected internal` on the base cannot be widened by subclass in a different assembly; C# requires `protected override`. Matches the InMemory-comparable pattern.

### REVIEW_AGENT verdict
- Base `ProviderName` contract satisfied.
- `KafkaConsumerHost` registered as a single instance behind both `IConsumerHost` and `IHostedService` → no duplicate lifecycle.
- `ValidateOnStart()` ensures misconfiguration fails DI startup, not runtime hot path.

Status: ✅ PASS.

---

## STEP 7 — Observability hardening

### Plan extraction
- `KafkaActivityEnrichment`: `EnrichProducer` / `EnrichConsumer` with §8.1 tag set.
- `KafkaConfigRedactor`: log-safe view of `KafkaOptions` with SASL/SSL credentials replaced by `"***"`.

### Invariants enforced
- ZERO new metric instruments (R4 + §8.2).
- Trace continuity: consumer span parent extracted via `ActivityContext.TryParse(TraceParent, TraceState)`.
- Redactor drops `SaslPassword`, `SslKeyPassword`, and any suffix-matched secret key in `AdditionalProperties`.

### Files written
- `Telemetry/KafkaActivityEnrichment.cs` (written in Step 4; referenced here).
- `Telemetry/KafkaConfigRedactor.cs`.

Status: ✅ PASS.

---

## STEP 8 — Governance validation

### Actions
- Added Kafka project to `src/Dsr.Architecture.sln`.
- Full-solution `dotnet build`: 554 pre-existing warnings, **0 errors** in any project.
- Verified 0-line diff in `EDA.Abstractions` and `EDA.Core` (R1 evidence).
- Verified no `Confluent.Kafka` reference in either abstractions or core packages.
- Verified only `EdaActivitySource.Source` is consumed from EDA.Core (authorized telemetry seam).
- Appended "Kafka provider — V4" section to `docs/Refactors/EDA/AuditReport.md`.

### Public surface census
- Kafka package exposes ONLY: `KafkaTransportBuilder`, `KafkaOptions`, `KafkaSecurity`, `CommitMode`, `PartitioningMode` (+ allow-listed Confluent enum surface on `KafkaOptions`/`KafkaSecurity`).
- All other 15+ provider types are `internal`.

### Final REVIEW_AGENT verdict

| Rule | Status |
|---|---|
| R1 — no Confluent types in Abstractions/Core signatures | ✅ |
| R2 — pure adapter over `EventEnvelope ↔ Message<byte[], byte[]>` | ✅ |
| R3 — binary-only past EventBus boundary | ✅ (mapper operates on `EventEnvelope`, not `EventEnvelope<TEvent>`) |
| R4 — no internal retry/idempotency/DLQ classification | ✅ (owners: OutboxDispatcher / IInboxStore / IPoisonClassifier / IConsumerDispositionResolver) |
| R5 — ExecutionBlueprint2.md unchanged | ✅ |
| R6 — lossless reversible mapping | ✅ (21-row §4 table implemented bidirectionally; reserved-collision precedence in `Extensions`) |
| R7 — single-owner failure model | ✅ (producer → dispatcher; consumer → resolver; rebalance → coordinator; DLQ wire → writer) |

---

## 🎯 FINAL DELIVERABLES

| Artifact | Location |
|---|---|
| Kafka project | `src/Dsr.Architecture.Infrastructure.EDA.Providers.Kafka/` |
| Solution entry | `src/Dsr.Architecture.sln` |
| Execution log | `docs/Refactors/EDA/KafkaExecutionLog.md` (this file) |
| Audit addendum | `docs/Refactors/EDA/AuditReport.md` — "Kafka provider — V4" |

**Provider pluggability proof:** Every consumer-side type referenced in
`KafkaTransportBuilder.Build` already exists in `EDA.Core` / `EDA.Abstractions`.
Switching `AddTransport<InMemoryTransportBuilder>` to
`AddTransport<KafkaTransportBuilder>(k => k.Options.BootstrapServers = "...")`
is a one-line composition change.

**End-to-end flow:** `IEventBus.PublishAsync<TEvent>` → `EnvelopeFactory` (typed→bytes) →
`IOutboxStore.EnqueueAsync` → `OutboxDispatcher` → `KafkaEventPublisher.PublishAsync` →
Kafka broker → `KafkaConsumerHost.PollLoop` → pipeline → handler. Provider
sees binary envelopes only.

**Rebalance safety:** §6 invariants I1–I5 each traceable to a specific
code path in `KafkaRebalanceCoordinator` + `KafkaConsumerHost`; sync commit
on revoke, CTS cancellation on revoke/lost, lazy rebuild on producer fault.

**Trace continuity:** Producer span (opened by `OutboxDispatcher`) carries
`traceparent` → mapper writes header → consumer host extracts + parents
`"{topic} receive"` activity — lossless W3C propagation.

**Mapping reversibility:** 21 header rows + body bytes round-trip verbatim;
reserved `dsr.eda.*` keys in `Extensions` collision-dropped with canonical
field precedence (R6).

Build status: **✅ COMPLETE** — execution-ready for integration test phase.
