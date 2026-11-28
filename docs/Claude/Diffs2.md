# Diffs — Runtime Passive Mode Activation

All diffs are **additive**. No deletions, no rewrites. Prior content is
preserved verbatim; new content is appended or inserted at clearly
marked section boundaries.

Format: unified-ish prose diff per file.

---

## 1. `.claude/runtime/orchestration.md`

**Change type:** Insert new `§6 Passive Runtime Influence Phase`.
Renumber prior `§6 Failure Mode` to `§7 Failure Mode`. Content of the
renumbered section is byte-identical to the original.

**Before (tail):**

```markdown
## 6. Failure Mode

If any aggregation step fails or is ambiguous:
...
```

**After (tail):**

```markdown
## 6. Passive Runtime Influence Phase

> **Status:** ACTIVE in **passive mode** (read-only influence). This
> phase is additive, deterministic, and non-blocking. It never changes
> decisions, never suppresses findings, and never writes to memory.

### 6.1 Position in the Pipeline
<ASCII pipeline diagram>

### 6.2 Invariants (Passive Mode)
1. Decision preservation
2. No suppression
3. No skill re-invocation
4. No memory writes
5. Deterministic
6. Removable

### 6.3 Pre/Post Equivalence
Decisions(PassivePhase(F)) ≡ Decisions(F)

### 6.4 Interaction with Memory (Read-Only)
Annotations: previously_dismissed | frequently_observed |
              previously_accepted | new_pattern

### 6.5 Failure Mode (Passive Phase)
Fall back to raw; preserve REJECT/REQUIRE; emit
`runtime.passive_phase_degraded`.

---

## 7. Failure Mode
<unchanged content from prior §6>
```

**Net delta:** +≈ 90 lines, 0 removed.

---

## 2. `.claude/runtime/signal-processing.md`

**Change type:** Append new `§8 Output Formatting Template (Passive
Mode)`.

**Before (tail):**

```markdown
## 7. Failure Mode
...
4. Continue evaluation — the governance system is never blocked by
   signal-processing failure.
```

**After (tail):**

```markdown
## 7. Failure Mode
<unchanged>

---

## 8. Output Formatting Template (Passive Mode)

### 8.1 Canonical Template
<┌─ Governance Evaluation ─┐ / [REJECT] / [REQUIRE] / [PROPOSE] /
 [INFORM] / └────┘ block>

### 8.2 Ordering Rules
1. Decision tier
2. FinalScore desc
3. severity desc, skill asc, rule_id asc, first_target asc

### 8.3 Aggregation Examples
Example A: 5 PROPOSE → 1 aggregated entry with Targets (5)
Example B: REJECT × 20 files → 1 REJECT entry with Targets (20)
Example C: different rules on same symbol → NOT merged

### 8.4 Equivalence Check
Raw view MUST be recoverable after passive processing.
```

**Net delta:** +≈ 115 lines, 0 removed.

---

## 3. `.claude/runtime/decision-engine.md`

**Change type:** Append new `§7 Passive Mode Clarification`.

**Before (tail):**

```markdown
## 6. Relationship to the Scoring Model
<unchanged>
...never change a finding's decision.
```

**After (tail):**

```markdown
## 6. Relationship to the Scoring Model
<unchanged>

---

## 7. Passive Mode Clarification

1. Runtime MUST NOT synthesize decisions.
2. Runtime MUST NOT upgrade decision strength.
3. Runtime MUST NOT downgrade decision strength.
4. Runtime MUST NOT collapse differing-strength decisions.
5. Aggregation is a reducer over presentation, not strength.

### 7.1 Invariants (Decision-Level)
{ decision(f) : f ∈ F } ≡ { decision(f') : f' ∈ F' }   (multiset)
Overall(F) ≡ Overall(F')

### 7.2 Audit Guarantee
Round-trip equivalence required; otherwise fall back to raw view.
```

**Net delta:** +≈ 45 lines, 0 removed.

---

## 4. `.claude/runtime/scoring-model.md`

**Change type:** Append new `§5 Passive Mode Sorting Logic`.

**Before (tail):**

```markdown
## 4. Example
<unchanged>
Both findings remain in the report; the translation-safety finding is
presented first. Neither decision is altered.
```

**After (tail):**

```markdown
## 4. Example
<unchanged>

---

## 5. Passive Mode Sorting Logic

sort findings by:
  1. decision_tier_rank  asc   // REJECT=0, REQUIRE=1, PROPOSE=2, INFORM=3
  2. FinalScore           desc
  3. severity_numeric     desc
  4. skill                asc
  5. rule_id              asc
  6. first_target         asc

### 5.1 What Sort Order Guarantees
Tier isolation | No cross-tier promotion | Stable output

### 5.2 What Sort Order Does NOT Do
No filter | No cross-tier merge | No reweight | No memory-as-authority

### 5.3 Examples
<table: 3 findings across REJECT / PROPOSE tiers>
Output order: REJECT first regardless of score magnitude.
```

**Net delta:** +≈ 60 lines, 0 removed.

---

## 5. `CLAUDE.md`

**Change type:** Append new top-level section `Runtime Passive Mode`
AFTER the existing `AI Governance Runtime (Advisory Layer)` section.

**Before (tail):**

```markdown
Authority order is unchanged: **Constitution (A–D) > Skills (J, K) >
Runtime layer**. When this section and any earlier section conflict,
earlier sections win.
```

**After (tail):**

```markdown
Authority order is unchanged: **Constitution (A–D) > Skills (J, K) >
Runtime layer**. When this section and any earlier section conflict,
earlier sections win.

---

## Runtime Passive Mode

The runtime layer is activated in **passive mode** (read-only
influence). Its full specification lives under `.claude/runtime/`;
this section is the constitutional stub.

The runtime layer MAY:
- Aggregate findings that share skill, rule, and scope.
- Reduce duplication across files and symbols.
- Order results by decision tier, then by score.
- Annotate findings using read-only memory.
- Render output in the structured template in
  `.claude/runtime/signal-processing.md §8`.

The runtime layer MUST NOT:
- Change any skill's decision type.
- Suppress any finding.
- Merge findings across skills or rules.
- Write to memory or telemetry from a decision path.
- Introduce hooks or automation.

**Invariant.** Decision multiset with/without runtime is identical.
Authority order: Constitution (A–D) > Skills (J, K) > Runtime (passive).
```

**Net delta:** +≈ 35 lines, 0 removed.

---

## Summary Table

| File | +Lines | −Lines | Type |
|---|---:|---:|---|
| `.claude/runtime/orchestration.md`       | ~90  | 0 | Insert + renumber |
| `.claude/runtime/signal-processing.md`   | ~115 | 0 | Append |
| `.claude/runtime/decision-engine.md`     | ~45  | 0 | Append |
| `.claude/runtime/scoring-model.md`       | ~60  | 0 | Append |
| `CLAUDE.md`                              | ~35  | 0 | Append |
| **Total**                                | **~345** | **0** | **Additive only** |

Zero skill files touched. Zero memory writes. Zero hooks. Zero
executable code introduced.
