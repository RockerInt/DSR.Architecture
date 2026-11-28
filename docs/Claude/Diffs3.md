# Diffs 3 — Memory Writer Shadow Mode Activation (Policy-Present Re-Run)

**Date:** 2026-04-20
**Scope:** All filesystem changes produced by the v2 shadow-mode run.

The v2 shadow run is **purely additive**. No existing file is modified
in place except `.claude/memory/.write-log.jsonl`, which is append-only
per schema and invariant I9. No existing file is deleted.

---

## Summary Table

| File | Change Type | Lines Added | Lines Removed | Category |
|---|---|---:|---:|---|
| `.claude/memory/.write-log.jsonl` | **Appended** | 3 | 0 | Runtime log artifact |
| `.claude/memory/patterns.json` | **Unchanged** | 0 | 0 | — (byte-identical, SHA-256 verified) |
| `.claude/memory/authorization-policy.json` | **Unchanged** | 0 | 0 | Installed by ExecutionLog4 bootstrap |
| `.claude/memory/actor-registry.json` | **Unchanged** | 0 | 0 | Installed by ExecutionLog4 bootstrap |
| `docs/Claude/ExecutionLog3.md` | **Overwritten** | ~300 | ~300 | Documentation (regenerated for v2) |
| `docs/Claude/Diffs3.md` | **Overwritten** (this file) | (self) | (prior) | Documentation |
| `docs/Claude/GeneratedFiles3.md` | **Overwritten** | ~50 | ~50 | Documentation |
| `docs/Claude/SafetySummary3.md` | **Overwritten** | ~130 | ~130 | Documentation |

Total: 1 appended runtime artifact + 4 regenerated doc files. No
deletions. No in-place edits to schemas, skills, runtime, or
governance sources.

---

## 1. `.claude/memory/.write-log.jsonl` (appended)

Append-only shadow log. Three new lines per
`write-log-entry.schema.json`. Lines 1–3 from the v1 run are preserved
unchanged (see I9, T6 — no retroactive mutation).

```diff
  {"logEntryId":"wlog-37517e5f-3dc6-6819-f61f-5a7bb8ace001", ... "outcome":"rejected","rejectionReason":"policy_violation", ... }
  {"logEntryId":"wlog-37517e5f-3dc6-6819-f61f-5a7bb8ace002", ... "outcome":"rejected","rejectionReason":"policy_violation", ... }
  {"logEntryId":"wlog-37517e5f-3dc6-6819-f61f-5a7bb8ace003", ... "outcome":"rejected","rejectionReason":"policy_violation", ... }
+ {"logEntryId":"wlog-37517e5f-3dc6-6819-f61f-5a7bb8ace101","intentId":"shadow-run2-20260420-001","triggeringEvaluationId":"eval-37517e5f-3dc6-6819-f61f-5a7bb8ace193","outcome":"rejected","recordedAt":"2026-04-20T00:00:00Z","preconditionHash":"sha256:37517e5f3dc66819f61f5a7bb8ace1921282415f10551d2defa5c3eb0985b570","rejectionReason":"io_error","intentKind":"create","targetPattern":"DSR_DEP_001","actor":"usr-shadow-simulator","authorizations":[{"tokenId":"auth-73c58750-1cfe-f957-e242-d6a16c47f101","actorId":"usr-shadow-simulator","capability":"create","proofFingerprint":"sha256:13de4364f51581ae9f418e3711ab23db38e4fef6b1e679d2f0eb54c854e0f896","verifiedAt":"2026-04-20T00:00:00Z","counterSignature":false}],"telemetryEventIds":[]}
+ {"logEntryId":"wlog-37517e5f-3dc6-6819-f61f-5a7bb8ace102","intentId":"shadow-run2-20260420-002","triggeringEvaluationId":"eval-37517e5f-3dc6-6819-f61f-5a7bb8ace193","outcome":"rejected","recordedAt":"2026-04-20T00:00:00Z","preconditionHash":"sha256:37517e5f3dc66819f61f5a7bb8ace1921282415f10551d2defa5c3eb0985b570","rejectionReason":"io_error","intentKind":"create","targetPattern":"DSR_DEP_002","actor":"usr-shadow-simulator","authorizations":[{"tokenId":"auth-73c58750-1cfe-f957-e242-d6a16c47f102","actorId":"usr-shadow-simulator","capability":"create","proofFingerprint":"sha256:13de4364f51581ae9f418e3711ab23db38e4fef6b1e679d2f0eb54c854e0f896","verifiedAt":"2026-04-20T00:00:00Z","counterSignature":false}],"telemetryEventIds":[]}
+ {"logEntryId":"wlog-37517e5f-3dc6-6819-f61f-5a7bb8ace103","intentId":"shadow-run2-20260420-003","triggeringEvaluationId":"eval-37517e5f-3dc6-6819-f61f-5a7bb8ace193","outcome":"rejected","recordedAt":"2026-04-20T00:00:00Z","preconditionHash":"sha256:37517e5f3dc66819f61f5a7bb8ace1921282415f10551d2defa5c3eb0985b570","rejectionReason":"io_error","intentKind":"create","targetPattern":"DSR_DEP_003","actor":"usr-shadow-simulator","authorizations":[{"tokenId":"auth-73c58750-1cfe-f957-e242-d6a16c47f103","actorId":"usr-shadow-simulator","capability":"create","proofFingerprint":"sha256:13de4364f51581ae9f418e3711ab23db38e4fef6b1e679d2f0eb54c854e0f896","verifiedAt":"2026-04-20T00:00:00Z","counterSignature":false}],"telemetryEventIds":[]}
```

**Rationale:**

- Each new line satisfies `write-log-entry.schema.json` (required
  fields, patterns, `if/then` branch enforcing `rejectionReason` on
  `outcome=rejected`).
- New IDs occupy a non-overlapping range (`…ace101`…`…ace103`) vs the
  v1 range (`…ace001`…`…ace003`). R12 (unique logEntryId) holds.
- `actor = usr-shadow-simulator` and shared `proofFingerprint` link
  back to the single entry in `actor-registry.json`, proving each
  token's authenticity before the shadow I/O suppressor short-circuits
  the write.
- `rejectionReason: io_error` distinguishes v2 rejections (shadow I/O
  suppression, *after* gate pass) from v1 rejections
  (`policy_violation`, *before* gate pass).
- The file remains valid JSONL; every existing byte in lines 1–3 is
  preserved (I9 append-only, T6 no retroactive mutation).

---

## 2. `.claude/memory/patterns.json` (UNCHANGED — verification diff)

```diff
  (no change)
```

SHA-256 pre-run and post-run:
`37517e5f3dc66819f61f5a7bb8ace1921282415f10551d2defa5c3eb0985b570`.
File size: 3 bytes (`[]\n`). The byte-identical guarantee is the
central safety property of shadow mode.

Verification command (re-runnable):

```sh
shasum -a 256 .claude/memory/patterns.json
# → 37517e5f3dc66819f61f5a7bb8ace1921282415f10551d2defa5c3eb0985b570
```

---

## 3. `.claude/memory/authorization-policy.json` (UNCHANGED)

```diff
  (no change)
```

Installed by the ExecutionLog4 bootstrap. Shadow mode is a **consumer**
of this policy, never an author. Byte-identical to its bootstrap state.

---

## 4. `.claude/memory/actor-registry.json` (UNCHANGED)

```diff
  (no change)
```

Installed by the ExecutionLog4 bootstrap. Shadow mode is a **consumer**
of this registry, never an author. Byte-identical to its bootstrap
state.

---

## 5. `docs/Claude/ExecutionLog3.md` (overwritten)

Structured execution log for the v2 shadow run. Covers:

- Pre-flight snapshot capture with SHA-256 verification.
- Candidate detection methodology (CLAUDE.md §J debt items).
- `WriteIntent` construction with a worked example using the new `shadow-run2-…` intent IDs.
- Pipeline stages executed: validation (PASS), authorization gate (PASS under v2 policy), isolation envelope (entered but not realized on disk), write simulation (log-only with `io_error`).
- Log output table for the v2 block.
- Invariant observance across W / T / C / S / P / V / I / D / X / R / A / G / U families, explicitly contrasting v1 (fail-closed) with v2 (authorized pass-through).
- Determinism and behavior-change checks.
- Rollback instructions specific to v2 (preserves v1 log entries).

No executable code introduced.

---

## 6. `docs/Claude/Diffs3.md` (this file, overwritten)

Consolidated diff record for the v2 shadow-mode activation.

---

## 7. `docs/Claude/GeneratedFiles3.md` (overwritten)

Per-file enumeration of every artifact produced by this v2 run, with
purpose and schema mapping.

---

## 8. `docs/Claude/SafetySummary3.md` (overwritten)

Safety argument for why the v2 shadow run is non-invasive, with explicit
proofs against each `CRITICAL CONSTRAINT` in the activation prompt and
each authority-order guarantee in `CLAUDE.md`.

---

## Files Considered and NOT Modified

| File | Reason for non-modification |
|---|---|
| `.claude/memory/patterns.json` | Critical constraint #1 — byte-identical required. |
| `.claude/memory/authorization-policy.json` | Read-only input to shadow gate. |
| `.claude/memory/actor-registry.json` | Read-only input to shadow gate. |
| `.claude/memory/schema.json`, `*.schema.json` | Schemas are the contract shadow mode consumes; shadow mode is not an author. |
| `.claude/memory/write-safety.md`, `lifecycle.md` | Authoritative specifications; unmodified. |
| `.claude/runtime/**` | Runtime passive-mode definitions; unchanged. |
| `.claude/skills/**` | No skill file touched; decisions cannot change. |
| `.claude/telemetry/**` | Telemetry emission spec unchanged; shadow log is local. |
| `.claude/settings*.json` | No hook added; no automation introduced. |
| `CLAUDE.md`, `ARCHITECTURE_BACKLOG.md`, `DEPRECATIONS.md` | Governance artifacts; untouched. |
| `src/**`, `tests/**` | Out of scope. |

---

## Verification

```sh
# patterns.json byte-identical
shasum -a 256 .claude/memory/patterns.json
# → 37517e5f3dc66819f61f5a7bb8ace1921282415f10551d2defa5c3eb0985b570

# write-log populated and append-only (6 lines: 3 v1 + 3 v2)
wc -l .claude/memory/.write-log.jsonl
# → 6

# only runtime change outside docs is the log append
git status .claude/
# → only .claude/memory/.write-log.jsonl modified (untracked lines appended)
```
