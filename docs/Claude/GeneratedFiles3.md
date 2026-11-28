# Generated Files 3 — Memory Writer Shadow Mode Activation (Policy-Present Re-Run)

**Date:** 2026-04-20
**Scope:** Complete enumeration of every filesystem artifact produced
by the v2 shadow run.

All artifacts are additive or append-only. No existing file was
overwritten in-place except the four documentation files, which are
regenerations of their prior v1 content for this v2 run. No schema,
skill, runtime, or governance source file was altered.

---

## 1. Runtime Artifacts

### 1.1 `.claude/memory/.write-log.jsonl` (appended, +3 lines)

| Property | Value |
|---|---|
| Change type | **Append** (append-only per I9; prior 3 v1 lines preserved) |
| Lines before | 3 (v1 rejections, `policy_violation`) |
| Lines after | 6 (v1 + v2 block) |
| Schema | `.claude/memory/write-log-entry.schema.json` |
| Purpose | Auditable record of every intent that reached the shadow pipeline, including gate-pass evidence |
| Determinism | IDs derived from snapshot hash prefix `37517e5f-3dc6-6819-f61f-5a7bb8ace10x` |

New entries (v2 block):

| logEntryId | intentId | outcome | rejectionReason | targetPattern |
|---|---|---|---|---|
| `wlog-37517e5f-3dc6-6819-f61f-5a7bb8ace101` | `shadow-run2-20260420-001` | `rejected` | `io_error` | `DSR_DEP_001` |
| `wlog-37517e5f-3dc6-6819-f61f-5a7bb8ace102` | `shadow-run2-20260420-002` | `rejected` | `io_error` | `DSR_DEP_002` |
| `wlog-37517e5f-3dc6-6819-f61f-5a7bb8ace103` | `shadow-run2-20260420-003` | `rejected` | `io_error` | `DSR_DEP_003` |

---

## 2. Documentation Artifacts

### 2.1 `docs/Claude/ExecutionLog3.md` (regenerated)

| Property | Value |
|---|---|
| Change type | Overwrite (was the v1 execution log; now regenerated for v2) |
| Approximate lines | ~300 |
| Purpose | Stage-by-stage narrative of the v2 shadow run, with explicit contrast to the v1 gate-rejected run |
| Consumes | `write-safety.md`, `write-intent.schema.json`, `write-log-entry.schema.json`, `authorization-policy.json`, `actor-registry.json`, `ExecutionLog4.md` |
| Produces | Human-readable audit trail referenced by this file and `SafetySummary3.md` |

### 2.2 `docs/Claude/Diffs3.md` (regenerated)

| Property | Value |
|---|---|
| Change type | Overwrite |
| Approximate lines | ~150 |
| Purpose | Complete per-file diff record for the v2 run, with explicit "unchanged" verifications |
| Unit of change | Files, not hunks (shadow mode produces whole-file append + new docs) |

### 2.3 `docs/Claude/GeneratedFiles3.md` (this file, regenerated)

| Property | Value |
|---|---|
| Change type | Overwrite |
| Approximate lines | ~80 |
| Purpose | Machine-verifiable inventory of artifacts, organized by category and schema |

### 2.4 `docs/Claude/SafetySummary3.md` (regenerated)

| Property | Value |
|---|---|
| Change type | Overwrite |
| Approximate lines | ~130 |
| Purpose | Formal safety argument: maps each of the 5 critical constraints and the cardinal invariant families to concrete observable proofs |

---

## 3. Classification by Authority Layer

| Layer | Files produced | Files modified | Files unchanged |
|---|---|---|---|
| Constitution (`CLAUDE.md`) | 0 | 0 | 1 (unchanged) |
| Skills (`.claude/skills/**`) | 0 | 0 | (all unchanged) |
| Runtime (`.claude/runtime/**`) | 0 | 0 | (all unchanged) |
| Memory (`.claude/memory/**`) | 0 | 1 (log append) | `patterns.json` byte-identical; schemas & policies untouched |
| Telemetry (`.claude/telemetry/**`) | 0 | 0 | (all unchanged) |
| Documentation (`docs/Claude/**`) | 0 new, 4 regenerated | 4 | — |
| Source / Tests (`src/**`, `tests/**`) | 0 | 0 | (out of scope) |

---

## 4. Total Footprint

| Metric | Value |
|---|---|
| New files created | 0 |
| Files regenerated (documentation) | 4 |
| Files with appends (schema-permitted, append-only) | 1 (`.write-log.jsonl`) |
| Files modified in-place | 0 |
| Files deleted | 0 |
| Bytes added to `patterns.json` | 0 (byte-identical) |
| Bytes added to `.write-log.jsonl` | 3 JSONL lines (v2 block) |
| Telemetry events emitted | 0 (shadow is log-local) |

---

## 5. Reproducibility

Every artifact in this list is reproducible from:

1. `snapshot_hash = sha256:37517e5f3dc66819f61f5a7bb8ace1921282415f10551d2defa5c3eb0985b570`
2. Candidate set = top 3 items in `CLAUDE.md §J` Known Architectural Debt.
3. `authorization-policy.json` + `actor-registry.json` at their post-bootstrap content (see `ExecutionLog4.md`).
4. Fixed timestamps `2026-04-20T00:00:00Z`.

Running the shadow pipeline again under the same inputs yields
byte-identical log lines (T5, V2, determinism §8 of `ExecutionLog3.md`).
