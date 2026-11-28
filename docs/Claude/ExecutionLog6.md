# Execution Log 6 — Recommendation Layer

**Date:** 2026-04-20
**Scope:** Design of a deterministic, annotation-only Recommendation
Layer attached to `GlobalPattern`. No runtime change, no persistence,
no new authority.
**Output artifact:** `docs/Claude/GlobalPatternRecommendations.md`.

---

## 1. Objective

Extend the governance system with **actionable guidance** per
`GlobalPattern`, preserving every non-negotiable constraint:

1. Must not influence decisions (`REJECT` / `REQUIRE` / `PROPOSE`
   unchanged).
2. Must not affect scoring or ranking (disjoint from `FinalScore`
   and `priorityScore`).
3. Must be deterministic (same pattern → same recommendations).
4. Must derive only from `(ruleId, semanticCategory)`.
5. Must introduce no new knowledge (rule intent, re-expressed).
6. Must live in the annotation layer only.
7. Must not persist anywhere.

---

## 2. Context read

| File | Purpose of read | Relevant sections |
|---|---|---|
| `CLAUDE.md` | Authority model, three-pillar separation, constitutional rules | §A–D, §F, §J, §Runtime Passive Mode, §Three-Pillar Separation |
| `docs/Claude/GlobalPatternModel.md` | Two-layer identity and semantic-category taxonomy | §3 (shape), §5 (taxonomy), §6 (consolidation), §9 (invariants) |
| `docs/Claude/GlobalPatternPriority.md` | Ranking surface the recommendation layer has to stay downstream of | §3 (priorityScore), §4 (tier), §5 (explanation), §9 (invariants) |
| `.claude/runtime/signal-processing.md` | Presentation contract, deduplication reversibility | §1 (objectives), §2 (dedup), §8 (template, already established) |
| `.claude/runtime/decision-engine.md` | Non-consumption invariant for memory/annotation | §6.1 (skim) |
| `.claude/memory/write-safety.md` | 139-invariant preservation contract | full-file contract |
| `docs/Claude/SafetySummary5.md` | Safety-proof template to follow for consistency | §1–3 (format) |

No runtime files or schemas were modified or re-read for write
intent. Reads are read-only, per the advisory-layer contract
(`CLAUDE.md §Runtime Passive Mode`).

---

## 3. Design decisions (chronological)

### 3.1 Where to attach

**Decision:** Attach to `GlobalPattern`, not to `PatternDefinition`
or `PatternInstance`.
**Why:** `GlobalPattern` already carries the `(ruleId,
semanticCategory)` pair the mapping table is keyed on
(`GlobalPatternModel.md §3.1`). Attaching at the scope layer would
re-introduce scope fragmentation — the very thing `GlobalPattern`
was introduced to eliminate.
**Trade-off considered and rejected:** per-instance recommendations
would have allowed per-file phrasing but would have broken G-6
(writer invisibility) and re-fragmented knowledge across scopes.

### 3.2 Where to run

**Decision:** Run as the **last** render step, after
`priorityScore` / `priorityTier` have been computed and rows have
been ordered.
**Why:** This position makes it mathematically impossible for the
layer to feed back into ranking — by the time it runs, the sort is
already committed. The claim in `SafetyGuarantees §5.2` is therefore
provable by construction, not by convention.
**Alternative considered:** run concurrently with ranking. Rejected
— concurrency would require a proof that the renderer serializes
reads correctly, which is more fragile than topological ordering.

### 3.3 How the mapping table is stored

**Decision:** The mapping table is part of **skill-owned read-only
metadata**, the same authority class as the semantic-category
taxonomy in `GlobalPatternModel.md §5`. It is NOT a memory artifact.
**Why:** Storing the table in `.claude/memory/*` would (a) trigger
write-safety review and (b) create a feedback channel through memory
snapshots. Storing it as skill metadata means it behaves like rule
declarations — shipped with the skill, reviewed as part of the skill
contract, versioned with the skill.
**Consequence:** `patterns.json` remains `[]`; `.write-log.jsonl`
remains at 8 lines; no schema changes.

### 3.4 Confidence floor

**Decision:** Allow `high` and `medium` only; forbid `low`.
**Why:** A `low`-confidence recommendation is a speculation. The
layer is explicitly not a speculator — if the fix direction is
unclear, the template is simply not defined, which yields `⊥` at
lookup time and an empty list at render time. Absence beats
guessing.
**Constraint implication:** Template authors may not add a template
whose best achievable confidence is `low`. This is a skill-contract
rule enforced at template-registry load.

### 3.5 Placeholder vocabulary

**Decision:** Close the placeholder set to
`{normalizedScope}`, `{ruleId}`, `{semanticCategory}`.
**Why:** Every one of these is stable under prior invariants
(definition `patternKey`, global `G-2`). Admitting any other
placeholder (e.g., `{priorityTier}`, `{instanceCount}`,
`{lastSeen}`) would bleed ranking, telemetry, or memory state into
the recommendation string — directly violating constraints #2 and
#5.
**Enforcement:** An unknown placeholder at template load time is a
registry error, rejected fail-closed.

### 3.6 Free-form text

**Decision:** Forbid free-form text in templates. Templates are
**authored** once, in the skill registry; the render step only
substitutes placeholders.
**Why:** Free-form generation would re-introduce non-determinism
and arbitrary claims that are not traceable to a rule. The
constraint "NO Inference Layer" in the prompt is absolute.

### 3.7 Empty-list rendering

**Decision:** Render nothing when the mapping table has no entry
for the pair. No placeholder text such as "no recommendation
available".
**Why:** A visible placeholder reads as a judgment ("nothing to do
here"), which crosses into the decision pillar. Silence is
annotation-faithful.

### 3.8 Multi-child ordering

**Decision:** When a `GlobalPattern` has multiple children (multiple
scopes), emit one recommendation per distinct `normalizedScope`, in
the order of `childPatternKeys` (append-only per `G-4`).
**Why:** The order is already deterministic and append-only; reusing
it avoids introducing a new sort key (which would be a new hidden
input and would break the determinism lemma).

---

## 4. Constraint-by-constraint self-check

| # | Constraint | How the design satisfies it |
|---|---|---|
| 1 | No REJECT/REQUIRE/PROPOSE changes | Recommendation runs strictly after `Overall(C)`; decision engine does not consume any recommendation field. |
| 2 | Disjoint from `FinalScore` and `priorityScore` | Recommendation runs after both are computed and after rows are ordered; the function has no path into either scoring input set (`scoring-model.md §1`, `GlobalPatternPriority.md §2`). |
| 3 | Deterministic | Pure function. Inputs: `(ruleId, semanticCategory, {normalizedScope})`. No clock, no randomness, no memory read, no telemetry read. §5.5 determinism lemma. |
| 4 | Only from `(ruleId, semanticCategory)` | Lookup is exactly-keyed on the pair. No fallback to either field alone. |
| 5 | No new knowledge | Every string is authored in the skill registry at rule-declaration time. Render is literal substitution. |
| 6 | Annotation layer only | Attached at render time; never consumed by decision engine or writer. |
| 7 | No persistence | Function produces values, not records. `patterns.json` and `.write-log.jsonl` untouched. No new schema. |

---

## 5. Validation checklist (from the prompt)

- [x] No schema modified
- [x] No memory write introduced
- [x] No runtime behavior changed
- [x] No decision logic touched
- [x] Recommendations deterministic
- [x] Mapping fully rule-driven
- [x] Annotation layer only

---

## 6. Artifacts produced

| File | Purpose |
|---|---|
| `docs/Claude/GlobalPatternRecommendations.md` | Primary design document — matches the `OUTPUT FORMAT` template from the prompt. |
| `docs/Claude/ExecutionLog6.md` | This log. |
| `docs/Claude/Diffs6.md` | Per-file diff summary (all new additions). |
| `docs/Claude/GeneratedFiles6.md` | File manifest. |
| `docs/Claude/SafetySummary6.md` | Invariant-by-invariant preservation argument. |

No existing file was modified.

---

## 7. Open questions (none blocking)

- Should the mapping-registry schema itself be formalized as a
  `.claude/memory/*.schema.json`? **No** — that would move the
  registry into memory and breach §3.3 above. Formalization belongs
  in the skill-authoring guide, not the memory directory.
- Should `recommendation_template_skipped` become a mandatory
  telemetry event? **Advisory only** — forcing it to be mandatory
  would create a soft coupling between recommendation and telemetry
  that could be misread as authority. Left as an optional audit hook.
- Should templates be able to reference the priority explanation?
  **No** — cross-reference is a renderer responsibility, not a
  template responsibility. Keeping the recommendation record disjoint
  from the ranking record is what lets §5.2 prove non-interference.

---

## 8. Outcome

The design introduces a deterministic, annotation-only
Recommendation Layer that:

- re-expresses rule intent the skill owner already declared,
- runs strictly downstream of every decision and score,
- preserves all 139 `write-safety.md` invariants,
- preserves both the decision pillar and both score pillars
  (`FinalScore` and `priorityScore`),
- requires zero schema, zero persistence, zero new authority,
- is fully reversible by deletion.

The system can now answer *what should I do about this pattern?*
without ever answering *is this pattern approved?* — the second
question remains exclusively the constitution's.
