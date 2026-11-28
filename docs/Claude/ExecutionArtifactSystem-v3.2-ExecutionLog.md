# Execution Artifact System v3.2 — Execution Log

Governance documentation for the v3.2 hardening pass over the
Execution Artifact System v3.1. This file records WHAT was
applied, WHY it was applied, and the SCOPE of changes.

**Authority order (preserved):**
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

---

## 1. Objective

Apply v3.2 STRICT, MINIMAL, NON-DISRUPTIVE hardening over the
existing Execution Artifact System v3.1. Fix exactly three gaps:

1. Canonicalization ambiguity (cross-environment hash drift).
2. Timestamp-based ordering instability (clock drift, equal
   `ts` values, FSM corruption potential).
3. Artifact cohesion integrity (no graph-level structural
   validation of the artifact set).

Without:

- modifying any existing decision behavior,
- changing decision logic, stage gates, or pipeline order,
- introducing new abstractions outside the artifact layer,
- affecting determinism guarantees of v3.1.

---

## 2. Fixes Applied

### Fix 1 — Strict Canonical Function (CRITICAL)

`contracts.md §12.23` and SKILL.md `Canonical Function — Strict
Definition`. The canonical function is now pinned to a single
byte-deterministic implementation specification:

- UTF-8, no BOM, LF line endings, single trailing LF.
- Object keys sorted by **UTF-8 byte order** (supersedes the
  v3 reference to UTF-16 code-unit order, which was language-
  runtime dependent).
- Hash-input form has NO insignificant whitespace; human-
  readable form uses two-space indent.
- Numbers in shortest IEEE-754 round-trip form; no trailing
  zeros, no exponent except for extreme magnitudes; `-0`
  serialized as `0`; `NaN` / `±Infinity` / locale separators
  forbidden.
- Strings escaped with shortest standard escapes; non-ASCII
  printable code points emitted literally (never
  `\uXXXX`-escaped); strings normalized to **NFC** before
  serialization.
- Arrays preserve order verbatim.

Determinism guarantee: `canonical(input)` yields a single
byte-identical UTF-8 sequence on every conforming
implementation, every OS, every runtime, every language.

### Fix 2 — Logical Clock for History Ordering (CRITICAL)

`contracts.md §12.24` and SKILL.md `Logical Clock for History
Ordering`. Every per-feature `history` entry written under
v3.2 carries an integer `sequence` field:

- `sequence ≥ 1`, strict +1 increment per append.
- First entry of any feature has `sequence = 1`.
- `sequence` is the **PRIMARY** ordering authority for replay,
  drift detection, and FSM reconstruction.
- `ts` becomes **INFORMATIONAL ONLY** and MUST NOT be used
  for ordering, monotonicity validation, or FSM
  reconstruction.

Replay validation:

- Gap in `sequence` → Replay Divergence (CRITICAL). HARD FAIL.
- Duplicate `sequence` → Replay Divergence (CRITICAL). HARD FAIL.
- Missing `sequence` field on any v3.2 entry → Context Drift
  (CRITICAL). HARD FAIL.

§v3.2 SUPERSEDES §v3.1 §12.19.2 (history monotonicity by
`ts`) with respect to the validating predicate. The text in
§12.19.2 remains for documentation continuity but is no
longer the authority under v3.2.

### Fix 3 — Artifact Cohesion Validation (CRITICAL)

`contracts.md §12.25` and SKILL.md `Artifact Cohesion
Validation`. Six rules (R1–R6) must hold simultaneously over
every `ExecutionLogs/{FeatureId}/` tree:

| Rule | Check                                                    |
|------|----------------------------------------------------------|
| R1   | Every artifact's `featureId` equals the directory's     |
| R2   | Iteration sets are contiguous from 1 to max (no gaps)   |
| R3   | No orphan MicroPlan / ExecutionPlan / step log          |
| R4   | Step log `parentHash` matches exactly one on-disk EP    |
| R5   | Directory purity (no mixed `featureId` in tree)         |
| R6   | Step quad shares same `parentHash` and `featureId`      |

Severity: every cohesion violation is **CRITICAL** (HARD FAIL).
No auto-repair, no inference, no orphan rebinding. Recovery
is always explicit user input.

---

## 3. Validation Flow Changes

§v3.2 extends §v3.1 §12.19.5. The full ordered flow is now:

```text
1.  Load context.json (READ).
2.  Validate against §11 invariants.
3.  Validate hashAlgorithm consistency (§v3.1).
4.  Compute FeatureSpecHash; compare with stored.
5.  Run drift checks on existing artifacts and bindings.
6.  Validate sequence continuity (§v3.2).        [REPLACES ts ordering]
7.  Validate stage FSM (reads stages by sequence).
8.  Validate step sequence completeness.
9.  Validate full-artifact hash (§v3.1).
10. Validate artifact cohesion (R1–R6, §v3.2).   [NEW]
11. (Optional) Run Replay Engine.
12. Proceed with stage-driven dispatch per §v2.
```

Order rationale: each step assumes the previous step held.
Cohesion runs last among validations because it is the most
expensive (graph-level) and only meaningful after every
per-artifact integrity check passes.

---

## 4. Files Touched

Two specification files were extended; no decision-layer file
was touched:

- `.claude/orchestration/contracts.md`
  - Added §12.23 (Canonical Function — Strict Definition).
  - Added §12.24 (Logical Clock for History Ordering).
  - Added §12.25 (Artifact Cohesion Validation).
  - Added §12.26 (v3.2 Validation Flow).
  - Added §12.27 (v3.2 Output Files).
  - Added §12.28 (v3.2 Non-interference Invariant).
- `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`
  - Added `Execution Artifact System v3.2` section after the
    v3.1 Non-interference Invariant block.

Generated documentation files (this set):

- `docs/Claude/ExecutionArtifactSystem-v3.2-ExecutionLog.md`
- `docs/Claude/ExecutionArtifactSystem-v3.2-Diffs.md`
- `docs/Claude/ExecutionArtifactSystem-v3.2-GeneratedFiles.md`
- `docs/Claude/ExecutionArtifactSystem-v3.2-SafetySummary.md`

Files NOT touched (per scope constraints):

- `.claude/agents/*` — unchanged.
- `.claude/runtime/*` — unchanged.
- `.claude/memory/*` — unchanged.
- `.claude/orchestration/pipeline.md` — unchanged.
- `.claude/orchestration/stage-gates.md` — unchanged.
- `tools/Dsr.Ieg`, `tools/Dsr.Qgs` — unchanged.
- `src/`, `tests/` — unchanged.

---

## 5. Invariants Preserved

All v3.1 invariants are preserved. v3.2 adds five new
invariants on top (canonical determinism, logical-clock
authority, sequence continuity, graph cohesion, no
decision-layer contamination — see SafetySummary §1).

The final-decision authority remains exactly:

```text
Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports
```

Gate 1 still fires only on the literal `APPROVED MACRO PLAN`.
No agent, no skill, no gate predicate reads `sequence`,
canonical bytes, or cohesion verdicts.

---

## 6. Anti-Patterns Avoided

Per the v3.2 task specification:

- Did NOT redefine v3 / v3.1 hash logic. §v3.2 only tightens
  canonicalization scope.
- Did NOT modify v3.1 rules other than the two explicitly
  superseded predicates (UTF-16 key ordering → UTF-8 byte
  ordering; `ts` monotonicity → `sequence` monotonicity).
- Did NOT introduce timestamps as authority anywhere.
- Did NOT add auto-fix paths for cohesion or sequence
  violations.
- Did NOT introduce inference of missing artifacts.
- Did NOT introduce a new Drift Type enum value (cohesion
  violations map onto existing `Context | Binding | Missing
  Artifact`).
- Did NOT touch the decision pillar.

---

## 7. Reversibility

§v3.2 is fully reversible:

- Removing §12.23–§12.28 from `contracts.md` and the §v3.2
  section from `SKILL.md` returns the system to v3.1
  behavior.
- Removing the `sequence` field from history entries returns
  ordering authority to `ts` per §v3.1 §12.19.2.
- Removing the cohesion check from the validation flow
  weakens structural validation but does not alter any
  decision.

The v3.2 hardening is a strict canonicalization-and-cohesion
strengthening; it never enters the decision pillar.
