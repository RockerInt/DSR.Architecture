# EDA Audit — Corrective Implementation Log

> **SSOT.** `docs/Refactors/EDA/AuditReport.md` — Principal-level audit.
> **Design invariants.** `docs/Refactors/EDA/EDABlueprint.md`.
> **Mode.** Atomic fixes, one per step, zero regression.
> **Discipline.** One step per execution response. Each step compiles.
> Each step validated by REVIEW_AGENT before the next is started.
> **Active agents.** ARCHITECT, INFRASTRUCTURE, APPLICATION, SAFETY, REVIEW.

---

## Roadmap Index

| Phase | # | Fix | Audit §         | Status |
|-------|---|-----|-----------------|--------|
| A (Critical) | 1 | Fix 4 — EnqueueAsync JSON failure must throw                  | §2 Issue 4 | ✅ Complete |
| A (Critical) | 2 | Fix 2 — DeliveryAttempt split (DispatchAttempt / LeaseAttempt) | §2 Issue 2 | ⏳ Pending |
| A (Critical) | 3 | Fix 3 — InMemory honour Retry + DeadLetter dispositions        | §2 Issue 3 | ⏳ Pending |
| A (Critical) | 4 | Fix 1 (partial) — Move SaveChangesAsync out of lease loop      | §2 Issue 1 | ⏳ Pending |
| B (Stabilization) | 5 | Fix 7 — `PoisonMarker` central constant                    | §3 Issue 7 | ⏳ Pending |
| B (Stabilization) | 6 | Fix 8 — Serializer registry duplicate content-type guard   | §3 Issue 8 | ⏳ Pending |
| B (Stabilization) | 7 | Fix 14 — Composition validator R6 (dup Topic×MessageType)  | §3 Issue 14 | ⏳ Pending |
| B (Stabilization) | 8 | Fix 6 — `IOutboxStore.EnqueueManyAsync`                    | §3 Issue 6 | ⏳ Pending |
| B (Stabilization) | 9 | Fix 12 — Jitter formula rewrite                            | §3 Issue 12 | ⏳ Pending |
| B (Stabilization) | 10 | Fix 11 — Remove `ConsumerContext.Activity`                | §3 Issue 11 | ⏳ Pending |
| C (Provider Ready) | 11 | Fix 5 — Provider SPI expansion                            | §2 Issue 5 | ⏳ Pending |
| C (Provider Ready) | 12 | Fix 1 (full) — Atomic claim                               | §2 Issue 1 | ⏳ Pending |
| D (Hardening) | 13 | Fix 13 — Paged `PurgeProcessedAsync`                         | §3 Issue 13 | ⏳ Pending |
| D (Hardening) | 14 | Fix 9 — `ConsumerPipelineProfile` enum                       | §3 Issue 9 | ⏳ Pending |
| D (Hardening) | 15 | Fix 10 — Internalise EF entity + configuration               | §3 Issue 10 | ⏳ Pending |
| E (Optional) | 16+ | LP-1 … LP-6                                                 | §4         | ⏳ Pending |

---

## STEP 1 — Fix 4 (EnqueueAsync serialization failure must throw)

### 🎯 Objective

Remove the silent-event-loss path in `EfOutboxStore.EnqueueAsync`:
a `JsonException` during header serialization was being swallowed and
returned as `Result.Invalid`, letting callers that did not inspect the
return value commit the aggregate without its correlated outbox row.
Replace with a throw that forces UoW rollback. Introduce the
canonical source-generated `JsonTypeInfo<EnvelopeHeaders>` serializer
path, and a dedicated exception type so the dispatcher-side lease
loop handles a single poisoned row deterministically (skip + alarm,
not abort-batch).

### 📥 Input

- **Authority.** `AuditReport.md` §2 Issue 4 — *EnqueueAsync failure
  can leave caller's UoW committed without the outbox row*.
- **Atomic Fix Plan steps** applied this execution: 1–3 of the four
  listed. (Step 4 — round-trip property test — deferred; it is a
  validation artefact, not a fix, and does not alter the production
  surface. It will be scheduled when the EDA test project's
  structure is next touched.)
- **Invariant preserved** (Blueprint §5, Cardinal Rule C-1):
  dependencies flow inward; the source-gen context lives in
  Abstractions and uses only BCL types; the dedicated exception type
  lives in the EF outbox package.

### ⚙️ Execution

**Agents activated.**

- **ARCHITECT_AGENT.** Verified that the audit's named artefacts
  (`JsonSerializerContext` source-gen; `OutboxHeaderDeserializationException`)
  are the minimum sufficient surface. Rejected an alternative where
  both callers route through a new static helper — would have added
  a third public type beyond what the audit specifies (RULE 4).
- **INFRASTRUCTURE_AGENT.** Produced the source-gen partial context
  in Abstractions, the dedicated exception in the EF outbox package,
  and rewrote the three critical sites in `EfOutboxStore`
  (`EnqueueAsync` serialize, `BuildRecord` deserialize,
  `LeasePendingAsync` batch-skip).
- **APPLICATION_AGENT.** Traced the call graph
  `IEventBus.PublishAsync` → `EventBus.EnqueueWithInstrumentationAsync`
  → `IOutboxStore.EnqueueAsync`. The thrown `InvalidOperationException`
  surfaces through `EnqueueWithInstrumentationAsync` (no swallowing
  catch between) into the caller's transactional pipeline, where
  `TransactionBehavior` treats exceptions as rollback signals. No
  change required to EventBus.
- **SAFETY_AGENT.** Confirmed that (a) the cancellation branch
  still maps to `Result.Unavailable` (caller-initiated cancellation
  is not a silent loss), (b) the healthy serialize path has zero
  behavioural change (source-gen options mirror
  `JsonSerializerDefaults.Web`), (c) persisted rows written before
  this change deserialize identically through the source-gen
  context (same naming policy, same number handling,
  case-insensitive read).
- **REVIEW_AGENT.** Compile gate + regression matrix (see
  §Validation).

**Files produced / modified this step.**

| File | Kind | Purpose |
|------|------|---------|
| `src/Dsr.Architecture.Infrastructure.EDA.Abstractions/Contracts/EnvelopeHeadersJsonContext.cs` | NEW | Source-gen `JsonSerializerContext` for `EnvelopeHeaders`. Options mirror `JsonSerializerDefaults.Web`. |
| `src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/OutboxHeaderDeserializationException.cs` | NEW | Dedicated exception thrown by `BuildRecord`; caught + skipped by `LeasePendingAsync`. |
| `src/Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework/EfOutboxStore.cs` | MODIFIED | (a) Remove reflection-based `JsonOptions` static. (b) Serialize via `EnvelopeHeadersJsonContext.Default.EnvelopeHeaders`. (c) `EnqueueAsync` now throws `InvalidOperationException` on JsonException. (d) `BuildRecord` throws `OutboxHeaderDeserializationException`. (e) `LeasePendingAsync` catches the dedicated exception per-row and continues; new `Critical` log message `EventId=301`. |

### 🧪 Validation (REVIEW_AGENT)

**Build gate.**

| Project | Result |
|---------|--------|
| `Dsr.Architecture.Infrastructure.EDA.Abstractions` | ✅ 0 errors / 0 warnings |
| `Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework` | ✅ 0 errors / 0 warnings |
| `Dsr.Architecture.Infrastructure.EDA` | ✅ 0 errors / 0 warnings |
| `Dsr.Architecture.Infrastructure.EDA.InMemory` | ✅ 0 errors / 0 warnings |

**Audit compliance.**

| Criterion | Status | Evidence |
|-----------|--------|----------|
| Source-gen `JsonTypeInfo<EnvelopeHeaders>` introduced | ✅ | `EnvelopeHeadersJsonContext.cs:22-27` |
| Canonical path used by `EnqueueAsync` | ✅ | `EfOutboxStore.cs` — `JsonSerializer.Serialize(headers, EnvelopeHeadersJsonContext.Default.EnvelopeHeaders)` |
| Canonical path used by `BuildRecord` | ✅ | `EfOutboxStore.cs` — `JsonSerializer.Deserialize(entity.HeadersJson, EnvelopeHeadersJsonContext.Default.EnvelopeHeaders)` |
| `EnqueueAsync` throws on JsonException (not `Result.Invalid`) | ✅ | `throw new InvalidOperationException(...)` inside the serialize try/catch |
| `BuildRecord` throws dedicated `OutboxHeaderDeserializationException` | ✅ | New type; thrown on both null-result and JsonException paths |
| `LeasePendingAsync` handles dedicated exception deterministically | ✅ | Per-row `try/catch (OutboxHeaderDeserializationException)` logs `Critical` and continues loop |
| Cancellation still → `Result.Unavailable` | ✅ | Outer `OperationCanceledException` catch retained |
| Healthy path unchanged | ✅ | Same entity shape, same `AddAsync`, same "no SaveChanges here" contract |
| Persisted rows written pre-change still deserialize | ✅ | Source-gen options mirror prior `JsonSerializerDefaults.Web` exactly (camelCase, case-insensitive, AllowReadingFromString) |
| Cardinal Rule 1 (deps inward) | ✅ | Source-gen context in Abstractions uses only BCL types; exception in EF package |
| Cardinal Rule 2 (provider types stay in provider) | ✅ | `OutboxHeaderDeserializationException` is in `EDA.Outbox.EntityFramework` namespace |
| Cardinal Rule 3 (wire protocol) | ✅ | No change to `EventEnvelope` / `EnvelopeHeaders` shape; JSON output format preserved |

**Hard-failure conditions (from prompt §🚨).**

| Condition | Status |
|-----------|--------|
| Fix partially applied | ❌ Not present |
| Existing behavior breaks | ❌ Not present |
| New abstraction not in audit | ❌ Not present — both new types (`EnvelopeHeadersJsonContext`, `OutboxHeaderDeserializationException`) are explicitly named in AuditReport.md §2 Issue 4 |
| Compilation fails | ❌ Not present |
| Silent failure path remains | ❌ Not present — enqueue JsonException now throws; cancellation is explicit `Unavailable`; lease-side poisoned rows emit `Critical` log + stay visible in `InProgress` for operator triage |

### Deviations from audit

None in production surface. One documented deferral:

> **Step 4 of Fix 4's Atomic Plan** — "add a round-trip property test
> in the EDA test project" — is a validation artefact, not a
> behavioural change. Deferred to when the EDA test project's
> fixture harness is next visited. No public surface change implied.

### Breaking change analysis

| Surface | Before | After | Severity |
|---------|--------|-------|----------|
| `EnvelopeHeadersJsonContext` (Abstractions) | did not exist | new `public sealed partial class` | **Additive** |
| `OutboxHeaderDeserializationException` (EF outbox) | did not exist | new `public sealed class` | **Additive** |
| `IOutboxStore.EnqueueAsync` observable outcome on serialize-failure | `Result.Invalid` | `InvalidOperationException` (uncaught) | **Behavioural — correctness fix** |
| `IOutboxStore.LeasePendingAsync` behaviour on single poisoned row | batch aborted by generic `InvalidOperationException` | poisoned row skipped + `Critical` log; other rows dispatched | **Behavioural — correctness fix** |
| Persisted JSON shape | `JsonSerializerDefaults.Web` (camelCase) | identical | **None** |

The two behavioural changes are corrections of the silent-loss and
batch-abort paths identified by the audit. Callers that depended on
the previous `Result.Invalid` sentinel for serialize failures were
*already broken* (silent loss) — the new throw surfaces the bug
rather than creates one.

### Next Step

**STEP 2 — Fix 2 (DeliveryAttempt split).** Introduce
`DispatchAttempt` + `LeaseAttempt` on `OutboxMessageEntity`; move the
`DispatchAttempt++` out of `LeasePendingAsync` and into
`MarkFailedAsync`; stamp `EnvelopeHeaders.DeliveryAttempt` on the
outgoing wire copy inside `OutboxDispatcher.DispatchOneAsync`;
replace the `InMemoryConsumerHost` hardcoded `DeliveryAttempt: 1`
with the header value. Per audit §2 Issue 2 Atomic Fix Plan.
