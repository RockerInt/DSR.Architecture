# Execution Artifact System v3.3.4 — Execution Log

Governance documentation for the v3.3.4 final-closure
hardening pass over the Execution Artifact System v3.3.3.
This file records WHAT was applied, WHY it was applied,
and the SCOPE of changes.

**Authority order (preserved):**
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

---

## 1. Objective

Apply **STRICT, MINIMAL, ADDITIVE hardening (v3.3.4)** over
the existing Execution Artifact System v3.3.3. Close
exactly four final formal gaps:

1. `MAX_DEPTH` (§v3.3.3 §12.47) was
   "implementation-declared" → cross-implementation
   determinism was not guaranteed.
2. `executionId` uniqueness (§v3.3.3 §12.48) was bounded
   to the **active feature scope** → reuse across the
   persisted history window was permitted.
3. Filesystem-independent identity (§v3.3.3 §12.50) was
   defined piecewise → no single canonical-path
   resolution rule.
4. FeatureSpec schema binding (§v3.3.3 §12.51) hashed the
   schema definition → no explicit, immutable
   `schemaVersion` identifier was anchored.

Without:

- modifying any existing invariant,
- introducing new Drift Type enum values,
- adding locks or concurrency primitives,
- changing decision logic, gates, IEG, or QGS,
- redesigning any subsystem.

---

## 2. Fixes Applied

- MAX_DEPTH Freeze
- executionId Uniqueness Window
- Path Canonicalization
- Schema Version Binding

### Fix 1 — MAX_DEPTH Freeze (CRITICAL)

`contracts.md §12.55` and SKILL.md `MAX_DEPTH Freeze`.
Globally fixes `MAX_DEPTH = 64`. NOT
implementation-declared, NOT runtime-configurable, NOT
per-deploy. Mismatch / absence / configurability →
Context (CRITICAL); HARD FAIL.

### Fix 2 — executionId Uniqueness Window (CRITICAL)

`contracts.md §12.56` and SKILL.md `executionId
Uniqueness Window`. Widens uniqueness from active feature
scope to the **full persisted history window**. Drops
§v3.3.3 §12.48.3's continuous-write reuse exception:
every persistence point uses a fresh `executionId`.

| Failure                                                | Drift Type        |
|--------------------------------------------------------|-------------------|
| Duplicate `executionId` in persisted history window    | Replay Divergence |
| `executionId` reused on continuous write               | Replay Divergence |

### Fix 3 — Path Canonicalization (CRITICAL)

`contracts.md §12.57` and SKILL.md `Path Canonicalization`.
Defines the formal `canonicalPath(path)` resolution
function:

```text
1. resolve symlinks → absolute path
   (reject if any link escapes project root or family dir)
2. normalize Unicode → NFC
3. normalize casing → case-insensitive comparison key
4. remove redundant segments (./, ../)
```

The output is the comparison key for artifact identity.
On-disk case is preserved; the case-fold is comparison-
time only.

### Fix 4 — Schema Version Binding (CRITICAL)

`contracts.md §12.58` and SKILL.md `Schema Version
Binding`. Adds explicit, immutable `schemaVersion`
identifier to `schemaDefinition`. Adds
`featureSpecSchemaVersion` to context and all artifact
front-matter. Three-way binding:
`context == MacroPlan(iter=1) == recomputed`. Both the
existing §v3.3.3 hash binding AND the new version binding
MUST hold.

---

## 3. Sections Added

| Section  | Purpose                                                           |
|----------|-------------------------------------------------------------------|
| §12.55   | MAX_DEPTH Freeze (= 64)                                           |
| §12.56   | executionId Uniqueness Window (history-wide)                      |
| §12.57   | Path Canonicalization                                             |
| §12.58   | Schema Version Binding                                            |
| §12.59   | v3.3.4 Validation Flow Extension (steps 4.3, 5.5, 6.5, 10.4)      |
| §12.60   | v3.3.4 Output Files & Non-interference Invariant                  |

SKILL.md adds the matching `Execution Artifact System
v3.3.4` section with the four invariants, validation flow
extensions, replay additions, anti-patterns, determinism
proof sketch, and non-interference invariant.

---

## 4. Validation Flow Changes

§12.53 is extended (not replaced). Four new sub-steps:

```text
4.3   Schema version validation.                       [NEW v3.3.4]
5.5   MAX_DEPTH consistency validation.                [NEW v3.3.4]
6.5   executionId history uniqueness validation.       [NEW v3.3.4]
10.4  Canonical path identity validation.              [NEW v3.3.4]
```

**No reordering of existing steps.** Any CRITICAL drift
at the four new sub-steps → HARD FAIL; emit
`DriftReport`; STOP.

---

## 5. Invariants Preserved

- All v2–v3.3.3 invariants unchanged.
- §12.4 HARD RESET semantics unchanged.
- §12.13 append-only semantics unchanged.
- §12.16 hash algorithm (`sha256-v1`) unchanged.
- §12.17 full-artifact hash unchanged.
- §12.23 / §12.29 canonical definition unchanged (v3.3.4
  fixes the `MAX_DEPTH` parameter to `64`; the function
  itself is unmodified).
- §12.42 / §12.49 fingerprint structure unchanged in form
  (input set unchanged; v3.3.4 widens uniqueness window).
- §12.43 / §12.50 / §12.57 identity-from-front-matter
  unchanged in form; v3.3.4 formalizes the auxiliary
  resolution function.
- §12.51 schema hash binding unchanged; v3.3.4 adds a
  parallel version binding alongside it.
- §12.45 / §12.53 step ordering unchanged; four new
  sub-steps inserted between existing sub-steps.
- §12.54 non-interference unchanged.
- Stage gates 1–5 unchanged. Gate 1 still fires on the
  literal `APPROVED MACRO PLAN`.
- IEG, QGS, Auditor, skill execution semantics unchanged.

---

## 6. Safety Guarantees

- **No decision-layer contamination.** v3.3.4 is a strict
  execution-enforcement strengthening. Skill verdicts,
  gate predicates, IEG tier labels, and QGS scores are
  unaffected.
- **No new Drift Types.** All v3.3.4 violations map onto
  existing values: `Context`, `Binding`,
  `Replay Divergence`, `FeatureSpec Drift`.
- **Fully reversible.** Removing §§12.55–12.60 from
  `contracts.md` and the v3.3.4 section from SKILL.md
  yields identical governance behavior to v3.3.3.
- **No locks introduced.** The history-wide uniqueness
  window is a detection mechanism via state lookup, not a
  synchronization mechanism.
- **Determinism strengthened.** `MAX_DEPTH` becomes
  globally fixed, eliminating the last
  cross-implementation degree of freedom.
- **Authority order untouched.** Constitution > Skills >
  Runtime > IEG > QGS > Execution Context > Artifacts >
  Replay / Drift Reports.

---

## 7. Backward Compatibility

| Source                                  | Impact                                              |
|-----------------------------------------|-----------------------------------------------------|
| v3.3.3 contracts                        | None (additive only).                               |
| v3.3.3 SKILL.md                         | None (additive only).                               |
| v3.3.3 context schema                   | Adds `featureSpecSchemaVersion` and (optionally) `maxDepth`. |
| Existing artifacts                      | None (read-only validation; v3.3.3 features pass first-write semantics for the new fields). |
| Stage gates (1–5)                       | None.                                               |
| Skills under `.claude/skills/*`         | None.                                               |
| Runtime layer (`.claude/runtime/*`)     | None.                                               |
| Memory (`.claude/memory/*`)             | None.                                               |
| Telemetry (`.claude/telemetry/*`)       | None.                                               |

Pre-v3.3.4 features without `featureSpecSchemaVersion`
or recorded `MAX_DEPTH` pass first-write semantics on
next persistence; they are NOT retroactively failed. The
§v3.3.3 §12.48.3 continuous-write `executionId` reuse
exception is dropped going forward; existing history is
not retroactively invalidated.

---

## 8. Output Files

```text
docs/Claude/
  ExecutionArtifactSystem-v3.3.4-ExecutionLog.md     ← this file
  ExecutionArtifactSystem-v3.3.4-Diffs.md
  ExecutionArtifactSystem-v3.3.4-GeneratedFiles.md
  ExecutionArtifactSystem-v3.3.4-SafetySummary.md
```

These are governance-documentation artifacts. They are
NOT consumed by skills, agents, gates, or the runtime
layer.
