# Signal Processing (Advisory)

> **Status:** Advisory noise-reduction model. Signal processing groups
> and ranks findings but **never drops a `REJECT` or `REQUIRE`**.

---

## 1. Objectives

1. Reduce duplicate noise when the same pattern appears in many places.
2. Group related findings for readability.
3. Filter low-signal informational output when higher-signal output is
   already present.

These are **presentation** objectives. Every finding remains in the
underlying record set and can be retrieved for audit.

---

## 2. Deduplication Rules

A finding is considered a **duplicate** of another when **all** of:

- Same `skill`
- Same `decision`
- Same *canonical rule identifier* (e.g. `DSR_DOM_001`, section anchor,
  or skill-emitted `rule_id`)
- Targets within the **same symbol scope** (type, method, or file if
  the finding is file-scoped)

Duplicates are collapsed into a single record with:

- `occurrences` = count
- `targets` = array of all original targets
- `first_target` = first target in source order
- `confidence` = max of collapsed confidences

Deduplication is **reversible**: the original records remain recoverable
from the audit log.

### 2.1.a Audit Log Schema (Normative)

Every aggregated finding MUST carry an `audit` block that makes
deduplication strictly reversible. This is a hard requirement — an
implementation that cannot produce the `audit` block falls back to the
raw view (`§7 Failure Mode`).

Required fields per aggregated record:

| Field              | Type                 | Required | Meaning                                                        |
|--------------------|----------------------|:--------:|----------------------------------------------------------------|
| `audit.source_ids` | array&lt;string&gt;  | yes      | Stable IDs of every raw finding collapsed into this record.    |
| `audit.targets`    | array&lt;TargetRef&gt; | yes    | Full target list; length equals `occurrences`.                 |
| `audit.skill`      | string               | yes      | Single originating skill (dedup never crosses skills).         |
| `audit.rule_id`    | string               | yes      | Single originating rule (dedup never crosses rules).           |
| `audit.decision`   | enum                 | yes      | Single originating decision (dedup never crosses strengths).   |
| `audit.severity`   | enum                 | yes      | Single originating severity (dedup never crosses severities).  |
| `audit.confidence_max` | float            | yes      | `max` of confidences across collapsed records.                 |
| `audit.first_seen` | int                  | yes      | Source-order position of the first collapsed record.           |

**Round-trip contract.** From the aggregated record plus the raw
finding set, the original records MUST be reconstructible by:

```
RawView(aggregated) = [ raw_findings[i] for i in aggregated.audit.source_ids ]
```

The reconstructed list equals the pre-aggregation records as a
multiset and preserves source order when sorted by
`audit.first_seen`.

### 2.1.b Reversibility Invariant

For any finding set `F` and its deduplicated view `D = Dedup(F)`:

```
Union over d ∈ D of RawView(d)  ≡  F       (multiset equality)
```

No record in `F` may be absent from the union. If this equivalence
cannot be verified, the deduplicator MUST discard `D` and emit `F`
directly.

### 2.1 What Never Dedupes

- `REJECT` findings across *different rules* — never collapsed.
- `REQUIRE` findings with *different conditions* — never collapsed.
- Findings with different `severity` — never collapsed.
- Findings from different skills, even if textually similar.

---

## 3. Cross-File Aggregation

When a single pattern appears across multiple files in one change:

1. Emit **one aggregated finding** with `occurrences` and the list of
   targets.
2. Retain **per-file sub-records** for navigation.
3. Apply the frequency weight from `scoring-model.md`.

Aggregation does not change the decision. A `REJECT` that appears in
20 files produces one aggregated `REJECT` with 20 targets — still a
`REJECT`, not a summary.

---

## 4. Noise Filtering Principles

Applied **only** to `INFORM` and `PROPOSE` findings, and only when:

1. Higher-severity findings exist on the **same target**, AND
2. The `INFORM`/`PROPOSE` finding covers a subset of the higher
   finding's rationale.

In that case the lower finding is **grouped under** the higher one, not
dropped. It remains visible as a child entry.

### 4.1 Hard Boundaries

The signal processor MUST NOT:

- Suppress any `REJECT` or `REQUIRE`.
- Hide findings from `governance/*`, `api-contract/*`, `persistence/*`,
  or `testing/*` at any severity.
- Filter findings solely by age, frequency, or memory state.
- Collapse findings across skills.

---

## 5. Interaction with Memory

Memory (`.claude/memory/patterns.json`) provides prior acceptance state.
Signal processing may:

- Mark a finding as `historically_accepted` for presentation.
- Apply the `historical_signal` factor to its score.

Signal processing may **not**:

- Drop a finding because it was previously dismissed.
- Auto-accept a finding because it was previously accepted.
- Modify the memory store (write-path is separate; see
  `../memory/lifecycle.md`).
- Treat a memory entry as evidence of correctness, approval,
  dispensation, waiver, or any form of authority.
- Use a memory entry to justify lowering a decision's strength or
  removing a finding from the report.
- Surface memory annotations in a way that could be read as a
  skill-issued decision — annotations are presentation labels, never
  decisions.

### 5.1 Memory Is a Label, Not a Verdict

Memory annotations (`previously_dismissed`, `frequently_observed`,
`previously_accepted`, `new_pattern`) carry **zero decision-making
weight**. They are presentation metadata, equivalent in authority to
a timestamp or a file path. Specifically:

1. `previously_accepted` does NOT mean "this finding can be ignored."
   It means a maintainer accepted a prior occurrence in context; the
   current occurrence is still evaluated by skills and rendered with
   its original decision strength.
2. `previously_dismissed` does NOT mean "this finding is invalid."
   It means a maintainer previously chose not to act; the current
   skill output stands.
3. `frequently_observed` does NOT confer importance beyond what the
   skill already assigned via `decision` and `severity`.
4. `new_pattern` does NOT confer novelty weight; it merely indicates
   the absence of memory.

Only **skills** produce decisions. Memory only annotates.

---

## 6. Determinism

Signal processing is a pure function of:

- The finding set for the current change.
- The memory snapshot at evaluation time.

Given identical inputs, the output is identical. The processor records
its inputs in telemetry (`../telemetry/events.md`, event
`signal.processed`) for reproducibility.

---

## 7. Failure Mode

If any processing step fails:

1. Emit raw, unprocessed findings.
2. Preserve every `REJECT` and `REQUIRE`.
3. Emit telemetry event `signal.processing_degraded`.
4. Continue evaluation — the governance system is never blocked by
   signal-processing failure.

---

## 8. Output Formatting Template (Passive Mode)

When the passive runtime influence phase is active
(`orchestration.md §6`), the final report is rendered in the structured
form below. The template is presentation-only; it does not change the
finding set.

### 8.1 Canonical Template

```markdown
┌─ Governance Evaluation ───────────────────────────────
│ Mode: Runtime Passive (Read-Only Influence)
├──────────────────────────────────────────────────────

[REJECT]
- <skill> — <rule_id>: <rationale>
  Targets (n): <file1>, <file2>, ...
  Score: <FinalScore>   Memory: <annotation?>

[REQUIRE]
- <skill> — <rule_id>: <condition>
  Targets (n): <file1>, ...
  Score: <FinalScore>   Memory: <annotation?>

[PROPOSE]
- <skill> — <rule_id>: <suggestion>
  Targets (n): <file1>, ...
  Score: <FinalScore>   Memory: <annotation?>

[INFORM]
- <skill> — <rule_id>: <observation>
  Targets (n): <file1>, ...
  Score: <FinalScore>   Memory: <annotation?>

└──────────────────────────────────────────────────────
```

### 8.2 Ordering Rules

1. **Decision tier** (outermost): `REJECT` → `REQUIRE` → `PROPOSE` →
   `INFORM`. This matches the decision lattice in
   `decision-engine.md §1`.
2. **Within a tier**: sort by `FinalScore` descending
   (`scoring-model.md §1`).
3. **Stable tiebreakers** (in order): `severity` numeric desc,
   `skill` ascending, `rule_id` ascending, `first_target` ascending.

Ordering is **display-only**. The underlying finding set remains
unordered and each record retains its provenance.

### 8.3 Aggregation Examples

**Example A — Cross-file duplicate `PROPOSE` (5 occurrences → 1 entry):**

Raw input:

```
PROPOSE  architecture/system-simplifier  R-SIMP-3  src/A.cs
PROPOSE  architecture/system-simplifier  R-SIMP-3  src/B.cs
PROPOSE  architecture/system-simplifier  R-SIMP-3  src/C.cs
PROPOSE  architecture/system-simplifier  R-SIMP-3  src/D.cs
PROPOSE  architecture/system-simplifier  R-SIMP-3  src/E.cs
```

Aggregated output:

```
[PROPOSE]
- architecture/system-simplifier — R-SIMP-3: collapse redundant
  DTO types into a single record.
  Targets (5): src/A.cs, src/B.cs, src/C.cs, src/D.cs, src/E.cs
  Score: 0.625   Memory: new_pattern
```

**Example B — `REJECT` in 20 files stays a single `REJECT` with 20 targets:**

```
[REJECT]
- governance/abstraction-leakage-detector — DSR_LEAK_002:
  Mongo.Bson type referenced in abstraction package.
  Targets (20): src/Abstractions/Foo.cs, ... (+19)
  Score: 1.800   Memory: previously_dismissed
```

The 20 underlying records remain retrievable from the audit log. The
decision is still a single `REJECT`.

**Example C — Different rules on same symbol are NOT merged:**

```
[REJECT]
- persistence/provider-convergence — DSR_PARITY_004: parity gap.
  Targets (1): src/Repo.cs
  Score: 0.900   Memory: new_pattern
- governance/dependency-direction-enforcer — DSR_DEP_001: inverted ref.
  Targets (1): src/Repo.cs
  Score: 0.844   Memory: frequently_observed
```

Two distinct rules → two distinct entries, even when they share a
target. Section 2.1 forbids cross-rule dedup.

### 8.4 Equivalence Check (Normative)

For audit, the passive phase MUST be able to produce a "raw view" that
reverses the aggregation. The raw view is the untransformed finding
set as produced by skills.

**Round-trip contract.** For any finding set `F` and its
presentation view `F' = PassivePhase(F, M, S)`:

```
RawView(F')    ≡  F              (multiset equality)
Decisions(F')  ≡  Decisions(F)   (multiset equality)
Overall(F')    ≡  Overall(F)     (scalar equality)
```

**Audit trace requirement.** Every aggregated record in `F'` carries
the `audit` block defined in `§2.1.a`. Every non-aggregated record
carries an equivalent single-element `audit` block so the raw view can
be reconstructed uniformly:

```
audit = {
  source_ids:     [ id ],
  targets:        [ target ],
  skill:          finding.skill,
  rule_id:        finding.rule_id,
  decision:       finding.decision,
  severity:       finding.severity,
  confidence_max: finding.confidence,
  first_seen:     finding.source_order
}
```

**Failure to round-trip.** If `RawView(F') ≠ F` (as multisets), the
passive phase MUST:

1. Discard `F'`,
2. Emit `F` as a flat list,
3. Emit telemetry event `signal.roundtrip_violation`,
4. Continue — the governance system is never blocked.

Silent loss of audit fidelity is a correctness bug. No implementation
is allowed to return a view it cannot round-trip.
