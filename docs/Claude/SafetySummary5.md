# Safety Summary 5 — Candidate Detection Redesign

**Date:** 2026-04-20
**Scope:** Proves that the candidate detection redesign documented in
`ExecutionLog5.md` preserves every governance invariant, every
`write-safety.md` invariant, and the runtime passive-mode contract.

---

## 1. What the redesign changes — in one sentence

It changes **the source from which the Memory Writer's candidate
stream is drawn** (from the static `CLAUDE.md §J` debt list to live
skill findings, repeated violations, high-severity patterns, and
cross-file consistency signals) and adds a conjunctive inclusion gate,
six deterministic filters, a round-trippable dedup rule, and a bounded
evidence window.

**That is the entire change.** Nothing else is touched.

---

## 2. What the redesign does NOT change

| Concern | Verification |
|---|---|
| `write-safety.md` | File not modified. All 139 invariants (W1–W12, T1–T10, C1–C10, S1–S10, P1–P5, V1–V10, I1–I12, D1–D10, X1–X14, R1–R14, A1–A12, G1–G10, U1–U10) are preserved by construction — the redesign operates **before** `WriteIntent` exists, outside the Writer Phase entirely. |
| Authorization system | `authorization-policy.json`, `actor-registry.json`, and all A/G/U-series schemas untouched. The gate's behavior (PASS for `create`/`maintainer`, fail-closed for all other capabilities) is identical. |
| Runtime passive mode | `.claude/runtime/**` untouched. Memory is still advisory; `historical_signal` is still read-only; the decision pillar still consumes zero bytes from memory. |
| Decision logic | `Overall(C)` computation is unchanged. Skill outputs are unchanged. The final report template in `signal-processing.md §8` is unchanged. |
| Persistence | `patterns.json` remains `[]`. The shadow-mode I/O suppression at step X10 of the isolation envelope is still active. No capability bit has been flipped. |
| Pipeline stages | Validate → authorize → isolate → write — same order, same schemas, same gate. Only the **producer** upstream of stage 1 is re-specified. |

---

## 3. Invariant-by-invariant preservation argument

### 3.1 Writer boundary (W-series, `write-safety.md §2`)

| Inv. | Claim | Why it holds |
|---|---|---|
| W1 | Post-report | Detector runs *before* `WriteIntent` construction; writer still runs after `Overall(C)`. |
| W2 | No evaluation feedback | Detector reads skill findings and telemetry. It does not mutate either, and its output is never consumed by `Overall(C)`. |
| W3 | Explicit authorization | Each candidate that becomes an intent still requires a signed authorization token — unchanged. |
| W4 | Transactional | Detector produces no file mutation at all. Writer's atomic-rename semantics unchanged. |
| W5 | Idempotent by command | Same inputs (findings, telemetry window, snapshot hash) → same candidates → same intents → same writer outcome. |
| W6–W12 | Bounded / non-recursive / decision-isolated / handle separation / human-initiated / auditability / removable | All preserved — the detector does not touch file handles, does not call skills, does not write, and is fully deletable. |

### 3.2 Temporal consistency (T-series, `write-safety.md §3`)

| Inv. | Claim | Why it holds |
|---|---|---|
| T1 | Snapshot freezing | The detector reads `patterns.json` only through the same snapshot (for the "not-already-in-memory" check) — identified by `snapshotHash` in the candidate record. |
| T4 | Monotonic `lastSeen` | `evidence.lastSeen = max(...)` across the evidence window is monotonic by construction. |
| T5 | Hash identity ⇒ identical effects | Candidate set is a pure function of `(F, telemetry_window_hash, snapshot_hash)`. Same triple → same candidate list. |
| T7 | No cross-snapshot leakage | Each evaluation re-runs the detector against a fresh snapshot. No detector state persists across evaluations. |
| T9 | Snapshot failure is neutral | If memory snapshot fails, the detector proceeds with "lookupResult = absent"; governance unaffected (neutral, consistent with existing T9 behavior). |
| T10 | No read-modify-write in evaluation | Detector only reads; any write remains a maintainer-initiated, out-of-evaluation act. |

### 3.3 Conflict resolution (C-series, `write-safety.md §4`)

| Inv. | Claim | Why it holds |
|---|---|---|
| C1 | Skills > Memory | Reinforced: candidates are now sourced from skill output. If memory disagrees, the skill wins (which is the whole point of the redesign). |
| C2 | Constitution > Memory | F-5 filter downgrades any mutation that would mark a Cardinal Rule violation as `accepted`; a cardinal-conflicting record cannot be produced via this detector. |
| C3 | Append-only history | Detector never writes to `decisions[]`. |
| C6 | No decision mutation | Detector cannot promote, demote, or rename any skill's decision enum. `filterTrace` is metadata, not a verdict. |

### 3.4 Saturation (S-series), Prune (P-series)

Detector does not prune and does not delete. F-6 emits a
`memory.saturation_warning` advisory and **excludes** the candidate
from the current run — it never forces a write, so no saturation
response matrix cell changes.

### 3.5 Snapshot visibility (V-series, §9)

Every candidate carries `notAlreadyInMemoryProof.snapshotHash`, which
is the exact `SnapshotDescriptor.hash` at evaluation start. V1, V2,
V5, V10 all hold — the descriptor is still emitted once, is still
deterministic, and is still invisible to `Overall(C)`.

### 3.6 Write intent (I-series, §10)

The candidate is the **input** to `WriteIntent`, not a substitute for
it. Every intent still:

- Is human-authored (I1 / I4) — the maintainer reviews the candidate
  and constructs an intent with explicit rationale.
- Carries `preconditionHash` matching the snapshot (I3).
- Is schema-validated against `write-intent.schema.json` (I6).
- Appends to `.write-log.jsonl` (I9).

The detector adds *evidence* that a maintainer can paste into the
`rationale` field. It does not bypass rationale authorship.

### 3.7 Confidence decay (D-series, §11)

Not on the detector's path; confidence decay is a read-side, scoring-
time concern. D1 (read-only), D4 (scoring reads `effective_confidence`),
D7 (determinism) are all unaffected.

### 3.8 Isolation envelope (X-series, §12)

Detector does not enter the envelope. It runs upstream of it. X1 (new
process), X6 (filesystem scope), X10 (atomic commit) all preserved.

### 3.9 Correlation (R-series, §13)

Detector embeds `evaluationIds[]` and emits `candidateId`. Downstream
intents can set `triggeringEvaluationId` from these IDs. R1, R2, R7,
R9, R10 all satisfiable. R14 (missing correlation degrades telemetry
only) is honored: missing telemetry degrades the evidence window to
the current evaluation and emits `memory.candidate_detection_degraded`.

### 3.10 Authorization model, gate, actor (A / G / U series, §14–§16)

Detector never constructs, consumes, or inspects authorization tokens.
The gate still runs between validate and isolate. G1 (gate position),
G3 (no bypass), G4/G8 (determinism), G9 (re-verification) are all
unaffected. The actor registry and capability matrix continue to
govern which intents can land a write.

---

## 4. Runtime passive-mode preservation

From `CLAUDE.md §Runtime Passive Mode`:

> For any change `C`, the multiset of decisions produced with the
> runtime layer present equals the multiset produced with the runtime
> layer absent.

The detector is **not** part of the decision path. It participates only
in candidate production for a writer that is still short-circuited
under shadow mode. Therefore:

- No skill decision is produced, suppressed, modified, or reordered.
- No `FinalScore` changes.
- No annotation changes.
- The decision-engine non-consumption invariant
  (`decision-engine.md §6.1`) holds — memory writes (real or shadow)
  never feed `Overall(C)`.

---

## 5. Three-pillar separation (CLAUDE.md §Three-Pillar Separation)

| Pillar | Who produces | Does the redesign affect it? |
|---|---|---|
| **Decisions** | Skills | **No.** Detector consumes skill findings; it does not synthesize decisions. |
| **Scores** | Passive runtime | **No.** Scoring model is unchanged. |
| **Annotations** | Memory (read) | **No.** Memory reads unchanged. The detector writes nothing to memory; it produces candidates for a writer that still does not persist. |

Cross-pillar rules hold:

- No score enters the decision pillar — detector is upstream of writer,
  produces no score.
- No annotation enters the decision pillar — detector is upstream,
  produces no annotation.
- The detector's `filterTrace` is explicitly marked as metadata, not
  a verdict (evidence structure §3.6 of ExecutionLog5).

---

## 6. Failure-mode analysis

| Failure mode | System response | Safety outcome |
|---|---|---|
| Detector code crashes | Zero candidates emitted; telemetry event `memory.candidate_detection_degraded`. | Writer has nothing to act on → `patterns.json` still `[]`. Governance untouched. |
| Telemetry log missing | Evidence window collapses to "current evaluation only." | Candidates require ≥ 2 findings within `F`; fewer → no candidate. Safe degradation. |
| Finding set malformed | Detector validates individual findings at filter F-3; malformed ones rejected with `ephemeral_target` or `out_of_scope_target`. | No invariant violated; a malformed finding cannot poison memory. |
| Memory snapshot fails | `notAlreadyInMemoryProof.lookupResult = absent`. | Candidate still produced; it will be rejected downstream if it conflicts with a record that reappears post-recovery (C-series). |
| Skill classification drift (same pattern, different decisions) | `memory.candidate_decision_drift` emitted; candidate suppressed until drift resolved. | Prevents accidental promotion of unstable signals. |
| F-6 soft cap warning | Candidate excluded from this run. | Prevents incremental saturation without any hard failure. |

The detector is **fail-open on its own path and fail-closed for the
write path.** When the detector degrades, the writer simply has fewer
(or zero) candidates — never more, never wrong ones.

---

## 7. Reversibility

The redesign is documentation-only. Deleting the four files produced
by this run returns every observable in the repository to its exact
pre-run state:

- `patterns.json` — unchanged throughout.
- `.write-log.jsonl` — unchanged throughout.
- `authorization-policy.json`, `actor-registry.json` — unchanged
  throughout.
- Runtime, skills, constitution — unchanged throughout.

This satisfies `write-safety.md §2.3 — Removable (W12)` at the
document layer.

---

## 8. Authority order (unchanged)

Constitution (`CLAUDE.md §A–§D`) > Skills (§J, §K) > Runtime (passive)
> Memory. The redesign does not re-order these. It strengthens the
position of **Skills** as the source of memory-worthy signal, which
is aligned with (not in tension with) the existing order.

---

## 9. Headline conclusion

> The redesign is a **presentation-upstream** change: it alters what
> the writer *considers*, never what the writer *does*. The writer is
> still in shadow mode. The gate still fails closed by default. The
> constitution still governs. Memory still does not influence any
> decision. Every invariant is preserved by construction because the
> redesign lives entirely upstream of the Writer Phase and touches no
> file that carries an invariant.

The system remains safe.
