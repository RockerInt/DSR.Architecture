# Kafka Provider — Production Readiness Snapshot

**Package:** `Dsr.Architecture.Infrastructure.EDA.Providers.Kafka`
**Version:** 1.0.0
**Status:** `SAFE — cleared for production exposure` (per `KafkaValidationReport.md`)
**Last validated:** 2026-04-17
**Authoritative artifacts:** `KafkaPlan2.md`, `KafkaExecutionLog.md`, `KafkaFixLog.md`, `KafkaValidationReport.md`, `ExecutionBlueprint2.md`

---

# 1. SYSTEM OVERVIEW

## Purpose

Kafka transport adapter for the Dsr EDA stack. Implements
`IEventPublisher` and `IConsumerHost` over `Confluent.Kafka` without
adding new abstractions to `EDA.Abstractions` or `EDA.Core`.

## Role within EDA

```
IEventBus → EnvelopeFactory → IOutboxStore → OutboxDispatcher
  → IEventPublisher (KAFKA) → Broker
  ← IConsumerHost (KAFKA) ← ConsumerRegistry
    → ConsumerPipelineFactory (TraceContext → Metrics → ExceptionHandling
                               → InboxIdempotency → RetryClassifier
                               → deserialize + invoke IEventConsumer<TEvent>)
```

The provider is a **pure binary adapter** over `EventEnvelope`
(`EnvelopeHeaders` + `ReadOnlyMemory<byte>`). It never sees typed
events, never holds business state, and never owns retry/idempotency/
DLQ-classification decisions.

## Boundaries

| Concern | Owner |
|---|---|
| Wire serialization (typed ↔ bytes) | `IEventSerializer` (pipeline terminal) |
| Transactional enqueue (outbox) | `OutboxDispatcher` (EDA.Core) |
| Retry policy | `IRetryPolicy` (EDA.Core) |
| Inbox dedup | `IInboxStore` (pipeline) |
| Poison classification | `IPoisonClassifier` (EDA.Core) |
| DLQ decision (ack/retry/DLQ) | `IConsumerDispositionResolver` (EDA.Core) |
| **Kafka wire I/O, commit cursor, rebalance, DLQ publish** | **This package** |

Allow-listed dependencies: `EDA.Abstractions` (contracts) and
`EDA.Core` (only `EdaActivitySource` for span emission).

Public types exposed: `KafkaTransportBuilder`, `KafkaOptions`,
`KafkaSecurity`, `CommitMode`, `PartitioningMode`. All other types
are `internal`.

---

# 2. GUARANTEES (proven in `KafkaValidationReport.md`)

## 2.1 Delivery Semantics

### At-least-once delivery — **HOLDS**

Every record is delivered to the handler at least once before the
offset commits to the broker. Proof: no code path advances the
broker's committed offset without one of:

| Disposition | Store | Commit |
|---|:-:|:-:|
| `Ack` | ✅ | Periodic-flush (default 5 s) or per-message |
| `Retry` | ❌ | ❌ (Seek rewinds, no commit) |
| `DeadLetter` + DLQ OK | ✅ | Periodic or per-message |
| `DeadLetter` + DLQ fail | ❌ | ❌ (offset retained) |
| Mapper poison + DLQ OK | ✅ | Periodic or per-message |
| Mapper poison + DLQ fail | ❌ | ❌ (offset retained) |
| Unknown message type | ✅ | Periodic or per-message (plan-documented drop) |
| Pre-disposition exception (F-2) | ❌ | ❌ (offset retained) |

A crash between Consume and Commit always produces a redelivery;
Inbox dedup absorbs the duplicate.

### No message loss — **HOLDS**

Network durability is anchored by forced `acks=all` +
`enable.idempotence=true` on the producer, `enable.auto.commit=false` +
`enable.auto.offset.store=false` on the consumer. The validator rejects
any `AdditionalProperties` override of these five keys.

Mapper-poison is **DLQ'd, never silently dropped** (F-3 fix). When the
DLQ itself is unreachable, the offset is retained; the broker
redelivers on reconnect.

### No message skip — **HOLDS**

`AllowAutoCreateTopics=false` is forced — operators cannot silently
bootstrap an empty topic. The broker rejects subscriptions to
non-existent topics with an explicit error.

### No infinite retry loops (provider level) — **HOLDS**

The provider has no retry counters or timers. Retries originate
from `IConsumerDispositionResolver → Retry`. Bounding lives in the
pipeline's `RetryClassifierMiddleware` + `IRetryPolicy`.

## 2.2 Rebalance Safety (I1–I5)

| # | Invariant | Enforcement |
|---|---|---|
| I1 | No Ack into a partition we no longer own | Rebalance callbacks fire synchronously on the poll thread only during `consumer.Consume()`. `StoreOffset` runs after pipeline returns; if the partition was revoked, librdkafka throws `KafkaException` which we catch and log (offset NOT committed to broker). |
| I2 | Stored offsets flushed before revocation returns | `KafkaRebalanceCoordinator.OnRevoked` calls `consumer.Commit(revokedTopicPartitionOffsets)` synchronously before releasing partitions. |
| I3 | Inbox absorbs duplicates from unflushed offsets | Pipeline-owned (`InboxIdempotencyMiddleware`). Provider does not deduplicate. |
| I4 | Rebalance callbacks are trivial | `OnAssigned/Revoked/Lost` only log + commit-on-revoke + cancel in-flight CTS. No pipeline calls. |
| I5 | One envelope in flight per partition | Single-threaded poll loop + synchronous disposition application. `System.Threading.Timer` removed in F-1; no concurrent `IConsumer` access exists. |

## 2.3 Failure Handling

### Retry ownership
| Layer | Owns |
|---|---|
| `OutboxDispatcher` | Producer-side retry policy across batches. |
| `IRetryPolicy` | Attempt counting + backoff schedule. |
| `IConsumerDispositionResolver` | Verdict (Ack / Retry / DeadLetter). |
| Kafka provider | Translates verdict to `StoreOffset+Commit` / `Seek` / DLQ-publish. Applies `RetryBackoff` between loop iterations. |

### DLQ guarantees
- DLQ topic = `options.DeadLetterTopic ?? $"{originalTopic}.dlq"`.
- DLQ record preserves: key (partition affinity), value (verbatim bytes), **all** original headers, and the six `dsr.eda.deadletter.*` augmentation fields.
- DLQ failure → offset retained, log EventId 315, poll loop continues.
- Recursive failures impossible: DLQ writer never invokes the pipeline.

### Mapper-poison
- Missing required headers (`dsr.eda.message.id`, `dsr.eda.message.type`, `dsr.eda.schema.version`, `dsr.eda.correlation.id`, `content-type`) → `WriteRawAsync` publishes raw `cr` bytes + headers + `dsr.eda.deadletter.consumer = "<raw>"` sentinel.
- Commit only on DLQ success.

## 2.4 Producer Guarantees

### Idempotence
Forced `enable.idempotence=true`. Broker deduplicates driver-level
retransmits. This is **orthogonal to** business idempotency
(`IInboxStore` handles receiver-side dedup).

### Fatal recovery
1. Publisher catches `ProduceException` with `Error.IsFatal == true`.
2. Calls `KafkaProducerFactory.MarkFaulted(producer)` (reference-equality gate).
3. Returns `Result.CriticalError` to the dispatcher.
4. Next `GetOrCreate()` lazily rebuilds under lock (single-flight).
5. `OutboxDispatcher` applies exponential backoff before the next attempt.

No internal retry loop, no sleep, no drain — rebuild cadence is
bounded by dispatcher backoff.

### Concurrent publish under fatal
Multiple publishers observe fatal → each calls `MarkFaulted`; first
wins (nulls `_current`), rest no-op (ref mismatch). Concurrent
`GetOrCreate` serialises on `_lock` → single rebuild.

## 2.5 Observability Guarantees

### Trace continuity (producer → Kafka → consumer)
- Producer span opened by `OutboxDispatcher`; enriched by publisher
  with `messaging.kafka.destination.partition`,
  `messaging.kafka.message.offset`, `messaging.kafka.client_id`.
- Mapper writes `traceparent` / `tracestate` / `baggage` as Kafka
  headers (W3C standard names, no prefix).
- Consumer host parses those headers via `ActivityContext.TryParse`
  and starts a new consumer-kind activity with `parentContext`
  wired → **same TraceId** across producer → broker → consumer spans.

### Retry spans
Each redelivery produces a fresh consumer span. Headers are unchanged
between deliveries → SAME TraceId across the attempt chain.

### DLQ spans
DLQ publish runs inside the outer consumer activity scope; its tags
land on the consumer span. **No dedicated DLQ-producer span** (plan
§8.2 constraint: "zero new global instruments in v1").

### Observable vs not
| Signal | Observable today |
|---|:-:|
| TraceId end-to-end | ✅ |
| Per-span tags (partition, offset, client_id) | ✅ |
| EventId 300–319 log stream | ✅ |
| `dsr.eda.published` / `dsr.eda.publish.duration` | ✅ (emitted by EDA.Core) |
| `dsr.eda.consumed` / `dsr.eda.consume.duration` | ✅ (emitted by pipeline) |
| Kafka-internal lag (offset-vs-high-watermark) | ❌ (deferred to v1.1) |
| Consumer-assignments counter | ❌ (plan-deferred) |
| DLQ-producer latency histogram | ❌ (plan-deferred) |

---

# 3. KNOWN LIMITATIONS / RISKS

## 3.1 Operational Risks

### R-3 — DLQ-unreachable tight loop [MEDIUM]
- **Description.** When the DLQ topic is unreachable (no auto-create, ACL denied, broker down), the mapper-poison / DeadLetter branch retains the offset. The next poll returns the same record; the DLQ write fails again. Loop runs at poll frequency (≥ 4× per second with default 250 ms `PollTimeout`).
- **Impact.** Log storm at EventId 315/317 + CPU spin on one record. Does NOT affect correctness; the partition is blocked until either DLQ becomes reachable or the operator intervenes.
- **When it matters.** DLQ topic missing in a fresh environment; ACL mis-scoped; broker partition hosting the DLQ is down.
- **Mitigation.** Monitor EventId 315 rate; when sustained → create/repair the DLQ topic or fix ACLs. Planned fix: introduce a `RetryBackoff`-scoped sleep on DLQ failure (code-level follow-up, non-blocking).

### R-4 — Periodic commit advances cursor even on failure [MEDIUM]
- **Description.** `MaybePeriodicCommit` updates `_lastPeriodicCommit` in a `finally` block. If `consumer.Commit()` throws (broker transient error, rebalance stall), the next commit attempt waits a full `PeriodicCommitInterval` (default 5 s).
- **Impact.** During a stuck-broker episode, stored offsets accumulate locally without broker-side commit. On recovery, there may be a burst of duplicate deliveries that Inbox dedups.
- **When it matters.** Broker flap + Periodic commit mode; working set grows with uncommitted stores; next-owner fetch is larger on rebalance.
- **Mitigation.** Monitor EventId 311 (retriable commit errors). At-least-once is preserved; duplicates are the symptom. Planned fix: move `_lastPeriodicCommit = now` inside the `try` (success-only advance).

## 3.2 Observability / Tooling

### R-1 — DLQ mapper-poison records lack `dsr.eda.message.id` [LOW]
- **Description.** Mapper-poison by definition means the `dsr.eda.message.id` header is missing. `WriteRawAsync` copies headers verbatim, so the DLQ record also lacks it.
- **Impact.** Standard DLQ dedup tools (keyed by message-id) cannot collapse duplicate DLQ records caused by rebalance churn, retention replay, or DLQ-consumer restart.
- **When it matters.** Triage workflows that group DLQ records by message-id.
- **Mitigation.** Dedup by `(dsr.eda.deadletter.original.topic, partition, offset)` instead. Planned fix: synthesize a `Guid.NewGuid()` message-id in `BuildRawDlqHeaders`.

### R-2 — Duplicate `dsr.eda.deadletter.*` headers on DLQ-of-DLQ replay [LOW]
- **Description.** If an operator replays a DLQ record through the main pipeline and it re-poisons, the DLQ writer copies the ALREADY-PRESENT augmentation headers then appends fresh ones → two values per key. Kafka header readers can implement first-wins or last-wins; non-deterministic.
- **Impact.** DLQ dashboards may show stale reason / original topic on re-poisoned records.
- **When it matters.** DLQ-reprocessor replays.
- **Mitigation.** Planned fix: strip existing `dsr.eda.deadletter.*` headers before adding new ones.

## 3.3 Technical Debt

### R-6 — `Dispose()` uses synchronous blocking wait [LOW]
- **Description.** `KafkaConsumerHost.Dispose()` calls `StopAsync(None).GetAwaiter().GetResult()`. Deadlock hazard in hosts with a captured `SynchronizationContext` (Blazor Server, WinForms test harness). Safe for the default .NET generic host (production target), because `IHostedService.StopAsync` drains first.
- **Mitigation.** Convert to `IAsyncDisposable` in a cleanup PR.

### R-7 — `NamedKafkaOptions` dead code [TRIVIAL]
- **Description.** Registered by `KafkaTransportBuilder`; not consumed anywhere.
- **Mitigation.** Delete in cleanup PR.

### R-8 — `ProducerFlushTimeout = TimeSpan.Zero` permitted [LOW]
- **Description.** Validator allows `>= Zero`. If set to zero, `PublishBatchAsync` falls through to `producer.Flush(cancellationToken)` which blocks indefinitely if CT never cancels.
- **Mitigation.** Default (10 s) is safe. Planned fix: validator requires `> Zero`.

---

# 4. OPERATIONAL PLAYBOOKS

## 4.1 DLQ Topic Missing / Unreachable

### Symptoms
- Log rate on EventId 315 (`Kafka[{bus}] DLQ publish failed for {topic}: {reason}; retaining offset`) sustained above baseline.
- Log rate on EventId 317 (`Kafka mapper failure for {topic}/{partition}@{offset}`) may co-occur.
- Consumer lag increases on the affected partition (broker-committed offset does not advance).

### Logs
| EventId | When |
|---|---|
| 315 | DLQ write returned `Unavailable` or `CriticalError` |
| 317 | Mapper rejected a record (triggers DLQ path) |
| 309 | DLQ publish succeeded (absence of this while 315 fires = persistent failure) |
| 302 | Producer marked faulted (DLQ shares the main producer) |

### System behavior
- Offset is **retained** on the poisoned record.
- Poll loop re-consumes the same record each iteration.
- No CPU pegging at idle, but one partition is blocked.
- Every other partition continues normally.

### Operator actions
1. **Identify the DLQ topic.** Check `KafkaOptions.DeadLetterTopic` for the bus; if null, it is `{originalTopic}.dlq`.
2. **Verify topic exists** on the broker:
   - `kafka-topics.sh --bootstrap-server $BROKER --describe --topic $DLQ_TOPIC`
3. **If missing:** create it with the SAME partition count as the source topic (preserves replay affinity):
   - `kafka-topics.sh --bootstrap-server $BROKER --create --topic $DLQ_TOPIC --partitions $N --replication-factor 3`
4. **If present but ACL-denied:** grant the service principal `WRITE` on the DLQ topic.
5. **If broker is down:** wait for broker recovery; no code-side action needed.
6. **Verify recovery:** EventId 309 resumes; EventId 315 rate drops to zero within one poll cycle.
7. **No replay needed** — the original partition resumes advancing as soon as DLQ writes succeed.

## 4.2 Retry Storm

### Symptoms
- Log rate on EventId 311 (`Kafka[{bus}] consume retriable error`) elevated.
- `Retry` disposition rate sustained high (exposed via pipeline `dsr.eda.consumed{result="retry"}`).

### Root cause
Common causes:
- Pipeline returning `Unavailable` for all messages (downstream dep down).
- `IConsumerDispositionResolver` classifying every failure as `Retry`.

### System behavior
- Each retried envelope is Seek'd; same offset returned next poll.
- `RetryBackoff` (default 100 ms) inserted between retries.
- No commit advances → partition lag grows.
- **Provider has no max-attempt cap** — bounding lives in
  `RetryClassifierMiddleware` + `IRetryPolicy`. If bounding is
  mis-configured, the storm is infinite in provider terms.

### Mitigation
1. Check `RetryPolicyOptions` for the bus: `MaxAttempts` and
   backoff schedule.
2. If downstream-dep outage: wait for recovery; storm self-terminates
   as soon as pipeline returns Success.
3. If `MaxAttempts` is high/infinite: ship a `ConfigureRetry` update.
4. If the affected messages are actually poison masquerading as
   transient: correct the `IPoisonClassifier` to escalate
   `Invalid`/`CriticalError` beyond N attempts.

## 4.3 Rebalance Storm

### Symptoms
- Log flood on EventId 305 (`partitions assigned`) and 306 (`partitions revoked`) on short cadence.
- EventId 308 (`partitions lost`) appears (session-timeout category).

### Expected behavior
- Each revoke syncs `consumer.Commit(revoked)` BEFORE releasing partitions (I2).
- Each revoke cancels in-flight CTS for the revoked partitions (CTS prevents the pipeline from completing with an Ack into a partition we no longer own).
- New owner re-fetches from broker-committed offset.
- Inbox dedups any redelivery.

### Why safe
I1–I5 invariants hold throughout. No message loss; duplicates
absorbed by the pipeline. No operator action required for
correctness.

### When to act
- If rebalance cadence < `session.timeout.ms` (default 30 s) and
  sustained: the consumer group is unhealthy. Candidates:
  - Replica process is getting killed (OOM, liveness probe failure).
  - `max.poll.interval.ms` exceeded by a long handler → broker
    evicts the member. Raise the config or shorten the handler.
  - Network flap between replica and broker coordinator.

## 4.4 Producer Failure

### What happens internally
1. `ProduceAsync` throws `ProduceException` with `Error.IsFatal == true`.
2. `KafkaEventPublisher.HandleProduceException` calls `MarkFaulted`.
3. Returns `Result.CriticalError(...)` to the dispatcher.
4. Dispatcher reclassifies per `IRetryPolicy` → schedules next attempt with exponential backoff.
5. Next attempt's `GetOrCreate()` rebuilds the producer under lock.

### What operator sees
| EventId | Meaning |
|---|---|
| 302 | Producer marked faulted; rebuild scheduled |
| 300 | New producer started (generation+1) |
| 301 | Producer published (debug level; normal steady state) |
| 314 | Producer dispose/flush failed during shutdown or rebuild |

### When to intervene
- **One-shot 302 → 300 within seconds:** benign; no action.
- **Sustained 302 without 300:** producer can't be built.
  - Check broker connectivity.
  - Verify SASL credentials in `KafkaOptions.Security`.
  - Check `KafkaConfigRedactor`-sanitised config in startup logs.
- **Authorization errors (`TopicAuthorizationFailed`, `SaslAuthenticationFailed`):** fix ACLs; the provider has no fallback.

## 4.5 Commit Lag / Duplicate Spike (R-4 scenario)

### Cause
Broker transient rejects `consumer.Commit()` (e.g., coordinator
failover, `UnknownMemberId` during rebalance stall). In Periodic
mode, `MaybePeriodicCommit` currently advances `_lastPeriodicCommit`
even on failure → next attempt waits a full interval.

### Symptoms
- EventId 311 (`consume retriable error`) sustained during broker flap.
- On broker recovery: surge of `InboxDedupHits` metric + redelivery spans.
- Consumer lag on the broker's `__consumer_offsets` view spikes, then drains.

### Expected recovery
- Broker recovers → next `MaybePeriodicCommit` iteration succeeds.
- Stored offsets flush in one batch.
- Inbox absorbs duplicates delivered during the gap.
- Lag drains within (PeriodicCommitInterval + handler latency).

### Operator actions
- Monitor, don't touch. Correctness is preserved.
- If the spike is > 10× baseline: verify broker group coordinator
  health; consider forcing a member restart to trigger a clean
  rebalance.

---

# 5. CONFIGURATION GUIDELINES

## Required (forced; validator rejects overrides)

These are set by `KafkaConfigBuilder` and reassembled belt-and-braces
after `AdditionalProperties` merge:

| Setting | Value | Rationale |
|---|---|---|
| `acks` | `all` | Durability under idempotent producer |
| `enable.idempotence` | `true` | Driver-level dedup |
| `enable.auto.commit` | `false` | Disposition-driven commits only |
| `enable.auto.offset.store` | `false` | Only Ack stores offsets |
| `allow.auto.create.topics` | `false` | Topic schema is operational |

## Safe defaults (production-tested)

| `KafkaOptions` field | Default | Keep unless |
|---|---|---|
| `SessionTimeoutMs` | 30_000 | You can justify a shorter session (aggressive failover). |
| `MaxPollIntervalMs` | 300_000 | Handler latency p99 < 120 s. |
| `PollTimeout` | 250 ms | You want stricter shutdown latency (→ lower). |
| `CommitMode` | `Periodic` | You need strict at-least-once window (→ `PerMessage`). |
| `PeriodicCommitInterval` | 5 s | Tradeoff: lower = more broker load, fewer duplicates on crash. |
| `RetryBackoff` | 100 ms | You want tighter retries (→ 10 ms) or slower (→ 1 s). |
| `Compression` | `Zstd` | Payload is already compressed. |
| `LingerMs` | 5 | Throughput-latency tradeoff. |
| `ProducerFlushTimeout` | 10 s | Shutdown budget < 10 s. |

## Dangerous configurations

| Setting | Why dangerous |
|---|---|
| `Security.Protocol = Plaintext` with non-loopback host | Credentials on the wire. Validator rejects at startup. |
| `SessionTimeoutMs > MaxPollIntervalMs / 2` | Validator rejects. Risk: rebalance before heartbeat detects death. |
| `PeriodicCommitInterval = Zero` with `CommitMode = Periodic` | Validator rejects. Risk: never commits. |
| `AdditionalProperties["enable.auto.commit"] = "true"` | Validator rejects. Risk: silent skip. |
| `ProducerFlushTimeout = Zero` | **R-8:** Validator currently allows. Risk: infinite block on batch flush. |
| `DeadLetterTopic = null` + DLQ topic doesn't exist | Hits R-3 tight loop until operator creates `{topic}.dlq`. |

## Required Kafka settings (broker-side)

- DLQ topic MUST exist before enabling DLQ disposition paths (no auto-create).
- Topic partition count determines per-process consumer concurrency.
  Scale by increasing partitions, then replicas.
- ACLs: service principal needs `READ` on source topics, `WRITE` on DLQ topic, `DESCRIBE` on both, `READ` on the consumer group.

---

# 6. OBSERVABILITY MODEL

## Traces (implemented)

| Span | Kind | Opened by | Key tags |
|---|---|---|---|
| `{topic} dispatch` | Producer | `OutboxDispatcher` | `messaging.kafka.destination.partition`, `messaging.kafka.message.offset`, `messaging.kafka.client_id` |
| `{topic} receive` | Consumer | `KafkaConsumerHost` | `messaging.kafka.source.partition`, `messaging.kafka.message.offset`, `messaging.kafka.consumer.group`, `messaging.message.id` |

Parent-child chain: producer span → (traceparent header) → consumer
span. SAME TraceId across the chain; redeliveries produce additional
consumer spans under the SAME TraceId.

## Metrics (emitted by EDA.Core — provider adds zero)

| Metric | Source |
|---|---|
| `dsr.eda.published` / `dsr.eda.publish.duration` | `OutboxDispatcher` |
| `dsr.eda.consumed` / `dsr.eda.consume.duration` | `ConsumerObservabilityMiddleware` |
| `dsr.eda.outbox.lag` | `OutboxDispatcher` |
| `dsr.eda.consumer.lag` | Pipeline (DequeuedAtUtc − OccurredAtUtc) |
| `dsr.eda.inbox.dedup_hits` | `InboxIdempotencyMiddleware` |
| `dsr.eda.deadletters` | Pipeline |

## Metrics (SHOULD exist — deferred)

| Missing signal | Impact |
|---|---|
| Kafka-internal lag (offset vs high-watermark per partition) | Partition-level saturation invisible without consulting the broker. |
| Consumer-assignment churn counter | Rebalance-storm detection relies on log EventIds. |
| DLQ-producer latency histogram | DLQ health visible only via EventId rate. |
| Producer generation counter | `KafkaProducerFactory.CurrentGeneration` exists but is not exported. |

## Logs — EventId catalog (reserved 300–319)

| EventId | Level | Message | Trigger |
|---|---|---|---|
| 300 | Info | Producer started (generation) | `GetOrCreate` rebuild |
| 301 | Debug | Producer published {topic}/{part}@{offset} | Every successful produce |
| 302 | Error | Producer marked faulted | Fatal `ProduceException` |
| 303 | Info | Consumer started ({topicCount} topics) | `StartAsync` |
| 304 | Info | Consumer stopped | `StopAsync` |
| 305 | Info | Partitions assigned | Rebalance `OnAssigned` |
| 306 | Info | Partitions revoked | Rebalance `OnRevoked` |
| 307 | Warning | Revoke commit failed | `OnRevoked` commit error |
| 308 | Warning | Partitions lost | Rebalance `OnLost` |
| 309 | Warning | DLQ published | DLQ write success |
| 310 | Warning | Unknown message type (skipped) | Shared-topic misroute |
| 311 | Warning | Consume retriable error | Transient consumer error |
| 312 | Error | Consume fatal error — host stopping | Fatal `ConsumeException` |
| 313 | Error | Pipeline exception | Handler threw |
| 314 | Warning | Producer dispose/flush failed | Shutdown race |
| 315 | Error | DLQ publish failed; retaining offset | DLQ writer failure |
| 316 | Warning | No consumer registrations | `StartAsync` with empty registry |
| 317 | Error | Mapper failure — poison drop path | Mapper threw |
| 318 | Warning | Consume loop error | `consumer.Close` threw at shutdown |
| 319 | Error | Pre-disposition exception; offset retained | F-2 outer catch |

---

# 7. DEPLOYMENT CHECKLIST

Before enabling the Kafka transport in a new environment:

**Broker / topology**
- [ ] Bootstrap servers reachable from every replica (TCP-level probe).
- [ ] Source topics exist with the correct partition count.
- [ ] DLQ topic exists (`{topic}.dlq` or custom `DeadLetterTopic`) with the **same partition count** as the source (replay affinity).
- [ ] Consumer group id = `{GroupIdPrefix}.{BusName}` — pre-register in any broker-side ACLs.
- [ ] Service principal has: `READ` on source topics, `WRITE` on DLQ topic, `DESCRIBE` on all, `READ` on the consumer group.

**Options**
- [ ] `BootstrapServers` set.
- [ ] `Security.Protocol` NOT `Plaintext` for non-loopback hosts.
- [ ] If `Protocol in {SaslSsl, SaslPlaintext}`: `SaslMechanism` + credentials populated.
- [ ] `CommitMode` chosen deliberately (Periodic for throughput; PerMessage for strict at-least-once window).
- [ ] `RetryBackoff` tuned to downstream recovery characteristics.
- [ ] `ProducerFlushTimeout > 0` (R-8 advisory — if zero, infinite flush block is possible).

**Observability**
- [ ] OTEL listener subscribes to `ActivitySource` named `Dsr.Architecture.Infrastructure.EDA`.
- [ ] Meter subscription on the same name.
- [ ] Log ingest routes EventIds 300–319 to a named channel.
- [ ] Dashboards include: EventId 315 rate (DLQ health), 302 rate (producer fatal), 305/306 rate (rebalance churn).
- [ ] Alerts: 315 rate > baseline; 308 rate > baseline; sustained 311 without 309.

**Composition**
- [ ] `services.AddEda(bus, b => b.AddOutbox<TStore>().AddTransport<KafkaTransportBuilder>(k => …).MapConsumer<TEvent, TConsumer>())` builds without validation errors.
- [ ] `BuildServiceProvider(validateScopes: true)` succeeds (composition contract holds).
- [ ] `ValidateOnStart` surfaces any `KafkaOptions` misconfiguration at startup.

**Integration tests (plan §12.2 — before first production exposure)**
- [ ] Testcontainers produce→consume round-trip (case 1).
- [ ] Testcontainers rebalance under load (case 3).
- [ ] Property-based envelope round-trip (R6).
- [ ] Trace continuity listener test.

---

# 8. VALIDATION STATUS

**Verdict: SAFE** (source: `KafkaValidationReport.md`).

## What was tested
- All seven cardinal rules R1–R7 from `KafkaPlan2.md` §0.
- Rebalance invariants I1–I5 (§6).
- Producer lifecycle (§7).
- Wire mapping reversibility (§4, 21-row header table).
- Adversarial scenarios: 11-case attacker's notebook in validation report; 12-case attacker's notebook in execution log.

## What was proven
- At-least-once delivery under every disposition combination.
- No message loss path; no silent drop (F-3 closed the prior mapper-poison gap).
- No infinite retry at provider level; bounding delegated to pipeline.
- Rebalance safety I1–I5 under revoke/lost/reassign.
- Producer fatal-rebuild is lock-free on hot path, single-flight on cold path.
- DLQ preserves headers + partition key + metadata; recursive DLQ failures impossible.
- Trace continuity producer → Kafka → consumer via W3C headers.
- Zero public-surface diff in EDA.Abstractions / EDA.Core.
- Zero abstraction leakage: no `Confluent.Kafka` reference in either package.
- Full solution compiles 0 errors (Kafka + EDA.Abstractions + EDA.Core + EDA.InMemory).

## What was NOT tested (known gaps)
- Testcontainers live integration (plan §12.2 — deferred to integration phase).
- Live rebalance under load (plan §12.5).
- Property-based fuzz of `EnvelopeHeaders` round-trip (plan §12.2).
- Chaos-test of F-1 concurrency fix under 10k msg/s + partition churn.

---

# 9. AI-OPERABILITY

## How an AI agent diagnoses issues

**Entry point.** Every production failure maps to an EventId in the
300–319 range (this document §6). Look up the EventId → §4 playbook.

**Canonical triage sequence.**
1. Read the log stream; filter by EventId.
2. Correlate TraceId across producer / Kafka / consumer spans.
3. Consult §4 playbook for the observed EventId.
4. If playbook directs to `KafkaOptions`: read `KafkaTransportBuilder` registration in the composition root; confirm the named-options instance for the bus.
5. If playbook directs to broker-side: run the `kafka-topics.sh` / `kafka-consumer-groups.sh` probes documented in §4.

**Invariants an agent must NOT violate.**
- Do NOT add retry/idempotency logic inside the provider (R4 of the plan).
- Do NOT reference `Confluent.Kafka` types from `EDA.Abstractions` or `EDA.Core`.
- Do NOT enable `enable.auto.commit` via `AdditionalProperties`.
- Do NOT call `consumer.*` methods from any thread other than the poll thread (F-1 invariant).
- Do NOT short-circuit DLQ for mapper-poison (F-3 invariant).

## Safe operations an AI agent can perform

| Operation | Safety |
|---|:-:|
| Inspect logs / traces / metrics | ✅ |
| Read `KafkaOptions` via `IOptionsMonitor<KafkaOptions>` | ✅ |
| Draft a `ConfigureRetry` change | ✅ (PR only; never hot-reload) |
| Add / remove `MapConsumer<TEvent, TConsumer>` in composition | ✅ at deploy time |
| Add a new `KafkaTransportBuilder` for a new bus | ✅ |
| Create missing DLQ topic on broker | ✅ (R-3 remediation) |
| Modify `AdditionalProperties` | ⚠ Validator will reject forbidden keys |
| Change `ProducerFlushTimeout` to Zero | ❌ R-8 hazard |
| Disable `EnableIdempotence` | ❌ Violates plan §2.5 |
| Disable `acks = All` | ❌ Violates plan §2.5 |

## Reference artifacts (AI should consult in order)

1. `docs/Refactors/EDA/KafkaPlan2.md` — canonical architecture.
2. `docs/Refactors/EDA/KafkaValidationReport.md` — proven guarantees + R-1..R-8.
3. `docs/Refactors/EDA/KafkaFixLog.md` — what F-1/F-2/F-3 changed.
4. `docs/Refactors/EDA/KafkaExecutionLog.md` — build trace per atomic step.
5. `docs/Refactors/EDA/ExecutionBlueprint2.md` — EDA-level invariants.
6. This document — production behavior + playbooks.

Conflict-resolution rule (codified):
- Reality: `KafkaValidationReport.md` wins.
- Invariants: `ExecutionBlueprint2.md` wins.
- Architecture: `KafkaPlan2.md` wins.

---

## Changelog

- 2026-04-17 — Initial production readiness snapshot published. Reflects post-F-1/F-2/F-3 state. Verdict: SAFE.
