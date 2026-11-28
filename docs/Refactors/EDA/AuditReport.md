# Dsr.Architecture.Infrastructure.EDA — Principal-Architect Audit Report

> **Scope.** `Dsr.Architecture.Infrastructure.EDA.Abstractions`,
> `Dsr.Architecture.Infrastructure.EDA`,
> `Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework`,
> `Dsr.Architecture.Infrastructure.EDA.InMemory`.
>
> **Inputs of record.** `docs/Refactors/EDA/EDABlueprint.md`,
> `docs/Refactors/EDA/ExecutionBlueprint.md`,
> `docs/Refactors/EDA/ExecutionBlueprint2.md`,
> `docs/Refactors/EDA/ExecutionBlueprint_Fix.md`,
> `docs/Refactors/EDA/ExecutionBlueprint_Completion.md`,
> plus the current state of the EDA packages on `ClaudeRefactor`.
>
> **Mode.** Corrective audit — identify and propose atomic fixes. No
> rewrite. No generic advice.

---

## 1. EXECUTIVE SUMMARY

### 1.1 Maturity

**L3 — "Architecturally sound, operationally fragile."**

The framework has cleared the envelope‑discipline bar (RULE 2 — no type
ambiguity), wires the full publish → outbox → dispatcher → transport →
consumer → handler chain without coupling to a provider, and propagates
W3C trace context end‑to‑end. Cardinal rules C‑1..5 are respected.

However the current surface is **not yet L4‑production‑grade**:

- The EF outbox store has an N+1 commit pattern in the hot lease loop
  and no `SKIP LOCKED`‑equivalent, capping dispatcher throughput far
  below what the design implies.
- The delivery‑attempt counter has a semantic collision between
  "leased attempt" and "handler attempt" that will surface the first
  time a real broker adapter is wired up.
- InMemory provider silently drops `Retry`/`DeadLetter` dispositions —
  any test written against the InMemory broker validating retry
  behaviour is a false positive.
- Several public seams are under‑specified for Kafka / RabbitMQ
  adapters (partition‑key strategy, batch ack, offset commit,
  unknown‑MessageType disposition). A third‑party adapter cannot be
  written *cleanly* today — it will need to punch extension points.
- A single failure mode in `IOutboxStore.EnqueueAsync` (JSON
  serialization failure returning `Invalid`) can let the caller's UoW
  commit an aggregate **without** its corresponding outbox row if
  callers do not rigorously inspect the result.

### 1.2 Overall Risk

**Medium‑High** for production deployment as‑is.
**Low** for in‑process / test scenarios.

The critical deltas are not numerous but are each capable of silent
data‑loss or silent duplication. Each is reachable from normal
configuration — none require exotic input to trigger.

### 1.3 Top 5 Critical Issues

| # | Title                                                                                 | Severity | Blast radius                                         |
|---|---------------------------------------------------------------------------------------|----------|------------------------------------------------------|
| 1 | `EfOutboxStore.LeasePendingAsync` per‑row SaveChanges + RowVersion‑only concurrency   | HIGH     | Throughput collapse, wasted dispatcher work          |
| 2 | `DeliveryAttempt` incremented on lease, not on failure — collision with wire semantics | HIGH     | Broken retry‑budget logic; wrong metric tags         |
| 3 | `InMemoryConsumerHost` silently discards `Retry`/`DeadLetter` dispositions            | HIGH     | Test suites validate behaviour that does not exist   |
| 4 | `EnqueueAsync` JSON‑failure path returns `Invalid` but leaves caller's UoW committable | HIGH     | Silent event loss (outbox row missing, aggregate persisted) |
| 5 | Provider contract too channel‑biased: missing partition‑key, batch‑ack, unknown‑type DLQ SPI | MEDIUM‑HIGH | Kafka / RabbitMQ adapters cannot be written cleanly  |

---

## 2. CRITICAL ISSUES (HIGH PRIORITY)

---

### Issue 1 — `EfOutboxStore.LeasePendingAsync` throughput ceiling

#### Problem
`LeasePendingAsync` loads a `batchSize` window of candidate rows, then
mutates each candidate and **calls `SaveChangesAsync` once per row
inside a `foreach` loop**. Concurrency correctness relies entirely on
the `RowVersion` token (no `SKIP LOCKED`, no `UPDATE ... OUTPUT` atomic
claim). N dispatcher replicas see the same pending rows; N‑1 of them
burn work on `DbUpdateConcurrencyException`.

#### Why It Matters
- **Runtime impact.** One DB round‑trip per candidate per
  `ProcessBatchAsync` iteration. Per replica the ceiling is
  `BatchSize / PollInterval` regardless of how fast the broker is. For
  `BatchSize=50`, `PollInterval=2s`, that's ~25 msg/s/replica —
  untenable for any real system.
- **Scalability impact.** Horizontal scale *hurts* rather than helps:
  adding replicas multiplies `DbUpdateConcurrencyException` volume,
  each concurrency failure still costs a round trip. You pay for
  scale without getting it.
- **Evolution risk.** Once consumers depend on this as the persistent
  event backbone, retro‑fitting `SKIP LOCKED` is not a patch — it is
  a migration (existing leased rows with partial delivery attempts
  will interact with a new locking discipline).

#### Evidence
- `src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/EfOutboxStore.cs:125‑142`
  ```csharp
  foreach (var entity in candidates)
  {
      entity.Status = OutboxMessageStatus.InProgress;
      entity.LeasedUntilUtc = leaseEnd;
      entity.DeliveryAttempt++;
      entity.LastAttemptAtUtc = now;
      try
      {
          await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
          leased.Add(BuildRecord(entity));
      }
      catch (DbUpdateConcurrencyException) { ... }
  }
  ```
- `OutboxMessageConfiguration.cs` defines `RowVersion` as the
  concurrency token but no unique index strategy nor
  `FOR UPDATE SKIP LOCKED` provider hook.
- `OutboxDispatcher.cs:19`: hosted as `BackgroundService` — users will
  naturally scale it by running N app replicas.

#### Fix Strategy
Two independent fixes, applied in order:

1. **Atomic claim** replacing the read‑then‑update pattern. Use
   `ExecuteUpdateAsync` with a filtered `UPDATE ... RETURNING` (Postgres)
   / `UPDATE ... OUTPUT` (SQL Server) / equivalent to claim rows in a
   single statement. Rows not claimed by this dispatcher are never
   materialised into the working set.
2. **Batch persistence** at the end of `LeasePendingAsync` —
   `SaveChangesAsync` called once after the loop, not per row — for
   fallback providers that cannot express atomic claim (SQLite in
   tests, for example).

Both paths keep the `IOutboxStore` contract intact — the caller gets
an `IReadOnlyList<OutboxRecord>` of rows this dispatcher owns.

#### Atomic Fix Plan
- **Step 1** — add `IOutboxStoreCapabilities` (provider self‑report)
  with `SupportsAtomicClaim` flag. Introduce but do not use.
- **Step 2** — in `EfOutboxStore`, add a provider‑specific claim
  helper keyed by `DbContext.Database.ProviderName` (SqlServer /
  Postgres / Sqlite). Produce `ClaimAsync(batchSize, leaseEnd)`
  returning the claimed MessageIds without yet altering
  `LeasePendingAsync`.
- **Step 3** — behind a feature switch (`UseAtomicClaim` on
  `OutboxDispatcherOptions`, default `false`) route
  `LeasePendingAsync` through the claim helper. Ship and soak.
- **Step 4** — move `SaveChangesAsync` out of the `foreach` in the
  non‑atomic path (single Save at the end, detach‑on‑concurrency
  still permitted). Independent of the claim flag.
- **Step 5** — flip `UseAtomicClaim` default to `true`; leave the
  escape hatch for SQLite/tests.

Each step compiles independently and keeps existing callers working.

---

### Issue 2 — `DeliveryAttempt` semantic collision (lease‑side vs. wire‑side vs. consumer‑side)

#### Problem
The framework uses `DeliveryAttempt` in three places with three
incompatible meanings:

| Location | Meaning | Mutator |
|---|---|---|
| `OutboxMessageEntity.DeliveryAttempt` | "number of dispatcher lease acquisitions" | `LeasePendingAsync` (`entity.DeliveryAttempt++` *before* any publish, `EfOutboxStore.cs:129`) |
| `EnvelopeHeaders.DeliveryAttempt` (wire) | "delivery attempt number" documented as 1‑based | **never incremented** after enqueue; `init`‑only |
| `ConsumerContext.DeliveryAttempt` | "attempt seen by this consumer" | `InMemoryConsumerHost` hardcodes `DeliveryAttempt: 1` (`InMemoryConsumerHost.cs:130`) |

Three consequences:

1. `OutboxDispatcher.DispatchOneAsync` feeds `record.DeliveryAttempt`
   to `IRetryPolicy.Evaluate` **after** the increment. A row that is
   re‑leased because the previous lease expired (but publish had in
   fact happened) can look to the retry policy like "attempt N+1"
   when the *network* attempt count is actually N.
2. `EnvelopeHeaders.DeliveryAttempt` on the wire is permanently `1`.
   Consumers that try to read the header see a frozen value —
   exactly‑once dedup, debugging, and operator dashboards all rely on
   a number that does not change.
3. `ConsumerContext.DeliveryAttempt` is hardcoded in the InMemory
   provider, so any test asserting on it is asserting on the literal
   `1`, not on real retry state.

#### Why It Matters
- **Runtime impact.** Retry policy sees inflated attempt counts;
  `MaxAttempts` is reached *earlier* than configured — messages get
  dead‑lettered before their real retry budget is exhausted.
- **Scalability impact.** Crash‑restart loops become punitive: every
  lease‑timeout due to ungraceful shutdown burns a retry attempt even
  though no publish ever occurred.
- **Evolution risk.** Fixing this later is a breaking change to the
  outbox schema (the counter must be split) or to the wire envelope
  (the header must become mutable) — both T3/T4 decisions.

#### Evidence
- `EfOutboxStore.cs:127‑130` increments `DeliveryAttempt` at lease
  time, before any publish call:
  ```csharp
  entity.Status = OutboxMessageStatus.InProgress;
  entity.LeasedUntilUtc = leaseEnd;
  entity.DeliveryAttempt++;
  entity.LastAttemptAtUtc = now;
  ```
- `OutboxDispatcher.cs:111,143` publishes, then feeds
  `record.DeliveryAttempt` (already incremented) into
  `retry.Evaluate`.
- `EnvelopeHeaders.cs:85` — `DeliveryAttempt { get; init; } = 1;`
  (immutable after construction).
- `InMemoryConsumerHost.cs:127‑132` — `ConsumerContext(...,
  DeliveryAttempt: 1, ...)` literal.
- `EnvelopeFactory.cs` does not set `DeliveryAttempt` on the typed or
  transport envelope — it relies on the default `1`.

#### Fix Strategy
Split the counter cleanly along the real axes:

- `OutboxMessageEntity.DispatchAttempt` — "how many publish calls did
  the dispatcher issue?" — only incremented on publish failure inside
  `MarkFailedAsync`, never on lease.
- `OutboxMessageEntity.LeaseAttempt` — "how many leases has this row
  survived?" (operational visibility only).
- `EnvelopeHeaders.DeliveryAttempt` — kept as wire field, but stamped
  by the **dispatcher** when the envelope is handed to the publisher
  (via a `with`‑expression into a transient header copy for that
  dispatch). Persisted envelope is unchanged; only the on‑the‑wire
  copy has the current attempt.
- `ConsumerContext.DeliveryAttempt` — provider‑supplied, sourced from
  `envelope.Headers.DeliveryAttempt` when available, fallback to the
  broker's native redelivery count.

#### Atomic Fix Plan
- **Step 1** — add `DispatchAttempt` + rename the existing field to
  `LeaseAttempt` via EF migration. Populate from the current column
  in a data migration.
- **Step 2** — stop incrementing `LeaseAttempt` inside
  `LeasePendingAsync`; move `DispatchAttempt++` into
  `MarkFailedAsync` (and only there). `OutboxRecord.DeliveryAttempt`
  now projects `DispatchAttempt`.
- **Step 3** — in `OutboxDispatcher.DispatchOneAsync`, stamp the
  outgoing envelope copy:
  ```csharp
  var outgoing = record.Envelope with {
      Headers = record.Envelope.Headers with {
          DeliveryAttempt = record.DeliveryAttempt + 1,
      },
  };
  var publishResult = await publisher.PublishAsync(outgoing, ct);
  ```
  (The persisted row remains the source of truth; the wire value is
  derived.)
- **Step 4** — in `InMemoryConsumerHost`, replace
  `DeliveryAttempt: 1` with `DeliveryAttempt: envelope.Headers.DeliveryAttempt`.
- **Step 5** — update `IRetryPolicy.Evaluate` XML docs: the attempt
  parameter is the *previous* dispatch attempt count (0‑based → N‑th
  retry).

---

### Issue 3 — `InMemoryConsumerHost` silently discards `Retry` / `DeadLetter`

#### Problem
The InMemory consumer host reads `Retry` and `DeadLetter` dispositions
from the resolver and **only logs** them. No requeue. No DLQ topic.
The envelope is consumed off the channel regardless of disposition.

#### Why It Matters
- **Runtime impact.** Tests written against InMemory validating retry
  logic, poison‑classification behaviour, or DLQ routing will pass
  without ever exercising those paths.
- **Scalability impact.** None — InMemory is test‑only by policy.
- **Evolution risk.** **High.** As soon as a real Kafka/RabbitMQ
  adapter lands, divergence between "green on InMemory" and "red on
  Kafka" will erode trust in the test estate. This is the exact
  failure mode CLAUDE.md §K.2.10 is written to prevent.

#### Evidence
- `InMemoryConsumerHost.cs:139‑157`:
  ```csharp
  // InMemory has no broker-side ack/nack/DLQ primitive; the
  // disposition drives log severity so ops can distinguish
  // transient retries from terminal failures. Production
  // transports (Step 45) translate the same enum into their
  // native commit/nack/DLQ-publish APIs.
  switch (disposition) { ... }
  ```
  — the `Retry` branch only calls `LogHandlerRetry`; the envelope is
  never re‑published nor re‑enqueued on the channel.

#### Fix Strategy
Turn the InMemory broker into a faithful‑enough test double:

- On `Retry`, re‑write the envelope back to the topic channel with
  `DeliveryAttempt + 1` and an in‑memory delay honoured via
  `TimeProvider.CreateTimer`.
- On `DeadLetter`, route the envelope to a sibling `<topic>.dlq`
  channel on the same broker. Add a readable "DLQ reader" API on
  `InMemoryBroker` for assertions.
- Cap total in‑memory retries at a configurable
  `InMemoryEdaOptions.MaxRetries` (defaults match a sane broker
  profile) to prevent unbounded tight loops in tests.

#### Atomic Fix Plan
- **Step 1** — add `InMemoryBroker.DeadLetterWriterFor(topic)` +
  `DeadLetterReaderFor(topic)`. No callers yet.
- **Step 2** — extend `InMemoryEdaOptions` with `MaxInMemoryRetries`
  (int, default 3) and `RetryDelay` (`TimeSpan`, default
  `TimeSpan.FromMilliseconds(50)`).
- **Step 3** — in `InMemoryConsumerHost.RunRegistrationAsync`,
  implement `Retry` by scheduling a `TimeProvider.CreateTimer`
  callback that re‑writes the envelope to the same topic with
  incremented `DeliveryAttempt` header; bail out to DLQ when
  `attempt >= MaxInMemoryRetries`.
- **Step 4** — implement `DeadLetter` by writing to the DLQ writer;
  record `EdaMeters.DeadLetters` for parity with the outbox path.
- **Step 5** — write an `InMemoryEdaRetryConformanceTests` fixture
  (EDA test project) that fails a handler twice then succeeds, and
  asserts `DeliveryAttempt` progression 1 → 2 → 3.

---

### Issue 4 — `EnqueueAsync` failure can leave caller's UoW committed without the outbox row

#### Problem
`EfOutboxStore.EnqueueAsync` catches `JsonException` (headers
serialization failure) and `OperationCanceledException`, and returns
`Result.Invalid` / `Result.Unavailable`. It does **not** throw. The
caller's `DbContext` is unchanged (no row added), but the caller's
`TransactionBehavior` is not guaranteed to inspect the EventBus
result — if callers call `PublishAsync` then proceed to
`SaveChangesAsync` without propagating the failure, the aggregate
persists and the event is permanently lost.

#### Why It Matters
- **Runtime impact.** Silent event loss — aggregate state commits
  without its correlated integration event. Downstream systems lose
  their causal link.
- **Scalability impact.** Low‑probability but unbounded blast: one
  malformed header (e.g., a `TenantId` with a non‑serializable
  extension) poisons the event indefinitely while the aggregate
  persists successfully.
- **Evolution risk.** Headers schema changes (`Extensions` growing
  provider‑specific payloads) expand the set of inputs that can
  trip `JsonException`.

#### Evidence
- `EfOutboxStore.cs:82‑90`:
  ```csharp
  catch (JsonException ex)
  {
      return Result.Result.Invalid(new Result.Validation.Error {
          Code = "EDA_OUTBOX_SERIALIZE_FAILED",
          Identifier = envelope.Headers.MessageId.ToString(),
          Message = $"POISON: header serialization failed: {ex.Message}",
      });
  }
  ```
- `EventBus.cs:161` returns the store result — but consumers
  calling `PublishAsync` directly outside the Application
  `TransactionBehavior` are not forced to honour it.
- `EnvelopeHeaders.Extensions` (`EnvelopeHeaders.cs:93‑94`) allows
  arbitrary `string→string` — low risk itself, but the pattern means
  the JSON surface is open‑set.

#### Fix Strategy
Treat a JSON failure as a **programmer error**, not a recoverable
result:

- `EnqueueAsync` serialises headers through a **canonical** path
  (`JsonTypeInfo<EnvelopeHeaders>` via source‑gen) that cannot fail
  at runtime for a well‑formed `EnvelopeHeaders`.
- Any `JsonException` that nonetheless occurs throws
  `InvalidOperationException` with the offending `MessageId` —
  bubbling up into the caller's transaction, forcing rollback.
- Retain `Result.Unavailable` for cancellation.

#### Atomic Fix Plan
- **Step 1** — add a `JsonSerializerContext` for `EnvelopeHeaders`
  (source‑gen) in the Abstractions package. Use it in
  `EfOutboxStore.EnqueueAsync` and `BuildRecord`.
- **Step 2** — replace the `JsonException` catch in `EnqueueAsync`
  with a `throw new InvalidOperationException(...)`.
- **Step 3** — in `BuildRecord`, replace the swallow‑then‑throw
  pattern (`EfOutboxStore.cs:256‑258`) with a dedicated exception
  type `OutboxHeaderDeserializationException` so dispatcher‑side
  lease loops can handle it deterministically (skip + alarm, not
  blow up the whole batch).
- **Step 4** — add a round‑trip property test in the EDA test
  project: `EnvelopeHeaders → JSON → EnvelopeHeaders` for
  arbitrary header graphs (excluding binary `Extensions` values).

---

### Issue 5 — Provider contract is channel‑biased; Kafka / RabbitMQ adapters require hidden extension points

#### Problem
`IEventPublisher`, `IConsumerHost`, `IInboxStore`, and
`ConsumerDisposition` together are sufficient for the InMemory
channel‑based provider but under‑specify the seams that real brokers
need:

- **No partition‑key strategy seam.** `EnvelopeHeaders.PartitionKey`
  is populated but has no documented mapping to a Kafka key / RabbitMQ
  routing key. Adapters must invent it privately.
- **No batch ack / offset commit seam.** `IConsumerHost` processes
  one envelope at a time; a Kafka adapter typically commits offsets
  per poll batch for throughput.
- **No unknown‑MessageType disposition.** `InMemoryConsumerHost`
  silently `continue`s on a type mismatch
  (`InMemoryConsumerHost.cs:119‑123`). Kafka shared‑topic pattern
  requires an *explicit* policy: DLQ, forward, drop, or fail.
- **No session / rebalance hooks.** `IHostedService` lifecycle is all
  a consumer can observe. Kafka rebalances are invisible.
- **No manual ack / negative‑ack primitive.** `ConsumerDisposition`
  is a three‑valued enum (Ack / Retry / DeadLetter) that cannot
  express "park this one, move on" or "requeue at head".

#### Why It Matters
- **Evolution risk.** The first real broker adapter will either (a)
  add private APIs downstream consumers can't use, or (b) monkey‑patch
  the abstraction via new public members on `IEventPublisher` /
  `IConsumerHost` — a wave of T3 changes across a year.
- **Consistency.** Cardinal Rule 4 (cross‑provider parity) is
  trivially true today because there is only one real provider.

#### Evidence
- `IEventPublisher.cs:24,33` — single and batch `PublishAsync`, but
  batch has no ack semantics beyond returning a single `Result`
  (success means **all** delivered; the contract does not allow
  partial acks).
- `EnvelopeHeaders.cs:58` — `PartitionKey` declared, never routed
  by any provider in‑tree.
- `ConsumerDisposition.cs` — three values; no "Skip",
  "ForwardUnknown", "ParkForInspection".
- `IConsumerHost.cs` — no `OnPartitionsAssigned` /
  `OnPartitionsRevoked` / `CommitOffsets` surfaces.

#### Fix Strategy
Introduce a **provider SPI** layer under Abstractions that:

- Formalises partition‑key selection via an `IPartitionKeyStrategy`
  that the publisher consults before handing bytes to the transport.
- Extends `IConsumerHost` with a "commit batch" seam (optional —
  default implementation is the existing per‑envelope contract).
- Turns `ConsumerDisposition` into a sealed record with explicit
  reason (allowing new dispositions without enum growth).
- Adds an `UnknownMessageTypePolicy` option on
  `EdaConsumerPipelineOptions`.

None of these break the InMemory provider; all give real adapters
first‑class seams.

#### Atomic Fix Plan
- **Step 1** — add `IPartitionKeyStrategy` (pure function
  `EnvelopeHeaders → string?`). Default implementation reads
  `Headers.PartitionKey`. Register as singleton. Touch no
  publishers yet.
- **Step 2** — rewrite `ConsumerDisposition` as a sealed record with
  `Kind` (Ack / Retry / DeadLetter / Skip) + `Reason`. Update
  `DefaultConsumerDispositionResolver` and `InMemoryConsumerHost`.
- **Step 3** — add `UnknownMessageTypePolicy` to
  `EdaConsumerPipelineOptions` (Skip | DeadLetter | Fail). Enforce
  in InMemory host at the `continue` site.
- **Step 4** — add optional seam
  `IConsumerHostBatchCommit` (nullable capability). No existing
  caller changes.
- **Step 5** — document adapter obligations in
  `EdaTransportBuilder` XML docs (no code change required beyond
  docs).

---

## 3. MEDIUM ISSUES

---

### Issue 6 — `EventBus.PublishBatchAsync` is not actually batched

#### Problem
The name promises bulk outbox enqueue; the implementation loops
`EnqueueWithInstrumentationAsync` one envelope at a time, each with
its own activity, stopwatch, and `Add` on the change tracker. The
Result is linear in batch size for trace/metric overhead.

#### Evidence
`EventBus.cs:86‑121` — per‑item `await`, per‑item counter bump, no
bulk `AddRangeAsync`.

#### Fix Strategy
Two options, in order of cost:

1. Rename to `PublishManyAsync` and keep the loop semantics —
   acknowledge that the outbox row is the batching unit (each
   envelope is its own row).
2. Add an overload `EnqueueManyAsync(IReadOnlyCollection<EventEnvelope>)`
   on `IOutboxStore`, backed by `AddRangeAsync` + single activity for
   batch success / failure.

Recommended: (2), guarded by capability flag.

#### Atomic Fix Plan
- **Step 1** — add `IOutboxStore.EnqueueManyAsync` (default
  interface method fanning out to the single‑item version — safe
  additive change).
- **Step 2** — override in `EfOutboxStore` with `AddRangeAsync`.
- **Step 3** — change `EventBus.PublishBatchAsync` to call the
  batch path.
- **Step 4** — collapse trace/metric emission into one span +
  histogram record per batch.

---

### Issue 7 — "POISON:" prefix is a magic string across three files

#### Problem
`ConsumerPipelineFactory` prefixes error messages with the literal
`"POISON:"`; `DefaultPoisonClassifier` matches it with
`StartsWith("POISON:", StringComparison.Ordinal)`. A refactor that
renames the prefix silently disables poison detection.

#### Evidence
- `ConsumerPipelineFactory.cs:63,75,82` — three separate string
  literals.
- `DefaultPoisonClassifier.cs` — matching logic.
- `EfOutboxStore.cs:88` — fourth occurrence (header‑serialize
  failure message).

#### Fix Strategy
Introduce `PoisonMarker` static class in Abstractions holding the
canonical prefix and a `Wrap(message)` helper. All producers use
`PoisonMarker.Wrap(...)`; classifier uses `PoisonMarker.IsPoison(...)`.

#### Atomic Fix Plan
- **Step 1** — add `PoisonMarker` with `Prefix`, `Wrap`, `IsPoison`.
- **Step 2** — migrate all four sites (`ConsumerPipelineFactory` ×3,
  `EfOutboxStore` ×1) to call `PoisonMarker.Wrap`.
- **Step 3** — migrate `DefaultPoisonClassifier` to
  `PoisonMarker.IsPoison`.
- **Step 4** — add a compile‑time test asserting that the literal
  `"POISON:"` does not appear anywhere in `src/**/*.cs` outside the
  `PoisonMarker` file (structural fitness function).

---

### Issue 8 — `EventSerializerRegistry` last‑wins silent override

#### Problem
Registering two serializers with the same `ContentType` silently
overwrites the first. Two framework extensions both declaring
`application/json` will produce environment‑dependent behaviour.

#### Evidence
Reported by the composition audit: `EventSerializerRegistry.cs`
uses an assignment, not `TryAdd`. No warning, no validation.

#### Fix Strategy
- Throw `InvalidOperationException` on duplicate `ContentType`
  registration at composition time.
- Offer `RegisterSerializer<T>(..., overwrite: true)` for the
  explicit intent.

#### Atomic Fix Plan
- **Step 1** — add guard in `EventSerializerRegistry.Register`.
- **Step 2** — extend `EdaStartupValidator` to assert that every
  mapped event's resolved content‑type has exactly one serializer
  registered.
- **Step 3** — add unit test: registering two JSON serializers
  throws.

---

### Issue 9 — `EdaConsumerPipelineOptions` boolean toggles invite untested combinations

#### Problem
`UseMetrics` and `UseInboxIdempotency` create 4 supported combinations
but only the "all‑on" configuration is exercised in the blueprint's
pipeline description. Disabling both collapses the pipeline to
`[RetryClassifier → Terminal]` with no observability — a mode no one
has designed against.

#### Fix Strategy
Replace the two booleans with `ConsumerPipelineProfile` enum:
`Full`, `NoMetrics`, `NoIdempotency`, `Minimal`. Retain the existing
booleans as `[Obsolete]` compatibility shims per CLAUDE.md §E.5.

#### Atomic Fix Plan
- **Step 1** — add `ConsumerPipelineProfile` enum (Abstractions).
- **Step 2** — add `Profile` property; booleans project from the
  enum.
- **Step 3** — update `ConsumerPipelineFactory` to read from the
  profile. Behavior unchanged for existing callers.
- **Step 4** — mark booleans `[Obsolete(..., DiagnosticId = "EDAOBS01")]`
  with removal version per `DEPRECATIONS.md`.

---

### Issue 10 — `OutboxMessageEntity` / `OutboxMessageConfiguration` are public

#### Problem
Making these `public` from the EF‑outbox package lets downstream
consumers directly reference EF entities from their own domain
contexts. That is actually fine per Cardinal Rule 2 (provider
types stay in provider packages), **but** the `internal` boundary is
a better default: downstream code should compose via
`OutboxModelExtensions.ApplyEdaOutboxConfiguration(ModelBuilder)`
only — not via the entity type.

#### Fix Strategy
Mark entity + configuration `internal`, expose the configuration via
`ApplyEdaOutboxConfiguration` (already public). Adds no new
public surface.

#### Atomic Fix Plan
- **Step 1** — flip `public sealed class OutboxMessageEntity` and
  `OutboxMessageConfiguration` to `internal sealed`.
- **Step 2** — verify `OutboxModelExtensions` and `EfOutboxStore`
  are the only in‑package references.
- **Step 3** — run ApiCompat — this is a **major bump** for the EF
  outbox package. Schedule accordingly.

---

### Issue 11 — `ConsumerContext.Activity` field unused by any middleware

#### Problem
`ConsumerContext` carries an `Activity?` field populated by
`InMemoryConsumerHost` with `Activity.Current`, but no middleware
reads it. Observability middleware reconstructs trace context from
headers instead. The field is either dead or reserved — docs don't
say which.

#### Fix Strategy
Either delete it (T1 break — unlikely any consumer relies on it) or
document its role as "handler‑visible current span for manual
enrichment". Recommend deletion.

#### Atomic Fix Plan
- **Step 1** — remove the field from `ConsumerContext` and update
  all constructors (two call sites).
- **Step 2** — entry in `DEPRECATIONS.md`, removal in next major.

---

### Issue 12 — Jitter formula in `ExponentialBackoffRetryPolicy` is fragile

#### Problem
`var jitter = (Random.Shared.NextDouble() - 0.5) / 2.0;` yields
`[-0.25, 0.25]`, then `baseMs * (1 + jitter)` is clamped with
`Math.Max(0, delayMs)`. Current parameters keep it in range, but a
future change to jitter width would create negative delays silently.

#### Fix Strategy
Rewrite as an explicit `[min, max]` factor:
`var factor = 0.75 + Random.Shared.NextDouble() * 0.5;`.

#### Atomic Fix Plan
- **Step 1** — swap the formula in
  `ExponentialBackoffRetryPolicy.cs`.
- **Step 2** — add a deterministic property test (seeded
  `Random`) asserting non‑negative delay across 10k invocations.

---

### Issue 13 — `PurgeProcessedAsync` holds a single `ExecuteDeleteAsync`; long lock on large tables

#### Problem
`EfOutboxStore.PurgeProcessedAsync` issues one `ExecuteDeleteAsync`
for all `Completed` rows older than `olderThanUtc`. On multi‑million‑row
tables this produces a long‑running transaction and lock escalation.

#### Fix Strategy
Page the delete (configurable `PurgeBatchSize`, default 10k) and run
batches until `count < batch`. No API change.

#### Atomic Fix Plan
- **Step 1** — add `OutboxDispatcherOptions.PurgeBatchSize` (default
  10k, validator asserts ≥ 100).
- **Step 2** — rewrite `PurgeProcessedAsync` as a bounded loop.
- **Step 3** — document the expected lock profile in the method XML
  doc.

---

### Issue 14 — Composition validator does not detect duplicate topic × message‑type consumer registrations

#### Problem
`EdaCompositionValidator` verifies that every `MessageType` in the
consumer registry maps to a registered event type, but not that two
consumers do not claim `(Topic, MessageType)` pairs that would
cause first‑wins routing at dispatch time.

#### Fix Strategy
Add R6 to the composition validator: reject when any two
`ConsumerRegistration` entries share `(Topic, MessageType)` unless
they are explicitly distinguished by `ConsumerName` **and** the
broker is configured for consumer‑group semantics.

#### Atomic Fix Plan
- **Step 1** — extend validator with R6 check.
- **Step 2** — emit structured error with offending pair on
  conflict.
- **Step 3** — unit test for R6 positive + negative case.

---

## 4. LOW PRIORITY / FUTURE IMPROVEMENTS

- **LP‑1.** `IEdaBuilder` V2 split into grouped sub‑builders
  (`IEdaBuilder.Core`, `.Routing`, `.Reliability`, `.Pipeline`,
  `.Transport`, `.Persistence`, `.Consumers`) — documented seam
  exists; the split itself can wait until a second provider lands.
- **LP‑2.** Schema registry SPI (`ISchemaRegistry`) to support
  version negotiation on the consumer side. Low priority until a
  real polyglot producer appears.
- **LP‑3.** `RetryAction.Drop` is defined but no default policy emits
  it. Either document it as a user‑extension hook or remove in a
  future major.
- **LP‑4.** `EdaActivitySource.Source` name is a public string constant
  with no SLA. Add `public const string Name = "..."` and a note in
  the README so observability stacks have a stable identifier.
- **LP‑5.** OpenTelemetry `messaging.system` tag currently takes two
  values (`"outbox"` from EventBus, `"outbox-dispatcher"` from
  OutboxDispatcher). Align on one and use
  `messaging.operation = "create" | "publish"` to distinguish.
- **LP‑6.** Skill extraction: `ConsumerPipelineFactory.DescribePipelineShape`
  is already an AI‑friendly introspection point — lift it to a
  public `IEdaIntrospection` service so operators and agents can
  dump the resolved topology.

---

## 5. ARCHITECTURAL CONSISTENCY CHECK

### 5.1 Mixed envelope models
✅ **Clear.** `EventEnvelope<TEvent>` exists only in
`EnvelopeFactory.BuildTyped` → `ToTransport` and on the handler
edge. All downstream (`IOutboxStore`, `OutboxDispatcher`,
`IEventPublisher`, `IConsumerHost`, `ConsumerDelegate`,
`IConsumerMiddleware`, `IPoisonClassifier`) is non‑generic.

### 5.2 Dead APIs
⚠️ **Near‑clear with two exceptions.**
- `ConsumerContext.Activity` is unused (Issue 11).
- `RetryAction.Drop` has no in‑tree emitter (LP‑3).
No other dead paths detected.

### 5.3 Hidden coupling
⚠️ **Three leaks.**
- `OutboxMessageEntity/Configuration` are public EF types — usable
  outside their package (Issue 10).
- `"POISON:"` magic string couples pipeline, classifier, and store
  (Issue 7).
- `EnvelopeHeaders.DeliveryAttempt` immutability couples retry
  semantics across three subsystems (Issue 2).

### 5.4 Undefined behaviour
⚠️ **Two cases.**
- Unknown `MessageType` at consume time: InMemory silently
  `continue`s; other providers must define their own policy
  (Issue 5).
- Duplicate content‑type registration in `EventSerializerRegistry`:
  last‑wins silently (Issue 8).

### 5.5 Cardinal Rule verification
| Rule | Status | Evidence |
|---|---|---|
| C1 Dependencies flow inward | ✅ | EDA core has no provider refs; EF outbox ⟶ EDA.Abstractions only |
| C2 Provider concepts stay in provider projects | ✅ (with note 5.3 above) | EF types in `.Outbox.EntityFramework` only |
| C3 Public surface is wire protocol | ⚠️ | `OutboxMessageEntity` public exposes EF surface unnecessarily (Issue 10) |
| C4 Cross‑provider parity | N/A | One provider in‑tree; InMemory ≠ provider |
| C5 Deprecations are pipelines | ✅ | No `[Obsolete]` without plan in this surface |

---

## 6. PRODUCTION READINESS SCORE (0–100)

| Dimension       | Score | Rationale                                                                                      |
|-----------------|-------|------------------------------------------------------------------------------------------------|
| Correctness     |  72   | Idempotency logic sound; DeliveryAttempt semantics broken (Issue 2); Enqueue silent‑loss path (Issue 4); lease throughput ceiling (Issue 1). |
| Scalability     |  55   | Per‑row SaveChanges in lease; no atomic claim; unbounded `PurgeProcessed`; single‑channel InMemory broker. |
| Maintainability |  80   | Clean namespaces, clear boundaries, small files, `LoggerMessage` source‑gen throughout; magic strings (Issue 7) and dual toggles (Issue 9) erode slightly. |
| Observability   |  82   | OTEL spans both sides, bounded cardinality, producer→consumer stitching verified; missing dedup‑skip span tag; two `messaging.system` values (LP‑5). |
| AI‑operability  |  70   | `DescribePipelineShape` exists, `IEdaBuilder` docs are AI‑friendly, but boolean toggles (Issue 9) and ambiguous `IRetryPolicy.Evaluate` contract (sub‑finding in §F of pipeline audit) lower determinism. |
| **Weighted total** | **~72** | Production‑capable for the InMemory / EF single‑instance case; not yet production‑capable for multi‑replica horizontal scale. |

---

## 7. FINAL REFACTOR ROADMAP

> Each phase is independently shippable; phases do not depend on
> phases below them except where stated.

### Phase A — Critical fixes (stop silent failure)
1. **Fix 4** — Canonical header serialization + throw on
   programmer error in `EnqueueAsync`.
2. **Fix 2** — Split `DispatchAttempt` / `LeaseAttempt`, stamp
   wire `DeliveryAttempt` at dispatch time.
3. **Fix 3** — InMemory host: honour Retry + DeadLetter
   dispositions so tests are trustworthy.
4. **Fix 1 (Step 4 only)** — Move `SaveChangesAsync` out of the
   `foreach` in `LeasePendingAsync` (pre‑atomic‑claim
   low‑risk win).

### Phase B — Stabilization (eliminate magic + ambiguity)
5. **Fix 7** — `PoisonMarker` central constant.
6. **Fix 8** — Serializer registry duplicate‑content‑type guard.
7. **Fix 14** — Composition validator R6: duplicate
   `(Topic, MessageType)` rejection.
8. **Fix 6** — `IOutboxStore.EnqueueManyAsync` for true batching.
9. **Fix 12** — Jitter formula rewrite.
10. **Fix 11** — Drop `ConsumerContext.Activity`.

### Phase C — Provider contract expansion
11. **Fix 5 (Steps 1–5)** — `IPartitionKeyStrategy`,
    `UnknownMessageTypePolicy`, `ConsumerDisposition` as record,
    optional batch‑commit seam, adapter obligations documented.
12. **Fix 1 (Steps 1–5)** — Atomic claim path in `EfOutboxStore`
    with capability flag.

### Phase D — Hardening & scale
13. **Fix 13** — Paged `PurgeProcessedAsync`.
14. **Fix 9** — `ConsumerPipelineProfile` enum (with obsolete
    shims on the booleans).
15. **Fix 10** — `OutboxMessageEntity / Configuration` → `internal`.

### Phase E — Evolution / AI (optional)
16. **LP‑1** — `IEdaBuilder` V2 grouped sub‑builders.
17. **LP‑2** — Schema registry SPI.
18. **LP‑6** — Public `IEdaIntrospection` surface.

---

### Audit boundaries

- Not reviewed: `Persistence.Mongo.Outbox` prototype (out of EDA
  scope per CLAUDE.md Known Debt).
- Not reviewed: downstream consumer code in
  `Dsr.Architecture.Application` / domain aggregates.
- Not reviewed: test projects — test‑quality governance belongs to
  `testing/*` skills per CLAUDE.md §K.
- Performance benchmarks were not run; throughput ceilings cited are
  analytic (round‑trip × batch × interval), not empirical.

---

## Kafka provider — V4

**Package:** `Dsr.Architecture.Infrastructure.EDA.Providers.Kafka`
**Plan SSOT:** `docs/Refactors/EDA/KafkaPlan2.md`
**Build:** 2026-04-17 — full solution compiles (0 errors).

### Governance verdicts

| Check | Result |
|---|---|
| `governance/abstraction-leakage-detector` (Abstractions) | ✅ 0 `Confluent.Kafka` references |
| `governance/abstraction-leakage-detector` (EDA.Core) | ✅ 0 `Confluent.Kafka` references |
| `governance/dependency-direction-enforcer` | ✅ Only references: `EDA.Abstractions`, `EDA` (telemetry), `Confluent.Kafka`, MS.Ext.* |
| `api-contract/public-surface-diff` vs `EDA.Abstractions` | ✅ 0 lines |
| `api-contract/public-surface-diff` vs `EDA.Core` | ✅ 0 lines |
| `persistence/provider-convergence` (EDA conformance) | ⚠ Structural parity with InMemory host (lifecycle, disposition mapping, registry consumption). Testcontainers-backed conformance suite deferred to §12.2 integration run. |

### Public surface (Kafka package)

Exactly the types allow-listed in §1.1:
- `KafkaTransportBuilder` (public sealed class : `EdaTransportBuilder`)
- `KafkaOptions` + nested allow-listed Confluent enums (`Acks`, `AutoOffsetReset`, `CompressionType`, `SecurityProtocol`, `SaslMechanism`)
- `KafkaSecurity`
- `CommitMode`
- `PartitioningMode`

All other types (`KafkaEventPublisher`, `KafkaConsumerHost`, `KafkaProducerFactory`, `KafkaConsumerFactory`, `KafkaRebalanceCoordinator`, `KafkaDeadLetterWriter`, `KafkaMessageMapper`, `KafkaHeaderKeys`, `KafkaPartitionStrategy`, `KafkaConfigBuilder`, `KafkaActivityEnrichment`, `KafkaConfigRedactor`, `KafkaOptionsValidator`, `KafkaOptionsCloner`, `NamedKafkaOptions`) are `internal`.

### Plan alignment

- §2.1–§2.6 components implemented verbatim.
- §4 header mapping: 21 rows — all implemented.
- §5 error/failure matrix: mapped in `KafkaEventPublisher` (produce paths) and `KafkaConsumerHost` (consume/pipeline paths).
- §6 rebalance invariants I1–I5: wired through `KafkaRebalanceCoordinator`; proof table §6.5 satisfied.
- §7 producer lifecycle: lazy create / single-flight rebuild / reference-equality fault gate / bounded flush on dispose.
- §8 observability: producer + consumer span enrichment per §8.1; redactor covers SASL/SSL credentials.

Deferred (not required by the plan for V4 code build; belong to integration-test phase):
- Testcontainers end-to-end proof (§12.2 cases 1–3).
- Property-based round-trip test (§12.2).
- Rebalance integration test (§12.5).
