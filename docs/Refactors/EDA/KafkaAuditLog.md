# Kafka Provider — Adversarial Validation Report

**Target package:** `Dsr.Architecture.Infrastructure.EDA.Providers.Kafka`
**Auditor role:** Principal Architect / Distributed-systems adversary.
**Mandate:** Try to break the system. No rubber stamps.
**SSOT inputs:** `KafkaPlan2.md`, `KafkaExecutionLog.md`, `ExecutionBlueprint2.md`, shipped code.
**Date:** 2026-04-17.

---

# VALIDATION REPORT

## System Verdict

> **CONDITIONAL** — core delivery semantics hold and rebalance invariants
> are structurally correct, but the provider ships **one critical concurrency
> bug** and **two high-severity correctness gaps** that will surface under
> production load. All three are bounded-scope fixes with no architectural
> impact.
>
> The provider is NOT safe to flip to production without addressing C-1.
> C-1 is a latent corruption vector, not a latent loss vector — Kafka's
> own replication + our inbox will cover the blast radius in most deploys,
> but librdkafka's state machine is undefined under concurrent
> mutation and the failure mode is non-deterministic.

---

## Critical Findings

### C-1 — **Concurrent `IConsumer` access from periodic-commit Timer**  [CRITICAL, data-integrity]

**Location:** `Consumers/KafkaConsumerHost.cs`
- `PeriodicCommit()` (line 352) → `consumer.Commit()`
- `PollLoop()` (line 175) → `consumer.Consume / StoreOffset / Seek`

**What breaks it.** Confluent's `IConsumer<,>` is documented as **NOT
thread-safe**; only `OffsetsStore` for a single partition is concurrent-safe
when `enable.auto.offset.store=false`. Every other call must be
single-threaded against the consumer instance.

We wire a `System.Threading.Timer` at `StartAsync`:

```csharp
_periodicCommitTimer = new Timer(_ => PeriodicCommit(), ...);
```

The timer runs on a ThreadPool thread. `PeriodicCommit` calls
`consumer.Commit()` concurrently with the poll thread's `Consume`,
`StoreOffset`, `Seek`, and `Commit`. This is **undefined behavior in
librdkafka**: internal state machines (member-id, generation, coordinator
session) are mutated without locks. Observable outcomes include:

- Heisenbug commits of stale offsets.
- Spurious `_STATE`/`_TIMED_OUT` rebalance loops.
- Silent commit failures while `Commit()` returns success (librdkafka's
  internal error propagation is single-writer in places).
- Process-level native crashes when state machine transitions overlap.

**Why the existing test log says "no-op" is wrong.** Review-agent verdict
in Step 5 cites I5 — "single-threaded single-consumer" — as a guarantee.
That guarantee is violated by the periodic timer. The in-memory review
missed the timer because the plan's §2.2 text (`_periodicCommitTimer
runs _consumer.Commit() every PeriodicCommitInterval`) doesn't state the
serialization requirement, but librdkafka's docs do.

**Blast radius.** Any bus where `CommitMode == Periodic` (the default).
Under low throughput the race window is small and likely invisible. Under
sustained load + partition churn you will see the symptoms above and
eventually hit a native crash.

**Proof-style test** (not yet implemented; must be added):
```csharp
// Expected to FAIL or flake under current code:
// produce 10k messages, run host with Periodic + short commit interval (25ms),
// inject a partition revoke every 500ms; assert:
//   (1) no uncaught KafkaException on the host Task;
//   (2) final committed offset == produced count (modulo inbox dedup);
//   (3) no "Local: Broker transport failure" in logs.
```

**Required fix (minimal).** Post the commit intent onto the poll thread:
- Replace the Timer with a `Volatile.Write(ref _commitPending, 1)` flag
  and have `PollLoop` check it between iterations, calling
  `consumer.Commit()` itself. OR
- Drop the manual Timer and let the poll loop compute
  `_lastCommit + interval <= now` each iteration.

Either option keeps **all** `IConsumer` calls on one thread. No API
change; internal refactor only.

---

### C-2 — **PollLoop crashes on pre-pipeline exceptions** [HIGH, availability]

**Location:** `Consumers/KafkaConsumerHost.cs`, `PollLoop` → `ProcessEnvelopeAsync`.

**What breaks it.** `ProcessEnvelopeAsync` only catches:
1. `InvalidOperationException` from the mapper.
2. Exceptions from `pipeline(envelope, context, ct)` execution.

Anything thrown between the mapper and the `pipeline(...)` await is
uncaught and propagates up into the `Task.Run(PollLoop)` — the run task
faults and the host stops.

Concrete throw paths:
- `_scopeFactory.CreateScope()` can throw under catastrophic DI state
  (rare but real at container warm-up).
- `registration.PipelineFactory(scope.ServiceProvider)` — any throwing
  middleware-factory or `GetRequiredService` failure will surface here.
- `EdaActivitySource.Source.StartActivity` returning null is handled, but
  `KafkaActivityEnrichment.EnrichConsumer` with a non-null activity that
  was created in a broken listener could throw from a user-installed
  `ActivityProcessor`.
- `_coordinator.CreateLinkedCts` — safe in practice, but the dictionary
  write under dictionary resize can throw under OOM.

A single transient exception anywhere in that band stops the entire bus
host until the .NET host orchestrator restarts the process. That is a
**single-message-of-death** failure mode — exactly the thing §5.2 says
should never happen outside a fatal ConsumeException.

**Blast radius.** Any bus with a consumer pipeline that has a scoped
service with a transient construction failure (e.g. EF DB not warm yet).

**Required fix (minimal).** Wrap the body of `ProcessEnvelopeAsync` from
after the mapper return through the resolver call in a single
`try { … } catch (Exception ex) { /* log 313, retain offset, continue */ }`.
Blueprint contract (§2.2 "Pipeline exception | Captured") already
specifies the semantic — code just needs to cover the full band.

---

### C-3 — **Mapper-poison record is silently dropped (not DLQ'd)** [HIGH, silent data loss]

**Location:** `KafkaConsumerHost.ProcessEnvelopeAsync`, lines 220–225.

**Current behavior.** When `KafkaMessageMapper.FromKafkaMessage` throws
`InvalidOperationException` (missing required header), we log an error and
call `StoreAndMaybeCommit`. The record is **committed and dropped**;
no DLQ write, no forensic copy.

**Plan §2.3:** *"Missing/empty `dsr.eda.message.id` header → throw
`InvalidOperationException`. Caught by host loop → resolver returns
`DeadLetter` via `Result.Invalid`."*

**Why this matters.** A malformed producer (third-party, misconfigured,
protocol-version-skewed) can silently erase records from the bus. The
invariant "every message is either processed or visible in DLQ" is
violated at the exact boundary where a forensic trail is most valuable.

**Required fix (minimal).** On mapper failure, synthesize a minimal
`EventEnvelope` directly from `cr` (headers present, body raw bytes, a
fabricated `MessageId = Guid.NewGuid()`) and call
`_deadLetterWriter.WriteAsync(cr, synthEnvelope, <sentinel
registration>, Result.Invalid(...), ...)`. Or promote the raw `cr` to
DLQ via a dedicated `WriteRawAsync` overload that skips registration-
bound headers. Either way: **DLQ-then-commit**, never silent drop.

---

## Hidden Risks (subtle bugs, not immediately observable)

### H-1 — `Dispose()` blocks synchronously via `GetAwaiter().GetResult()`

`KafkaConsumerHost.Dispose()` calls `StopAsync(None).GetAwaiter().GetResult()`.
In any host that has a captured `SynchronizationContext` (Blazor Server,
UI hosts, legacy ASP.NET integration), this deadlocks on the first
`await` inside StopAsync. For the default .NET generic host this is fine
(no SyncContext). Still: code smell, and the consumer is registered as a
singleton so any container that disposes by Dispose() rather than
StopAsync → Dispose sequence will hit this.

**Mitigation.** Drop `IDisposable.Dispose` and rely on the
`IHostedService.StopAsync` contract; or convert to async-dispose:
`public ValueTask DisposeAsync() => new(StopAsync(CancellationToken.None))`.

### H-2 — `NamedKafkaOptions` is registered but never resolved

`KafkaTransportBuilder.Build` registers `NamedKafkaOptions` via
`TryAddSingleton`. Nothing in the rest of the package takes a dependency
on it — singletons pull `IOptionsMonitor<KafkaOptions>` directly and call
`.Get(busName)`. The type is dead weight and will mislead future readers
into thinking there's a multi-bus coordination primitive.

**Mitigation.** Delete the class and its registration.

### H-3 — DLQ augmentation keys are not in `ReservedKeys`

`KafkaHeaderKeys.ReservedKeys` excludes the `dsr.eda.deadletter.*` set.
A producer populating `Extensions` with `dsr.eda.deadletter.reason` can
masquerade as DLQ provenance when the message later fails. On the other
hand, adding them would BLOCK legitimate DLQ-replay producers that want
to carry the original DLQ provenance forward. There is no clean answer
without a clearer DLQ-replay protocol spec; document the ambiguity.

### H-4 — Retry `Seek` on a revoked partition fails but is logged "retriable"

If the partition is revoked after the pipeline finishes and before
`ApplyDispositionAsync.Retry` runs, `consumer.Seek(cr.TopicPartitionOffset)`
throws `KafkaException { ErrorCode.Local_State }`. The `catch` treats it
as retriable and swallows. The poll loop proceeds normally; the new
owner re-delivers; the inbox absorbs. Outcome is **correct**, but the
log severity (Warning) obscures a signal that *partition churn is
racing dispositions*. Non-blocking; recommend upgrading the log event
to a distinct EventId with `IsPartitionAssigned()` context.

### H-5 — `ProducerFlushTimeout = Zero` validator gap

`KafkaOptionsValidator.Validate` allows `ProducerFlushTimeout >=
TimeSpan.Zero`. If zero, `KafkaEventPublisher.PublishBatchAsync` calls
`producer.Flush(cancellationToken)` — which blocks indefinitely if the
CT is never cancelled. Validator should require `> Zero` to match the
§2.5 "bounded flush" intent.

### H-6 — PollLoop doesn't handle generic `KafkaException`

`consumer.Consume()` is documented to throw `ConsumeException` only, but
librdkafka occasionally surfaces raw `KafkaException` (e.g., on
assignor protocol errors). Current loop has no generic-KafkaException
catch: it would propagate to `Task.Run` and terminate the host. Low
probability in practice; noteworthy for defense in depth.

### H-7 — Periodic commit timer uses `Timer` with captured `this`

Beyond C-1's thread-safety concern, the `Timer` keeps `this`
reachable. If a user constructs + abandons a host without `StopAsync`
(uncommon but possible in test code), the timer prevents GC and the
consumer leaks. `StopAsync` handles the normal path correctly.

---

## Proofs (per guarantee)

### ✅ At-least-once delivery — **HOLDS** (conditional on C-1 fix)

- **Ack path:** `StoreAndMaybeCommit` runs AFTER pipeline returns
  success; offset is broker-committed either synchronously (PerMessage)
  or by periodic-flush (Periodic, broken under C-1).
- **Retry path:** offset NEVER stored, NEVER committed. `consumer.Seek`
  rewinds the local fetch position; broker redelivers on next Consume.
  Same record resurfaces.
- **Revoke path:** `OnRevoked` synchronously commits stored offsets
  BEFORE releasing partitions (§6.3 I2). Any uncommitted in-flight
  envelope gets re-delivered to the new owner; inbox absorbs (I3).
- **Lost path:** `OnLost` does NOT commit (broker already reassigned);
  in-flight CTS cancelled; new owner re-fetches; inbox absorbs.

**Why it holds:** every path either commits or doesn't, and the
broker's last-committed-offset is the delivery cursor. There is no
pathway where the code stores an offset BEFORE the pipeline returns, so
a crash in the middle of processing always re-delivers.

**Caveat.** Under C-1, `Commit()` called from the timer may race with
`StoreOffset()` from the poll loop. librdkafka may commit a stored
offset earlier than intended — this does NOT cause loss (the store
precedes successful disposition by the poll loop) but it can delay a
retry's re-fetch by one commit cycle (invisible to upper layers).

### ✅ No message skip — **HOLDS**

`enable.auto.commit = false` and `enable.auto.offset.store = false`
are forced in `KafkaConfigBuilder` and the validator rejects
`AdditionalProperties` overrides (§2.5 explicit list). No code path
moves the consumer cursor without an explicit disposition outcome.

### ✅ No infinite retry loops at provider level — **HOLDS**

The provider has no retry counter and no internal retry loop. Retries
are driven by `IConsumerDispositionResolver → ConsumerDisposition.Retry`.
A pathological resolver that always returns Retry would loop forever,
but that is outside R4 and explicitly delegated to
`RetryClassifierMiddleware` (§5.5).

### ⚠ No message loss — **HOLDS (conditional on C-3 fix)**

- Core path: **no loss** — proven by the ack/retry/revoke paths above.
- Mapper-poison path (C-3): **silent drop**. Not broker loss, but loss
  of forensic visibility. Currently violates plan §2.3.
- DLQ-publish failure: **retained offset**, operator must intervene.
  Correct per §10.
- Unknown-message-type: **commit + drop**. Explicit plan decision
  (§10); not a bug but worth calling out — shared-topic misrouting
  will silently drain records.

### ✅ Rebalance safety (I1–I5) — **STRUCTURALLY HOLDS**

- **I1 (no Ack into unowned partition):** Enforced by ordering —
  `StoreAndMaybeCommit` runs in the same synchronous block as the
  disposition decision; rebalance callbacks fire only during `Consume()`,
  never during pipeline await. A pipeline that outlasts
  `max.poll.interval.ms` will cause a rebalance on next Consume, at
  which point the pipeline has already returned. I1 holds but there is
  a subtle window where a stale commit is ATTEMPTED; the broker
  rejects it (`UnknownMemberId`) and the code logs retriable.
- **I2 (sync commit on revoke):** `KafkaRebalanceCoordinator.OnRevoked`
  calls `consumer.Commit(revoked)` before any other action.
- **I3 (Inbox absorbs duplicates):** Enforced by the pipeline's
  `InboxIdempotencyMiddleware`. Provider does not deduplicate.
- **I4 (callbacks trivial):** `OnAssigned`/`OnRevoked`/`OnLost` only
  log + commit + cancel CTS. No pipeline calls.
- **I5 (one envelope in flight per partition):** Single-threaded poll
  loop enforces driver's invariant — UNTIL C-1's timer races with it.

### ✅ Producer lifecycle — **HOLDS**

- **Single-flight rebuild:** `lock (_lock)` + double-check in
  `GetOrCreate`.
- **Fatal handling:** `MarkFaulted` reference-compares so stale callers
  cannot trample a newer producer generation.
- **No deadlock:** lock is held only across synchronous field
  mutation; `Dispose` uses the same lock.
- **No dropped messages:** Confluent's producer owns in-flight
  buffering until `Dispose` flushes with bounded timeout.

The §7.6 shutdown ordering (host-first, factory-second) is respected
because the host is registered BEFORE the factory in DI (factory is
`TryAddSingleton`; host is `AddSingleton` later) — but DI disposal
order is registration order, so actual disposal goes **factory first**,
**host second**. That is **the wrong order**: if the factory disposes
(flushing) while the host is still trying to publish DLQ messages,
DLQ writes fail and offsets are retained → operator toil. Low probability
in practice because `StopAsync` cancels the poll loop before any
component is disposed. Noted for completeness.

### ✅ DLQ correctness — **HOLDS**

- Poison messages reaching the resolver's `DeadLetter` verdict are
  published to `options.DeadLetterTopic ?? $"{cr.Topic}.dlq"`.
- **Headers:** all original headers copied verbatim, augmented with
  six `dsr.eda.deadletter.*` fields.
- **Partition key:** `cr.Message.Key` preserved verbatim (replay
  affinity).
- **No recursive failures:** DLQ writer does NOT invoke the pipeline;
  DLQ failures retain the offset, logged at EventId 315.

Fails if C-3 is unpatched: mapper-poison bypasses DLQ entirely.

### ✅ Observability / trace continuity — **HOLDS**

- Producer span is opened by `OutboxDispatcher`;
  `KafkaEventPublisher.PublishAsync` enriches it with
  `messaging.kafka.destination.partition`, `messaging.kafka.message.offset`,
  `messaging.kafka.client_id`.
- Headers carry `traceparent`/`tracestate`/`baggage` verbatim via
  mapper §4.
- Consumer span is parented via `ActivityContext.TryParse(TraceParent,
  TraceState)` → `StartActivity(..., parentContext: ctx)`.
- Retry disposition keeps the same activity scope (disposed at
  `ProcessEnvelopeAsync` exit); the NEXT retry opens a fresh span with
  the same trace context propagated through the (unchanged) headers —
  so the three spans (producer → consume-1 → consume-2) share TraceId.
- DLQ publish inherits the consumer span's context when invoked under
  `ApplyDispositionAsync` — the DLQ writer doesn't explicitly start its
  own span, so the DLQ producer tags go on the outer consumer span
  rather than a distinct "kafka dlq produce" span. **Minor:** the
  absence of a dedicated DLQ-produce span makes ops dashboards lose
  the producer-side tags on DLQ writes. Not a correctness bug.

### ✅ Edge cases — **HOLDS**

| Edge case | Verdict |
|---|---|
| Large messages (`MsgSizeTooLarge`) | Publisher returns `Result.Invalid("POISON: …")` → dispatcher → DLQ. ✅ |
| Unknown message type | Explicit commit+drop per plan §10. ⚠ Silent drain on misrouting (plan-documented). |
| Tombstones (`Value == null`) | Mapper substitutes `Array.Empty<byte>()` → Body empty → pipeline deserialize fails → Invalid → DLQ. ✅ |
| Network partition | Publisher: `Unavailable`; dispatcher backs off. Consumer: keeps polling; on session loss → `OnLost` → Inbox absorbs. ✅ |
| Broker down at startup | `GetOrCreate` builds the producer; librdkafka retries internally. First `ProduceAsync` call blocks until bootstrap or dispatcher CT fires. ✅ |
| Malformed headers (missing `MessageId`) | **C-3: silent drop.** ❌ |
| Malformed headers (missing `MessageType`/`SchemaVersion`/etc) | Same path as C-3. ❌ |
| Schema version skew | Pipeline concern — deserialize failure → Invalid → DLQ. ✅ |
| Out-of-order events | Kafka per-partition ordering; application must set PartitionKey. Correct provider behavior. ✅ |

---

## Required Fixes (atomic steps)

Three patches, all in `Consumers/KafkaConsumerHost.cs` except as noted.
None touch public surface. Cardinal rules intact.

### Fix F-1 (addresses C-1) — Serialize commits onto the poll thread

**Files modified:**
- `Consumers/KafkaConsumerHost.cs`

**Changes:**
1. Remove `_periodicCommitTimer` creation and dispose.
2. Track `_lastPeriodicCommit = _timeProvider.GetUtcNow()` field.
3. At the top of every `PollLoop` iteration, check:
   ```
   if (options.CommitMode == CommitMode.Periodic &&
       now - _lastPeriodicCommit >= options.PeriodicCommitInterval)
   {
       try { consumer.Commit(); } catch (KafkaException ex) { LogConsumeRetriable(...); }
       _lastPeriodicCommit = now;
   }
   ```
4. Delete `PeriodicCommit()`.

**Why minimal.** Same cadence, same semantics; only the thread owning
the consumer changes.

**Validation.** Replay the "produce 10k + inject revoke" scenario; run
under `dotnet run -p:DefineConstants=THREAD_SANITIZE` (librdkafka
emits no races now).

---

### Fix F-2 (addresses C-2) — Outer try/catch in `ProcessEnvelopeAsync`

**Files modified:**
- `Consumers/KafkaConsumerHost.cs`

**Changes:**
1. Wrap the body of `ProcessEnvelopeAsync` (after the mapper
   early-return) in:
   ```
   try { /* existing body */ }
   catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
   catch (Exception ex)
   {
       LogPipelineException(_logger, ex, _busName, cr.Topic, "<pre-pipeline>");
       // Retain offset; next poll redelivers; inbox absorbs after container
       // recovers.
   }
   ```
2. Introduce a new EventId 319 `Log.PreDispositionException` to
   distinguish pre-pipeline exceptions from pipeline-body exceptions
   captured at 313.

**Why minimal.** Aligns the code with §2.2's "Pipeline exception
captured" contract across the full band, not just the pipeline call.

---

### Fix F-3 (addresses C-3) — DLQ mapper-poison records

**Files modified:**
- `Bus/KafkaDeadLetterWriter.cs` — add `WriteRawAsync(cr, reason, busName, ct)`.
- `Consumers/KafkaConsumerHost.cs` — on `InvalidOperationException` from
  mapper, call `WriteRawAsync`; `StoreAndMaybeCommit` only when DLQ
  write succeeds.

**Changes:**
1. `WriteRawAsync` builds a DLQ message directly from `cr` (key, value,
   original headers) + the six `dsr.eda.deadletter.*` fields, bypassing
   the registration.
2. `KafkaConsumerHost.ProcessEnvelopeAsync` mapper-failure branch:
   ```
   var dlq = await _deadLetterWriter.WriteRawAsync(cr, ex.Message, _busName, ct);
   if (dlq.IsSuccess) StoreAndMaybeCommit(consumer, cr);
   else LogDlqFailure(...);
   ```

**Why minimal.** Reuses the same DLQ topic resolution and header scheme;
no contract changes; no plan section disagreement.

---

### Optional hygiene (non-blocking)

- **F-4** Delete `NamedKafkaOptions` and its registration (H-2).
- **F-5** Validator: require `ProducerFlushTimeout > TimeSpan.Zero` (H-5).
- **F-6** Add `catch (KafkaException)` in PollLoop post-Consume (H-6).
- **F-7** Rename `KafkaConsumerHost.Dispose` into
  `ValueTask DisposeAsync()` (H-1).

---

## Execution Readiness

- ✅ Core delivery semantics (at-least-once, no skip, no infinite
  retry, no loss except C-3) hold on paper.
- ✅ Rebalance invariants I1–I5 hold once C-1 is patched.
- ✅ Producer lifecycle (§7) holds.
- ✅ Trace continuity holds.
- ❌ **NOT production-ready until C-1, C-2, C-3 are fixed.**

**Required fix ordering:** F-1 first (concurrency hazard), F-2 second
(availability), F-3 third (silent-loss closure). F-4..F-7 batched as a
cleanup PR.

---

## Attacker's notebook (things I tried that did NOT break it)

Documented so the next reviewer doesn't repeat the work.

1. **Double `StartAsync`** — idempotent via `_startLock`. ✅
2. **`StopAsync` without `StartAsync`** — early return. ✅
3. **Batch publish with one null item** — returns
   `Result.Invalid(EDA_KAFKA_BATCH_NULL_ITEM)` before any produce. ✅
4. **Empty `envelopes` collection** — early `Success`. ✅
5. **Revoke then immediate reassign of the same partition** — coordinator
   clears the CTS on revoke, next assignment creates fresh CTS at
   next envelope start. ✅
6. **Extensions key named `content-type`** — reserved-key drop in
   mapper writer. ✅
7. **UTF-8 `PartitionKey` with multi-byte chars** — preserved
   byte-for-byte through mapper/partition strategy. ✅
8. **`Offset.Unset` on first assignment** — driver falls back to
   committed/earliest. ✅
9. **`MarkFaulted` with a stale (previous-generation) producer
   reference** — reference-equality gate no-ops. ✅
10. **Concurrent dispatcher workers on a fresh factory** — single-flight
    lock guarantees one build. ✅
11. **Reserved header collision in Extensions** — mapper drops the
    Extensions entry; canonical field wins (R6 holds). ✅
12. **Very large `AdditionalProperties`** — merged into ClientConfig
    via `Set(key, value)`; no caps enforced. Non-issue unless operator
    self-DoSes.

---

## Closing note

The provider's **adapter shape** is clean: zero public-surface diff in
Abstractions/Core, explicit wire protocol (§4), single-owner failure
table (§5.5), and a faithful §6 rebalance model. The three blocking
issues are all implementation-local: one concurrency bug, one missing
exception boundary, one silent-drop path. Fix the three, run the
integration suite (§12.2 cases 1–3 + §12.5 live rebalance), and the
provider is production-ready.

Meta-rule verdict: **the adapter contract survives adversarial scrutiny;
the implementation does not — yet.**
