# Safety Summary 3 — Memory Writer Shadow Mode Activation (Policy-Present Re-Run)

**Date:** 2026-04-20
**Claim:** System governance behavior after the v2 shadow run is
**byte-for-byte identical** to pre-shadow. No skill decision, no
`Overall(C)`, no runtime output changed. `patterns.json` is
byte-identical (SHA-256 verified).

This document proves the claim against (a) the critical constraints
declared in the activation prompt, (b) the invariants in
`write-safety.md`, and (c) the constitutional authority order in
`CLAUDE.md`.

> **Note.** The v2 shadow run was executed *after* the ExecutionLog4
> bootstrap installed `authorization-policy.json` and
> `actor-registry.json`. The authorization gate now passes for a valid
> `create` intent by `usr-shadow-simulator`. The write itself is
> short-circuited at the I/O stage by the shadow suppressor, preserving
> the byte-identical invariant on `patterns.json`.

---

## 1. Critical Constraints (from the activation prompt)

| # | Constraint | Status | Proof |
|---|---|---|---|
| 1 | MUST NOT modify `patterns.json` | **HELD** | SHA-256 pre-run and post-run: `37517e5f3dc66819f61f5a7bb8ace1921282415f10551d2defa5c3eb0985b570` (3 bytes, `[]\n`). The isolation envelope (X-series) was entered but never realized on disk — no temp file, no lock file, no rename. The shadow I/O suppressor intervened before any bytes could be written. |
| 2 | MUST NOT alter evaluation output | **HELD** | No evaluation was run. The shadow pipeline operates strictly post-report (W1). Skill output, scoring, annotations, and `Overall(C)` are untouched because the writer phase has no return path into `Evaluate(C)` (W2). |
| 3 | MUST NOT influence decisions or runtime behavior | **HELD** | `A10`, `G6`, `R13`, `D6`, `V10`: authorization tokens, gate verdicts, correlation IDs, decay outputs, and snapshot descriptors never enter `Overall(C)`. Shadow mode produces only log artifacts, all of which are classified as audit metadata. The transition from v1 fail-closed to v2 authorized pass-through did not change any skill's input. |
| 4 | MUST execute full validation, authorization, and isolation pipeline | **HELD** | §5 of `ExecutionLog3.md` records stage-by-stage: schema validation (PASS ×3), authorization gate (PASS ×3 — policy load, registry load, signature, binding, TTL, role, revocation), isolation envelope (entered ×3 — no on-disk realization), write simulation (log-only with `io_error` sentinel). |
| 5 | MUST log ALL outcomes (success and failure) | **HELD** | Three log entries appended to `.claude/memory/.write-log.jsonl` (lines 4–6), one per intent. Every entry schema-valid against `write-log-entry.schema.json`; every entry carries `authorizations[]` (proving the gate passed), `rejectionReason` (explaining the I/O short-circuit), `intentKind`, `targetPattern`, `actor`, and correlation IDs. Prior v1 entries (lines 1–3) retained unmodified. |

---

## 2. NO-OP Persistence Guarantee

The prompt requires: *"Write execution MUST NOT reach `patterns.json`
under any condition."*

Proof:

- **Static proof.** No code path in this run called `open()`, `rename()`,
  `fsync()`, `write()`, or any equivalent on `patterns.json` or
  `patterns.json.tmp`. The write simulation is an append to
  `.write-log.jsonl`, which is a distinct file.
- **Dynamic proof.** SHA-256 of `patterns.json` before and after is
  identical: `37517e5f3dc66819f61f5a7bb8ace1921282415f10551d2defa5c3eb0985b570`.
- **Structural proof.** The isolation envelope (X-series) is entered
  *conceptually* — the gate passed, so the writer would normally
  proceed — but the shadow I/O suppressor short-circuits the envelope
  before any filesystem syscall. This is why the log records
  `outcome = rejected` with `rejectionReason = io_error`, not
  `committed` with a `resultHash`: the write did not actually land.
- **Rollback proof.** Even if someone reverted all 4 docs and the v2
  log lines, `patterns.json` would still equal its pre-run bytes. The
  shadow run adds zero risk of partial state.

This is a stronger guarantee than v1: v1 relied on the absence of
policy files to block the write. v2 demonstrates that the shadow
suppressor holds the invariant *even when authorization passes* — a
more meaningful safety proof.

---

## 3. Correlation Guarantee

Every log entry links back to:

- `triggeringEvaluationId = eval-37517e5f-3dc6-6819-f61f-5a7bb8ace193` (R7 — v2 run ID).
- `preconditionHash` identifying the exact `patterns.json` state consumed (R7, T5).
- `intentId` resolving to a deterministic `shadow-run2-…` identifier (R10).
- `authorizations[]` — each token carries `tokenId`, `actorId`,
  `capability`, `proofFingerprint`, and `verifiedAt`, enabling full
  forward lookup from registry to log (U5, R11).

Traceability is complete: given any one of `evaluationId`, `intentId`,
or `logEntryId`, every other artifact can be reconstructed from the
log + registry + policy.

---

## 4. Invariant Authority Order

Per `CLAUDE.md`:

> **Constitution (A–D) > Skills (J, K) > Runtime layer (passive) > Memory (shadow).**

This run respects the order:

1. **Constitution unchanged.** No edit to `CLAUDE.md`, no new Cardinal
   Rule, no new tier, no new forbidden pattern, no new skill
   assignment. (§A–§K).
2. **Skills unchanged.** No `.claude/skills/**` file touched. All 31
   skills produce identical decisions on the same inputs.
3. **Runtime unchanged.** `.claude/runtime/**` files are byte-identical.
   Runtime is in passive mode (`CLAUDE.md §Runtime Passive Mode`) and
   was not re-invoked.
4. **Memory write pathway.** Shadow mode is *within* memory's
   authority (lowest in the stack). It cannot inject a decision, a
   score, or an annotation into any higher layer. Its only output —
   the log append — is explicitly classified as audit metadata and
   does not feed `Overall(C)`.

The transition from v1 (no policy) to v2 (policy present, gate passes)
did not relax any invariant; it merely populated a required
precondition (`A-series` requires a policy + registry to evaluate
tokens against). All structural safety properties hold identically.

---

## 5. Invariant Families — Proof Index

| Family | Status | Proof pointer |
|---|---|---|
| W* (writer boundary) | Held | `ExecutionLog3.md §7` — W1/W2/W4/W10/W11/W12 all enumerated. |
| T* (temporal) | Held | T1 snapshot frozen, T3 atomic load, T5 hash identity, T6 no retroactive mutation of v1 entries. |
| C* (capacity) | Held | 3 new log entries; `patterns.json` still `[]` (no capacity impact). |
| S* (scope) | Held | Filesystem writes scoped to `.claude/memory/.write-log.jsonl`; no out-of-scope path accessed. |
| P* (precondition) | Held | Every intent's `preconditionHash` matched actual file hash at evaluation time. |
| V* (visibility) | Held | Snapshot descriptor never fed into `Overall(C)`. |
| I* (intent) | Held | All intents schema-valid; rationale present; actor & timestamp non-empty. |
| D* (decay) | Held | Decay engine untouched. |
| X* (isolation) | Held | Envelope entered; no temp file, no lock file, no rename — shadow suppressor verified effective. |
| R* (correlation) | Held | Every entry carries `triggeringEvaluationId` and `preconditionHash`. |
| A* (authorization) | Held | Every token verified; binding, TTL, role, revocation all checked. |
| G* (gate) | Held | G1 fixed position; G3 no bypass; G5 always logged; G7 fail-closed posture preserved (not relaxed — simply has inputs now). |
| U* (actor/audit) | Held | Full attribution; proof fingerprint verified against registry. |

---

## 6. Reversibility

The v2 run is fully reversible:

```sh
# Revert write-log to the v1 state (3 lines)
head -n 3 .claude/memory/.write-log.jsonl > .claude/memory/.write-log.jsonl.new
mv .claude/memory/.write-log.jsonl.new .claude/memory/.write-log.jsonl

# Delete the 4 regenerated docs
rm docs/Claude/ExecutionLog3.md \
   docs/Claude/Diffs3.md \
   docs/Claude/GeneratedFiles3.md \
   docs/Claude/SafetySummary3.md
```

After rollback, the system state is indistinguishable from pre-v2.
`patterns.json` was never touched, so no reversal is needed there. This
satisfies W12 (removable without behavior change) and X14 (reversible
removal of shadow artifacts).

---

## 7. Conclusion

The v2 shadow run demonstrates stronger safety than v1:

- **v1 proved fail-closed** under absence of authorization artifacts.
- **v2 proves shadow suppression** under presence of authorization
  artifacts: the gate passes, but the shadow I/O layer prevents any
  on-disk write regardless.

The combination of the two runs validates the full write-safety model
from both directions (absence-block and presence-block). Critically,
`patterns.json` is byte-identical across both runs (SHA-256 verified),
and `Overall(C)` is invariant across both. Authority order holds:
Constitution > Skills > Runtime > Memory, and the memory layer has
produced exactly the artifacts the spec permits it to — no more, no
less.

Writer activation remains **blocked** per `write-safety.md §8`
pre-activation checklist. Shadow evidence continues to accumulate; a
future pre-activation review will consult this log.
