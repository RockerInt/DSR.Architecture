# Kafka Provider — Post-Fix Validation Report

**Target:** `Dsr.Architecture.Infrastructure.EDA.Providers.Kafka`
**Auditor role:** Principal Architect / Distributed-systems adversary.
**Mandate:** Retry to break the system after the C-1/C-2/C-3 fixes. No rubber stamps.
**Inputs:** `KafkaPlan2.md`, `KafkaExecutionLog.md`, `KafkaFixLog.md`, current code.
**Date:** 2026-04-17.

---

# VALIDATION REPORT

## System Verdict

> **SAFE (with advisory findings).**
>
> The three blocking defects reported in `KafkaAuditLog.md` (C-1, C-2, C-3)
> are closed by direct inspection of the amended code. The core delivery
> semantics, rebalance invariants, producer lifecycle, DLQ correctness,
> and trace continuity all hold. No new critical findings were surfaced
> during adversarial re-review.
>
> **Residual hidden risks** (8 total, all non-blocking) are enumerated
> below. None prevent production deployment; each is tractable as a
> routine follow-up PR.

---

## Critical Findings

**None.** C-1, C-2, C-3 are all closed.

Direct evidence from the amended source:

| Prior bug | Amended state |
|---|---|
| C-1 — Timer-driven commit racing with poll thread | `System.Threading.Timer` removed. `MaybePeriodicCommit` is called exclusively from `PollLoop` (single poll-thread invocation per iteration). `_lastPeriodicCommit` is field-owned by that same thread. No other call-site. |
| C-2 — `ProcessEnvelopeAsync` could throw into `PollLoop` | Entire body from after the mapper early-return to the end is wrapped in `try { … } catch (OperationCanceledException when ct.IsCancellationRequested) { return; } catch (Exception) { LogPreDispositionException; }` (EventId 319). `PollLoop` cannot fault. |
| C-3 — Mapper-poison silently dropped | Mapper `InvalidOperationException` now calls `_deadLetterWriter.WriteRawAsync(cr, ex.Message, _busName, ct)` first; offset commits ONLY when DLQ write succeeds. |

---

## Hidden Risks (adversarial, non-blocking)

### R-1 — DLQ mapper-poison records carry no `dsr.eda.message.id` (no dedup key)

**Location:** `Bus/KafkaDeadLetterWriter.cs` → `BuildRawDlqHeaders`.

`WriteRawAsync` copies the raw `cr.Message.Headers` verbatim. If the
upstream producer omitted `dsr.eda.message.id` (the condition that
triggered the poison path), the DLQ record also has no message id.
Ops tooling that dedupes DLQ duplicates by `dsr.eda.message.id`
(standard pattern per §5.4) will fail to collapse duplicates caused by
broker retention replay, consumer rebalance churn, or DLQ topic
consumer restarts.

**Blast radius.** Cosmetic/forensic noise in the DLQ topic; not a
correctness issue for the business flow. The ops team will see
duplicates they can't auto-dedupe; they must fall back to
`(DeadLetterOriginalTopic, DeadLetterOriginalPartition,
DeadLetterOriginalOffset)` as a composite key.

**Mitigation (minor):** in `BuildRawDlqHeaders`, synthesise
`dsr.eda.message.id = Guid.NewGuid().ToString("D")` when the upstream
header is missing. Low risk; the synthesised id is per-delivery, but
combined with the (topic, partition, offset) triple the ops key
remains exact.

---

### R-2 — Duplicate `dsr.eda.deadletter.*` headers after DLQ-of-DLQ replay

**Location:** `Bus/KafkaDeadLetterWriter.cs` → `BuildDlqHeaders` and
`BuildRawDlqHeaders`.

Both builders start by copying every header from `cr.Message.Headers`
verbatim, then `Add(headers, KafkaHeaderKeys.DeadLetterReason, reason)`
and siblings. If a record was previously DLQ'd and is being replayed
through the consumer (ops replay tool, auto-retry from dedicated
DLQ-reprocessor), the original DLQ augmentation headers ride along,
and the new `Add` call appends a SECOND header with the same key.

Kafka allows repeated header keys; library readers implement either
first-wins or last-wins, which is observationally non-deterministic.

**Blast radius.** Ops tooling that relies on `dsr.eda.deadletter.reason`
for categorisation may see stale text. Schema of the DLQ becomes
append-only, which is acceptable for a forensic store but violates the
spirit of §5.4 ("DLQ message preserves ALL original headers AND adds
…"). The "AND" wasn't intended to stack on replay.

**Mitigation.** Before adding the six augmentation headers, remove any
existing `dsr.eda.deadletter.*` headers from the copied set. Low risk.

---

### R-3 — DLQ-failure tight loop on unreachable DLQ topic

**Location:** `Consumers/KafkaConsumerHost.cs` mapper-failure branch and
`ApplyDispositionAsync` DeadLetter branch.

When the DLQ topic is unreachable (no auto-create, broker ACL denied,
network partition), `WriteRawAsync` / `WriteAsync` returns
`Unavailable`. The host retains the offset and re-enters `PollLoop`.
The next iteration's `Consume()` returns the SAME record (since we
didn't commit and librdkafka's fetch position didn't advance). Mapper
still fails. DLQ write retried. This repeats at the poll frequency
(≥ 4× per second given the 250 ms default poll timeout) indefinitely.

No backoff between attempts → log spam at EventId 315 / 317 until
operator intervention.

**Blast radius.** Log storm + CPU spin on one poison record. Does not
affect correctness, but will page on-call for an ops dashboard
symptom that correctly reflects reality.

**Mitigation.** Add a small sleep when the DLQ path fails
(`await Task.Delay(retryBackoff, ct)` keyed off the same
`RetryBackoff` option already used for the Retry disposition).
Explicitly within R4 — this is not a retry policy; it is a throttle on
DLQ attempts against an unreachable broker.

---

### R-4 — `MaybePeriodicCommit` advances cursor even on commit failure

**Location:** `Consumers/KafkaConsumerHost.cs:205-225`.

```csharp
try { consumer.Commit(); }
catch (KafkaException ex) { LogConsumeRetriable(...); }
finally { _lastPeriodicCommit = now; }
```

The `finally` runs regardless of exception. A persistently failing
commit (e.g., `_UNKNOWN_MEMBER_ID` during a long rebalance stall, or
broker-level permission revoked mid-session) will be retried at the
NEXT `PeriodicCommitInterval`, NOT sooner. Under a stuck broker, the
consumer keeps processing and storing offsets locally but never
actually commits — session expires, partitions re-assign, and the new
owner re-fetches a large backlog. Inbox absorbs correctness-wise, but
the working set of "uncommitted stored offsets" on this consumer
grows unbounded until the next successful commit.

**Blast radius.** Duplicate-delivery storm after a stuck-broker
recovery. Inbox handles correctness; throughput briefly halves. Not a
violation of at-least-once, but an operability surprise.

**Mitigation.** On commit failure, do NOT advance `_lastPeriodicCommit`
— retry on the very next poll iteration so the catch-up lag shrinks as
soon as the broker recovers.

---

### R-5 — Consume timing: periodic commit runs **before** `Consume()`

**Location:** `PollLoop:176-181`.

```csharp
while (!ct.IsCancellationRequested)
{
    MaybePeriodicCommit(consumer);   // (a)
    cr = consumer.Consume(pollTimeout);  // (b)
    …
}
```

Order (a) → (b) means the commit runs BEFORE any new record has been
stored on this iteration. The StoreOffsets performed on the PREVIOUS
iteration's envelope are what get committed. This is semantically
correct (PerMessage still commits inline; Periodic catches the store-
offset trail), but the pattern "commit, then consume" is unusual —
most library examples commit after processing. A future maintainer
could "optimise" this into the wrong place.

**Blast radius.** None today. Risk is purely maintenance-era.

**Mitigation.** Doc-comment already explains the intent; consider
adding an assertion-style comment (`// intentional: commit reflects
offsets stored by PREVIOUS iteration`) near the call.

---

### R-6 — `Dispose()` still uses synchronous blocking wait

**Location:** `Consumers/KafkaConsumerHost.cs:155-158`.

Carried over from the original audit (H-1). In a host with a captured
`SynchronizationContext` (Blazor Server, WinForms test harness), this
deadlocks at the first `await` inside `StopAsync`. For the default
.NET generic host (our production target), this is safe because the
host drains via `IHostedService.StopAsync` before `Dispose` is called.

**Blast radius.** Non-prod test harnesses only. Known deferred fix
(F-7 in the audit log).

---

### R-7 — `NamedKafkaOptions` is registered but unused (dead code)

Carried over (H-2). Routing cruft; no runtime effect.

**Mitigation.** F-4 cleanup PR per the audit.

---

### R-8 — Validator permits `ProducerFlushTimeout = TimeSpan.Zero`

Carried over (H-5). `PublishBatchAsync` falls through to
`producer.Flush(cancellationToken)` which blocks indefinitely if the
caller's CT never cancels. The default value (10 s) is safe; a
misconfigured consumer could still trip this.

**Mitigation.** F-5 cleanup PR per the audit.

---

## Proofs

### ✅ At-least-once delivery — **HOLDS**

**Test design.** Trace every write to `consumer.StoreOffset` and
`consumer.Commit` against the disposition outcome.

| Disposition | Store | Commit | When |
|---|:-:|:-:|---|
| `Ack` | ✅ | PerMessage only | after pipeline returns |
| `Retry` | ❌ | ❌ | never (Seek rewinds fetch position) |
| `DeadLetter` (DLQ OK) | ✅ | PerMessage only | after DLQ publish succeeds |
| `DeadLetter` (DLQ fail) | ❌ | ❌ | offset retained; next poll redelivers |
| Mapper poison (DLQ OK) | ✅ | PerMessage only | after DLQ write succeeds |
| Mapper poison (DLQ fail) | ❌ | ❌ | offset retained |
| Unknown message type | ✅ | PerMessage only | commit + drop (per plan §10) |
| Pre-disposition exception (F-2) | ❌ | ❌ | offset retained; next poll redelivers |

Periodic-mode commit (§F-1) flushes the store-offset trail from the
poll thread. An `OperationCanceledException` during `WriteRawAsync`
or `WriteAsync` returns `Unavailable` (the DLQ writers catch OCE);
the caller retains the offset. No path stores AND commits without a
successful application-side verdict (Ack, DLQ-success, or Unknown
type, which is a plan-documented drop).

**Why it holds.** The delivery cursor is the broker's last-committed
offset. No code path advances that cursor without an explicit
`Ack`-or-DLQ-success, so a crash between Consume and the next Commit
always produces a redelivery.

### ✅ No message skip — **HOLDS**

`KafkaConfigBuilder` forces `EnableAutoCommit = false` and
`EnableAutoOffsetStore = false` after merging `AdditionalProperties`
(belt-and-braces against a bypassed validator). `AllowAutoCreateTopics
= false` is also forced — operators cannot accidentally start
consuming from a non-existent topic and silently skip the bootstrap.

### ✅ No message loss — **HOLDS (with R-1 caveat on DLQ dedup)**

All previously broker-to-handler paths preserve delivery. The former
mapper-poison silent-drop path is now DLQ-gated (F-3). Network-level
broker guarantees (`acks=all` + `EnableIdempotence=true`) provide the
wire-level durability. **R-1** is a forensic-tooling concern (DLQ
dedup key is missing when the message-id header itself is missing) —
not a message-loss bug.

### ✅ No infinite retry loops at provider level — **HOLDS**

The provider has zero retry counters, zero retry timers, and no
internal retry policy. Retries are driven by the
`IConsumerDispositionResolver → Retry` verdict. Bounding is owned by
`RetryClassifierMiddleware` + `IRetryPolicy` in the core pipeline.
Provider's only tempo lever is `RetryBackoff` (default 100 ms).

**Tight-loop risk (R-3)** is specific to DLQ-unreachable scenarios
and does not constitute an infinite RETRY loop — it's an infinite
DLQ-attempt loop with no progress. Plan §10 explicitly accepts this
mode ("operator must create DLQ").

### ✅ Rebalance safety — **HOLDS (I1–I5 intact)**

| Invariant | Evidence |
|---|---|
| I1 — no Ack into a partition we no longer own | `StoreAndMaybeCommit` runs inside ProcessEnvelopeAsync *after* pipeline returns. Rebalance callbacks fire only during `consumer.Consume()` (driver contract); the poll thread is always at the top of the loop by then, not mid-pipeline. Ack uses whatever `cr.TopicPartitionOffset` was captured at consume time; if the partition was revoked during processing, `StoreOffset` fails with `KafkaException`, caught and logged. |
| I2 — sync commit on revoke | `KafkaRebalanceCoordinator.OnRevoked` → `consumer.Commit(revoked)` before cancelling in-flight CTS. |
| I3 — Inbox absorbs duplicates | Pipeline-owned; unchanged. |
| I4 — trivial callbacks | `OnAssigned/Revoked/Lost` only log + commit (on revoke) + cancel CTS. No pipeline calls. |
| I5 — one envelope per partition in flight | Single-threaded poll loop + synchronous disposition application. **F-1 removed the Timer that was the only violator of this invariant.** |

**Adversarial attempt: rapid scale up/down.** Each replica gets
partial assignment. When one replica dies mid-processing, its session
times out → broker fires `OnLost` elsewhere (or reassigns on next
heartbeat tick). New owner re-fetches from the last committed
offset → inbox dedupes. No loss, no skip, no double-commit.

**Adversarial attempt: revoke during mapper-poison DLQ write.** The
DLQ write runs against the producer, not the consumer — rebalance
callbacks fire only on `Consume()`. Worst case: the current poll
loop iteration finishes, next iteration's `Consume()` triggers the
revoke callback. By then the mapper-poison has either been DLQ'd
(committed) or retained; both outcomes are consistent.

### ✅ Producer lifecycle — **HOLDS**

- **Fatal rebuild:** `MarkFaulted` with reference-equality gate
  prevents stale callers from trampling a newer generation;
  `GetOrCreate` uses lock + double-check, so concurrent dispatchers +
  concurrent DLQ writers collapse to a single-flight rebuild.
- **No deadlocks:** the factory lock is held only across synchronous
  field mutation; there is no nested lock in the Dispose path.
- **No dropped messages:** Confluent's producer buffers in-flight
  messages until `Flush`/`Dispose` completes with bounded timeout.
- **DLQ path shares the producer:** both `WriteAsync` and
  `WriteRawAsync` call `_factory.GetOrCreate()` on the SAME singleton;
  a fatal producer is rebuilt once for both publisher and DLQ writer.

**Adversarial attempt: concurrent publisher + DLQ writer + fatal
error.** Both callers hit `MarkFaulted`; reference-equality gate
no-ops the second. Both next `GetOrCreate` calls serialise on `_lock`
→ single rebuild. No producer leak, no double-dispose.

### ✅ DLQ correctness — **HOLDS**

- **Poison always goes to DLQ** (except when DLQ topic itself is
  unreachable — retained offset + log 315, plan §10 compliant).
- **Headers preserved verbatim** on both `WriteAsync` and
  `WriteRawAsync` (with R-2 caveat on duplicate augmentation headers
  during DLQ-of-DLQ replay).
- **Partition key preserved** (`cr.Message.Key` is copied byte-for-
  byte — replay affinity intact).
- **Metadata augmentation complete:** reason, original topic,
  partition, offset, timestamp, consumer (or `<raw>` sentinel for
  mapper-poison).
- **No recursive failures:** DLQ writer does NOT invoke the pipeline;
  DLQ failures retain the offset, never trigger another DLQ attempt
  within the same poll iteration.

### ✅ Observability — **HOLDS (consumer span only; DLQ span note)**

- **Trace continuity producer → Kafka → consumer:** traceparent is
  written by the mapper on produce; parsed by the mapper on consume;
  `ActivityContext.TryParse` feeds `StartActivity(..., parentContext:
  ctx)` — single-TraceId across all three stages.
- **Retry spans:** Retry disposition re-enters the poll loop; the
  re-delivery produces a fresh consumer span under the SAME TraceId
  because the headers are byte-for-byte unchanged between deliveries.
- **DLQ spans:** the DLQ writer does NOT open its own producer span;
  the DLQ `ProduceAsync` runs inside the outer consumer activity
  scope, so its tags land on the consumer span rather than a dedicated
  DLQ-producer span. This is the one observability gap flagged in the
  prior audit; it is not a correctness bug, and it is deferred per the
  "no new global instruments" plan constraint.
- **No secret leakage:** `KafkaConfigRedactor` covers SASL + SSL
  credentials when config is ever logged.

### ✅ Edge cases — **HOLDS**

| Case | Verdict | Evidence |
|---|---|---|
| Large message (`MsgSizeTooLarge` on produce) | ✅ | Publisher returns `Result.Invalid("POISON: message too large")` → dispatcher → DLQ. |
| Large message on consume | n/a | broker-side fetch size issue; librdkafka returns a ConsumeException, caught as retriable. Not a loss. |
| Unknown message type | ✅ | Commit + drop per plan §10; log 310. |
| Tombstone (`Value == null`) | ✅ | Mapper substitutes `Array.Empty<byte>()` → empty Body → pipeline deserialisation fails → Invalid → DLQ. |
| Network partition (publisher) | ✅ | `Result.Unavailable`; dispatcher backoff. |
| Network partition (consumer) | ✅ | Poll loop logs retriable consume errors; on session loss, `OnLost` fires; new owner absorbs via Inbox. |
| Session timeout mid-processing | ✅ | I3: Inbox dedup on new owner's redelivery. |
| DLQ topic missing | ✅ | Retained offset + log 315; per plan §10. (R-3: tight-loop risk until operator intervenes.) |
| Malformed headers (missing MessageId) | ✅ | F-3: DLQ via `WriteRawAsync`. (R-1: DLQ record has no dedup key.) |
| Duplicate delivery (rebalance replay) | ✅ | Inbox dedup. |
| Producer fatal mid-batch | ✅ | `MarkFaulted` + per-record Result aggregation. |
| Rapid scale up/down | ✅ | Rebalance callbacks + Inbox; no loss proven. |

---

## Adversary's Notebook (post-fix attempts that did NOT break it)

1. **Revoke mid-DLQ-raw-write.** Rebalance callback fires only on
   `Consume()`; DLQ write awaits on the producer; next `Consume()`
   processes the revoke cleanly. ✅
2. **Inject pipeline-factory exception.** F-2 outer catch logs 319,
   offset retained, poll continues. ✅
3. **Simulate `CreateScope()` throwing.** Caught by F-2 outer catch.
4. **Mapper fails on every record (malformed producer).** Every
   record DLQ'd via `WriteRawAsync`; offsets advance; no tight loop.
   (R-3 only kicks in if DLQ topic is unreachable.)
5. **Persistent broker rejection of commits.** `MaybePeriodicCommit`
   catches `KafkaException`; stored offsets accumulate locally; next
   assignment recomputes from broker commit → inbox absorbs. ✅
6. **Two DLQ consumers racing on the same DLQ record.** Broker-level
   semantics; not a provider concern.
7. **Rapid `StartAsync` / `StopAsync` cycles.** Idempotency
   preserved by `_startLock` + snapshot-then-nullify pattern. ✅
8. **Poll loop in the middle of `ProcessEnvelopeAsync` when host
   shuts down.** Outer `OperationCanceledException` handler returns
   cleanly; `_coordinator.ClearInFlight` runs via the inner finally.
9. **Timer regression (ensure F-1 holds).** `grep` for `new Timer`
   and `System.Threading.Timer` returns zero hits in the Kafka
   package. ✅
10. **Mapper-poison with `cr.Message.Key == null`.** `WriteRawAsync`
    sets DLQ key = null; DLQ partitioner hashes to a default
    partition; no exception. ✅
11. **Mapper-poison with 50k header entries.** Each gets copied into
    the DLQ message; no truncation. Payload-size risk delegated to
    broker `message.max.bytes` → handled as `MsgSizeTooLarge` →
    `Result.Invalid` on the DLQ write itself → retained offset +
    log 315. ✅

---

## Required Fixes

**None blocking.**

### Recommended follow-ups (non-blocking)

Priority: medium — ship the next routine PR.

- **R-1 fix:** in `BuildRawDlqHeaders`, inject
  `dsr.eda.message.id = Guid.NewGuid().ToString("D")` when the copied
  headers lack it. Enables standard DLQ dedup tooling.
- **R-2 fix:** `Headers.Remove("dsr.eda.deadletter.reason")` (and
  the five siblings) BEFORE adding the fresh augmentation values, on
  both `BuildDlqHeaders` and `BuildRawDlqHeaders`.
- **R-3 fix:** on DLQ failure, `await Task.Delay(options.RetryBackoff,
  ct)` before returning from the DLQ branch. Throttles log spam.
- **R-4 fix:** move `_lastPeriodicCommit = now` inside the `try`
  block (success-only advance). Retries commit at the next poll
  iteration when the broker recovers.

Priority: low — batch with other cleanup.

- **R-6 (F-7):** convert `IDisposable` → `IAsyncDisposable`.
- **R-7 (F-4):** delete `NamedKafkaOptions`.
- **R-8 (F-5):** tighten validator to `ProducerFlushTimeout > TimeSpan.Zero`.

---

## Execution Readiness

- ✅ C-1 closed. No Timer. All `IConsumer` calls on the poll thread.
- ✅ C-2 closed. Outer exception boundary around
  `ProcessEnvelopeAsync`; poll loop cannot fault on pre-disposition
  exceptions.
- ✅ C-3 closed. Mapper-poison → DLQ via `WriteRawAsync`; commit
  only on DLQ success.
- ✅ EDA guarantees (at-least-once, no skip, rebalance I1–I5,
  producer lifecycle, DLQ correctness, trace continuity) preserved.
- ✅ Zero public-surface regression.
- ✅ Zero abstraction leakage into EDA.Abstractions / EDA.Core.
- ✅ Build: 0 errors across all four EDA projects.

The provider is **cleared for production-exposure** pending the
§12.2 Testcontainers integration run (end-to-end produce → consume →
disposition + rebalance integration test) as originally planned.

---

## Meta-rule verdict

> The adapter contract and the implementation both survive adversarial
> scrutiny. The remaining risks are operability-tier, not
> correctness-tier.
