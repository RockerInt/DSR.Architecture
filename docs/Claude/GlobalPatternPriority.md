# Global Pattern Prioritization — Derived Ranking Signal

**Date:** 2026-04-20
**Extends:** `GlobalPatternModel.md` (which extended
`CandidateModelRefinement.md` which refined `ExecutionLog5.md §3.6`).
**Relationship:** Additive, presentation-only. Introduces one derived
quantity (`priorityScore`) and one derived tier (`priorityTier`) per
`GlobalPattern`. No new stored field on any layer.

**Hard constraints preserved:**

- `priorityScore` is **computed at render time**, never persisted, and
  never stored on `GlobalPattern`, `PatternDefinition`,
  `PatternInstance`, `patterns.json`, or any artifact on disk.
- The score lives strictly in the **annotation pillar**
  (`CLAUDE.md §Three-Pillar Separation`). It cannot enter the decision
  pillar or the score pillar used by `scoring-model.md`.
- Writer input is unchanged. `WriteIntent` does not reference
  `priorityScore` or `priorityTier`.
- `patternKey` formula is unchanged. `globalPatternKey` formula is
  unchanged.
- All 139 `write-safety.md` invariants (W / T / C / S / P / V / I /
  D / X / R / A / G / U) are preserved — the extension is upstream of
  nothing and downstream of everything: it runs only when a report is
  rendered.
- Runtime passive-mode contract (`orchestration.md §6.2`) and
  decision-engine non-consumption invariant
  (`decision-engine.md §6.1`) are unaffected.

**Goal:** Let presentation surface the patterns that matter most to
the maintainer without shifting authority, without changing what the
writer does, and without introducing non-determinism.

---

## 1. Placement in the three-pillar model

| Pillar | Who produces | `priorityScore` / `priorityTier`? |
|---|---|---|
| Decisions | Skills | **No.** Never derived from, never input to. |
| Scores | Passive runtime (`scoring-model.md`) | **No.** `priorityScore` is disjoint from `FinalScore`; they share no terms, no range, no consumer. |
| Annotations | Memory (read) | **Yes.** `priorityScore` is a presentation label, same authority class as `previously_dismissed` or `frequently_observed`. |

Cross-pillar rules that hold by construction:

- A score never enters the decision pillar — `priorityScore` never
  flows to `Overall(C)`.
- An annotation never enters the decision pillar — tier labels are
  presentation metadata.
- An annotation never enters the score pillar as authority —
  `priorityScore` is **not** the `historical_signal` from
  `scoring-model.md §1.3` and does not replace it. They are computed
  on disjoint inputs and surface in disjoint sections of the report.

---

## 2. Inputs — all derivable, all deterministic

Every input is read from existing records. No new stored value is
introduced.

| Input | Source | Bounded | Monotone |
|---|---|:---:|:---:|
| `decisionStrength` | `GlobalPattern.decisionStrength` (inherited from rule) | enum | — |
| `constitutionalSeverity` | `GlobalPattern.constitutionalMapping` | enum | — |
| `scopeSpread` | `len(GlobalPattern.childPatternKeys)` | int ≥ 1 | non-decreasing across runs |
| `instanceVolume` | `sum(len(def.instances) for def in children)` from the current evaluation window | int ≥ 1 | per-evaluation |

### 2.1 Weight tables

```
decisionWeight       : REJECT  = 1.00
                       REQUIRE = 0.70
                       PROPOSE = 0.40

constitutionalWeight : Cardinal (§C.*)  = 1.00
                       Forbidden (§F.*) = 0.70
                       Normal (neither) = 0.40
```

Pairing rule: if `constitutionalMapping` is `{cardinalRule: §C.2, forbiddenPattern: null}`, `constitutionalWeight = 1.00`.
If both are non-null (a rule that is both a Cardinal Rule and a
Forbidden Pattern), the **Cardinal weight wins** — Cardinal Rules are
strictly more severe.

### 2.2 Normalization

Both volumetric inputs are log-compressed and saturated at a cap so
that a 100-instance pattern does not dominate the ranking:

```
scopeSpreadFactor    = min(1.0, log2(1 + scopeSpread)    / log2(1 + 8))     // saturates at 8 scopes
instanceVolumeFactor = min(1.0, log2(1 + instanceVolume) / log2(1 + 32))    // saturates at 32 instances
```

Both factors are in `[0, 1]`. `log2` is the canonical binary
logarithm; for determinism, implementations use IEEE-754 double-
precision with round-to-nearest-even and standard `log2` semantics.

---

## 3. The `priorityScore`

```
priorityScore =
    0.35 * constitutionalWeight
  + 0.30 * decisionWeight
  + 0.20 * scopeSpreadFactor
  + 0.15 * instanceVolumeFactor
```

Coefficients sum to `1.00`, so `priorityScore ∈ [0.12, 1.00]` with a
natural floor (`0.35·0.40 + 0.30·0.40 + 0 + 0 = 0.26`) and ceiling
(`1.00`).

### 3.1 Properties

| Property | Statement |
|---|---|
| Bounded | `priorityScore ∈ [0.26, 1.00]` under the fixed weight table. |
| Deterministic | Pure function of four inputs; no clock, no randomness, no memory read. |
| Monotone in severity | For fixed volumetric inputs, `REJECT > REQUIRE > PROPOSE` and `Cardinal > Forbidden > Normal`. |
| Bounded volume influence | Scope spread and instance volume together cap at `0.35` of the score (0.20 + 0.15). Volume alone cannot promote a `PROPOSE/Normal` item above `REJECT/Cardinal`. |
| Stable across re-renders | Same `(GlobalPattern, evaluation window)` → same score. |

**Sanity check (by design):** a `REJECT` tied to a Cardinal Rule
observed in a single scope with a single instance scores at least
`0.35·1.0 + 0.30·1.0 + 0.20·log2(2)/log2(9) + 0.15·log2(2)/log2(33) ≈ 0.743`.
A `PROPOSE` with no constitutional mapping observed in 100 scopes at
200 instances caps at `0.35·0.40 + 0.30·0.40 + 0.20·1.0 + 0.15·1.0 = 0.610`.
A systemic nuisance never outranks an isolated constitutional
violation. This is the intended asymmetry.

---

## 4. Tier assignment

### 4.1 Tier table

| Tier | Condition | Meaning for presentation |
|---|---|---|
| **critical** | `decisionStrength = REJECT` AND `constitutionalSeverity = Cardinal` | Short-circuit. Surfaced at the top of the report regardless of score. |
| **critical** | `priorityScore ≥ 0.85` | Score threshold. |
| **high**  | `0.65 ≤ priorityScore < 0.85` | Elevated attention. |
| **medium** | `0.45 ≤ priorityScore < 0.65` | Normal attention. |
| **low**   | `priorityScore < 0.45` | Low attention; may be collapsed into a summary footer. |

The tier is a **derived label**. It is computed alongside the score
and shares its purity guarantees. Two renders with identical inputs
produce identical tiers.

### 4.2 Short-circuit rationale

A Cardinal-Rule `REJECT` is a constitutional breach; it is the most
severe class the framework recognizes. Treating it as `critical`
regardless of score guarantees:

- An isolated but constitutionally-grave pattern cannot be demoted by
  a low instance count.
- The tier ordering cannot conflict with `Priority Order Under
  Conflict` in `CLAUDE.md §D` (Correctness > Compatibility >
  Consistency > …).

The short-circuit only **raises** tiers. It cannot lower a
`REJECT/Forbidden` that happens to score `0.90` (that remains
`critical` via the score branch).

---

## 5. The ranking explanation

To avoid opacity, every ranked pattern carries a structured,
auto-generated explanation.

### 5.1 Shape (derived alongside the score)

```json
{
  "priorityScore": 0.74,
  "priorityTier": "high",
  "components": {
    "constitutional": { "weight": 0.35, "value": 0.70, "contribution": 0.245 },
    "decision":       { "weight": 0.30, "value": 1.00, "contribution": 0.300 },
    "scopeSpread":    { "weight": 0.20, "value": 0.33, "contribution": 0.066 },
    "instanceVolume": { "weight": 0.15, "value": 0.32, "contribution": 0.048 }
  },
  "dominantFactor": "decision",
  "shortCircuit": false,
  "explanation": "Ranked 'high' because the decision strength is REJECT (contributing 0.30). The pattern is a Forbidden Pattern (§F.2) observed in 1 scope with 2 instances."
}
```

### 5.2 Explanation-generation rules

- `dominantFactor` is the component with the largest `contribution`;
  ties are broken in the order `constitutional > decision > scopeSpread > instanceVolume`.
- Narrative text is generated from a **fixed template** per
  `(priorityTier, dominantFactor, shortCircuit)` triple. No free-form
  prose enters the explanation; all parameters are drawn from the
  record.
- When `shortCircuit = true`, the narrative opens with
  *"Ranked 'critical' because this is a Cardinal-Rule REJECT (§C.N)."*
- When `priorityScore = priorityScoreFor(constitutional=Normal,
  decision=PROPOSE, spread=1, volume=1)` (the floor), the narrative
  explicitly marks the pattern as *"No constitutional mapping; surfaced
  for visibility only."*

---

## 6. Worked examples — v3 shadow candidates under the ranking

### 6.1 Candidate A — `gp-<sync-over-async-via-taskrun>`

Inputs:

| Input | Value |
|---|---|
| `decisionStrength` | `REJECT` → `decisionWeight = 1.00` |
| `constitutional`   | Forbidden (§F.2) → `constitutionalWeight = 0.70` |
| `scopeSpread`      | 1 → `log2(2)/log2(9) ≈ 0.315` |
| `instanceVolume`   | 2 → `log2(3)/log2(33) ≈ 0.453` |

Score:

```
0.35·0.70 + 0.30·1.00 + 0.20·0.315 + 0.15·0.453
= 0.245 + 0.300 + 0.063 + 0.068
= 0.676
```

Tier: **high** (score ∈ `[0.65, 0.85)`; no short-circuit, since
`constitutional ≠ Cardinal`).

Explanation record:

```json
{
  "priorityScore": 0.676,
  "priorityTier": "high",
  "components": {
    "constitutional": { "weight": 0.35, "value": 0.70, "contribution": 0.245 },
    "decision":       { "weight": 0.30, "value": 1.00, "contribution": 0.300 },
    "scopeSpread":    { "weight": 0.20, "value": 0.315, "contribution": 0.063 },
    "instanceVolume": { "weight": 0.15, "value": 0.453, "contribution": 0.068 }
  },
  "dominantFactor": "decision",
  "shortCircuit": false,
  "explanation": "Ranked 'high' because the decision strength is REJECT (contributing 0.30). Pattern is a Forbidden Pattern (§F.2), currently seen in 1 scope with 2 instances."
}
```

### 6.2 Candidate B — `gp-<ef-core-leak-in-abstraction>`

Inputs:

| Input | Value |
|---|---|
| `decisionStrength` | `REJECT` → `decisionWeight = 1.00` |
| `constitutional`   | Cardinal (§C.2) → `constitutionalWeight = 1.00` |
| `scopeSpread`      | 1 → `log2(2)/log2(9) ≈ 0.315` |
| `instanceVolume`   | 7 → `log2(8)/log2(33) ≈ 0.857` |

Score:

```
0.35·1.00 + 0.30·1.00 + 0.20·0.315 + 0.15·0.857
= 0.350 + 0.300 + 0.063 + 0.129
= 0.842
```

Tier: **critical** via short-circuit (`REJECT` + Cardinal §C.2).

Explanation record:

```json
{
  "priorityScore": 0.842,
  "priorityTier": "critical",
  "components": {
    "constitutional": { "weight": 0.35, "value": 1.00, "contribution": 0.350 },
    "decision":       { "weight": 0.30, "value": 1.00, "contribution": 0.300 },
    "scopeSpread":    { "weight": 0.20, "value": 0.315, "contribution": 0.063 },
    "instanceVolume": { "weight": 0.15, "value": 0.857, "contribution": 0.129 }
  },
  "dominantFactor": "constitutional",
  "shortCircuit": true,
  "explanation": "Ranked 'critical' because this is a Cardinal-Rule REJECT (§C.2). Pattern is an EF Core leak in an abstraction package, currently seen in 1 scope with 7 instances."
}
```

Note: score would have been `high` on its own (0.842 < 0.85), but the
Cardinal/REJECT short-circuit lifts it to `critical`. Both candidates
rank correctly relative to each other — the Cardinal-Rule violation
outranks the Forbidden-Pattern violation, consistent with
`CLAUDE.md §D` priority order.

---

## 7. Compute surface — never stored

The ranking is produced by a pure function at report-render time:

```
rank(globalPattern, evaluationWindow) -> { score, tier, explanation }
```

| Property | Consequence |
|---|---|
| No write to `patterns.json` | Writer (real or shadow) never emits a ranking field. |
| No write to `.write-log.jsonl` | Log entries carry no ranking data; v3 entries (lines 7–8) are unchanged. |
| No write to `telemetry` | Optionally, the renderer may **echo** a computed tier into `signal.processed` for audit. If so, the echo is **idempotent**: the same global + window reproduces the same tier. No new persistence is introduced — telemetry is write-once per event and already append-only. |
| No schema change | `schema.json`, `write-intent.schema.json`, `write-log-entry.schema.json`, `snapshot-descriptor.schema.json`, `authorization-*.schema.json`, `actor-registry.schema.json` — all unchanged. |

Every consumer of the ranking computes it afresh from the same
inputs. Determinism is preserved because the inputs themselves are
deterministic per `(snapshot_hash, evaluation window hash)` —
identical hashes → identical inputs → identical rank.

---

## 8. Presentation (optional, non-normative sketch)

How a renderer **might** surface the ranking in the governance
report footer — illustrative only; the template in
`signal-processing.md §8` is unchanged.

```
┌─ Pattern Consolidation (Annotation Layer) ─────────────
│ [critical]  gp-<ef-core-leak-in-abstraction>      (score 0.84, cardinal §C.2)
│             └─ 1 scope / 7 instances
│ [high]      gp-<sync-over-async-via-taskrun>      (score 0.68)
│             └─ 1 scope / 2 instances
└──────────────────────────────────────────────────────
```

This section renders **below** the canonical governance report
(`signal-processing.md §8.1`). It is explicitly labelled
`Annotation Layer` so it cannot be mistaken for a decision.

---

## 9. Invariants preserved

| Layer | Status |
|---|---|
| `patternKey` formula | Unchanged. |
| `globalPatternKey` formula | Unchanged. |
| `GlobalPattern.childPatternKeys[]` | Unchanged — the ranking *reads* it; never mutates it. |
| `write-safety.md` invariants (139) | Unchanged — nothing on the write path sees `priorityScore`. G-6 (`GlobalPattern` invisible to writer) still holds; `priorityScore` inherits that invisibility. |
| `patterns.json` | `[]` — unchanged. |
| `.write-log.jsonl` | 8 lines — unchanged. |
| Authorization system | Unchanged. |
| Runtime passive-mode decision/score pillars | Unchanged. The ranking is an annotation pillar artifact. |
| `scoring-model.md §1` (`FinalScore`) | Unchanged and disjoint from `priorityScore`. |
| `decision-engine.md §6.1` non-consumption | Preserved. Decision engine consumes neither the ranking nor the tier. |
| Skills, schemas, constitution, source tree | Unchanged. |

---

## 10. Reversibility

The ranking is a pure function. Removing it means deleting this
document and turning off the corresponding render step. Every
observable on disk — `patterns.json`, `.write-log.jsonl`, authorization
artifacts, runtime files — is already byte-identical to the pre-
ranking state, because the ranking never touched any of them.

---

## 11. Summary

> `priorityScore` and `priorityTier` are **derived**, **read-only**,
> **annotation-layer** signals attached to `GlobalPattern` at render
> time. They rank patterns by the combination of constitutional
> severity, decision strength, scope spread, and instance volume,
> with a short-circuit that elevates any Cardinal-Rule REJECT to
> `critical`. Nothing is stored. No pipeline stage is modified. No
> invariant is relaxed. The ranking surfaces what matters most
> without altering who decides what matters.

The system now knows how to say *this one first*, without ever
saying *this one is approved* or *this one is denied* — that
authority remains exclusively with the skills and the constitution.
