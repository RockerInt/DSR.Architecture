# Execution Artifact System v3.1 — Hardening

## Fixes Applied

### 1. Full Artifact Hashing

Hash input scope expanded from body-only to **front-matter (without
`hash` field) + `"\n---\n"` + body**. Closes integrity gaps in:

- `featureId` tampering (binding redirect),
- `iteration` tampering (replay-order swap),
- `parentHash` tampering (chain forgery),
- `hashAlgorithm` tampering (algorithm downgrade).

The `hash` field is excluded from its own input. Everything else is
included. Replay recomputes under the new definition; mismatch is
**Hash Drift (CRITICAL)** with HARD FAIL.

Specification: `contracts.md §12.17`, `SKILL.md → "Full Artifact Hash"`.

### 2. Atomic Write Hardening

Persistence sequence extended from
`tmp → flush → fsync → rename` (v3) to:

```text
1. write   bytes → context.json.tmp        (in same directory)
2. flush   context.json.tmp                (userland buffer → kernel)
3. fsync   context.json.tmp                (file data + metadata → disk)
4. rename  context.json.tmp → context.json (atomic dirent swap)
5. fsync   parent_directory                (dirent change → disk)
```

Step 5 (parent-directory `fsync`) is the v3.1 addition. ANY failure
HARD FAILs the current turn. `.tmp` cleanup on failure is
best-effort. The orchestrator never considers a write durable until
step 5 returns successfully.

Specification: `contracts.md §12.18`, `SKILL.md → "Atomic Write Completeness"`.

### 3. Timeline Validation

Three new strict checks added to the v3.1 validation flow:

- **History monotonicity** — `history[i].ts` strictly increasing
  (full ISO-8601 precision, equal timestamps forbidden).
  Violation → Context Drift (CRITICAL).
- **Stage transition FSM** — only the six legal transitions
  (`macro → macro_refinement`, `macro_refinement → macro_refinement`,
  `macro_refinement → micro`, `micro → implementation`,
  `implementation → governance`, `governance → done`) plus explicit
  reset / demote edges. Anything else → Context Drift (CRITICAL).
- **Step sequence completeness** — `ExecutionLog-Step-{X}.md` exists
  exactly once for every `X ∈ [1..lastCompletedStep]`. Gap or
  duplicate → Replay Divergence (CRITICAL).

Specification: `contracts.md §12.19`, `SKILL.md → "Timeline Consistency Validation"`.

### 4. Hash Versioning

A single fixed identifier `hashAlgorithm = "sha256-v1"` is added to:

- every v3.1 artifact front-matter,
- the v3.1 `context.json` root,
- every per-feature entry written under v3.1.

Replay validates that artifact-level `hashAlgorithm` equals the
context-level value. NO multi-algorithm fallback. Missing or
differing field → Context Drift (CRITICAL). Pre-v3.1 artifacts
(no field, body-only hash) are detected and reported as
`LegacyHashAlgorithm` with severity CRITICAL; recovery requires
explicit user input.

Specification: `contracts.md §12.16`, `SKILL.md → "Hash Algorithm Versioning"`.

### 5. FeatureId Hardening

For every feature created under v3.1:

```text
FeatureId = "feat-"
          + first12(hex(sha256(FeatureSpec.id)))           # legacy prefix
          + "-"
          + first4 (hex(sha256(canonical(FeatureSpec))))    # v3.1 suffix
```

Combined: 64 bits of namespace, deterministic and stable over
`(FeatureSpec.id, canonical FeatureSpec content)`. Forward-only —
pre-v3.1 features whose path already exists on disk keep their
legacy path verbatim. NO renaming. Mixing legacy and v3.1 forms
inside the same `{FeatureId}` tree is forbidden.

Specification: `contracts.md §12.20`, `SKILL.md → "FeatureId Hardening"`.

---

## Invariants Preserved

- **Decision layer unchanged.** No skill verdict, gate predicate,
  IEG tier, or QGS score is altered. Gate 1 still fires only on
  the literal `APPROVED MACRO PLAN`.
- **Stage gates unchanged.** The five-gate ladder
  (Gate 1 → Gate 5) and its predicates in
  `.claude/orchestration/stage-gates.md` are not modified.
- **Pipeline unchanged.** `.claude/orchestration/pipeline.md`
  stages 1–4 and the agent dispatch order remain as-is.
- **Agents unchanged.** No file under `.claude/agents/*` is
  modified.
- **Determinism preserved.** Same `(FeatureSpec, user-instruction
  sequence)` + same context yields identical artifacts modulo
  `ts`. Every v3.1 addition is a pure function over canonical
  inputs.
- **No behavioral change.** The orchestrator's outputs (artifacts,
  reports, gate verdicts) for any pre-v3.1-compatible run are
  unchanged when no drift is present.

---

## Safety Improvements

- **Corruption detection expanded.** Front-matter integrity, hash
  algorithm explicitness, and FeatureId collision risk are now
  detectable failure classes. None of them fall through silently
  to "successful" replay under v3.
- **Replay correctness strengthened.** Replay validates temporal
  correctness (monotonicity + FSM + step completeness) on top of
  v3's structural and hash checks. Three new failure modes
  (history reorder, illegal stage edge, missing/duplicate step)
  are caught at activation.
- **Crash safety guaranteed.** `context.json` durability is
  contingent on parent-directory `fsync`. A crash between
  `rename` and the directory flush is now detectable: either the
  durable `context.json` reflects the new content, or the
  orchestrator HARD FAILs and surfaces the partial state for
  user recovery. No silent loss.
- **HARD FAIL discipline preserved.** No drift class auto-repairs.
  Every CRITICAL drift halts the current turn and emits a
  structured DriftReport. Recovery is always explicit user
  input.

---

## Files Modified

- `.claude/orchestration/contracts.md`

  Appended §12.16 (Hash Algorithm Versioning), §12.17 (Full
  Artifact Hash), §12.18 (Atomic Write Completeness), §12.19
  (Timeline Consistency Validation), §12.20 (FeatureId
  Hardening), §12.21 (v3.1 Output Files), §12.22 (v3.1
  Non-interference Invariant). §§12.1–12.15 are unchanged.

- `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`

  Appended `## Execution Artifact System v3.1 (final hardening)`
  section after the v3 section. Covers hash algorithm
  versioning, full artifact hash, atomic write completeness,
  timeline consistency validation, FeatureId hardening, the
  extended v3.1 validation flow, replay validation additions,
  v3.1 invariants, anti-patterns, determinism proof, and
  non-interference invariant. The pre-existing v3 section is
  unchanged.

---

## Files Created

- `docs/Claude/ExecutionArtifactSystem-v3.1-ExecutionLog.md`
  (this file — stage trace of the v3.1 hardening pass)
- `docs/Claude/ExecutionArtifactSystem-v3.1-Diffs.md`
  (surface-level diff summary)
- `docs/Claude/ExecutionArtifactSystem-v3.1-GeneratedFiles.md`
  (full file inventory)
- `docs/Claude/ExecutionArtifactSystem-v3.1-SafetySummary.md`
  (invariant proofs and non-interference receipts)

---

## Decision Tier (Constitution §B)

T1 — internal contract refinement of the orchestration skill;
zero public surface delta on `Dsr.Architecture` (no `src/` or
`tests/` files touched); confined to `.claude/orchestration/`
and `.claude/skills/orchestration/` plus governance docs under
`docs/Claude/`.

## Authority Order (Constitution §J)

Constitution > Skills (J, K) > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports.

The v3.1 layer is strictly subordinate. It cannot override any
skill verdict, alter any gate predicate, or affect any score.
Removing §v3.1 yields identical governance behavior to §v3.
