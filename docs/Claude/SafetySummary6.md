# Safety Summary 6 — Recommendation Layer

**Date:** 2026-04-20
**Scope:** Proves that the Recommendation Layer documented in
`GlobalPatternRecommendations.md` preserves every governance
invariant, every `write-safety.md` invariant, the three-pillar
separation, and the runtime passive-mode contract.

---

## 1. What the layer adds — in one sentence

A **pure function** `recommend(globalPattern) → RecommendedAction[]`
that is evaluated **at render time**, driven by a **static
skill-owned mapping table** keyed on `(ruleId, semanticCategory)`,
and whose output is attached to the governance report as an
**annotation-only** section labelled *"Recommended Actions
(Non-authoritative)"*.

That is the entire change. Everything else is untouched.

---

## 2. What the layer does NOT change

| Concern | Verification |
|---|---|
| `write-safety.md` (all 139 invariants) | File not modified. The recommendation layer runs **after** `Overall(C)` and **after** the report has been rendered; it is outside every write-pipeline stage by construction. |
| Authorization system | `authorization-policy.json`, `actor-registry.json`, and all A/G/U-series schemas untouched. No capability bit is introduced, checked, or changed. |
| Runtime passive mode | `.claude/runtime/**` untouched. Memory is still advisory; `historical_signal` is still read-only; the decision pillar still consumes zero bytes from memory or from any recommendation. |
| Decision logic | `Overall(C)` computation is unchanged. Skill outputs are unchanged. The canonical report template in `signal-processing.md §8` is unchanged. |
| Scoring model | `FinalScore` inputs enumerated in `scoring-model.md §1.1–1.4` are unchanged. `priorityScore` inputs enumerated in `GlobalPatternPriority.md §2` are unchanged. Both are disjoint from the recommendation layer. |
| Persistence | `patterns.json` remains `[]`. `.write-log.jsonl` remains at 8 lines. No new schema is introduced; no memory write is emitted. |
| Pipeline stages | Candidate → Intent → Validate → Authorize → Isolate → Write — same order, same schemas, same gate. The recommendation layer is strictly post-report and touches none of these stages. |

---

## 3. Invariant-by-invariant preservation argument

### 3.1 Writer boundary (W-series, `write-safety.md §2`)

| Inv. | Claim | Why it holds |
|---|---|---|
| W1 | Post-report only | Recommendation runs at render time, after every decision. |
| W2 | No evaluation feedback | Recommendation reads only `GlobalPattern.ruleId` and `GlobalPattern.semanticCategory`. It does not mutate any record, and its output is not consumed by `Overall(C)`. |
| W3 | Explicit authorization | No writer invocation occurs; no token required. |
| W4 | Transactional | No file mutation. The writer's atomic-rename semantics are untouched. |
| W5 | Idempotent by command | Same `GlobalPattern` + same registry version → same output. §5.5 determinism lemma in `GlobalPatternRecommendations.md`. |
| W6 | Bounded by record | The function touches only one `GlobalPattern` at a time; outputs are value records, not writes. |
| W7–W11 | Non-recursive / decision-isolated / handle-separate / human-initiated / auditable | All preserved — the layer is pure, consumes no handles, emits no writes, and its output is trivially auditable (deterministic under fixed inputs). |
| W12 | Removable | Deleting the layer yields identical observables on disk. |

### 3.2 Temporal consistency (T-series, `write-safety.md §3`)

| Inv. | Claim | Why it holds |
|---|---|---|
| T1 | Snapshot freezing | Layer reads no snapshot. The only inputs are two enum-like fields on `GlobalPattern` plus a static registry. |
| T4 | Monotonic `lastSeen` | Layer does not touch `lastSeen`. |
| T5 | Hash identity ⇒ identical effects | Pure function; identical input → identical output. |
| T7 | No cross-snapshot leakage | Layer has no state. Each render recomputes from the current `GlobalPattern` view. |
| T9 | Snapshot failure is neutral | Layer does not read memory snapshots. Snapshot failure has no effect on recommendations (they remain renderable). |
| T10 | No read-modify-write | Pure read of static registry. No write exists. |

### 3.3 Conflict resolution (C-series, `write-safety.md §4`)

| Inv. | Claim | Why it holds |
|---|---|---|
| C1–C10 | Skill veto hierarchy / tiered enforcement / REJECT supremacy / constitution precedence | The layer produces no decision. It is an annotation. Veto hierarchy is unaffected because there is nothing new to veto. |

### 3.4 Schema validation (V-series, I-series, `write-safety.md §7,8`)

| Inv. | Claim | Why it holds |
|---|---|---|
| V1–V10 | Schema-validated write intents | No write intent is produced by the layer. `WriteIntent` schema is unchanged. |
| I1–I12 | Input invariants on intents | Not triggered — no intents originate from the layer. |

### 3.5 Snapshot / Isolation (S-series, X-series)

| Inv. | Claim | Why it holds |
|---|---|---|
| S1–S10 | Snapshot descriptor integrity | Layer does not interact with snapshots. |
| X1–X14 | Isolation envelope (incl. shadow-mode `io_error` termination at X10) | Layer performs no I/O. Isolation envelope semantics are unaffected. |

### 3.6 Persistence integrity (P-series, D-series, R-series)

| Inv. | Claim | Why it holds |
|---|---|---|
| P1–P5 | patterns.json remains canonical JSON | Layer does not touch `patterns.json`. Contents remain `[]`. |
| D1–D10 | Dry-run / determinism / durability | Layer is pure; dry-run and replay give identical results. |
| R1–R14 | Replay and rollback | Rollback is trivial: discard the layer; nothing to revert on disk. |

### 3.7 Authorization (A/G/U-series)

| Inv. | Claim | Why it holds |
|---|---|---|
| A1–A12 | Actor registry integrity | No new actor, no new capability. |
| G1–G10 | Authorization gate behavior | No authorization gate traversal. Layer is pre-gate (it runs after the gate has decided not to write). |
| U1–U10 | Token usage | No token is created or consumed. |

### 3.8 `GlobalPattern`-specific invariants (`GlobalPatternModel.md §3.3`)

| Inv. | Claim | Why it holds |
|---|---|---|
| G-1 | `globalPatternKey` pure function | Unchanged; layer does not compute or alter keys. |
| G-2 | `ruleId`/`semanticCategory` never mutated | Layer reads these values; never writes. |
| G-3 | `decisionStrength` fixed at creation | Not relevant to recommendation; layer does not read it. |
| G-4 | `childPatternKeys` append-only | Layer reads the list to derive `{normalizedScope}` substitutions; never mutates. |
| G-5 | `GlobalPattern` carries no location data | Preserved. Recommendation uses `normalizedScope` from children only. |
| G-6 | `GlobalPattern` invisible to writer | Preserved and inherited by the recommendation — the writer sees neither. |
| G-7 | `GlobalPattern` is advisory | Preserved and inherited. Recommendation is strictly advisory. |

### 3.9 Priority-layer invariants (`GlobalPatternPriority.md §9`)

| Claim | Why it holds |
|---|---|
| `priorityScore` formula unchanged | The recommendation layer attaches **after** `priorityScore` is computed; it has no edge into the scoring input set. |
| `priorityTier` unchanged | Same argument. |
| Disjoint from `FinalScore` | Two distinct score pillars, disjoint by construction; neither depends on recommendations. |
| Stable under re-render | Same inputs → same tier → same recommendations, byte-identical. |

---

## 4. Three-pillar separation (`CLAUDE.md §Three-Pillar Separation`)

| Pillar | Touched by recommendation layer? | Verification |
|---|---|---|
| Decisions | **No.** | Layer runs after `Overall(C)`. No skill produces a recommendation; the decision engine reads no recommendation. |
| Scores (FinalScore) | **No.** | `scoring-model.md §1.1–1.4` input set does not contain any recommendation field. |
| Scores (priorityScore, sub-pillar) | **No.** | `GlobalPatternPriority.md §2` inputs are `decisionStrength`, `constitutionalSeverity`, `scopeSpread`, `instanceVolume`. None are recommendation-derived. Layer runs **after** priority is computed. |
| Annotations | **Yes — exclusively.** | Layer produces annotation records only. Same authority class as `previously_dismissed`, `globally_observed_in_<N>_scopes`. |

**Cross-pillar rules:**
- Recommendation never enters decision pillar ✅
- Recommendation never enters score pillar as authority ✅
- Recommendation never enters score pillar as ordering term — the
  row sort is finalized before recommendations are attached ✅

---

## 5. Runtime passive-mode contract (`CLAUDE.md §Runtime Passive Mode`)

The runtime layer MAY (and the recommendation layer stays within
these bounds):

- Aggregate findings — ❌ not done (each recommendation is per
  `GlobalPattern`).
- Reduce duplication — ❌ not done.
- Order results — ❌ not done; ordering is the priority layer's
  job, which is upstream.
- Annotate findings using read-only memory — ❌ not done; the
  registry is read from **skill metadata**, not from memory.
- Render output — ✅ the recommendation is pure render-time
  attachment.

The runtime layer MUST NOT (and the recommendation layer does not):

- Change any skill's decision type ✅
- Suppress any finding ✅
- Merge findings from different skills or different rules ✅
- Write to memory or telemetry from a decision path ✅
- Introduce hooks, automation, or side effects outside
  `.claude/runtime/` ✅

**Invariant.** For any change `C`, the multiset of decisions
produced with the recommendation layer present equals the multiset
produced with the recommendation layer absent. The layer is a pure
presentation addition and is fully removable without loss of
governance behavior.

---

## 6. Explicit proof of non-interference

**Theorem.** Let `R` be the set of recommendations produced for a
given render, and let `D` be the decision set produced by
`Overall(C)` on the same evaluation. Then `D` is independent of `R`.

**Proof.**

1. `D = Overall(C)` by definition.
2. `Overall(C)` consumes, per `CLAUDE.md §J`, the outputs of skills
   subject to the conflict-resolution protocol.
3. No skill reads from `R`; the mapping registry is consumed only
   by the render step, not by any skill.
4. The render step executes **after** `Overall(C)` has completed
   and emitted `D`.
5. Therefore no edge in the data-flow graph connects `R` to `D`.
6. Hence for any two mapping registries `M₁`, `M₂` (including an
   empty registry), and any fixed evaluation input, `D` is
   identical. ∎

**Corollary.** Deleting the mapping table collapses `R` to `∅` for
every `GlobalPattern`. `D` is unaffected; the governance report
renders without the *"Recommended Actions"* section. The rest of
the report — decisions, consolidation, priority ranking — is
byte-identical.

---

## 7. Validation checklist (mirrors the prompt)

| Check | Status | Evidence |
|---|:---:|---|
| No schema modified | ✅ | §2, §3.4; Diffs6.md §3 |
| No memory write introduced | ✅ | §3.6, §5; `patterns.json` unchanged |
| No runtime behavior changed | ✅ | `.claude/runtime/**` unchanged; `Overall(C)` identical |
| No decision logic touched | ✅ | §3.3, §6 non-interference theorem |
| Recommendations deterministic | ✅ | §5.5 determinism lemma in `GlobalPatternRecommendations.md` |
| Mapping fully rule-driven | ✅ | `GlobalPatternRecommendations.md §2` lookup is on the `(ruleId, semanticCategory)` pair only |
| Annotation layer only | ✅ | §4 three-pillar verification |

---

## 8. Reversibility

The recommendation layer consists of (a) this documentation set and
(b) a skill-owned read-only mapping registry. Removal:

```
rm docs/Claude/GlobalPatternRecommendations.md
rm docs/Claude/ExecutionLog6.md
rm docs/Claude/Diffs6.md
rm docs/Claude/GeneratedFiles6.md
rm docs/Claude/SafetySummary6.md
# (and optionally) discard the mapping registry from skill metadata
```

After removal:

- `Overall(C)` — identical output.
- `FinalScore` — identical output.
- `priorityScore` / `priorityTier` — identical output.
- `patterns.json` — still `[]`.
- `.write-log.jsonl` — still 8 lines.
- Every schema under `.claude/memory/` — unchanged bytes.
- Every file under `.claude/runtime/`, `.claude/skills/`,
  `.claude/telemetry/`, `src/`, `tests/` — unchanged bytes.

Full reversibility by deletion. No migration required.

---

## 9. Conclusion

> The Recommendation Layer is **derived**, **read-only**,
> **annotation-only**, **deterministic**, and **fully reversible**.
> It preserves every `write-safety.md` invariant, the three-pillar
> separation, the runtime passive-mode contract, and the
> constitutional authority order. It adds the ability to surface
> *what to try next* for each `GlobalPattern` without altering the
> authority that decides *what is approved*.

The system remains safe.
