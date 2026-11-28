# Scoring Model (Advisory)

> **Status:** Advisory ranking model. Scores **do not** change decisions.
> Scores order findings for presentation and prioritize remediation
> effort. A high score never turns a `PROPOSE` into a `REJECT`; a low
> score never neutralizes a `REJECT`.

---

## 0. Separation of Scoring and Decision Semantics (Normative)

Scoring and decisions live in **separate, non-communicating domains**.
This is an invariant of the governance system.

| Domain        | Produced by         | Consumed by         | Affects                  |
|---------------|---------------------|---------------------|--------------------------|
| **Decision**  | Skills              | Decision engine     | `Overall(C)`, outcome    |
| **Scoring**   | Passive runtime     | Presentation layer  | Row order, emphasis only |

**Decision flow (authoritative):**

```
Skills → Decision Engine → Overall(C)
```

No step in this flow reads `FinalScore`, `confidence`, `severity` (as
a float), `frequency_weight`, or `historical_signal`. The decision
engine sees only the `decision` enum (`REJECT | REQUIRE | PROPOSE |
INFORM`) and the `conditions` attached to `REQUIRE` findings.

**Scoring flow (advisory):**

```
Passive Runtime → FinalScore → Presentation Sort
```

Scoring reads skill outputs and optional memory, but writes only to
the sort key and display metadata. It never writes back to decisions.

### 0.1 Hard Separation Invariants

1. **Score is never a decision input.** `Overall(F)` is a function of
   decisions alone; it is invariant under any score transformation
   applied to `F`.
2. **Decision is never a score input.** The score formula reads
   `confidence`, `severity`, `frequency`, `historical_signal`. It
   does not read the `decision` enum — tier-based display ordering
   is separate from the score and is applied **after** score-based
   intra-tier ordering.
3. **Scoring cannot escape presentation.** A score is attached to
   a finding for display; it is never written back to the finding's
   decision, to memory, or to telemetry as a decision-influencing
   signal.
4. **Zero-score and max-score are semantically equivalent to the
   decision engine.** Both produce the same `Overall(F)`.

---

## 1. Scoring Formula

```
FinalScore(f) =
    (confidence(f) × severity(f))
  × frequency_weight(f)
  × historical_signal(f)   // optional; defaults to 1.0 if unknown
```

Where:

| Factor              | Type     | Range         | Source                                    |
|---------------------|----------|---------------|-------------------------------------------|
| `confidence`        | float    | `[0.0, 1.0]`  | Skill output (`finding.confidence`)       |
| `severity`          | float    | `[0.1, 1.0]`  | Mapped from `severity` enum (table below) |
| `frequency_weight`  | float    | `[1.0, 2.0]`  | Signal processor (`signal-processing.md`) |
| `historical_signal` | float    | `[0.5, 1.5]`  | Memory (`../memory/patterns.json`)        |

### 1.1 Severity Mapping

| Severity   | Numeric |
|------------|---------|
| `critical` | 1.0     |
| `high`     | 0.75    |
| `medium`   | 0.5     |
| `low`      | 0.25    |
| `info`     | 0.1     |

### 1.2 Frequency Weight

Computed per change, based on deduplicated occurrences of the same
pattern across targeted files:

| Occurrences | Weight |
|-------------|--------|
| 1           | 1.0    |
| 2–5         | 1.25   |
| 6–20        | 1.5    |
| 21+         | 2.0    |

### 1.3 Historical Signal (Optional)

Drawn from `.claude/memory/patterns.json`. Absent memory entries produce
`1.0` — i.e., no effect. Precedents:

| Memory Status             | Historical Signal |
|---------------------------|-------------------|
| `accepted` (user accepted)| 0.5               |
| `dismissed` (user rejected)| 1.5              |
| `observed` (neutral)      | 1.0               |

Accepted patterns are de-emphasized (less noisy on re-appearance);
dismissed patterns stay prominent because the user chose not to fix
them — they should not quietly disappear.

### 1.3.a Historical Signal Is Not Authority

The `historical_signal` factor is a **presentation weight only**. It
MUST NOT be interpreted as:

- Approval or waiver of the current finding.
- Evidence that the finding is no longer valid.
- A directive to hide, suppress, or downgrade the finding.
- A substitute for a skill-issued decision.

Bounds: `historical_signal ∈ [0.5, 1.5]`. The minimum value of `0.5`
cannot drive `FinalScore` to zero; a finding with
`historical_signal = 0.5` is still rendered and still preserves its
decision enum. The maximum value of `1.5` cannot elevate a
`PROPOSE` above the `REJECT` tier — tier ordering dominates the
score (`§5.1`).

If `historical_signal` is absent, malformed, or produced by a
memory file that fails schema validation, the value defaults to
`1.0` (no effect). Missing memory MUST NOT degrade governance
output — it MUST degrade to "no annotation."

---

## 2. What Scoring Is Advisory About

Scoring influences:

- **Order** in which findings are presented.
- **Grouping** of near-duplicate findings.
- **Summary emphasis** in multi-finding reports.

Scoring does **not** influence:

- Decision type (`REJECT | REQUIRE | PROPOSE | INFORM`).
- Whether a finding is surfaced at all — every finding is surfaced.
- Cardinal rule enforcement — Sections C and D.1 of `CLAUDE.md`.
- Any skill's internal logic.

---

## 3. Guarantees

1. **Non-invasive.** Removing the scoring model produces the same
   decisions; only the presentation ordering reverts to skill-declared
   order.
2. **No suppression.** A low score never drops a finding from the report.
3. **No upgrade.** A high score never elevates a finding's decision.
4. **Deterministic.** Given the same inputs, the score is identical.
5. **Transparent.** The score's inputs are recorded alongside the
   finding for audit.

---

## 4. Example

A `persistence/expression-translation-safety` finding:

```
confidence        = 0.9
severity          = high       → 0.75
frequency         = 3 files    → 1.25
historical_signal = unknown    → 1.0

FinalScore = (0.9 × 0.75) × 1.25 × 1.0 = 0.844
```

Compared to an `ai-usability/api-design-standards` finding on the same
change:

```
confidence        = 0.7
severity          = medium     → 0.5
frequency         = 1          → 1.0
historical_signal = accepted   → 0.5

FinalScore = (0.7 × 0.5) × 1.0 × 0.5 = 0.175
```

Both findings remain in the report; the translation-safety finding is
presented first. Neither decision is altered.

---

## 5. Passive Mode Sorting Logic

Under the passive runtime influence phase (`orchestration.md §6`),
scores drive a **two-level sort** applied to the final report:

```
sort findings by:
  1. decision_tier_rank  asc   // REJECT=0, REQUIRE=1, PROPOSE=2, INFORM=3
  2. FinalScore           desc
  3. severity_numeric     desc
  4. skill                asc  // stable tiebreaker
  5. rule_id              asc
  6. first_target         asc
```

### 5.1 What Sort Order Guarantees

1. **Tier isolation.** No finding is ever displayed in a tier it does
   not belong to. A high-scored `PROPOSE` never appears above a
   `REJECT`, regardless of score magnitude.
2. **No cross-tier promotion.** Scoring cannot move a finding between
   tiers. Section 3 guarantees this.
3. **Stable output.** The tiebreaker chain produces byte-identical
   output for identical inputs. Determinism is a hard requirement.

### 5.2 What Sort Order Does NOT Do

- It does not **filter**. Every finding is still rendered.
- It does not **merge** findings across tiers.
- It does not **reweight** decisions. `FinalScore` affects the
  position of the line, not the prefix (`[REJECT]`, `[REQUIRE]`, etc.).
- It does not **consult memory as authority**. Memory's
  `historical_signal` is a float multiplier; it never gates visibility.

### 5.3 Examples

Given three findings on a single change:

| # | Skill                                    | Decision | Score |
|---|------------------------------------------|----------|-------|
| 1 | `architecture/system-simplifier`         | PROPOSE  | 0.95  |
| 2 | `persistence/provider-convergence`       | REJECT   | 0.55  |
| 3 | `governance/abstraction-leakage-detector`| REJECT   | 0.60  |

Sorted output order:

```
[REJECT]
  3. governance/abstraction-leakage-detector  (score 0.60)
  2. persistence/provider-convergence         (score 0.55)

[PROPOSE]
  1. architecture/system-simplifier           (score 0.95)
```

The `PROPOSE` with the highest raw score still appears **below** both
`REJECT` entries because tier rank dominates. Inside the `REJECT`
tier, the higher score leads.
