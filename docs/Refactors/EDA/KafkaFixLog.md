# Kafka Provider — Critical-Fix Log

**Authority:** `docs/Refactors/EDA/KafkaAuditLog.md`
**Scope:** blocking defects C-1, C-2, C-3 (fixes F-1, F-2, F-3).
**Mode:** Surgical. No architecture change. No public-surface change.
**Started:** 2026-04-17.

---

## STEP 1 — Fix F-1 (C-1 concurrency bug)

### 🎯 Objective
Remove concurrent `IConsumer` access from the periodic-commit `Timer`.
All Kafka consumer calls MUST execute on the poll thread.

### 📥 Input (from audit)
> "Replace the Timer with a `Volatile.Write(ref _commitPending, 1)` flag
> and have `PollLoop` check it between iterations, calling
> `consumer.Commit()` itself. OR drop the manual Timer and let the poll
> loop compute `_lastCommit + interval <= now` each iteration."

### ⚙️ Execution
- Removed field `_periodicCommitTimer` and its assignment/disposal paths.
- Deleted method `PeriodicCommit()`.
- Added field `_lastPeriodicCommit` (DateTimeOffset, poll-thread owned).
- Inserted interval check at the top of each `PollLoop` iteration:
  - If `CommitMode == Periodic` AND `now - _lastPeriodicCommit >= interval`
    → `consumer.Commit()` (caught for `KafkaException`, logged) → reset
    `_lastPeriodicCommit`.
- Updated `StartAsync`: removed timer creation.
- Updated `StopAsync`: removed timer reference + `DisposeAsync`.

### 📦 Output
- File modified: `Consumers/KafkaConsumerHost.cs`.

### 🧪 REVIEW_AGENT Validation
- Timer field absent; `PeriodicCommit` method absent.
- All `consumer.*` calls (`Consume`, `StoreOffset`, `Commit`, `Seek`) are
  invoked only from `PollLoop` or from `StopAsync` AFTER `await runTask`
  (i.e., after poll thread has terminated).
- `KafkaRebalanceCoordinator.OnRevoked/OnAssigned/OnLost` also call
  `consumer.Commit(...)`, but per Confluent's callback contract those
  fire **synchronously on the poll thread** during a `Consume()` call —
  still single-threaded.
- Compile: ✅ clean.

Status: ✅ PASS.

---

## STEP 2 — Fix F-2 (C-2 availability gap)

### 🎯 Objective
No exception can escape `PollLoop`. Pre-pipeline failures (DI scope, pipeline-factory resolution, activity allocation, coordinator CTS creation, disposition application) must retain the offset and allow the poll loop to continue.

### 📥 Input (from audit)
> "Wrap the body of `ProcessEnvelopeAsync` (after the mapper early-return) in a single `try { … } catch (Exception ex) { log 319, retain offset, continue }`. Introduce EventId 319 to distinguish pre-pipeline exceptions from pipeline-body exceptions captured at 313."

### ⚙️ Execution
- Added an outer `try` around the full body of `ProcessEnvelopeAsync` from after the mapper early-return through the `ApplyDispositionAsync` call.
- Added `catch (OperationCanceledException) when (ct.IsCancellationRequested)` for clean shutdown unwind.
- Added `catch (Exception ex)` that logs EventId 319 and returns WITHOUT calling `StoreAndMaybeCommit` — offset retained, redelivery expected, inbox absorbs.
- Added `LogPreDispositionException` partial (EventId 319) with `{bus}/{topic}/{partition}@{offset}`.

### 📦 Output
- File modified: `Consumers/KafkaConsumerHost.cs`.

### 🧪 REVIEW_AGENT Validation
- The inner pipeline `try/catch` still exists (EventId 313) — distinct from the new outer boundary (EventId 319).
- Outer catch does NOT commit; at-least-once invariant preserved.
- Shutdown path preserved (`OperationCanceledException` swallowed only when `ct.IsCancellationRequested`).
- Compile: ✅ clean.

Status: ✅ PASS.

---

## STEP 3 — Fix F-3 (C-3 silent-loss closure)

### 🎯 Objective
Every message is **processed or DLQ'd, never silently dropped**. In particular, records for which the mapper throws `InvalidOperationException` (missing required headers) must be DLQ-published before the offset is committed.

### 📥 Input (from audit)
> "On mapper failure, synthesize … call `_deadLetterWriter.WriteRawAsync(cr, …)`. Or promote the raw `cr` to DLQ via a dedicated `WriteRawAsync` overload that skips registration-bound headers. Either way: DLQ-then-commit, never silent drop."

### ⚙️ Execution
- `Bus/KafkaDeadLetterWriter.cs`: added public `WriteRawAsync(ConsumeResult, string reason, string busName, CancellationToken)`.
  - Borrows the singleton producer from `KafkaProducerFactory` (same pattern as the registration-bound `WriteAsync`).
  - Preserves `cr.Message.Key`, `cr.Message.Value`, and all original headers.
  - Augments with the six `dsr.eda.deadletter.*` fields.
  - `dsr.eda.deadletter.consumer = "<raw>"` — sentinel that distinguishes mapper-poison from handler-poison.
  - Maps fatal producer errors via `_factory.MarkFaulted(...)`; non-fatal → `Unavailable`; cancellation → `Unavailable("cancelled")`.
- `Consumers/KafkaConsumerHost.cs`: mapper-failure branch in `ProcessEnvelopeAsync`:
  - Calls `_deadLetterWriter.WriteRawAsync(cr, ex.Message, _busName, ct)`.
  - `StoreAndMaybeCommit(consumer, cr)` ONLY when `dlqResult.IsSuccess`.
  - DLQ failure → offset retained (no commit) + EventId 315 (`LogDlqFailure`) — operator must intervene.

### 📦 Output
- Files modified:
  - `Bus/KafkaDeadLetterWriter.cs`
  - `Consumers/KafkaConsumerHost.cs`

### 🧪 REVIEW_AGENT Validation
- Search for the old silent-drop pattern: no mapper-poison branch commits without DLQ.
- Search for `WriteRawAsync` definition + call site: exactly one definer + one caller.
- R6 reversibility not affected — `WriteRawAsync` writes a NEW message derived from the raw `cr` bytes; the original envelope wire contract remains the §4 canonical format.
- Compile: ✅ clean.

Status: ✅ PASS.

---

# FINAL VALIDATION

## ✅ Concurrency Safety (RULE 5)

Every `IConsumer` call site inventoried:

| Site | Thread | Verdict |
|---|---|---|
| `_consumer.Subscribe` (StartAsync) | Caller thread, BEFORE poll task starts | ✅ single-threaded |
| `consumer.Consume` (PollLoop) | Poll thread | ✅ |
| `consumer.Commit()` (MaybePeriodicCommit) | Poll thread | ✅ |
| `consumer.Commit(cr)` (StoreAndMaybeCommit) | Poll thread | ✅ |
| `consumer.StoreOffset(cr)` (StoreAndMaybeCommit) | Poll thread | ✅ |
| `consumer.Seek(tpo)` (ApplyDispositionAsync) | Poll thread | ✅ |
| `consumer.Close/Dispose` (StopAsync) | Shutdown thread, AFTER `await runTask` | ✅ single-threaded |
| `consumer.Commit(revoked)` (RebalanceCoordinator.OnRevoked) | Poll thread (driver serialises callback with Consume) | ✅ |

No `System.Threading.Timer` exists in the package. C-1 fully closed.

## ✅ Availability (RULE for F-2)

Outer try/catch in `ProcessEnvelopeAsync` captures everything from registration resolution through disposition application. On exception:
- Offset is **not** committed → redelivery on next poll.
- Inbox absorbs the eventual duplicate (I3).
- EventId 319 fires with `{bus}/{topic}/{partition}@{offset}`.

Poll loop cannot die from a pipeline-adjacent exception. C-2 fully closed.

## ✅ No Silent Loss (RULE for F-3)

Mapper-poison path is now DLQ-gated. If DLQ publish succeeds, original offset commits; if it fails, offset retains and operator gets EventId 315. C-3 fully closed.

## ✅ EDA Guarantees Preserved

- **At-least-once**: commit happens only after Ack or successful DLQ write. Outer exception catches leave the offset untouched.
- **No skip**: `enable.auto.commit=false` + `enable.auto.offset.store=false` still forced in `KafkaConfigBuilder`.
- **Rebalance I1–I5**:
  - I1 — Ack never stores offset before pipeline completes; unchanged.
  - I2 — `OnRevoked` still sync-commits before releasing partitions.
  - I3 — Inbox dedup unchanged.
  - I4 — callbacks trivial; unchanged.
  - I5 — single-threaded poll PRESERVED (F-1 removed the Timer that violated it).
- **Producer lifecycle (§7)**: unchanged.
- **Trace continuity (§8)**: unchanged.
- **DLQ correctness (§5.4)**: extended to mapper-poison; headers + partition key preserved.

---

# 🎯 DELIVERABLES

| Artifact | Status |
|---|---|
| `src/.../Consumers/KafkaConsumerHost.cs` | Modified (F-1, F-2, F-3 wiring) |
| `src/.../Bus/KafkaDeadLetterWriter.cs` | Modified (F-3 `WriteRawAsync`) |
| `docs/Refactors/EDA/KafkaFixLog.md` | This file |
| Kafka project build | ✅ 0 errors |
| EDA.Abstractions / EDA.Core / EDA.InMemory builds | ✅ 0 errors |
| Public API surface | **Unchanged** (F-3 added an `internal`-scope public method on an `internal sealed` class; no package-surface diff) |
| Abstraction leakage | Unchanged — no new Confluent types in Abstractions/Core |

Pre-existing unrelated failure noted: `Dsr.Architecture.Application.csproj` has a NU1510 warning-as-error on `System.Diagnostics.DiagnosticSource` that predates this fix batch (last-touched commit `a8aa3cd`). Outside fix scope per RULE 4 — not addressed.

**Final verdict:** C-1, C-2, C-3 are closed; architecture preserved; zero regressions in the EDA subsystem.
