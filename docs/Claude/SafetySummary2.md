# Safety Summary — Runtime Passive Mode Activation

**Date:** 2026-04-20
**Thesis:** The governance system remains **deterministic and
behaviorally equivalent** after activating the runtime layer in
passive mode. Only the *presentation* of output changes; the set of
decisions does not.

---

## 1. Formal Invariant

Let:

- `C` — a proposed change.
- `Skills(C)` — the finding set produced by all skills when evaluating
  `C`, independent of the runtime layer.
- `F = Skills(C)` — the raw finding set.
- `F' = PassivePhase(F, M, S)` — the passive-processed view, where
  `M` is the memory snapshot and `S` is the static scoring model.
- `Decisions(X) = { decision(f) : f ∈ X }` as a **multiset**.
- `Overall(X)` = the reduction rule from
  `.claude/runtime/decision-engine.md §2.1`.

The core safety claim is:

```
Decisions(F)  ≡  Decisions(F')         (multiset equality)
Overall(F)    ≡  Overall(F')           (scalar equality)
```

Both equalities hold **for every change `C`, every memory snapshot
`M`, and every scoring model `S`**. This is asserted in:

- `decision-engine.md §7.1`
- `orchestration.md §6.3`
- `scoring-model.md §5.1`

---

## 2. How the Invariant Is Preserved

### 2.1 Decision Preservation

The passive phase is a **reducer over presentation**, not over
decision strength. Four independent guards ensure decisions are never
altered:

| Guard | Where |
|---|---|
| No synthesis of new decisions | `decision-engine.md §7 (1)` |
| No upgrade `PROPOSE → REQUIRE → REJECT` | `decision-engine.md §7 (2)` |
| No downgrade `REJECT → REQUIRE → PROPOSE` | `decision-engine.md §7 (3)` |
| No collapse across decision strengths | `decision-engine.md §7 (4)` |

### 2.2 No Suppression

`REJECT` and `REQUIRE` findings are **never** deduplicated away and
**never** hidden:

| Guard | Where |
|---|---|
| Cross-rule dedup forbidden | `signal-processing.md §2.1` |
| Cross-skill dedup forbidden | `signal-processing.md §2.1, §4.1` |
| Governance / api-contract / persistence / testing — never hidden | `signal-processing.md §4.1` |
| Aggregated `REJECT` stays a `REJECT` | `signal-processing.md §8.3 Example B` |

Scoring cannot suppress either:

| Guard | Where |
|---|---|
| Low score never drops a finding | `scoring-model.md §3 (2), §5.2` |
| Memory `accepted` never hides a finding | `scoring-model.md §5.2` |

### 2.3 No Memory Writes

Memory is strictly read-only from the passive phase:

| Guard | Where |
|---|---|
| `orchestration.md §6.2 (4)` — "No memory writes" invariant |
| `orchestration.md §6.4` — annotations are labels only |
| `signal-processing.md §5` — "may not modify the memory store" |
| `CLAUDE.md Runtime Passive Mode MUST NOT (4)` — constitutional |

Absent or malformed memory yields `new_pattern` and is equivalent to
no annotation — determinism is preserved.

### 2.4 No Hooks / Automation

No entry was added to `settings.json`. `.claude/runtime/hooks-intent.md`
remains a design note and is not referenced by any executable path.
The passive phase is a **descriptive protocol** followed by the LLM
during output rendering, not a background process.

### 2.5 No Skill Modification

`.claude/skills/**` was not read, edited, re-ordered, or re-weighted
as part of this activation. Skills continue to be evaluated
independently, in parallel, in the order specified in
`CLAUDE.md §J` — exactly as before.

---

## 3. Determinism

The passive phase is a **pure function**:

```
PassivePhase : (F, M, S) → F'
```

Where:

- `F` = raw finding set (from skills, deterministic per change).
- `M` = memory snapshot (file read at evaluation time; read-only).
- `S` = scoring model (static constants in `scoring-model.md`).

**Tiebreaker chain** (`scoring-model.md §5`) guarantees byte-identical
output for byte-identical input:

```
sort key: (decision_tier_rank, -FinalScore, -severity_numeric,
           skill, rule_id, first_target)
```

All six sort keys are total orders; the chain is lexicographic; there
is no randomness, no clock read, no network call, no concurrency.

---

## 4. Removability (Backward Compatibility)

If `.claude/runtime/` is deleted in its entirety, and the `Runtime
Passive Mode` section is removed from `CLAUDE.md`:

- Skills continue to evaluate `C` identically.
- `Decisions(F)` is identical (skills are independent of runtime).
- `Overall(F)` is identical (reduction rules live in
  `CLAUDE.md §J` and are duplicated, not originated, in
  `decision-engine.md`).
- Only the *rendering* reverts: findings are listed per-skill, in
  skill-declared order, without grouping or memory annotations.

This is asserted in `orchestration.md §4 (1)` and `§6.2 (6)`.

---

## 5. Failure-Mode Safety

Under any internal failure of the passive phase:

| Step | Behavior |
|---|---|
| Deduplication fails | Emit raw findings; preserve `REJECT`/`REQUIRE` (`signal-processing.md §7`). |
| Aggregation fails | Fall back to per-file records (`orchestration.md §6.5`). |
| Scoring fails | Skip score-based ordering; keep decision-tier ordering. |
| Memory read fails | Treat all patterns as `new_pattern`; no annotations. |
| Template render fails | Emit flat list; no loss of findings. |

In every failure mode, **all `REJECT` and `REQUIRE` findings are
preserved verbatim**. The worst case is visual regression to raw
output, never a governance regression.

---

## 6. Threat Model Walk-through

| Threat | Mitigation |
|---|---|
| Runtime turns a `REJECT` into an `APPROVE` | `decision-engine.md §4, §7 (3)`; multiset invariant (`§7.1`). |
| Runtime hides a low-score `REJECT` | `scoring-model.md §5.2`; `signal-processing.md §4.1`. |
| Runtime writes to memory unexpectedly | `orchestration.md §6.2 (4), §6.4`; no write API referenced. |
| Memory corruption suppresses findings | `§6.4` — malformed memory yields `new_pattern`, no behavior change. |
| Score drift causes nondeterministic order | All sort keys are total, static, and deterministic (`§5`). |
| Hidden side effects via hooks | No `settings.json` change; no hook introduced. |
| Skill file drift | No skill file edited; pre-flight check in `ExecutionLog2.md §2`. |
| Constitution drift | Authority order preserved; `Runtime Passive Mode` sits below Sections A–K. |

---

## 7. Proof That the System Remains Safe

The safety argument reduces to four statements:

1. **Decisions are produced by skills alone.**
   Skills run independently and in parallel (`CLAUDE.md §J`). The
   runtime layer has no write path to skill state.

2. **The passive phase is a pure presentation layer.**
   Its input is `(F, M, S)`; its output differs from `F` only in
   grouping, ordering, and annotation — never in decision identity.

3. **The constitution retains absolute authority.**
   `CLAUDE.md §A–§D > Skills (§J, §K) > Runtime (passive)`.
   When this activation conflicts with any earlier section, earlier
   sections win by constitutional mandate.

4. **The activation is removable with zero loss.**
   Deleting the five additive edits restores pre-activation behavior
   exactly. No migration, no cleanup, no data loss.

---

## 8. Conclusion

The runtime layer is now in **passive mode**: it improves output
quality, reduces noise, and prioritizes findings — **without** altering
any governance decision, suppressing any finding, modifying any skill
file, writing to memory, or introducing any hook or automation.

The system is:

- **Deterministic** — byte-identical output for byte-identical input.
- **Safe** — REJECT and REQUIRE always preserved.
- **Reversible** — full rollback is five small text deletions.
- **Constitutionally consistent** — authority order unchanged.

The foundation is prepared for a future, opt-in active runtime —
without committing to any current behavioral change.
