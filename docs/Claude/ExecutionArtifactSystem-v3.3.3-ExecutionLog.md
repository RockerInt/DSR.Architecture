# Execution Artifact System v3.3.3 — Execution Log

Governance documentation for the v3.3.3 hardening pass over
the Execution Artifact System v3.3.2. This file records
WHAT was applied, WHY it was applied, and the SCOPE of
changes.

**Authority order (preserved):**
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

---

## 1. Objective

Apply **STRICT, MINIMAL, ADDITIVE hardening (v3.3.3)** over
the existing Execution Artifact System v3.3.2. Close
exactly six formal-correctness gaps left open by v3.3.2:

1. Canonical completeness (§v3.3.2 §12.41) is declared but
   **not bounded** — no closed domain definition.
2. `executionId` (§v3.3.2 §12.42) is referenced but its
   uniqueness, entropy, and generation discipline are
   **not governed**.
3. `writerFingerprint` (§v3.3.2 §12.42) hashes
   `writerInstanceId` but does **not include `executionId`
   directly** in the canonical input.
4. Iteration uniqueness (§v3.3.2 §12.43) is
   **filesystem-coupled** — filename-based identity is
   sensitive to casing, symlinks, and Unicode
   normalization.
5. FeatureSpec semantic stability (§v3.3.2 §12.44) is
   **not schema-anchored** — no immutable schema hash
   binds the spec to its declared contract.
6. Semantic equality (§v3.3.2 §12.44) is described in
   prose but **not formally constrained**.

Without:

- modifying any existing invariant,
- introducing new Drift Type enum values,
- adding locks or concurrency primitives,
- changing decision logic, gates, IEG, or QGS,
- redesigning any subsystem.

---

## 2. Fixes Applied

- Canonical Closure Boundary
- Execution Identity Hardening
- Writer Identity Strengthening
- Filesystem-Independent Iteration Uniqueness
- FeatureSpec Schema Binding
- Semantic Equality Constraint

### Fix 1 — Canonical Closure Boundary (CRITICAL)

`contracts.md §12.47` and SKILL.md `Canonical Closure
Boundary`. Defines `canonicalDomain` as a closed JSON
subset bounded by `MAX_DEPTH`, IEEE-754 finite numerics,
NFC strings, unique non-empty UTF-8 keys, and acyclic
structure. `canonical()` totality is required only inside
the domain; inputs outside are rejected as Context
(CRITICAL).

### Fix 2 — Execution Identity Hardening (CRITICAL)

`contracts.md §12.48` and SKILL.md `Execution Identity
Hardening`. `executionId` MUST be UUID v4 or sha256-based
with ≥ 122 bits of entropy and be unique across the active
feature scope. Duplicates → Replay Divergence (CRITICAL).
Insufficient entropy → Context (CRITICAL).

### Fix 3 — Writer Identity Strengthening (CRITICAL)

`contracts.md §12.49` and SKILL.md `Writer Identity
Strengthening`. The `writerFingerprint` canonical input is
extended from a three-tuple to a four-tuple:
`(runtimeId, sessionId, executionId, writerInstanceId)`.
Omission of `executionId` → Context (CRITICAL).
Recompute mismatch → Replay Divergence (CRITICAL).

### Fix 4 — Filesystem-Independent Iteration Uniqueness (CRITICAL)

`contracts.md §12.50` and SKILL.md `Filesystem-Independent
Iteration Uniqueness`. Artifact identity is now the
front-matter triple
`(featureId, planType, iteration)`. Filename, casing,
symlinks, and Unicode-normalization form of filenames are
non-authoritative. Directory enumeration is normalized
case-insensitively. Symlinks escaping the family directory
are rejected.

### Fix 5 — FeatureSpec Schema Binding (CRITICAL)

`contracts.md §12.51` and SKILL.md `FeatureSpec Schema
Binding`. Adds `featureSpecSchemaHash =
sha256(canonical(schemaDefinition))` to context and
artifact front-matter. Three-way binding:
`context == MacroPlan(iter=1) == recomputed`.
Mismatch → FeatureSpec Drift (CRITICAL).

### Fix 6 — Semantic Equality Constraint (CRITICAL)

`contracts.md §12.52` and SKILL.md `Semantic Equality
Constraint`. Formalizes §12.44's prose into testable
rules:

```text
1 ≠ 1.0 unless schema explicitly defines equivalence.
"1" ≠ 1 always.
"é" (NFD) ≠ "é" (NFC) at semantic positions where the
  schema does not declare Unicode-normalized equality.
```

Violation → FeatureSpec Drift (CRITICAL).

---

## 3. Sections Added

| Section  | Purpose                                                           |
|----------|-------------------------------------------------------------------|
| §12.47   | Canonical Closure Boundary                                        |
| §12.48   | Execution Identity Hardening                                      |
| §12.49   | Writer Identity Strengthening                                     |
| §12.50   | Filesystem-Independent Iteration Uniqueness                       |
| §12.51   | FeatureSpec Schema Binding                                        |
| §12.52   | Semantic Equality Constraint                                      |
| §12.53   | v3.3.3 Validation Flow Extension (steps 4.2, 5.4, 6.4, 10.3)      |
| §12.54   | v3.3.3 Output Files & Non-interference Invariant                  |

SKILL.md adds the matching `Execution Artifact System
v3.3.3` section with the six invariants, validation flow
extensions, replay additions, anti-patterns, determinism
proof sketch, and non-interference invariant.

---

## 4. Validation Flow Changes

§12.45 is extended (not replaced). Four new sub-steps:

```text
4.2   FeatureSpec schema hash validation.              [NEW v3.3.3]
5.4   Canonical domain boundary validation.            [NEW v3.3.3]
6.4   executionId uniqueness validation.               [NEW v3.3.3]
10.3  Filesystem-independent identity validation.      [NEW v3.3.3]
```

§12.49 (writer identity strengthening) is enforced via
existing steps 6.3 and 6.4 — no new step number.
§12.52 (semantic equality) is enforced via existing step
4.1 — no new step number.

**No reordering of existing steps.** Any CRITICAL drift at
the four new sub-steps → HARD FAIL; emit `DriftReport`;
STOP.

---

## 5. Invariants Preserved

- All v2–v3.3.2 invariants unchanged.
- §12.4 HARD RESET semantics unchanged.
- §12.13 append-only semantics unchanged.
- §12.16 hash algorithm (`sha256-v1`) unchanged.
- §12.17 full-artifact hash unchanged.
- §12.23 / §12.29 canonical definition unchanged (v3.3.3
  bounds the domain; the function itself is unmodified).
- §12.30 single-writer invariant signals unchanged.
- §12.31 R7 cohesion rule unchanged.
- §12.35 test vector unchanged.
- §12.36 fingerprint structure unchanged in form;
  v3.3.3 extends the canonical input set.
- §12.37 binding unchanged.
- §12.38 continuity unchanged.
- §12.41 completeness unchanged within `canonicalDomain`.
- §12.42 instance disambiguation unchanged in form.
- §12.43 uniqueness + linearity unchanged in form;
  identity resolution moves to front-matter triples.
- §12.44 semantic stability unchanged in form;
  formalized by §12.52.
- §12.45 validation flow ordering unchanged; four
  sub-steps inserted between existing sub-steps.
- §12.46 non-interference unchanged.
- Stage gates 1–5 unchanged. Gate 1 still fires on the
  literal `APPROVED MACRO PLAN`.
- IEG, QGS, Auditor, skill execution semantics unchanged.

---

## 6. Safety Guarantees

- **No decision-layer contamination.** v3.3.3 is a strict
  execution-enforcement strengthening. Skill verdicts,
  gate predicates, IEG tier labels, and QGS scores are
  unaffected.
- **No new Drift Types.** All v3.3.3 violations map onto
  existing values: `Context`, `Hash`, `Binding`,
  `Replay Divergence`, `FeatureSpec Drift`.
- **Fully reversible.** Removing §§12.47–12.54 from
  `contracts.md` and the v3.3.3 section from SKILL.md
  yields identical governance behavior to v3.3.2.
- **No locks introduced.** Execution-identity governance
  and writer-identity strengthening are detection
  mechanisms, not synchronization mechanisms.
- **Determinism preserved.** All six checks are pure
  functions of declared schema, on-disk artifact set,
  and persisted context state.
- **Authority order untouched.** Constitution > Skills >
  Runtime > IEG > QGS > Execution Context > Artifacts >
  Replay / Drift Reports.

---

## 7. Backward Compatibility

| Source                                  | Impact                                              |
|-----------------------------------------|-----------------------------------------------------|
| v3.3.2 contracts                        | None (additive only).                               |
| v3.3.2 SKILL.md                         | None (additive only).                               |
| v3.3.2 context schema                   | Adds `featureSpecSchemaHash`; extends fingerprint input. |
| Existing artifacts                      | None (read-only validation; v3.3.2 features pass first-write semantics for the new field). |
| Stage gates (1–5)                       | None.                                               |
| Skills under `.claude/skills/*`         | None.                                               |
| Runtime layer (`.claude/runtime/*`)     | None.                                               |
| Memory (`.claude/memory/*`)             | None.                                               |
| Telemetry (`.claude/telemetry/*`)       | None.                                               |

Pre-v3.3.3 features without `featureSpecSchemaHash` fall
through §12.4 HARD RESET path on next FeatureSpec
recomputation if the schema has evolved; otherwise the
field is set on the next persistence point under
first-write semantics.

The `writerFingerprint` field semantic now incorporates
`executionId` as a direct canonical input. Pre-v3.3.3
features pass first-write semantics; the four-tuple
fingerprint is set on the next persistence point.

---

## 8. Output Files

```text
docs/Claude/
  ExecutionArtifactSystem-v3.3.3-ExecutionLog.md     ← this file
  ExecutionArtifactSystem-v3.3.3-Diffs.md
  ExecutionArtifactSystem-v3.3.3-GeneratedFiles.md
  ExecutionArtifactSystem-v3.3.3-SafetySummary.md
```

These are governance-documentation artifacts. They are
NOT consumed by skills, agents, gates, or the runtime
layer.
