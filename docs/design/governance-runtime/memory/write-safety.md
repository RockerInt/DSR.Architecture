# Memory Write Safety Preconditions

> **Status:** Normative specification of the constraints that any future
> memory-write capability MUST satisfy. **No writer is authorized in v1.**
> `patterns.json` remains `[]`; the runtime is read-only
> (`lifecycle.md §5`, `orchestration.md §6.2`). This document defines the
> invariants that gate activation of a writer. It introduces no code,
> no tool, no hook, and no automation.
>
> **Authority order is unchanged:**
> Constitution (`CLAUDE.md` §A–§D) > Skills (§J, §K) >
> Runtime (passive) > Memory. Nothing in this document elevates memory
> above any layer above it.

---

## 1. Scope

This document is the safety precondition catalogue for a future
**Writer Phase**. It covers twelve concerns, each of which MUST be
resolved before a writer may be built:

1. Explicit write boundary outside the evaluation pipeline.
2. Temporal consistency of memory across concurrent evaluations.
3. Conflict resolution strategy between memory records, skill output,
   and the constitution.
4. Saturation, capacity, and pruning rules.
5. Snapshot visibility — observable snapshot identity for audit and
   reproducibility (§9).
6. Explicit write intent declaration — pre-image of every mutation
   (§10).
7. Time-based confidence decay — aging model for `confidence` (§11).
8. Write execution isolation — sandboxed, capability-bounded, crash-
   isolated writer (§12).
9. End-to-end correlation — `evaluationId` / `intentId` / `resultHash`
   threaded through evaluation, memory, and telemetry (§13).
10. Explicit write authorization model — signed, bound, role-gated
    tokens separate from intent authorship (§14).
11. Mandatory authorization gate — single, unbypassable verification
    step in the write pipeline (§15).
12. Actor identity and authorization audit — registered principals,
    cryptographic proofs, append-only audit trail (§16).

Every rule below is a **precondition**. A change that introduces a
writer without satisfying all of them is rejected by default. The
writer is T3 under `CLAUDE.md` Section B (public-adjacent, hard to
reverse); none of these invariants may be waived without an
explicit maintainer acknowledgment.

Out of scope for this document: writer UX, persistence format beyond
`schema.json`, memory-driven analytics, or any read-path change.

---

## 2. Explicit Memory Write Boundary (Writer Phase)

The writer lives in a **separate pipeline phase** from evaluation.
Writing is not a skill, not an aggregator, and not a decision input.

### 2.1 Placement

```
[Skills: Phase 1..4]  →  [Passive Runtime Phase]  →  [Final Report]
                                                          │
                                                          ▼
                                                  [Writer Phase]   (future)
                                                          │
                                                          ▼
                                                  [patterns.json]
```

The Writer Phase runs **strictly after** the final report has been
rendered to the maintainer. It has no return path into `Evaluate(C)`.

### 2.2 Invariants (W-series)

| ID  | Invariant                                                                             |
|-----|---------------------------------------------------------------------------------------|
| W1  | **Post-Report.** Writes occur only after `Overall(C)` has been emitted.               |
| W2  | **No Evaluation Feedback.** A write in session `N` cannot influence `Overall(C)` in session `N`. |
| W3  | **Explicit Authorization.** Every write carries `actor`, `reason`, and `timestamp`. Anonymous writes are rejected. |
| W4  | **Transactional.** A write either fully succeeds (schema-valid, append-only) or leaves `patterns.json` byte-identical. |
| W5  | **Idempotent by command.** Replaying the same write command with the same inputs produces byte-identical memory state. |
| W6  | **Bounded by record.** A single writer invocation mutates at most one record.         |
| W7  | **Non-Recursive.** The writer cannot invoke skills, scoring, the decision engine, or another writer. |
| W8  | **Decision-Isolated.** The writer cannot read `Overall(C)`, `FinalScore`, or any decision enum. It sees only the maintainer command and the current file state. |
| W9  | **Handle Separation.** Read and write paths use separate file handles. Readers open `patterns.json` read-only at snapshot time (§3); writers open for append-write only after evaluation completes. |
| W10 | **Human-Initiated.** Writes are triggered only by explicit maintainer action. No skill finding, no telemetry event, and no runtime heuristic may initiate a write. |
| W11 | **Auditability.** Every write appends an entry to a write-log (future: `.claude/memory/.write-log.jsonl`). A write without a log entry is malformed. |
| W12 | **Removable.** Deleting the writer restores pre-writer behavior; `patterns.json` remains readable and the runtime continues to function. |

### 2.3 Forbidden Write-Path Behaviors

The writer MUST NOT:

- Run while any evaluation holds an open memory snapshot (§3).
- Emit a governance decision, even as telemetry.
- Mutate any field not listed as writable in §3.6.
- Collapse multiple records in a single transaction.
- Short-circuit schema validation.
- Suppress telemetry on failure — every rejected write emits
  `memory.write_rejected` with a reason code.

---

## 3. Temporal Consistency Model (Snapshot-Based Evaluation)

Every evaluation operates on a **frozen snapshot** of memory.
Concurrent writes never interleave with an in-flight evaluation.

### 3.1 Snapshot Contract

At the start of `Evaluate(C)`:

```
M_t = load(patterns.json, at = t_start)
hash_t = sha256(raw_bytes(M_t))
```

`M_t` is immutable within the scope of the evaluation. `hash_t` is
recorded as `memory.snapshot_hash` in the evaluation's telemetry.

### 3.2 Invariants (T-series)

| ID  | Invariant                                                                             |
|-----|---------------------------------------------------------------------------------------|
| T1  | **Snapshot Freezing.** `M_t` is immutable within a single `Evaluate(C)`.              |
| T2  | **Write Deferral.** If a write is requested while any evaluation holds a snapshot, the write is deferred until all in-flight evaluations complete. Writes are never interleaved with reads. |
| T3  | **Atomic Load.** Snapshots are either fully loaded or the evaluation proceeds with `M = []`. Partial reads are forbidden. |
| T4  | **Monotonic `lastSeen`.** Per-pattern `lastSeen` is non-decreasing across its decision history. Writes that would regress `lastSeen` are rejected. |
| T5  | **Hash Identity.** Two evaluations with the same `snapshot_hash` have identical memory input; determinism requirements (`scoring-model.md §3`, `signal-processing.md §6`) are evaluated against the hash, not the file path. |
| T6  | **No Retroactive Mutation.** Prior entries in `decisions[]` are never rewritten. Appends only. |
| T7  | **No Cross-Snapshot Leakage.** Data read from `M_t` does not persist into a later evaluation's `M_{t'}`; each evaluation reloads. |
| T8  | **Clock Source.** Timestamps use a single monotonic clock source (future: `TimeProvider`). No `DateTime.Now` or wall-clock reads from distributed locations. |
| T9  | **Snapshot Failure Is Neutral.** If `load(patterns.json)` fails for any reason (missing, malformed, over size cap), the evaluation proceeds with `M = []` and emits `memory.snapshot_degraded`. Governance behavior is unaffected. |
| T10 | **No Read-Modify-Write in Evaluation.** The evaluation pipeline never reads memory and then asks a writer to update it. Any update is a separate, maintainer-initiated Writer Phase invocation with its own snapshot. |

### 3.3 Concurrency Semantics

The memory store follows a **single-writer, multi-reader** model:

- N readers may hold snapshots concurrently.
- At most one writer runs at a time.
- A writer waits until the reader count drops to zero before acquiring
  the write handle (`W9`).
- Readers never block each other; writers never interrupt readers.

### 3.4 Reproducibility Guarantee

For any evaluation `E`:

```
reproduce(E) :=
    Evaluate(C) with memory = snapshot identified by E.memory.snapshot_hash
    ⇒ byte-identical Overall(C), byte-identical presentation order.
```

If a reproduction yields a different hash, the reproduction is invalid.
This is the hard contract that makes memory safe as a presentation
layer: the decision outcome is a function of snapshot hash, not of
the current file state.

### 3.5 Writable Field Set

A future writer may only mutate the following fields of an existing
record:

- `status`, `frequency`, `lastSeen`, `confidence`
- `decisions[]` — append-only
- `ttlDays`, `invalidation.targetFramework`, `invalidation.skillVersions`

Fields explicitly **not writable** after creation:

- `pattern` (the canonical key; rename is equivalent to delete + create)
- Any historical `decisions[i]` entry
- Any field not listed in `schema.json`

### 3.6 Order of Operations (Normative)

A legal write sequence is:

1. Evaluation `E` completes and emits its report.
2. Maintainer issues a write command (outside the evaluation).
3. Writer acquires write handle once no reader snapshots remain.
4. Writer loads the current file, validates the target record, applies
   the mutation against `schema.json`, and persists atomically.
5. Writer emits `memory.write_committed` with the resulting hash.
6. The next evaluation loads a fresh snapshot; its `snapshot_hash`
   differs from the prior evaluation's.

Any deviation from this order is a correctness bug.

---

## 4. Memory Conflict Resolution Strategy

Memory records can disagree with each other, with live skill output,
or with the constitution. Resolution never elevates memory to an
authority; it determines how non-authoritative signal is displayed
and stored.

### 4.1 Conflict Classes

| Class | Description                                                                  | Resolution                                                                        |
|-------|------------------------------------------------------------------------------|-----------------------------------------------------------------------------------|
| A     | Two records, same `pattern`, contradictory `status` or `confidence`.         | **Latest-writes-win** by `lastSeen`. `decisions[]` merged as union (append-only). Tiebreaker: named `actor` beats unnamed. |
| B     | Record vs live skill output for the same pattern, diverging disposition.     | **Skill wins, always.** Memory is marked `invalidation.skill_output_mismatch = true` for the current evaluation only. Record is not deleted; next maintainer action decides. |
| C     | Record asserts `accepted` for a pattern that now violates a Cardinal Rule (§C) or a Tier 0 invariant (§D.1 / §K.2). | **Constitution wins.** The record becomes **inert**: zero effect on scoring, annotation, or presentation. Retained for audit. |
| D     | Two records with different `pattern` keys that a maintainer considers overlapping. | **No implicit merge.** Pattern keys are independent. Relationships must be declared explicitly via a maintainer write; the runtime never infers them. |
| E     | A proposed write is malformed, violates `schema.json`, or would regress `lastSeen` (T4). | **Write rejected.** No partial record persists. `memory.write_rejected` emitted with a reason code. |
| F     | A proposed write targets an inert record (§4.C).                             | **Write rejected** unless the command carries `revive = true` with rationale recorded in `decisions[]`. Revive is a maintainer-explicit act. |

### 4.2 Invariants (C-series)

| ID  | Invariant                                                                             |
|-----|---------------------------------------------------------------------------------------|
| C1  | **Skills > Memory.** When a skill contradicts memory, the memory entry is non-authoritative for this evaluation. Evaluation is not blocked or retried. |
| C2  | **Constitution > Memory.** Records in conflict with §C or §D.1 are inert. Inert records do not contribute `historical_signal`, do not add annotations, and are excluded from frequency weighting. |
| C3  | **Append-Only History.** `decisions[]` is never truncated or rewritten. Conflict resolution produces a new append, never a replacement. |
| C4  | **No Cascading Resolution.** Resolving one conflict never triggers additional writes or additional conflicts. Resolution is a single-step function. |
| C5  | **Determinism.** Given `(M_t, F, constitution_version)`, conflict resolution produces an identical presentation annotation set. |
| C6  | **No Decision Mutation.** Conflict resolution never changes a skill's decision enum. It only alters presentation metadata (annotation label, historical signal weight). |
| C7  | **Inert Is Not Deletion.** An inert record is still visible to audit tools. Pruning is a separate operation subject to §5. |
| C8  | **Revive Is Explicit.** Returning an inert record to active use requires a maintainer-authored `revive` write with written rationale. |
| C9  | **No Cross-Pattern Inference.** The runtime never concludes that pattern `P1` implies pattern `P2`. Only explicit maintainer writes relate keys. |
| C10 | **Constitution Version Tracking.** Every inert marking records the `constitution_version` that caused it. A constitution change does not retroactively revive a record. |

### 4.3 Non-Goals of Conflict Resolution

Conflict resolution MUST NOT:

- Delete records silently.
- Rewrite `pattern` keys.
- Merge records with different `pattern` keys.
- Promote `historical_signal` beyond `[0.5, 1.5]` bounds
  (`scoring-model.md §1.3`).
- Suppress any skill finding.
- Emit a governance decision.

---

## 5. Memory Saturation and Pruning Rules

Memory must not grow unbounded, lose data silently, or mask governance
failure through size-driven degradation.

### 5.1 Capacity Limits

| Limit                  | Value             | Enforcement                                         |
|------------------------|-------------------|-----------------------------------------------------|
| Hard record cap        | **10,000 records**| Writer rejects new records until pruning occurs.    |
| Soft record cap        | **5,000 records** | Writer succeeds; emits `memory.saturation_warning`. |
| Per-pattern history    | **100 `decisions[]` entries** per `pattern`. | Writer rejects further appends unless oldest entry is on an inert record. |
| File size cap          | **5 MB** (`patterns.json`) | Reader falls back to `M = []`; emits `memory.snapshot_degraded`. |
| Archive retention      | **Unbounded by count, bounded by disk** (see §5.4) | Pruning records a pre-prune copy; archive is never auto-deleted. |

### 5.2 Saturation Invariants (S-series)

| ID  | Invariant                                                                             |
|-----|---------------------------------------------------------------------------------------|
| S1  | **No Silent Loss.** Saturation never drops a record without emitting telemetry and writing a pre-prune snapshot. |
| S2  | **Degraded Mode Is Safe.** Exceeding the file size cap produces `M = []` for that evaluation; governance still functions. Decisions are unaffected. |
| S3  | **Pruning Is Manual.** The runtime never prunes on its own. Every prune is maintainer-initiated. |
| S4  | **Audit Trail.** Every pruned record is written to `.claude/memory/.archive/patterns-{timestamp}.json` before removal. |
| S5  | **Reversibility.** Any prune operation can be rolled back by restoring from archive. The archive format matches `schema.json`. |
| S6  | **Prune Batch Bound.** A single prune invocation removes at most **10% of records** (rounded up, minimum 1). Guards against catastrophic loss. |
| S7  | **No Auto-Prune on Read.** Readers never prune. Readers never open a write handle. |
| S8  | **Pruning Does Not Reset History.** Archived records remain recoverable; pruning is not deletion, it is relocation. |
| S9  | **Capacity Is Advisory Until Reached.** Under the hard cap, evaluations function normally. Saturation never pre-emptively suppresses findings. |
| S10 | **No Priority Inversion.** When at capacity, the writer rejects new writes rather than pruning active records to make room. Active records (non-expired, non-inert, recent decisions) are never evicted automatically. |

### 5.3 Prune Eligibility (P-series)

A record is **prune-eligible** only when at least one holds:

| ID  | Eligibility                                                                           |
|-----|---------------------------------------------------------------------------------------|
| P1  | **TTL-expired.** `lastSeen + ttlDays < now` (per `lifecycle.md §2`).                  |
| P2  | **Invalidation-triggered.** Record matches an invalidation trigger (`lifecycle.md §3`) and has been invalid for ≥ 30 days. |
| P3  | **Inert with aging.** Marked inert under §4.C AND the constitutional conflict has persisted across **two constitution versions**. The delay preserves audit context through at least one review cycle. |
| P4  | **Never prune active.** A record with `status ∈ {accepted, dismissed}` whose `lastSeen` is within its active TTL window is **never** prune-eligible. This is absolute. |
| P5  | **Never prune unarchived.** A record is prune-eligible only if a pre-prune archive write has been successfully persisted first. |

### 5.4 Archive Semantics

- Location: `.claude/memory/.archive/patterns-{ISO8601-timestamp}.json`
- Format: Conforms to `schema.json`; one file per prune invocation.
- Read path: Archive files are **not** loaded by the runtime. They are
  recovery artifacts only.
- Retention: Manual. Maintainers may compact or relocate archive files,
  but the runtime must not depend on archive presence.
- Size management: If the archive directory exceeds a maintainer-defined
  threshold, the maintainer compacts it manually. The runtime never
  deletes archive files.

### 5.5 Saturation Response Matrix

| State                          | Read Path                           | Write Path                                          |
|--------------------------------|-------------------------------------|-----------------------------------------------------|
| Below soft cap                 | Normal                              | Normal                                              |
| Soft ≤ records < hard          | Normal                              | Accept; emit `memory.saturation_warning`.           |
| At or above hard cap           | Normal                              | Reject all non-prune writes; `memory.write_rejected` with reason `capacity_exceeded`. |
| Per-pattern history at 100     | Normal                              | Reject append to that pattern; `memory.write_rejected` with reason `history_exceeded`. |
| File exceeds 5 MB              | `M = []`; `memory.snapshot_degraded`| Reject all writes until file is repaired.           |
| Schema-invalid file            | `M = []`; `memory.snapshot_degraded`| Reject all writes until file is repaired.           |

---

## 6. Invariants Summary

Total: **W1–W12**, **T1–T10**, **C1–C10**, **S1–S10**, **P1–P5**,
**V1–V10**, **I1–I12**, **D1–D10**, **X1–X14**, **R1–R14**,
**A1–A12**, **G1–G10**, **U1–U10** = **139 invariants**. Any future
writer implementation is conformant if and only if all 139 hold.
Violation of a single invariant fails activation.

| Family | Concern                   | Scope                                                    |
|--------|---------------------------|----------------------------------------------------------|
| W*     | Writer Phase boundary     | Writer runs outside evaluation; decision-isolated.       |
| T*     | Temporal consistency      | Snapshot-based, single-writer / multi-reader, monotonic. |
| C*     | Conflict resolution       | Skills > Memory; Constitution > Memory; append-only.     |
| S*     | Saturation limits         | Caps, degradation modes, no silent loss.                 |
| P*     | Prune eligibility         | Manual, archived, bounded batch, active-never-pruned.    |
| V*     | Snapshot visibility       | Observable `snapshot_hash` + `loadedAt`; reproducible.   |
| I*     | Write intent declaration  | Pre-image contract: kind, target, mutation, rationale.   |
| D*     | Confidence decay          | Read-side aging of `confidence`; never mutates stored.   |
| X*     | Write execution isolation | Sandboxed writer: capability-bounded, crash-isolated.    |
| R*     | End-to-end correlation    | Unified IDs thread evaluation, memory, telemetry.        |
| A*     | Authorization model       | Signed token bound to intent, actor, capability, TTL.    |
| G*     | Authorization gate        | Single, unbypassable verification step in the pipeline.  |
| U*     | Actor identity + audit    | Registered principals, cryptographic proofs, audit log.  |

---

## 7. Cross-References

- `lifecycle.md §2` — TTL rules (inputs to P1).
- `lifecycle.md §3` — Invalidation triggers (inputs to P2).
- `lifecycle.md §5` — Write path stub (this document supersedes it
  once a writer is activated; until then, lifecycle.md §5's
  "runtime does not write" remains the active rule).
- `lifecycle.md §6` — Read path (snapshot semantics formalized here
  in §3).
- `lifecycle.md §7` — Hard guarantees (this document extends them).
- `../runtime/orchestration.md §6.2` — Passive-mode invariants that
  the writer must not violate.
- `../runtime/decision-engine.md §6.1` — Non-consumption invariant;
  writer phase inherits it.
- `../runtime/scoring-model.md §0.1` — Separation invariants;
  writer phase must not breach them.
- `schema.json` — Record shape; writer validates against this.
- `snapshot-descriptor.schema.json` — Shape of the snapshot descriptor
  exposed per §9 (V-series). Carries `evaluationId` (R-series).
- `write-intent.schema.json` — Shape of the write intent declared per
  §10 (I-series). Optional `triggeringEvaluationId` (R-series).
- `write-log-entry.schema.json` — Shape of `.write-log.jsonl` entries
  per §10 (I9), §12 (X-series), §13 (R-series). Records
  authorizations[] per §14 (A-series).
- `authorization-token.schema.json` — Shape of the signed token that
  gates a write per §14 (A-series) and §15 (G-series).
- `authorization-policy.schema.json` — Capability matrix mapping
  roles to permitted intent kinds per §14 (A-series).
- `actor-registry.schema.json` — Principal identity records per §16
  (U-series).

---

## 8. Pre-Activation Checklist

No writer may be introduced until **every** box below is checked and
recorded in `ARCHITECTURE_BACKLOG.md`:

- [ ] Writer phase tooling exists and runs outside `Evaluate(C)`.
- [ ] Snapshot loader computes and records `snapshot_hash`.
- [ ] Single-writer / multi-reader concurrency enforced (W9, T2).
- [ ] Schema validation on every write (W4, E-class rejection).
- [ ] Conflict resolution (classes A–F) implemented with test coverage.
- [ ] Capacity limits enforced at write time (§5.1, §5.5).
- [ ] Pre-prune archive mechanism implemented (S4, S5).
- [ ] Telemetry events defined:
  - `memory.write_attempted`
  - `memory.write_committed`
  - `memory.write_rejected` (with reason code)
  - `memory.saturation_warning`
  - `memory.snapshot_degraded`
  - `memory.prune_committed`
- [ ] Round-trip determinism test: same `snapshot_hash` ⇒ same
  `Overall(C)` and same presentation order.
- [ ] Reversibility test: prune + restore from archive produces
  byte-identical `patterns.json`.
- [ ] Constitution-conflict test: a record marked `accepted` for a
  Cardinal Rule violation is inert across scoring, annotation, and
  presentation.
- [ ] Documented maintainer-invocation workflow; no automation path.
- [ ] Decision-engine non-consumption test: adding or removing memory
  never changes `Overall(C)` for any fixture change set.
- [ ] `SnapshotDescriptor` is emitted for every evaluation (V1–V4) and
  validates against `snapshot-descriptor.schema.json`.
- [ ] Snapshot-identity test: two evaluations with identical `hash`
  produce identical `historical_signal` outputs for the same pattern
  (V5).
- [ ] `WriteIntent` schema-validation pipeline exists and rejects
  malformed intents with `memory.write_rejected` (I1, I6).
- [ ] Precondition-hash enforcement: intent whose `preconditionHash`
  diverges from current file state is rejected with
  `precondition_failed` (I3).
- [ ] Expected-result-hash enforcement (when supplied): post-apply hash
  must match or the write is rolled back with `postcondition_mismatch`
  (I8).
- [ ] Write-log (`.write-log.jsonl`) records every intent — accepted
  AND rejected — as an immutable append (I9).
- [ ] Decay model documented and wired: scoring reads
  `effective_confidence(record, now)` rather than raw `confidence`
  (D4), with `historical_signal` clamped to `1.0` for records older
  than 90 days (D5).
- [ ] Decay determinism test: `(record, now)` ⇒ identical
  `effective_confidence` (D7).
- [ ] Decay-does-not-mutate test: applying scoring over any age does
  not modify `record.confidence` on disk (D1, D2).
- [ ] Writer runs in a distinct process invocation with no shared
  in-memory state (X1, X2).
- [ ] Filesystem scope confined to `.claude/memory/patterns.json`,
  `.claude/memory/.archive/**`, `.claude/memory/.write-log.jsonl`
  (X6); attempts outside scope rejected with `scope_violation`.
- [ ] No network I/O from the writer (X7); offline-only.
- [ ] Atomic commit: temp-file + rename; crash between steps leaves
  `patterns.json` byte-identical to pre-write (X10).
- [ ] Bounded execution: wall-clock and I/O budgets enforced; exceed
  ⇒ `timeout` rejection (X11).
- [ ] Capability minimality: writer holds only read on
  `patterns.json`, write on temp/archive/log; no other capabilities
  (X8, X12).
- [ ] Every evaluation emits a fresh UUIDv4-style `evaluationId` and
  embeds it in `SnapshotDescriptor` (R1, R2).
- [ ] Every finding, telemetry event, and log entry carries the
  correlation IDs appropriate to its origin (R3, R4, R7, R8).
- [ ] ID uniqueness verified at emission; collisions abort the
  emission with a telemetry event (R12).
- [ ] Backward-query test: given `evaluationId`, all findings,
  decisions, and subsequent linked writes can be reconstructed (R9).
- [ ] Forward-query test: given `intentId`, the triggering eval (if
  any), precondition hash, result hash, and rejection reason (if any)
  can be reconstructed (R10).
- [ ] `resultHash` inverse lookup: given a hash, the producing intent
  is identifiable (R11).
- [ ] Missing correlation metadata degrades telemetry only; governance
  pipeline is not blocked (R14).
- [ ] Authorization token schema validation pipeline exists and
  rejects malformed tokens with `authorization_missing` or
  `signature_invalid` (A1, A4).
- [ ] Signature verification implemented for every supported
  `signatureAlgorithm`; algorithm mismatch with `proofMethod`
  rejected (A4).
- [ ] Token TTL enforcement: tokens past `expiresAt` rejected with
  `authorization_expired` (A6).
- [ ] Binding enforcement: `tokenId`, `intentId`, `preconditionHash`,
  `capability` in the token must match the intent and current file
  state; mismatch ⇒ `authorization_mismatch` (A3, A5).
- [ ] Capability matrix loaded from `authorization-policy.json` and
  consulted on every write; role-insufficient rejected with
  `role_insufficient` (A7, G3).
- [ ] Two-actor capabilities require a distinct `counterSignature`
  from a second actor holding a permitted role; absent ⇒
  `two_actor_required` (A8, G7).
- [ ] Revoked proofs and retired actors fail verification
  immediately; `authorization_revoked` emitted (A9, U6).
- [ ] Gate position test: authorization check occurs after intent
  schema validation and before any file access (G1).
- [ ] No-bypass test: no flag, environment variable, or maintenance
  mode bypasses the gate (G3).
- [ ] Gate determinism test: identical `(intent, token, current
  bytes, now)` ⇒ identical verdict (G4, G8).
- [ ] Re-verification test: every write re-verifies the token; no
  cached verdict (G9).
- [ ] Actor registry loaded and validated against
  `actor-registry.schema.json`; unknown `actorId` rejected (U1).
- [ ] Anti-impersonation test: signature produced with an
  unregistered `proofFingerprint` rejected (U2, U5).
- [ ] Registry-change authorization: modifications to
  `actor-registry.json` require an authorization token from a
  distinct actor (U4).
- [ ] Retirement is append-only; retired actor's historical
  signatures remain valid for audit (U6).
- [ ] PII-free test: actor identity in all audit artifacts uses
  `actorId`, never legal names, emails, or other PII (U10).
- [ ] Audit-retention test: every authorized and every rejected
  write is discoverable in `.write-log.jsonl` with full
  `authorizations[]` array (U5, U9).

Until all items are satisfied, the memory store remains `[]` and this
document remains the authoritative gate on writer activation.

---

## 9. Snapshot Visibility (V-series)

The memory snapshot concept introduced in §3 must be **observable**.
A snapshot that cannot be identified is indistinguishable from a
silent tamper. Every evaluation exposes a structured descriptor so
that any report, telemetry event, or audit query can be resolved to
the exact memory bytes that were consumed.

### 9.1 The `SnapshotDescriptor`

Every evaluation produces exactly one `SnapshotDescriptor` at load
time. Its normative shape is `snapshot-descriptor.schema.json`. The
descriptor is **read-only**: skills, scoring, and presentation may
cite it, but none may mutate it.

Required fields:

| Field           | Type        | Meaning                                                                |
|-----------------|-------------|------------------------------------------------------------------------|
| `hash`          | string      | `sha256:<hex>` of the raw bytes of `patterns.json` at load time.       |
| `loadedAt`      | date-time   | Monotonic-clock timestamp of the load (T8).                            |
| `recordCount`   | integer ≥ 0 | Number of records in the snapshot (0 if degraded).                     |
| `schemaVersion` | string      | Identifier of `schema.json` at load time (its `$id` or a version tag). |
| `sourcePath`    | string      | Expected `.claude/memory/patterns.json`.                               |
| `degraded`      | boolean     | True iff the snapshot degraded to `M = []` (T9).                       |

Conditional fields:

- `degradedReason` — required when `degraded = true`. Enum:
  `missing | malformed | size_exceeded | schema_invalid | io_error`.
- `shortHash` — optional 12-char prefix of the hex digest; presentation
  convenience (V8).

### 9.2 Invariants (V-series)

| ID  | Invariant                                                                             |
|-----|---------------------------------------------------------------------------------------|
| V1  | **Mandatory emission.** Every evaluation emits exactly one `SnapshotDescriptor`, even when no memory exists. |
| V2  | **Deterministic hash.** `hash` = SHA-256 over the byte stream read at load time. Not recomputed from in-memory structures. |
| V3  | **Monotonic timestamp.** `loadedAt` uses the clock source declared in T8; no wall-clock derivations. |
| V4  | **Audit retention.** The descriptor is persisted in telemetry (`.claude/telemetry/evaluation-log.jsonl`) so any past evaluation can be resolved to its memory state. |
| V5  | **Hash identity ⇒ annotation identity.** Two evaluations with identical `hash` and identical finding set produce identical `historical_signal` values and identical memory annotations. |
| V6  | **Immutable descriptor.** Once emitted, the descriptor is never rewritten. A corrected descriptor is a new descriptor with a new `loadedAt`. |
| V7  | **Degraded is explicit.** A degraded snapshot carries `degraded = true` and a `degradedReason`. Silent `hash = null` without `degraded = true` is malformed and rejected by the schema. |
| V8  | **Presentation visibility.** The passive runtime MAY render `shortHash` + `loadedAt` in the footer of the governance report (`signal-processing.md §8.1`). It MUST NOT render the full hash in a way that could be mistaken for a decision marker. |
| V9  | **Reproducibility proof.** Given a prior `SnapshotDescriptor.hash`, a reproducer can verify a current file's bytes produce the same digest; divergence means the snapshot is unreachable, not that the old evaluation was wrong. |
| V10 | **No authority.** The descriptor is metadata. It never enters `Overall(C)`; the decision-engine non-consumption invariant (`decision-engine.md §6.1`) still holds. |

### 9.3 Relationship to Existing Layers

- **Telemetry.** `SnapshotDescriptor` extends the telemetry contract
  in `../telemetry/events.md` (future field
  `memory.snapshot_descriptor`). Until telemetry is activated, the
  descriptor lives transiently within the evaluation.
- **Scoring.** Scoring consumes `historical_signal` drawn from the
  snapshot identified by `hash`. Different hashes may yield different
  scores; same hash MUST yield the same score.
- **Decision engine.** The decision engine does **not** read the
  descriptor. `hash` is invisible to `Overall(C)`.

---

## 10. Explicit Write Intent Declaration (I-series)

Every prospective memory mutation is represented by a **declared
intent** prior to application. An intent is the pre-image of a write;
a write without a valid intent is rejected.

### 10.1 The `WriteIntent`

Normative shape: `write-intent.schema.json`. Every intent is:

- **Human-authored.** Intents are maintainer-constructed, not derived
  from skill output or runtime heuristics.
- **Schema-validated.** Rejected at the schema layer before any file
  access (I1, I6).
- **Self-describing.** Carries `kind`, `target`, `rationale`,
  `actor`, `declaredAt`, `preconditionHash`. Optional
  `expectedResultHash` and `intentId`.

Permitted `kind` values and their mutation payloads are defined by
the `allOf` branches in `write-intent.schema.json`:

| kind              | Required mutation payload                                  |
|-------------------|------------------------------------------------------------|
| `create`          | `status`, `confidence`, `lastSeen` (full record creation). |
| `updateStatus`    | Any of `status`, `confidence`, `confidenceObservedAt`, `frequency`, `lastSeen`, `ttlDays`. |
| `appendDecision`  | A `decision` entry for the append-only history.            |
| `markInert`       | `inertMarker` with `constitutionVersion` + `reason`.       |
| `revive`          | `revive = true` + a `decision` entry recording revival.    |
| `prune`           | No mutation body; target identifies the record to archive. |

### 10.2 Invariants (I-series)

| ID  | Invariant                                                                             |
|-----|---------------------------------------------------------------------------------------|
| I1  | **Intent precedes write.** Every write is preceded by a schema-valid `WriteIntent`. A write without an intent is rejected. |
| I2  | **Immutable declaration.** Once declared, an intent is frozen. In-flight modification is forbidden; changes require a fresh intent. |
| I3  | **Precondition binding.** `preconditionHash` MUST equal the current file hash at apply time. Mismatch ⇒ reject with reason `precondition_failed`. |
| I4  | **Human rationale.** `rationale` is required, non-empty, and maintainer-authored. Skill output is not a substitute. |
| I5  | **Kind-scoped mutation.** The fields allowed in `mutation` are determined by `kind`. Extras cause schema rejection. |
| I6  | **Rejection is observable.** Every rejected intent emits `memory.write_rejected` with a reason code and the intent's `intentId` (if provided). No silent drops. |
| I7  | **Commit is observable.** Every accepted intent emits `memory.write_committed` with the resulting file hash. |
| I8  | **Idempotency at intent level.** Replaying the same intent against the same `preconditionHash` produces byte-identical file state. If `expectedResultHash` is supplied, a mismatch after apply rolls back with reason `postcondition_mismatch`. |
| I9  | **Intent log.** Accepted and rejected intents append to `.claude/memory/.write-log.jsonl`. The log is immutable; prior entries are never rewritten. |
| I10 | **No decision influence.** Intents cannot be cited by the decision engine, scoring, or presentation. They are post-evaluation artifacts bound to the Writer Phase. |
| I11 | **Inert records require `revive`.** A mutation targeting an inert record (per §4.C / schema `inertMarker`) is rejected unless `kind = revive` with a decision-entry rationale. Matches C8. |
| I12 | **Actor & timestamp are mandatory.** `actor` is non-empty; `declaredAt` is present and monotonic. Anonymous or undated intents are rejected. |

### 10.3 Lifecycle of an Intent

```
[ maintainer authors intent ]
            │
            ▼
[ schema-validate WriteIntent ]  ── fail ──▶ reject (I1/I5/I12)
            │
            ▼
[ Writer waits for zero readers ]   (§3.3 / W9)
            │
            ▼
[ load current file, compute hash ]
            │
            ▼
[ preconditionHash match? ]  ── no ──▶ reject (I3)
            │
            ▼
[ apply mutation atomically ]
            │
            ▼
[ expectedResultHash match? ]  ── no ──▶ rollback (I8)
            │
            ▼
[ append to .write-log.jsonl ] (I9)
            │
            ▼
[ emit memory.write_committed ] (I7)
```

At no point does the intent or its application feed back into the
evaluation pipeline. The Writer Phase remains post-report.

### 10.4 Worked Example (Normative)

```json
{
  "intentId": "int-2026-04-20-0001",
  "kind": "appendDecision",
  "target": { "pattern": "DSR_DEP_001" },
  "mutation": {
    "decision": {
      "decision": "dismissed",
      "reason": "Quarantined violation; scheduled for v15 removal.",
      "timestamp": "2026-04-20T09:12:44Z",
      "actor": "jjimenez"
    }
  },
  "rationale": "Known architectural debt per CLAUDE.md §J; keep visible but historically dismissed in this context.",
  "actor": "jjimenez",
  "declaredAt": "2026-04-20T09:12:40Z",
  "preconditionHash": "sha256:3a4b...e1f0"
}
```

Validation outcome: the schema's `kind = appendDecision` branch
requires `mutation.decision`; the intent supplies it; all required
top-level fields present; accepted subject to §3.3 quiescence and §5
capacity checks.

---

## 11. Time-Based Confidence Decay (D-series)

Stored `confidence` reflects the skill's reading at observation time.
Memory is long-lived; skills evolve. A confidence value produced a
year ago should not contribute the same presentation weight as one
produced last week. Decay is the formal model for that aging.

### 11.1 Decay Function

```
effective_confidence(record, now) = record.confidence × decay(age)

where
  age      = now − (record.confidenceObservedAt ?? record.lastSeen)
  decay(a) = 1.0                          if a ≤ 30 days
             1.0 − 0.5 × (a − 30) / 60    if 30 < a ≤ 90 days
             0.5                          if a > 90 days
```

Properties:

- Piecewise linear, continuous at the knot points (30d, 90d).
- Minimum value is `0.5`; never degrades to zero.
- Deterministic function of `(record, now)`.

### 11.2 Invariants (D-series)

| ID  | Invariant                                                                             |
|-----|---------------------------------------------------------------------------------------|
| D1  | **Read-side only.** Decay is computed at evaluation time. It NEVER mutates `record.confidence` in `patterns.json`. |
| D2  | **Stored value is raw.** `record.confidence` is always the last observed skill confidence. It does not embed decay. |
| D3  | **Bounded output.** `effective_confidence ∈ [0.5 × confidence, confidence]`. The half-life clamp at `0.5` is a hard lower bound. |
| D4  | **Scoring consumes effective value.** The scoring model (`scoring-model.md §1`) reads `effective_confidence(record, now)` in the `confidence` slot of `FinalScore`. Decay never changes the scoring formula; it only refines the `confidence` factor. |
| D5  | **Old-record neutrality.** For any record with `age > 90 days`, `historical_signal` is clamped to `1.0` (neutral). Stale memory loses its directional push in both directions (`accepted → 0.5` and `dismissed → 1.5` both collapse to `1.0`). |
| D6  | **No decision effect.** Decay never changes a decision enum. The decision engine non-consumption invariant (`decision-engine.md §6.1`) continues to hold — `effective_confidence` is not read by `Overall(C)`. |
| D7  | **Determinism.** `(record, now)` ⇒ identical `effective_confidence`. Given the same snapshot hash (§9) and the same `now`, two evaluations compute the same decay. |
| D8  | **Clock source.** `now` comes from the monotonic clock declared in T8. Wall-clock deviations do not enter the decay calculation. |
| D9  | **Observation-time field.** When present, `confidenceObservedAt` is authoritative for `age`. When absent, `lastSeen` is used as the fallback. Future writes SHOULD populate `confidenceObservedAt` on every `confidence` mutation. |
| D10 | **Activation gated.** Decay is a **future** transformation. Until scoring is updated to read `effective_confidence`, the model is documentation only. Activation is tracked in the pre-activation checklist (§8). |

### 11.3 Interaction with Memory Lifecycle

- **TTL (`lifecycle.md §2`)** and decay are orthogonal:
  - TTL determines when a record is *ignored entirely* (expired).
  - Decay determines the *weight* of records that are still alive.
  A record with `age > 90 days` but `age < ttlDays` is neutral but
  still rendered; a record with `age > ttlDays` is ignored outright.
- **Invalidation (`lifecycle.md §3`)** bypasses decay: invalidated
  records are ignored regardless of decay value.
- **Inert records (§4.C)** bypass decay: inert records contribute
  zero weight regardless of age.

### 11.4 Rejected Alternatives

| Option                          | Reason rejected                                                                 |
|---------------------------------|---------------------------------------------------------------------------------|
| Exponential decay `e^(−λt)`     | Harder to reason about; no operational gain over piecewise linear.              |
| Decay to zero                   | Silently suppresses findings; violates `historical_signal ∈ [0.5, 1.5]` bounds. |
| Mutate stored `confidence`      | Violates append-only / monotonic-lastSeen invariants (T4, T6).                  |
| Per-skill decay curves          | Skill-version invalidation (`lifecycle.md §3`) already handles skill-specific staleness; per-skill curves would duplicate that mechanism. |

### 11.5 Worked Example

A record captured 100 days ago with `confidence = 0.9`,
`status = accepted`:

```
age = 100 days
decay(100) = 0.5
effective_confidence = 0.9 × 0.5 = 0.45

historical_signal:
  stored status is "accepted" (would normally contribute 0.5)
  but age > 90 days → clamp to 1.0 (D5)

FinalScore factor contribution:
  effective_confidence × historical_signal = 0.45 × 1.0 = 0.45
  vs. pre-decay: 0.9 × 0.5 = 0.45  (coincidentally equal here; see below)
```

A record captured 35 days ago with `confidence = 0.9`,
`status = dismissed`:

```
age = 35 days
decay(35) = 1.0 − 0.5 × (35 − 30) / 60 = 1.0 − 0.042 = 0.958
effective_confidence = 0.9 × 0.958 ≈ 0.862

historical_signal:
  "dismissed" → 1.5 (age ≤ 90, clamp does not apply)

FinalScore factor contribution:
  effective_confidence × historical_signal ≈ 0.862 × 1.5 ≈ 1.294
```

Decay bends recent dismissals gently (still prominent) while flattening
old acceptances into neutral — exactly the behavior §5 of
`scoring-model.md` §1.3 intends ("dismissed patterns stay prominent").

---

## 12. Write Execution Isolation (X-series)

The W-series (§2) defines the Writer Phase *position* in the pipeline.
The X-series defines its *execution environment*. A writer that honors
W1–W12 but shares process state, filesystem capabilities, or runtime
context with the evaluation pipeline is not safe. X-series makes the
sandbox explicit.

### 12.1 Isolation Envelope

Conceptually, a writer runs inside an envelope:

```
┌──────────────────────────────────────────────────────────┐
│  Writer Envelope                                         │
│                                                          │
│  Capabilities                                            │
│    • read  .claude/memory/patterns.json                  │
│    • write .claude/memory/patterns.json (via temp+rename)│
│    • append .claude/memory/.write-log.jsonl              │
│    • write .claude/memory/.archive/patterns-*.json       │
│    • emit telemetry events (one-way channel)             │
│                                                          │
│  Forbidden                                               │
│    • any other filesystem path                           │
│    • network I/O                                         │
│    • inter-process signals                               │
│    • reading evaluation state (findings, scoring, decisions) │
│    • invoking skills, scoring, or the decision engine    │
│    • reading source code, docs, git metadata             │
│                                                          │
│  Environment                                             │
│    • monotonic clock (T8)                                │
│    • bounded wall-clock time (X11)                       │
│    • bounded I/O footprint (X11)                         │
│    • fresh process context; no inherited state (X1)      │
└──────────────────────────────────────────────────────────┘
```

The envelope is a **capability constraint**, not a platform choice.
An implementation MAY satisfy it via OS process isolation,
containerization, a restricted runtime host, or a purpose-built CLI
tool — the constraint is behavioral, not architectural.

### 12.2 Invariants (X-series)

| ID  | Invariant                                                                             |
|-----|---------------------------------------------------------------------------------------|
| X1  | **Distinct invocation.** The writer runs in a different invocation from any evaluation. The evaluation process does not host the writer; the writer does not observe evaluation in-flight state. |
| X2  | **No shared in-memory state.** The writer inherits no objects, caches, or handles from an evaluation. Skill outputs, scoring caches, finding sets, and decision records are inaccessible to the writer. |
| X3  | **No reader-writer handle overlap.** The writer opens `patterns.json` only after all reader snapshots are released (§3.3 / W9). The writer never holds a read handle concurrent with another reader. |
| X4  | **No logger context reuse.** Logger / telemetry contexts from an evaluation are not inherited by the writer. The writer opens its own telemetry context bound to `intentId` (§13). |
| X5  | **Shared clock source, independent samples.** `now` is drawn from the same monotonic source declared in T8. The writer's sample is taken inside the envelope; it does not receive pre-computed timestamps from an evaluation. |
| X6  | **Filesystem scope.** The writer may read and write only: `.claude/memory/patterns.json`, `.claude/memory/.archive/**`, `.claude/memory/.write-log.jsonl`. Any access outside this set is rejected with reason `scope_violation`. |
| X7  | **Network offline.** The writer performs no network I/O. Hostname lookups, HTTP requests, and external service calls are forbidden. Attempts are rejected with `scope_violation`. |
| X8  | **No source-of-truth mutation.** The writer never modifies `CLAUDE.md`, `DEPRECATIONS.md`, `ARCHITECTURE_BACKLOG.md`, source code, tests, or any governance artifact. Memory writes touch only the files listed in X6. |
| X9  | **Deterministic environment.** Given `(intent, preconditionHash, current_bytes, now)`, the writer produces identical `(new_bytes, log_entry, telemetry_events)`. Determinism is a hard requirement; environmental nondeterminism is a bug. |
| X10 | **Crash-atomic commit.** Writes land via temp-file + rename (or equivalent POSIX-atomic sequence). A crash at any point leaves `patterns.json` byte-identical to the pre-write state. Partial writes are impossible. |
| X11 | **Bounded execution.** The writer honors a wall-clock timeout and an I/O footprint budget (default: 5 s, 10 MB). Exceeding either terminates the writer with `timeout`; no partial state remains. |
| X12 | **One-way telemetry.** The writer emits telemetry via an append-only channel. It does not receive telemetry responses, does not poll metrics, does not consult other runtime state. Signals out, nothing back. |
| X13 | **No signal or IPC to evaluation.** The writer cannot send prompts, IPC messages, or control signals to any evaluation (in flight, completed, or queued). Communication is strictly file-based and one-directional (memory + log + telemetry). |
| X14 | **Reversible removal.** Deleting the writer tooling returns the system to the pre-writer state. Invariants in §9 (V-series), §10 (I-series except I9 log append), and §11 (D-series) remain enforceable on the read side; only new mutations stop. |

### 12.3 Forbidden Side-Channels

Even inside the envelope, certain behaviors are forbidden:

- **Reading evaluation telemetry.** The writer does not tail
  `.claude/telemetry/evaluation-log.jsonl` to infer skill output.
- **Cross-writer coordination.** Two writer invocations do not
  coordinate via shared memory; serialization is enforced by §3.3
  single-writer semantics.
- **Time-based inference.** The writer does not branch on whether
  a recent evaluation exists. Presence of an evaluation never
  influences the writer's decision to accept or reject an intent.
- **Environment-variable branching.** The writer does not read
  `ENV` variables to change behavior; all behavior comes from the
  intent and the current file bytes.

### 12.4 Failure Semantics

| Failure                                       | Outcome                                                                                   |
|-----------------------------------------------|-------------------------------------------------------------------------------------------|
| Capability denied (scope / network)           | Reject intent with reason `scope_violation`; log entry with `outcome=rejected`.           |
| Timeout exceeded                              | Terminate writer; reject intent with reason `timeout`; no partial file changes (X10).     |
| Crash during temp-write                       | Temp file discarded; `patterns.json` byte-identical; next writer invocation sees clean state. |
| Crash after rename but before log append      | Log reconciliation: next writer detects orphan `resultHash` and appends a catch-up log entry marked `outcome=committed` with a diagnostic `telemetryEventIds[]` pointer. The committed write is never silently unlogged. |
| Crash after log append but before telemetry   | Telemetry event replayed on next writer startup from log entry; idempotent emission (I8). |

All failure paths preserve governance correctness: the evaluation
pipeline is never blocked by writer failure (§12.2 X14, §5.1 S2).

---

## 13. End-to-End Correlation (R-series)

A change `C` flows through the system as a chain of artifacts. Without
correlation, each artifact is opaque: a log entry cannot be traced
back to the evaluation that motivated it, and an evaluation cannot be
traced forward to the writes it produced. The R-series threads a
small set of identifiers through every layer so that every artifact
is recoverable from any other.

### 13.1 Correlation Graph

```
                   ┌──────────────────────────────┐
                   │   change C (git diff, PR)    │
                   └──────────────┬───────────────┘
                                  │
                                  ▼
                    evaluationId = eval-{uuid}
                                  │
              ┌───────────────────┼────────────────────┐
              ▼                   ▼                    ▼
     SnapshotDescriptor     findings F              telemetry
     (hash, loadedAt,       (each carries           (evaluationId on
      evaluationId)          evaluationId)           every event)
                                  │
                                  ▼
                           Overall(C) + report
                                  │
                 ──── later, maintainer-initiated ────
                                  │
                                  ▼
                     WriteIntent (intentId,
                    triggeringEvaluationId?)
                                  │
                                  ▼
                        Writer Envelope (§12)
                                  │
                      ┌───────────┴───────────┐
                      ▼                       ▼
         write-log entry               telemetry events
         (logEntryId, intentId,        (tev-{uuid}, intentId,
          triggeringEvaluationId?,      triggeringEvaluationId?,
          resultHash, outcome)          resultHash)
                      │
                      ▼
              updated patterns.json
              (new snapshot hash for
               subsequent evaluations)
```

Every arrow is a correlation link: given an ID at any node, the
traversal reaches every other artifact connected to it.

### 13.2 ID Conventions

| ID form                                  | Prefix  | Scope                                                       |
|------------------------------------------|---------|-------------------------------------------------------------|
| `eval-{uuid4}`                           | `eval-` | One per evaluation.                                         |
| Intent `intentId`                        | (none)  | Maintainer-authored; `^[A-Za-z0-9_\-]{8,64}$`.              |
| Log entry `logEntryId` = `wlog-{uuid4}`  | `wlog-` | One per append to `.write-log.jsonl`.                       |
| Telemetry event `tev-{uuid4}`            | `tev-`  | One per emitted event (future `../telemetry/events.md`).    |
| `resultHash` = `sha256:{hex}`            | `sha256:` | Post-apply file hash; doubles as a content-addressed ID. |

### 13.3 Invariants (R-series)

| ID  | Invariant                                                                             |
|-----|---------------------------------------------------------------------------------------|
| R1  | **Every evaluation has an `evaluationId`.** UUIDv4-style; generated once at evaluation start; embedded in the `SnapshotDescriptor`. |
| R2  | **Snapshot-evaluation binding.** `SnapshotDescriptor.evaluationId` uniquely identifies the evaluation that owns the snapshot. Two evaluations never share an `evaluationId`. |
| R3  | **Findings carry `evaluationId`.** Each finding emitted by a skill is tagged with the owning `evaluationId`, either directly or via a sidecar map attached to the finding set. |
| R4  | **Telemetry carries `evaluationId`.** Every telemetry event emitted during an evaluation records its `evaluationId`. Events emitted outside an evaluation (e.g. prune telemetry) carry `evaluationId = null` explicitly — absence of the field is malformed. |
| R5  | **Intents declare uniqueness.** Every `WriteIntent.intentId` is globally unique over time. Collision at write-time ⇒ reject with `unauthorized_actor` reuse guard and telemetry. |
| R6  | **Optional triggering link.** `WriteIntent.triggeringEvaluationId` is present iff the intent is motivated by a specific evaluation. Scheduled / unrelated writes (e.g. administrative prunes) MUST omit the field rather than fake it. |
| R7  | **Log entries record correlation.** Every `.write-log.jsonl` append carries `logEntryId`, `intentId`, optional `triggeringEvaluationId`, `preconditionHash`, and (on success) `resultHash`. See `write-log-entry.schema.json`. |
| R8  | **Telemetry cross-links.** `memory.write_committed` and `memory.write_rejected` events carry `intentId` and, when present, `triggeringEvaluationId`. Log entries may carry `telemetryEventIds[]` back-references (R7). |
| R9  | **Backward query.** Given an `evaluationId`, the system can list: the `SnapshotDescriptor`, all findings, the final outcome, and every log entry whose `triggeringEvaluationId` matches. |
| R10 | **Forward query.** Given an `intentId`, the system can resolve: triggering evaluation (if any), `preconditionHash`, `resultHash` on commit, `rejectionReason` on reject, and associated telemetry events. |
| R11 | **Content-addressed lookup.** Given a `resultHash`, the producing `intentId` is identifiable through the write log. Hash collisions are cryptographically negligible under SHA-256. |
| R12 | **No reuse.** Correlation IDs (`evaluationId`, `intentId`, `logEntryId`, `tev-*`) are never reused across time, sessions, or invocations. Reuse is treated as a correctness bug and aborts the emission. |
| R13 | **No authority.** Correlation IDs are audit metadata. They never enter `Overall(C)`, scoring, or presentation decisions. A rename, gap, or malformed ID does not change any skill decision. |
| R14 | **Degradation is non-blocking.** Missing, malformed, or unreconstructable correlation metadata emits telemetry (`memory.correlation_degraded`) but does NOT block governance. The evaluation still produces a report; the writer still rejects or commits based on §2–§11. |

### 13.4 What Correlation Does Not Do

- It does **not** connect arbitrary future evaluations to past
  writes. An evaluation is linked to a write only when a maintainer
  explicitly records `triggeringEvaluationId` in the intent.
- It does **not** permit a writer to look back at an evaluation's
  findings. The writer remains isolated (§12); correlation metadata
  is for downstream audit, not upstream introspection.
- It does **not** alter decision semantics. The decision-engine
  non-consumption invariant (`decision-engine.md §6.1`) holds — none
  of `evaluationId`, `intentId`, `logEntryId`, `resultHash`, or
  telemetry event IDs enter `Overall(C)`.
- It does **not** replace audit retention policy. Correlation IDs
  only enable queries; the retention of telemetry and write-log
  files is governed separately by `../telemetry/*` and maintainer
  compaction policy.

### 13.5 Worked Query Example

Question: *"Which writes were produced by evaluation
`eval-3a4b1c2d-…`?"*

Resolution path:

1. Load `.write-log.jsonl`.
2. Filter entries where `triggeringEvaluationId == "eval-3a4b1c2d-…"`.
3. For each match, join with telemetry via `telemetryEventIds[]` and
   with the intent via `intentId`.

Question: *"What evaluation motivated write with
`resultHash = sha256:9f8e…`?"*

Resolution path:

1. Scan `.write-log.jsonl` for `resultHash == sha256:9f8e…`.
2. Read the entry's `triggeringEvaluationId`; if present, load the
   telemetry record for that `evaluationId`; if absent, the write
   was administrative (unlinked by design, R6).

These queries depend only on schema conformance (R7) and append-only
retention (I9). They do not require any runtime to be active; they
are performed by inspecting the log files directly.

### 13.6 Summary

Correlation is the final brick in the memory safety wall. §2–§8
prevent the writer from corrupting governance; §9 makes snapshots
observable; §10 forces a declared pre-image; §11 ages confidence
gracefully; §12 sandboxes the writer. §13 makes every artifact
reachable from every other for audit — closing the loop without
introducing new authority.

---

## 14. Explicit Write Authorization Model (A-series)

§10 requires an intent with an `actor` string. That string is the
**author** of the intent — who drafted it. The A-series adds a
second, cryptographically verifiable layer: the **authorizer** — who
approved applying it. Author and authorizer are separable roles; the
same person may hold both, but the system models and audits them
independently.

Authorization is realized as a signed **token** that binds:

```
(actor, intentId, preconditionHash, capability, issuedAt, expiresAt)
```

The token is verifiable offline under the actor's registered proof.
The schema is `authorization-token.schema.json`.

### 14.1 Roles and Capability Matrix

Roles are declarative labels assigned in the actor registry (§16).
The capability matrix, stored in `authorization-policy.json`
(shape: `authorization-policy.schema.json`), maps each WriteIntent
`kind` to the roles permitted to sign and whether two-actor
co-signature is required.

Bootstrap (recommended) policy:

| kind              | Permitted roles             | Two-actor | Notes                                                          |
|-------------------|-----------------------------|:---------:|----------------------------------------------------------------|
| `create`          | maintainer                  | no        | New records; reversible via prune.                             |
| `updateStatus`    | maintainer                  | no        | Status / confidence / ttl updates.                             |
| `appendDecision`  | maintainer                  | no        | Append-only history; low blast radius.                         |
| `markInert`       | maintainer, architect       | **yes**   | Constitutional-conflict marking; destructive to scoring.       |
| `revive`          | architect                   | **yes**   | Reverses inert; requires architect-tier judgment (C8).         |
| `prune`           | maintainer, architect       | **yes**   | Archived but highest-impact; require two actors.               |

The bootstrap policy is a recommended baseline; the authoritative
source is whatever `authorization-policy.json` contains at
verification time. Policy changes are themselves authorized writes.

### 14.2 Token Binding (Canonical Signing Payload)

The signature is computed over the UTF-8 bytes of:

```
tokenId | intentId | preconditionHash | actor.actorId |
actor.proofFingerprint | capability | issuedAt | expiresAt
```

Field separator: U+001F (Unit Separator). No trailing separator.
No JSON canonicalization required — the binding is a well-defined
byte string, deterministic across implementations.

### 14.3 Invariants (A-series)

| ID  | Invariant                                                                             |
|-----|---------------------------------------------------------------------------------------|
| A1  | **Mandatory authorization.** Every committed write is gated by at least one verified authorization token. Unauthorized writes are rejected (G-series). |
| A2  | **Author vs authorizer.** The author (intent `actor`) and the authorizer (token `actor`) are separable roles. The schema records both; policy may require them to differ for destructive operations. |
| A3  | **Binding.** A token binds `(tokenId, intentId, preconditionHash, actor.actorId, actor.proofFingerprint, capability, issuedAt, expiresAt)`. A mismatch between any bound field and the corresponding field in the intent or file state ⇒ reject with `authorization_mismatch`. |
| A4  | **Offline verifiability.** A token's `signature` verifies under `actor.proofFingerprint` using `signatureAlgorithm`, with no network dependency. Verification failures ⇒ `signature_invalid`. |
| A5  | **Non-transferable.** A token authorizes exactly one `intentId` and exactly one `capability`. Reuse across different intents is rejected; reuse across different `capability` values is rejected. |
| A6  | **Finite TTL.** `expiresAt − issuedAt` MUST be ≤ `maxTtlMinutes` from the capability rule (default 15 minutes, absolute maximum 60 minutes). Tokens presented after `expiresAt` ⇒ `authorization_expired`. |
| A7  | **Policy-gated capability.** The actor's roles MUST include at least one role listed in the capability rule. Absence ⇒ `role_insufficient`. |
| A8  | **Two-actor principle.** Capabilities marked `twoActor = true` require at least one `counterSignature` from a distinct actor whose roles also satisfy the rule. Same-actor counter-signatures are rejected (`two_actor_required`). |
| A9  | **Revocation is immediate.** A revoked proof or retired actor invalidates tokens at verification time, even if issued before revocation. Past-written log entries remain valid for audit; new writes are rejected with `authorization_revoked`. |
| A10 | **No decision authority.** Authorization tokens never enter `Overall(C)`. Presence, absence, or validity of a token has zero effect on skill decisions or scoring (`decision-engine.md §6.1`). |
| A11 | **No intent mutation.** Authorization does not modify the intent. Author rationale (`WriteIntent.rationale`) and authorizer rationale (implicit in the token + its log entry) are distinct. |
| A12 | **Policy changes are themselves authorized writes.** Modifying `authorization-policy.json` or `actor-registry.json` requires an authorization token that satisfies the policy currently in force. The bootstrap policy is the single exception, explicitly recorded in the initial `changeLog` entry. |

### 14.4 Worked Token Example

A single-actor token authorizing `appendDecision`:

```json
{
  "tokenId": "auth-7c4e1a82-9b3d-4f5e-b2a1-0d8c9e7f3ab1",
  "intentId": "int-2026-04-20-0001",
  "preconditionHash": "sha256:3a4b...e1f0",
  "actor": {
    "actorId": "usr-jjimenez",
    "proofFingerprint": "sha256:9d2b...4c8e",
    "proofMethod": "ssh-ed25519"
  },
  "capability": "appendDecision",
  "issuedAt": "2026-04-20T09:12:45Z",
  "expiresAt": "2026-04-20T09:27:45Z",
  "signature": "MEUCIQD...==",
  "signatureAlgorithm": "ed25519"
}
```

A two-actor token authorizing `prune` would additionally carry a
`counterSignatures[]` entry from a distinct `actorId` with its own
signature over the same binding.

---

## 15. Mandatory Authorization Gate (G-series)

The A-series defines *what* a valid authorization looks like. The
G-series defines *where* and *how* the writer verifies it. The gate
is a single, unbypassable step in the write pipeline.

### 15.1 Gate Position

Extending the pipeline from §10.3:

```
[ maintainer authors intent ]
            │
            ▼
[ schema-validate WriteIntent ]  ── fail ──▶ reject (I1/I5/I12)
            │
            ▼
┌───────────────────────────────────────────────────┐
│ AUTHORIZATION GATE (G-series)                     │
│   1. Load authorization-policy.json               │
│   2. Load actor-registry.json                     │
│   3. Validate token(s) against schema             │
│   4. Verify signature(s) under registered proof   │
│   5. Check binding (A3) and TTL (A6)              │
│   6. Check role(s) against policy (A7)            │
│   7. Enforce two-actor (A8) if required           │
│   8. Reject if revoked / expired / mismatched     │
└───────────────────────────────────────────────────┘
            │  pass                       │  fail
            ▼                             ▼
[ Writer envelope: §12 ]           reject with code
            │                      (authorization_*/signature_invalid
            ▼                      /role_insufficient/etc.)
[ apply mutation atomically ]               │
            │                               ▼
            ▼                  [ append .write-log.jsonl ] (I9)
[ expectedResultHash match? ] ─ no ─▶ rollback
            │
            ▼
[ append .write-log.jsonl ] (I9, with authorizations[])
            │
            ▼
[ emit memory.write_committed ]
```

The gate runs **between** intent schema validation and file access.
No other order is permitted.

### 15.2 Invariants (G-series)

| ID  | Invariant                                                                             |
|-----|---------------------------------------------------------------------------------------|
| G1  | **Fixed position.** The gate runs AFTER intent schema validation (I1) and BEFORE any read or write on `patterns.json`. Reordering is a correctness bug. |
| G2  | **Single path.** The gate is the ONLY path from intent to mutation. No alternate path exists in the writer. |
| G3  | **No bypass.** No flag, environment variable, configuration option, maintenance mode, or debug switch bypasses the gate. Bypass code paths MUST NOT be compiled into the writer. |
| G4  | **Deterministic verdict.** Given `(intent, tokens, policy, registry, current bytes, now)`, the gate produces an identical verdict. |
| G5  | **Always logged.** Every gate evaluation — pass or fail — produces a `.write-log.jsonl` entry with the `authorizations[]` array reflecting what was presented (even if rejected). Silent drops are forbidden. |
| G6  | **Non-blocking to governance.** A gate failure rejects a write but never blocks the evaluation pipeline. `Overall(C)` runs to completion regardless of write outcomes. |
| G7  | **Fail-closed for two-actor.** If the capability requires two actors (A8) and only one valid signature is presented, the gate rejects with `two_actor_required`. There is no "best-effort single-actor" fallback. |
| G8  | **Idempotent.** The same `(intent, tokens, policy snapshot, registry snapshot, current bytes, now)` always yields the same verdict. Re-running the gate does not change the outcome. |
| G9  | **No cached verdicts.** Every write re-verifies tokens from scratch. Prior successful verifications do not authorize future writes. |
| G10 | **Policy/registry snapshot consistency.** The gate loads `authorization-policy.json` and `actor-registry.json` at evaluation time and uses a consistent snapshot of both for the duration of this single gate evaluation. Mid-evaluation policy changes do not affect an in-flight verdict. |

### 15.3 Rejection Semantics

The gate emits precise rejection codes so audit queries can
distinguish failure modes:

| Code                       | Cause                                                                        |
|----------------------------|------------------------------------------------------------------------------|
| `authorization_missing`    | No token presented for an intent that requires one.                          |
| `authorization_expired`    | Token `expiresAt` is in the past at verification time (A6).                  |
| `authorization_mismatch`   | Token's bound fields do not match the intent or current file (A3, A5).       |
| `authorization_revoked`    | Actor is retired or proof fingerprint is revoked (A9, U6).                   |
| `two_actor_required`       | Capability requires co-signature; absent or same-actor counter (A8, G7).     |
| `signature_invalid`        | Signature does not verify under the registered public key (A4).              |
| `role_insufficient`        | Actor's roles do not include any permitted role for this capability (A7).    |
| `policy_violation`         | Catch-all for policy configuration errors (e.g. unknown capability).         |

All rejection codes surface in `write-log-entry.rejectionReason` and
in the corresponding `memory.write_rejected` telemetry event (R8).

### 15.4 Gate Failure ≠ Governance Failure

A gate failure means "this write does not happen." It never means
"the evaluation that motivated this write is invalid." The decision
engine never reads authorization state; a rejected intent leaves
`Overall(C)` untouched (A10, G6).

---

## 16. Actor Definition and Audit (U-series)

The A- and G-series assume a well-defined notion of "actor." The
U-series makes that notion precise: who is registered, what proofs
they hold, how changes to the registry are audited, and what is
stored about each actor.

### 16.1 The `ActorRegistry`

Location: `.claude/memory/actor-registry.json`.
Shape: `actor-registry.schema.json`.

Each entry records:

- `actorId` — stable, non-reassignable, non-PII handle (e.g.
  `usr-jjimenez`). Project-local; not a legal name or email.
- `status` — `active` or `retired`. Retirement is permanent and
  append-only.
- `roles` — capability-granting labels (`maintainer`, `architect`,
  `observer`).
- `proofs[]` — registered authentication materials (public key
  fingerprints or OIDC subjects). At least one required for active
  status.
- `createdAt`, optional `retiredAt`.
- `changeLog[]` — append-only list of registry modifications.

### 16.2 Invariants (U-series)

| ID   | Invariant                                                                             |
|------|---------------------------------------------------------------------------------------|
| U1   | **Stable identity.** `actorId` is assigned once and never reassigned. Uniqueness is enforced at registration; collisions are rejected. |
| U2   | **Non-impersonable.** A signature verifies ONLY under the specific `proofFingerprint` registered for that actor. Signatures produced with unregistered material are rejected with `signature_invalid`. |
| U3   | **Declared roles.** Roles come from the registry, not from the token or the intent. A token naming a role not present in the registry is rejected. |
| U4   | **Authorized registry changes.** Any modification to `actor-registry.json` is itself a write subject to the full pipeline: intent + authorization token + gate. Self-modifying entries are forbidden: `changeLog.by` MUST differ from the entry's `actorId`, except for the initial bootstrap. |
| U5   | **Full actor attribution in audit.** Every `.write-log.jsonl` entry records every actor that participated in the authorization via `authorizations[]`: `tokenId`, `actorId`, `capability`, `proofFingerprint`, `verifiedAt`, and `counterSignature` flag. |
| U6   | **Append-only retirement.** Retiring an actor sets `status = retired` and `retiredAt`; no entries are ever removed. Retired actors cannot sign new tokens, but past signatures remain valid for audit. |
| U7   | **Anonymity forbidden.** Anonymous or placeholder actors are rejected at intent authorship (I12) and at gate verification (A1). An empty or absent `actorId` is malformed. |
| U8   | **Consistency of actor identity.** The `actor.actorId` in the authorization token MUST match at least one of: (a) the `WriteIntent.actor` field when author and authorizer are the same person, or (b) a registered actor distinct from the author when policy requires separation. Inconsistency ⇒ `authorization_mismatch`. |
| U9   | **Audit retention.** `.write-log.jsonl` is append-only, never truncated in place, and never rewritten. Maintainer-initiated compaction MAY roll older entries into a timestamped archive under `.claude/memory/.write-log-archive/`, but the combined archive + live log MUST remain fully reconstructible. |
| U10  | **PII-free audit trail.** Audit artifacts (`.write-log.jsonl`, registry `changeLog`, telemetry) carry only `actorId`, `proofFingerprint`, and `roles`. They MUST NOT record legal names, email addresses, IP addresses, or any other PII. Mapping from `actorId` to real-world identity, if needed, is maintained out-of-band by maintainers and is outside the scope of this system. |

### 16.3 Registry Bootstrap

The initial registry entry is the sole exception to U4 (self-modifying
prohibition): the bootstrap actor registers themselves with an
initial `changeLog` entry where `by` equals the bootstrap actor's
own `actorId` and `authorizationTokenId` is absent. This entry is
the root of trust; all subsequent registry changes are authorized
writes.

The bootstrap is a one-time event. After bootstrap, U4 is strictly
enforced.

### 16.4 Separation of Duties (Operational Guidance)

The authorization model enables (but does not mandate) separation
of duties. Concrete operational patterns:

- **Single-actor, same-person author & authorizer.** Common for
  low-impact writes (`appendDecision`, `updateStatus`). The author
  drafts the intent and signs the token.
- **Same-author, different-authorizer.** The author drafts; a
  distinct actor with appropriate role reviews and signs. Policy
  MAY require this for `markInert`.
- **Two-actor for destructive writes.** `markInert`, `revive`, and
  `prune` require two distinct signatures (A8). This is a hard
  policy requirement, not guidance.

Separation of duties is an operational choice expressed via
`authorization-policy.json`. The system enforces whatever the policy
specifies, no more and no less.

### 16.5 What Authorization Does Not Cover

- **Governance decisions.** Authorization gates writes; it does not
  gate skill output, scoring, or `Overall(C)`. A rejected write
  leaves governance behavior unchanged (A10, G6).
- **Intent authorship.** The intent's `actor` field records the
  author. Authorship is not cryptographically verified; it is a
  self-declaration. Only the authorization token carries
  verifiable identity (A4, U2).
- **Read access.** Memory is readable by anyone who can read the
  filesystem. Authorization applies only to writes. Read-side
  invariants (T1–T10, V1–V10, D1–D10) are not gated by tokens.
- **Non-memory actions.** The authorization model is scoped to
  memory writes. Other governance actions (editing source,
  committing code, modifying CLAUDE.md) are out of scope for this
  document and governed elsewhere.

---

## Document Summary

| § | Concern                         | Invariants   | Artifacts                                          |
|---|---------------------------------|--------------|----------------------------------------------------|
| 2 | Writer Phase boundary           | W1–W12       | —                                                  |
| 3 | Temporal consistency            | T1–T10       | —                                                  |
| 4 | Conflict resolution             | C1–C10       | —                                                  |
| 5 | Saturation & pruning            | S1–S10, P1–P5| `.archive/`                                        |
| 9 | Snapshot visibility             | V1–V10       | `snapshot-descriptor.schema.json`                  |
| 10| Write intent declaration        | I1–I12       | `write-intent.schema.json`                         |
| 11| Confidence decay                | D1–D10       | (read-side transformation)                         |
| 12| Write execution isolation       | X1–X14       | —                                                  |
| 13| End-to-end correlation          | R1–R14       | `write-log-entry.schema.json`                      |
| 14| Authorization model             | A1–A12       | `authorization-token.schema.json`, `authorization-policy.schema.json` |
| 15| Authorization gate              | G1–G10       | (pipeline position)                                |
| 16| Actor identity + audit          | U1–U10       | `actor-registry.schema.json`                       |

**Total: 139 invariants, 13 concern areas, 6 normative schemas.**
Authority order remains: Constitution (A–D) > Skills (J, K) >
Runtime (passive) > Memory. No invariant added in §14–§16 elevates
memory or authorization above any layer above it; all new artifacts
are audit and gating metadata, never decision inputs.

