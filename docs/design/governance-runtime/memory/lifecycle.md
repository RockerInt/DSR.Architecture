# Memory Lifecycle (Advisory)

> **Status:** Governed lifecycle for the advisory memory store. Memory
> is a **supporting signal**, never a source of truth, and **never**
> overrides skill decisions or cardinal rules.

---

## 1. Scope

`.claude/memory/patterns.json` holds pattern records conforming to
`schema.json`. Records capture:

- Which patterns have been seen.
- How often they appeared.
- Whether a maintainer accepted or dismissed them.

Memory **informs** ranking and presentation. It does **not**:

- Approve or reject changes.
- Suppress skill findings.
- Replace `DEPRECATIONS.md`, `ARCHITECTURE_BACKLOG.md`, or any
  authoritative document.

---

## 2. TTL

Each record carries `ttlDays` (default **60**, allowed range
**30–90**).

- **30 days** — fast-moving rules (naming, ergonomics, noise filters).
- **60 days** — default; broad enough to capture re-occurrence,
  short enough to avoid staleness.
- **90 days** — slow-moving architectural patterns.

Once `lastSeen + ttlDays < now`, the record is **expired**. Expired
records are ignored by the runtime. They may be pruned (see §4) or
retained for audit.

---

## 3. Invalidation Triggers

A record is **invalidated early** (ignored before its TTL expires) when
any of:

1. **TargetFramework change.** If `invalidation.targetFramework` is
   set and the solution's `TargetFramework` no longer matches, the
   record is invalidated. Rationale: framework upgrades often change
   what is idiomatic or safe.
2. **Skill version change.** If any skill listed in
   `invalidation.skillVersions` has a different version, the record
   is invalidated. Rationale: updated skills may detect new cases or
   correct old ones.
3. **Manual refresh.** A maintainer may mark a record invalid by
   deleting it or setting `lastSeen` to a past date. Manual overrides
   are always permitted.
4. **Conflict with current skill output.** If a skill now reports a
   different `rule_id` or `decision` for the same pattern, the stored
   record is treated as stale; the skill output is authoritative.

---

## 4. Pruning

Pruning is **manual** by default. Recommended cadence:

- Monthly review of expired records.
- Delete or archive records that are no longer relevant.
- Do not auto-prune — the runtime never writes to `patterns.json`.

Because memory is write-gated by maintainers, the runtime cannot
accumulate stale entries on its own.

---

## 5. Write Path

The runtime **does not write** to memory. All writes are human-initiated
or performed by a maintainer-approved tool outside this layer.

Write-path guidance:

1. When a maintainer accepts or dismisses a finding, append an entry
   to `decisions[]` and update `status`, `lastSeen`, and `frequency`.
2. Preserve the full history — `decisions[]` is append-only.
3. Validate every write against `schema.json`.

Until a maintainer-approved write tool is introduced, `patterns.json`
remains an empty array. This is the intended v1 state.

**Safety preconditions.** Before any writer is activated, the invariants
in `write-safety.md` (W/T/C/S/P/V/I/D/X/R/A/G/U series, §1–§16) MUST
hold. That document defines the explicit write boundary, snapshot-based
temporal consistency, conflict resolution between memory, skills, and
the constitution, saturation / pruning rules, snapshot visibility
(§9, V-series), explicit write intent declarations
(§10, I-series, `write-intent.schema.json`), the time-based confidence
decay model (§11, D-series), the write execution isolation envelope
(§12, X-series), end-to-end correlation across evaluation, memory, and
telemetry (§13, R-series), the explicit write authorization model
(§14, A-series, `authorization-token.schema.json`,
`authorization-policy.schema.json`), the mandatory authorization gate
(§15, G-series), and actor identity + audit requirements
(§16, U-series, `actor-registry.schema.json`). Snapshot descriptors
are specified by `snapshot-descriptor.schema.json`; write-log entries
by `write-log-entry.schema.json`. Activation is gated on the
pre-activation checklist in `write-safety.md §8` — currently **139
invariants** across 13 families.

---

## 6. Read Path

The runtime **reads** memory to:

- Compute `historical_signal` in `scoring-model.md`.
- Mark findings as `historically_accepted` for presentation
  (see `signal-processing.md`).
- Surface "previously dismissed — revisit rationale" context in
  conflict resolution.

The runtime **must**:

- Treat missing entries as neutral (`historical_signal = 1.0`).
- Tolerate malformed entries: skip invalid records, emit telemetry
  event `memory.record_invalid`, continue processing.
- Never modify memory on the read path.

---

## 7. Hard Guarantees

1. **Memory never overrides rules.** A governance `REJECT` stands
   regardless of memory state.
2. **Memory never suppresses findings.** A previously accepted pattern
   still surfaces; it is only down-weighted in presentation.
3. **Memory is reversible.** Deleting `patterns.json` (or resetting to
   `[]`) restores the pre-memory behavior.
4. **Memory is auditable.** Every decision carries a timestamp and
   reason.
5. **Memory is optional.** If the file is missing, the runtime behaves
   as if it contained `[]`.
