# Decision Engine (Advisory)

> **Status:** Advisory reduction model for combining multi-skill findings
> into a single governance outcome. **Does not override** skill outputs,
> `CLAUDE.md` Section J, or the Cardinal Rules (Section C).

---

## 1. Decision Priority

Decisions are ordered by strength. In any aggregation, the strongest
decision present wins the overall outcome.

```
REJECT  >  REQUIRE  >  PROPOSE  >  INFORM
```

| Decision   | Semantics                                                 | Blocking? |
|------------|-----------------------------------------------------------|-----------|
| `REJECT`   | Change must not proceed.                                  | Yes       |
| `REQUIRE`  | Change may proceed only if the named condition is met.    | Yes       |
| `PROPOSE`  | Non-blocking improvement suggestion.                      | No        |
| `INFORM`   | Contextual observation, no action required.               | No        |

`REQUIRE` with an unmet condition is **treated as `REJECT`** — matching
`CLAUDE.md` Section J "Decision Semantics".

---

## 2. Multi-Skill Aggregation Rules

Let `F` = the set of all findings produced by all skills for a single
change.

**Rule 2.1 — Presence-based reduction.**

```
Overall(F) =
    REJECT               if any f ∈ F has decision = REJECT
  | CONDITIONAL_APPROVE  if any f ∈ F has decision = REQUIRE
  | APPROVE_WITH_ADVICE  if any f ∈ F has decision = PROPOSE
  | APPROVE              otherwise
```

**Rule 2.2 — No override by aggregation.** The runtime may not upgrade
or downgrade a skill's own decision. A `PROPOSE` from one skill never
becomes a `REJECT` because another skill also reported; the per-skill
record is preserved verbatim in the final report.

**Rule 2.3 — Conditions are conjunctive.** Multiple `REQUIRE` findings
produce `CONDITIONAL_APPROVE` only if **all** conditions are satisfied.
Otherwise the outcome is `REJECT`.

**Rule 2.4 — Findings are not suppressed.** Aggregation may group
duplicate findings (see `signal-processing.md`) but the source records
remain addressable for audit.

---

## 3. Conflict Resolution Strategy

Follows `CLAUDE.md` Section J "Conflict Resolution Protocol" verbatim.
Summarized here for convenience; the constitution is authoritative.

1. **Constitution wins** — Sections A–D of `CLAUDE.md` override every
   skill output.
2. **Priority order** — Correctness > Compatibility > Consistency >
   Performance > AI Usability > Ergonomics.
3. **Veto hierarchy** —
   - `governance/*` → absolute veto
   - `api-contract/*`, `persistence/*` → conditional veto
   - `architecture/*` → counter-proposal only
   - `evolution/*` → advisory only
   - `testing/*` → conditional veto, test code only
4. **Mandatory decision** — choose one outcome, justify by priority
   order, offer a fallback only when ambiguity is irreducible.
5. **Conflict logging** — record conflicting skills, winning rule, and
   justification.

See also `conflict-resolution.md` for worked examples.

---

## 4. No Enforcement Override

The decision engine:

- **Cannot** invert a `REJECT` into an `APPROVE`.
- **Cannot** downgrade `REQUIRE` to `PROPOSE`.
- **Cannot** introduce a `REJECT` that no skill produced.
- **Cannot** suppress a skill's finding from the final report.

Aggregation is strictly a **reducer** over the decision lattice, not a
policy override.

---

## 5. Output Shape

A fully-evaluated change produces:

```
{
  "outcome": "APPROVE | APPROVE_WITH_ADVICE | CONDITIONAL_APPROVE | REJECT",
  "winning_rule": "<section reference from CLAUDE.md>",
  "findings": [ <raw per-skill records, untouched> ],
  "conditions": [ <REQUIRE records that must be satisfied> ],
  "conflicts": [ <pairs of skills with divergent decisions on same target> ],
  "justification": "<priority-order reasoning>"
}
```

This shape is **advisory** and for presentation only. It does not
replace any existing skill report format.

---

## 6. Relationship to the Scoring Model

Scoring (`scoring-model.md`) is a **presentation ranker**, not a
decision source. The decision engine consumes skill outputs; scores
may reorder findings within the same decision tier but never change a
finding's decision.

### 6.1 Non-Consumption Invariant (Normative)

The decision engine **does not read**:

- `FinalScore`
- `confidence` (as a numeric factor in `Overall`)
- `severity` (as a numeric factor in `Overall`)
- `frequency_weight`
- `historical_signal`
- any memory entry from `.claude/memory/patterns.json`

The decision engine **only reads**:

- `finding.decision` — the enum `REJECT | REQUIRE | PROPOSE | INFORM`
- `finding.conditions` — the condition list attached to `REQUIRE`

Formally, for any two finding sets `F₁` and `F₂` differing only in
scoring, memory annotations, or ordering:

```
Decisions(F₁) ≡ Decisions(F₂)  ⇒  Overall(F₁) ≡ Overall(F₂)
```

Scoring and memory are thus **isolated** from `Overall`. This is the
hard boundary between the presentation layer and the decision layer.

---

## 7. Passive Mode Clarification

When the passive runtime influence phase is active
(`orchestration.md §6`), the decision engine operates under
**stricter** non-override rules:

1. The runtime MUST NOT synthesize a decision not produced by a skill.
2. The runtime MUST NOT upgrade `PROPOSE → REQUIRE` or
   `REQUIRE → REJECT`, even when scoring is high.
3. The runtime MUST NOT downgrade `REJECT → REQUIRE` or
   `REQUIRE → PROPOSE`, even when scoring is low or memory marks the
   pattern `accepted`.
4. The runtime MUST NOT collapse decisions of different strength into
   a single entry. `REJECT` and `PROPOSE` on the same target are
   rendered separately (`signal-processing.md §8.3 Example C`).
5. Aggregation is a **reducer over presentation**; it is not a
   reducer over decision strength. The presence of a `REJECT` always
   surfaces a `REJECT` in the final output.

### 7.1 Invariants (Decision-Level)

For any finding set `F` and its passive-processed view `F'`:

```
{ d : f ∈ F,  d = decision(f) }  ≡  { d : f' ∈ F', d = decision(f') }
                                                (as a multiset)

Overall(F)  ≡  Overall(F')
```

Decisions are preserved as a multiset; the overall outcome is
byte-identical. The passive phase affects ordering, grouping, and
annotation only.

### 7.2 Audit Guarantee

Every finding in the raw set `F` must be recoverable from the
presentation set `F'` via the audit log emitted by
`signal-processing.md §8.4`. Round-trip equivalence is a hard
requirement; any implementation that cannot round-trip MUST fall back
to the raw view (`orchestration.md §6.5`).
