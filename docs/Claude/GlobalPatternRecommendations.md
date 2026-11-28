# Recommendation Layer Design

**Date:** 2026-04-20
**Extends:** `GlobalPatternPriority.md` (which extended
`GlobalPatternModel.md`, which extended `CandidateModelRefinement.md`,
which refined `ExecutionLog5.md §3.6`).
**Relationship:** Additive, annotation-only. Introduces one derived
artifact (`recommendedActions[]`) per `GlobalPattern`. No new stored
field on any layer, no new schema, no new persistence.

**Hard constraints preserved:**

- `recommendedActions[]` is **computed at render time**, never
  persisted, and never stored on `GlobalPattern`, `PatternDefinition`,
  `PatternInstance`, `patterns.json`, or any artifact on disk.
- Recommendations live strictly in the **annotation pillar**
  (`CLAUDE.md §Three-Pillar Separation`). They cannot enter the
  decision pillar, nor the score pillar used by `scoring-model.md`,
  nor the annotation sub-channel used by `priorityScore`.
- Writer input is unchanged. `WriteIntent` does not reference
  `recommendedActions`.
- `patternKey`, `globalPatternKey`, and `priorityScore` formulas are
  unchanged.
- All 139 `write-safety.md` invariants (W / T / C / S / P / V / I /
  D / X / R / A / G / U) are preserved.
- Runtime passive-mode contract (`orchestration.md §6.2`) and the
  decision-engine non-consumption invariant
  (`decision-engine.md §6.1`) are unaffected.
- Recommendations introduce **no new knowledge**. Every string
  surfaced is authored once, at skill-definition time, as part of the
  skill's read-only metadata — the render step only substitutes
  bounded placeholders.

**Goal:** Give the maintainer a deterministic, rule-driven next step
for each `GlobalPattern` without introducing authority, automation,
or inference.

---

## 1. Placement in the three-pillar model

| Pillar | Who produces | `recommendedActions[]`? |
|---|---|---|
| Decisions | Skills | **No.** Never derived from, never input to. |
| Scores | Passive runtime (`scoring-model.md`) | **No.** Disjoint from `FinalScore`. |
| Scores (sub-channel) | Presentation runtime (`GlobalPatternPriority.md`) | **No.** Disjoint from `priorityScore`; attached *after* ranking. |
| Annotations | Memory (read) + skill metadata (read) | **Yes.** Same authority class as `globally_observed_in_<N>_scopes`, `previously_dismissed`, or `frequently_observed`. |

Cross-pillar rules that hold by construction:

- A recommendation never enters the decision pillar — it never flows
  to `Overall(C)` nor to any skill's `Decision` output.
- A recommendation never enters the score pillar as authority —
  it does not contribute to `FinalScore` (`scoring-model.md §1`) nor
  to `priorityScore` (`GlobalPatternPriority.md §3`).
- A recommendation never enters the score pillar as an ordering term
  — the presentation render attaches recommendations **after** the
  priority tier has already been computed and the rows have already
  been ordered. The recommendations cannot re-sort the report.

---

## Model

A pure function, evaluated at render time:

```
recommend(globalPattern) -> recommendedActions[]
```

| Property | Statement |
|---|---|
| Determinism | Same `GlobalPattern` → same `recommendedActions[]`, byte-identical, every render, forever. |
| Purity | No clock, no randomness, no memory read, no telemetry read, no file read outside the skill's static recommendation registry (read-only). |
| Arity | `0..N`. A `GlobalPattern` whose `(ruleId, semanticCategory)` pair is not in the mapping table yields the empty list; nothing is fabricated. |
| Inputs | Exactly three fields from `GlobalPattern`: `ruleId`, `semanticCategory`, and the `normalizedScope` values of its children (read indirectly via `childPatternKeys` for placeholder substitution only). |
| Outputs | A bounded list of `RecommendedAction` records (shape below). |
| Reversibility | Deleting the mapping table collapses every list to `[]`. No residual state anywhere on disk. |

### 1.1 `RecommendedAction` shape

```json
{
  "actionType": "refactor | remove | isolate | rename | replace | split | move",
  "target":     "human-readable scope description",
  "description": "what should be done (templated)",
  "expectedOutcome": "what improves (architecture / correctness / maintainability)",
  "ruleSource": "ruleId",
  "confidence": "high | medium"
}
```

### 1.2 Field contracts

| Field | Type | Source | Constraints |
|---|---|---|---|
| `actionType` | enum | mapping table | Closed vocabulary (7 values). Expansion is a **T2** change per `CLAUDE.md §D`. |
| `target` | string | derived from `normalizedScope` of child definitions | Human-readable; no paths invented. Same `normalizedScope` → same string. |
| `description` | string | template in mapping table, with `{normalizedScope}`, `{ruleId}`, `{semanticCategory}` substituted | Free-form text is forbidden; template rendering is pure literal replacement. |
| `expectedOutcome` | string | template in mapping table (static phrase per template) | Declared at skill-definition time; never synthesized. |
| `ruleSource` | string | `globalPattern.ruleId`, copied verbatim | Keeps lineage back to the constitutional rule. |
| `confidence` | enum `high \| medium` | mapping table (per-template constant) | No `low`. A template whose fix direction is uncertain is simply not defined — absence beats guessing. |

### 1.3 What `confidence` does and does not mean

- `high` — the fix direction is mechanical and unambiguous given the
  rule (e.g., "sync-over-async via `Task.Run` → remove wrapper").
- `medium` — the fix direction is correct in shape but the target of
  the move/rename depends on the scope (e.g., "move EF reference out
  of abstraction package" — the destination is consumer-specific).
- `low` — **not permitted.** A template that can only produce a
  low-confidence action is not defined. This is a deliberate floor to
  prevent the layer from degrading into speculation.

### 1.4 Non-goals (negative space)

The layer **does not**:

- Read or analyze code.
- Inspect git history, telemetry, or memory.
- Generate patches, diffs, or code suggestions.
- Call any LLM inference step.
- Produce cross-pattern "bundled" recommendations.
- Rank or order recommendations within the list — the mapping table
  defines a fixed order per `(ruleId, semanticCategory)` pair and
  preserves it.

The layer **re-expresses** rule intent that has already been declared
by the skill owner. It is a **lookup**, not a generator.

---

## Mapping Table

The mapping is a **static, skill-owned registry** keyed on the pair
`(ruleId, semanticCategory)`. It is authored once, reviewed as part of
the skill contract, and versioned with the skill. The table itself
is not a memory artifact — it carries the same authority class as the
semantic-category taxonomy in `GlobalPatternModel.md §5`.

### 2.1 Table schema (conceptual — not persisted to memory)

```
MappingEntry := {
  key: { ruleId: string, semanticCategory: string },
  templates: Template[]   // ordered, 1..N; order is part of the contract
}
```

### 2.2 Initial entries (parity with the initial taxonomy)

| `ruleId` | `semanticCategory` | Template count | Summary |
|---|---|---|---|
| `DSR_CONC_001` | `concurrency.async-misuse` | 1 | Remove `Task.Run` wrapper; expose the delegate's natural shape (sync → sync, async → async). |
| `DSR_LEAK_001` | `dependency.abstraction-leakage` | 2 | (a) Move EF Core reference into an infrastructure project. (b) Isolate the abstraction behind a provider-neutral seam. |
| `DSR_LEAK_002` | `dependency.abstraction-leakage` | 2 | (a) Move `MongoDB.Bson` out of `Utilities`. (b) Extract the Bson-dependent code into a Mongo provider project. |
| `DSR_NAME_001` | `naming.utility-noun` | 1 | Rename the type; choose a domain-centric noun in place of `Helper` / `Util` / `Manager` / `Common`. |
| `DSR_API_002` | `public-api.signature` | 2 | (a) Remove the boolean parameter; split the method into two intention-revealing methods. (b) Replace the boolean with a purposeful enum. |
| `DSR_API_003` | `public-api.signature` | 1 | Replace `dynamic` with a typed contract (generic constraint, interface, or sealed DTO). |
| `DSR_SPEC_007` | `persistence.expression-safety` | 1 | Replace `Expression.Invoke` composition with `ParameterRebinder` (`And` / `Or` in the spec composition helpers). |

*(Additions are **T2** per `CLAUDE.md §D.1`. No entry may be added at
render time. No entry may be generated from runtime signal.)*

### 2.3 Lookup rule

```
lookup(ruleId, semanticCategory) -> MappingEntry | ⊥
```

- Exact match on the pair. No fuzzy match, no fallback to either
  field alone.
- Result `⊥` (not found) produces the empty recommendation list.
  The presentation still renders the `GlobalPattern`; it simply omits
  the "Recommended Actions" section for that row.
- Duplicate keys are forbidden at registry-load time and are rejected
  as a skill-metadata error; they never reach the render step.

### 2.4 Cross-skill discipline

As with rule identifiers themselves (`GlobalPatternModel.md §6`),
the mapping table does not cross skills. Two skills that happen to
share a `ruleId` (a bug surfaced as `memory.global_rule_collision`)
produce no recommendations until the collision is resolved —
fail-closed by design.

---

## Templates

Templates are **pure string templates** with a closed placeholder set.

### 3.1 Placeholder vocabulary (closed)

| Placeholder | Source | Stability |
|---|---|---|
| `{normalizedScope}` | `PatternDefinition.normalizedScope` of a child of the global | Stable under `CandidateModelRefinement.md §2.1`. |
| `{ruleId}` | `GlobalPattern.ruleId` | Stable under `GlobalPatternModel.md §G-2`. |
| `{semanticCategory}` | `GlobalPattern.semanticCategory` | Stable under `GlobalPatternModel.md §G-2`. |

No other placeholders exist. Adding one is a **T2** change.

### 3.2 Substitution rules

- Literal replacement. No expression evaluation, no conditional
  rendering, no loops.
- Missing input → the template is **skipped**, not rendered with a
  blank substitution. Skipping is deterministic and logged to the
  render-time trace as `recommendation_template_skipped` (advisory
  telemetry only — `.claude/telemetry/events.md` is append-only and
  already permits render-time events).
- Multi-child scope: when a `GlobalPattern` has multiple children
  (multiple scopes), the template emits **one recommendation per
  distinct `normalizedScope`**, in the order of
  `childPatternKeys` (append-only per `G-4`). This preserves
  determinism and respects the append-only contract of the child
  list.

### 3.3 Template catalogue (by entry in §2.2)

Each bullet is `actionType — description (expectedOutcome, confidence)`.

#### `DSR_CONC_001` / `concurrency.async-misuse`

- `refactor` — *"Remove the `Task.Run` wrapper around the synchronous
  delegate in `{normalizedScope}`; expose the delegate's natural
  shape (sync callers call sync, async callers call an async
  overload)."* (*outcome:* correctness; *confidence:* `high`)

#### `DSR_LEAK_001` / `dependency.abstraction-leakage`

- `move` — *"Move the `Microsoft.EntityFrameworkCore` reference out
  of `{normalizedScope}` (abstraction layer) into an infrastructure
  project."* (*outcome:* architecture; *confidence:* `high`)
- `isolate` — *"Introduce a provider-neutral seam in
  `{normalizedScope}` and relocate EF-specific types behind it
  (Cardinal Rule §C.2)."* (*outcome:* architecture; *confidence:*
  `medium`)

#### `DSR_LEAK_002` / `dependency.abstraction-leakage`

- `move` — *"Move the `MongoDB.Bson` reference out of
  `{normalizedScope}` into a Mongo provider project."* (*outcome:*
  architecture; *confidence:* `high`)
- `split` — *"Extract the Bson-dependent portion of
  `{normalizedScope}` into a dedicated Mongo-facing module; keep the
  remainder provider-neutral."* (*outcome:* architecture;
  *confidence:* `medium`)

#### `DSR_NAME_001` / `naming.utility-noun`

- `rename` — *"Rename the type in `{normalizedScope}` to a
  domain-centric noun; the `Helper` / `Util` / `Manager` / `Common`
  family is forbidden (`CLAUDE.md §F` item 8)."* (*outcome:*
  maintainability; *confidence:* `medium`)

#### `DSR_API_002` / `public-api.signature`

- `split` — *"Remove the boolean parameter in `{normalizedScope}`
  and split the method into two intention-revealing methods."*
  (*outcome:* maintainability; *confidence:* `high`)
- `replace` — *"Replace the boolean parameter in `{normalizedScope}`
  with a purposeful `enum`; the call sites become self-documenting."*
  (*outcome:* maintainability; *confidence:* `medium`)

#### `DSR_API_003` / `public-api.signature`

- `replace` — *"Replace `dynamic` in `{normalizedScope}` with a typed
  contract (generic constraint, interface, or sealed DTO)."*
  (*outcome:* correctness; *confidence:* `high`)

#### `DSR_SPEC_007` / `persistence.expression-safety`

- `replace` — *"Replace `Expression.Invoke` composition in
  `{normalizedScope}` with `ParameterRebinder` (`And` / `Or` helpers)
  — Cardinal posture on expression translation safety."*
  (*outcome:* correctness; *confidence:* `high`)

### 3.4 Template authoring discipline

- Templates are **authored, not generated**. Every string above exists
  in the skill's read-only metadata; the render step only substitutes
  `{normalizedScope}`, `{ruleId}`, `{semanticCategory}`.
- Templates **do not reference** any memory or telemetry signal
  (`historical_signal`, `priorityScore`, `priorityTier`, or any
  disposition). A template whose text mentions "frequently observed"
  or "recently dismissed" is a **contract violation** and is
  rejected at registry-load time.
- Templates **do not cite** `priorityScore` or `priorityTier`; they
  re-express rule intent only. Cross-reference to priority is the
  responsibility of the presentation layer (§4), not the template.

---

## Integration

### 4.1 Attachment point

Recommendations attach to `GlobalPattern`. Not to `PatternInstance`,
not to `PatternDefinition`, not to `WriteIntent`, not to any skill
finding. The attachment is a read-time annotation, never written back.

```
render(report)
  ├── compute(FinalScore)                              [scoring-model.md §1]
  ├── compute(priorityScore, priorityTier, explanation) [GlobalPatternPriority.md §3–5]
  ├── order(rows by priorityTier then priorityScore)    [GlobalPatternPriority.md §4]
  └── foreach row → attach(recommend(row.globalPattern)) [THIS LAYER]
```

The attachment step is **the last** transformation before the report
is serialized. It cannot feed back into ranking because ranking has
already been finalized by the time it runs.

### 4.2 Rendering contract

- Rendered under a dedicated section per row, labelled
  **"Recommended Actions (Non-authoritative)"**. The
  non-authoritative label is normative — renderers MUST include it.
- Rendered **after** the priority-ranking row
  (`GlobalPatternPriority.md §8`) and **after** the consolidation
  annotation (`GlobalPatternModel.md §10`).
- Empty lists render as nothing — no placeholder text, no "no
  recommendations available" line. Absence of a section means the
  mapping table had no entry; there is no weaker state to communicate.

### 4.3 Presentation sketch (illustrative, non-normative)

```
┌─ Pattern Consolidation (Annotation Layer) ─────────────
│ [critical]  gp-<ef-core-leak-in-abstraction>        (score 0.84, cardinal §C.2)
│             └─ 1 scope / 7 instances
│             └─ Recommended Actions (Non-authoritative)
│                • [move]    Move the Microsoft.EntityFrameworkCore reference
│                            out of Domain.Specifications/Aggregations
│                            into an infrastructure project.
│                            outcome: architecture · confidence: high · rule: DSR_LEAK_001
│                • [isolate] Introduce a provider-neutral seam in
│                            Domain.Specifications/Aggregations and
│                            relocate EF-specific types behind it.
│                            outcome: architecture · confidence: medium · rule: DSR_LEAK_001
│ [high]      gp-<sync-over-async-via-taskrun>        (score 0.68)
│             └─ 1 scope / 2 instances
│             └─ Recommended Actions (Non-authoritative)
│                • [refactor] Remove the Task.Run wrapper around the
│                             synchronous delegate in TryCatchExtensions;
│                             expose the delegate's natural shape.
│                             outcome: correctness · confidence: high · rule: DSR_CONC_001
└─────────────────────────────────────────────────────────
```

### 4.4 Explanation linkage

Each `RecommendedAction` is explainable through two independent
pointers, both of which already exist in the system:

1. `ruleSource = ruleId` — points back to the skill rule and, via
   `constitutionalMapping`, back to the constitutional section
   (`§C.*` / `§F.*`).
2. The adjacent priority explanation
   (`GlobalPatternPriority.md §5.1`) — answers "why is this one
   surfaced first?"

These pointers are **read-only references**. The recommendation does
not carry the priority explanation as a field; cross-reference is
the renderer's responsibility. This keeps the recommendation record
disjoint from the ranking record, which is what lets §5.2 prove
non-interference.

### 4.5 Worked examples (the two v3 shadow candidates)

#### Candidate A — `gp-<sync-over-async-via-taskrun>`

Inputs:
- `ruleId = DSR_CONC_001`
- `semanticCategory = concurrency.async-misuse`
- child `normalizedScope = TryCatchExtensions` (illustrative)

Output:

```json
[
  {
    "actionType": "refactor",
    "target": "TryCatchExtensions",
    "description": "Remove the Task.Run wrapper around the synchronous delegate in TryCatchExtensions; expose the delegate's natural shape (sync callers call sync, async callers call an async overload).",
    "expectedOutcome": "correctness",
    "ruleSource": "DSR_CONC_001",
    "confidence": "high"
  }
]
```

#### Candidate B — `gp-<ef-core-leak-in-abstraction>`

Inputs:
- `ruleId = DSR_LEAK_001`
- `semanticCategory = dependency.abstraction-leakage`
- child `normalizedScope = Domain.Specifications/Aggregations`

Output:

```json
[
  {
    "actionType": "move",
    "target": "Domain.Specifications/Aggregations",
    "description": "Move the Microsoft.EntityFrameworkCore reference out of Domain.Specifications/Aggregations (abstraction layer) into an infrastructure project.",
    "expectedOutcome": "architecture",
    "ruleSource": "DSR_LEAK_001",
    "confidence": "high"
  },
  {
    "actionType": "isolate",
    "target": "Domain.Specifications/Aggregations",
    "description": "Introduce a provider-neutral seam in Domain.Specifications/Aggregations and relocate EF-specific types behind it (Cardinal Rule §C.2).",
    "expectedOutcome": "architecture",
    "ruleSource": "DSR_LEAK_001",
    "confidence": "medium"
  }
]
```

Neither list depends on `priorityScore`, `priorityTier`, memory
history, or telemetry. Both lists are byte-identical across renders.

---

## Safety Guarantees

Four independent properties. Each is stated, then proven by
construction.

### 5.1 Recommendations do not alter decisions

**Claim.** For every change `C`, `Overall(C)` is identical with and
without the recommendation layer.

**Proof.**
- Skills read: skill inputs, memory snapshot, telemetry window.
  Recommendations are not in any of these sets.
- `Overall(C)` consumes skill decisions via the conflict-resolution
  protocol (`CLAUDE.md §J`). Recommendations are not a skill output.
- The recommendation function runs strictly downstream of
  `Overall(C)` — it executes at render time, when the decision is
  already final (`§4.1` flow). No feedback edge exists.
- Therefore the decision path is a strict prefix of the render path,
  and the render suffix cannot perturb the prefix. ∎

### 5.2 Recommendations do not affect scoring or ranking

**Claim.** Neither `FinalScore` (`scoring-model.md §1`) nor
`priorityScore` (`GlobalPatternPriority.md §3`) depend on
`recommendedActions[]`.

**Proof.**
- `FinalScore` inputs are enumerated in `scoring-model.md §1.1–1.4`;
  the set contains no reference to any recommendation field.
- `priorityScore` inputs are enumerated in
  `GlobalPatternPriority.md §2` (`decisionStrength`,
  `constitutionalSeverity`, `scopeSpread`, `instanceVolume`). No
  recommendation-derived term appears.
- The flow in §4.1 places `recommend(...)` after both score
  computations and after ordering. The recommendation step
  **cannot re-sort** the row set because the sort has already
  committed and the result has been materialized.
- No shared mutable state exists between the recommendation step and
  either score computation (both are pure functions consuming
  disjoint input sets). ∎

### 5.3 Recommendations do not trigger writes

**Claim.** The recommendation layer performs no write to
`patterns.json`, `.write-log.jsonl`, `actor-registry.json`,
`authorization-policy.json`, any `.claude/telemetry/*` file (other
than advisory `recommendation_template_skipped` events, which are
append-only by the existing telemetry contract and carry no
recommendation payload), or any schema.

**Proof.**
- The function is pure: input `GlobalPattern`; output a list of
  value records. No file descriptor is opened on the write path.
- The mapping table is a **skill-owned read-only registry**, the same
  authority class as the semantic-category taxonomy in
  `GlobalPatternModel.md §5`. It is part of the skill contract, not
  a memory artifact.
- The writer's input set (the `Candidate → WriteIntent` pipeline of
  `ExecutionLog5.md §3`) contains no recommendation field.
  `WriteIntent` schemas under `.claude/memory/*.schema.json` are
  untouched. W1–W12 in `write-safety.md` remain satisfied because
  the recommendation step is strictly post-report.
- Therefore every observable on disk — `patterns.json`,
  `.write-log.jsonl`, the authorization triplet, and every `schema.json`
  — is byte-identical with and without this layer. ∎

### 5.4 Recommendations are removable without system impact

**Claim.** Deleting this layer yields identical governance behavior.

**Proof.**
- The layer's only artifacts are (a) this document and (b) the
  skill-owned mapping registry. Neither is referenced by the
  decision engine, the writer, or any schema.
- Removing (a) deletes documentation only.
- Removing (b) makes the lookup function universally return `⊥`,
  which collapses every `recommendedActions[]` to `[]`. The renderer
  then omits the "Recommended Actions (Non-authoritative)" section,
  per §4.2. The rest of the report — priority ranking,
  consolidation, raw findings — is byte-identical.
- All 139 `write-safety.md` invariants continue to hold because the
  layer never interacted with them. ∎

### 5.5 Determinism lemma

Given a fixed `GlobalPattern` and a fixed mapping registry version,
`recommend(globalPattern)` is a pure function with no hidden inputs:

```
recommend(gp) = apply(templates(lookup(gp.ruleId, gp.semanticCategory)),
                      gp.ruleId,
                      gp.semanticCategory,
                      sortedDistinct(child.normalizedScope for child in gp.children))
```

- `lookup` is a finite map with no wildcards.
- `apply` is literal string substitution with a closed placeholder
  set.
- `sortedDistinct` is a deterministic projection on an append-only
  list (`G-4`).

Therefore two renders with identical `(gp, registryVersion)` produce
identical lists, in identical order, with identical bytes. ∎

---

## 6. Invariants preserved (summary table)

| Layer | Status |
|---|---|
| `patternKey` formula | Unchanged. |
| `globalPatternKey` formula | Unchanged. |
| `priorityScore` / `priorityTier` formulas | Unchanged, disjoint. |
| `GlobalPattern.childPatternKeys[]` | Unchanged — recommendation reads it; never mutates it. |
| `write-safety.md` invariants (139) | Unchanged — nothing on the write path sees `recommendedActions[]`. `G-6` (`GlobalPattern` invisible to writer) still holds; the recommendation inherits that invisibility. |
| `patterns.json` | `[]` — unchanged. |
| `.write-log.jsonl` | 8 lines — unchanged. |
| Authorization system | Unchanged. |
| Runtime passive-mode decision/score pillars | Unchanged. The recommendation is an annotation-pillar artifact. |
| `scoring-model.md §1` (`FinalScore`) | Unchanged and disjoint. |
| `decision-engine.md §6.1` non-consumption | Preserved. Decision engine consumes neither the recommendation nor any template. |
| Skills, schemas, constitution, source tree | Unchanged. |

---

## 7. Reversibility

The recommendation layer is a pure function with a static registry.
Removing it means deleting this document and turning off the
corresponding render step; the registry collapses and every list
becomes `[]`. Every observable on disk is already byte-identical to
the pre-recommendation state — because the recommendation layer
never touched any of them.

---

## 8. Summary

> `recommendedActions[]` is a **derived**, **read-only**,
> **annotation-layer** list attached to `GlobalPattern` at render
> time. It re-expresses existing rule intent through a
> skill-authored mapping table keyed on `(ruleId, semanticCategory)`,
> producing 0..N deterministic recommendations with bounded
> placeholder substitution. Nothing is stored. No pipeline stage is
> modified. No invariant is relaxed. Recommendations surface
> *what to do next* without altering *who decides what matters* —
> that authority remains exclusively with the skills and the
> constitution.

The system now knows how to say *try this fix first*, without ever
saying *this fix is approved*, *this fix is required*, or *this
pattern is more important because this fix exists*. The
recommendation layer is purely additive, fully reversible, and
annotation-only.
