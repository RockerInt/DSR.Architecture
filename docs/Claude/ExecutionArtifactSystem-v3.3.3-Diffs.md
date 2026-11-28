# Execution Artifact System v3.3.3 — Diffs

This document is a SUMMARY of the textual changes applied
in the v3.3.3 hardening pass. All changes are
**append-only**.

---

## Files Modified

| File                                                                                  | Change Class | Behavior |
|---------------------------------------------------------------------------------------|--------------|----------|
| `.claude/orchestration/contracts.md`                                                  | Append-only | Adds §§12.47–12.54 |
| `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`                | Append-only | Adds the `Execution Artifact System v3.3.3` section between the v3.3.2 closing block and `## Stage gates (why they matter)` |

## Files Created

| File                                                                  | Purpose                                      |
|-----------------------------------------------------------------------|----------------------------------------------|
| `docs/Claude/ExecutionArtifactSystem-v3.3.3-ExecutionLog.md`          | What was applied and why                     |
| `docs/Claude/ExecutionArtifactSystem-v3.3.3-Diffs.md`                 | This file (textual change summary)           |
| `docs/Claude/ExecutionArtifactSystem-v3.3.3-GeneratedFiles.md`        | Manifest of v3.3.3 outputs                   |
| `docs/Claude/ExecutionArtifactSystem-v3.3.3-SafetySummary.md`         | Non-interference and safety guarantees       |

## Files NOT Modified

The following files are explicitly untouched and preserve
v3.3.2 behavior:

```text
.claude/orchestration/pipeline.md
.claude/orchestration/stage-gates.md
.claude/orchestration/context.json
.claude/agents/**
.claude/skills/governance/**
.claude/skills/api-contract/**
.claude/skills/persistence/**
.claude/skills/performance/**
.claude/skills/distributed-systems/**
.claude/skills/observability/**
.claude/skills/ai-usability/**
.claude/skills/architecture/**
.claude/skills/evolution/**
.claude/skills/testing/**
.claude/runtime/**
.claude/memory/**
.claude/telemetry/**
```

---

## Diff: `.claude/orchestration/contracts.md`

Insertion point: end of file, immediately after the v3.3.2
closing line `Authority order is unchanged: …`. Eight new
sections appended in order:

```diff
+ ## 12.47 Canonical Closure Boundary (v3.3.3, CRITICAL)
+ ## 12.48 Execution Identity Hardening (v3.3.3, CRITICAL)
+ ## 12.49 Writer Identity Strengthening (v3.3.3, CRITICAL)
+ ## 12.50 Filesystem-Independent Iteration Uniqueness (v3.3.3, CRITICAL)
+ ## 12.51 FeatureSpec Schema Binding (v3.3.3, CRITICAL)
+ ## 12.52 Semantic Equality Constraint (v3.3.3, CRITICAL)
+ ## 12.53 v3.3.3 Validation Flow Extension (extends §12.45)
+ ## 12.54 v3.3.3 Output Files & Non-interference Invariant
```

No preceding section text is modified. Cross-references
into prior sections are read-only:

- §12.47 cites §12.41 (completeness obligation).
- §12.48 cites §12.42 (executionId reference).
- §12.49 cites §12.42 (fingerprint structure).
- §12.50 cites §12.43 (uniqueness + linearity).
- §12.51 cites §12.44 (semantic stability).
- §12.52 cites §12.44 (semantic-equality prose),
  §12.51 (schema hash).
- §12.53 cites §12.45 (validation flow extension).
- §12.54 cites §§12.47–12.52 (output and non-interference).

### Drift Type usage in the new sections (existing values only)

| Section  | Failure Path                                       | Drift Type        |
|----------|----------------------------------------------------|-------------------|
| §12.47   | Input outside `canonicalDomain`                    | Context           |
| §12.47   | `MAX_DEPTH` undeclared or variable                 | Context           |
| §12.48   | Duplicate `executionId` across active features    | Replay Divergence |
| §12.48   | `executionId` entropy < 122 bits                  | Context           |
| §12.48   | `executionId` not UUID v4 / sha256-based          | Context           |
| §12.49   | `executionId` omitted from fingerprint input      | Context           |
| §12.49   | Fingerprint mismatch (any cause)                  | Replay Divergence |
| §12.50   | Multiple artifacts with same artifactIdentity     | Binding           |
| §12.50   | Symlink escapes family directory                  | Context           |
| §12.50   | Case-fold ambiguity in directory entries          | Context           |
| §12.50   | Filename ↔ front-matter inconsistency             | Context           |
| §12.50   | Hard-link pair presenting same content            | Context           |
| §12.51   | `featureSpecSchemaHash` mismatch                  | FeatureSpec Drift |
| §12.51   | `featureSpecSchemaHash` missing on v3.3.3 artifact | Context           |
| §12.52   | Implicit integer/float equivalence                 | FeatureSpec Drift |
| §12.52   | Implicit string/number equivalence                 | FeatureSpec Drift |
| §12.52   | Implicit Unicode-normalization equivalence         | FeatureSpec Drift |

**No new Drift Type enum value introduced.**

---

## Diff: SKILL.md

Insertion point: end of the v3.3.2 block, immediately
before `## Stage gates (why they matter)`. One new top-level
section added:

```diff
+ ## Execution Artifact System v3.3.3 (formal-correctness hardening: canonical closure boundary + execution identity + writer identity strengthening + filesystem-independent identity + schema binding + semantic equality)
+
+ ### Canonical Closure Boundary (CRITICAL)
+ ### Execution Identity Hardening (CRITICAL)
+ ### Writer Identity Strengthening (CRITICAL)
+ ### Filesystem-Independent Iteration Uniqueness (CRITICAL)
+ ### FeatureSpec Schema Binding (CRITICAL)
+ ### Semantic Equality Constraint (CRITICAL)
+ ### v3.3.3 Validation Flow (extends §v3.3.2)
+ ### v3.3.3 Replay Validation Additions
+ ### v3.3.3 Invariants (MUST hold)
+ ### v3.3.3 Anti-Patterns (FORBIDDEN)
+ ### v3.3.3 Determinism Proof (sketch)
+ ### v3.3.3 Non-interference Invariant
```

The existing v3, v3.1, v3.2, v3.3, v3.3.1, and v3.3.2
sections are unchanged.

---

## Validation Flow Diff (§12.45 → §12.53)

```diff
   1.    Load context.json (READ).
   2.    v2 invariants.
   3.    hashAlgorithm consistency.
   4.    FeatureSpecHash compare — context AND iter 1 cross-check.
   4.1   FeatureSpec semantic stability validation (v3.3.2).
+  4.2   FeatureSpec schema hash validation.              [NEW v3.3.3]
   5.    Drift checks.
   5.1   Canonical equivalence (declared, v3.3).
   5.2   Canonical equivalence test vector execution (v3.3.1).
   5.3   Canonical completeness validation (v3.3.2).
+  5.4   Canonical domain boundary validation.            [NEW v3.3.3]
   6.    Sequence continuity.
   6.1   Single-writer invariant (v3.3).
   6.2   Writer fingerprint (v3.3.1).
   6.3   writerInstanceId validation (v3.3.2).
+  6.4   executionId uniqueness validation.               [NEW v3.3.3]
   7.    Stage FSM (by sequence).
   8.    Step sequence completeness.
   9.    Full-artifact hash.
   10.   Cohesion R1–R7 (v3.2 + v3.3).
   10.1  Iteration continuity per family (v3.3.1).
   10.2  Iteration uniqueness validation (v3.3.2).
+  10.3  Filesystem-independent identity validation.      [NEW v3.3.3]
   11.   (Optional) Replay; numeric traversal.
   12.   Stage-driven dispatch.
```

Pre-existing step numbers, names, and ordering are
**unchanged**. The four new sub-steps are inserted between
existing sub-steps and never displace them.

§12.49 (writer identity strengthening) folds into existing
steps 6.3 and 6.4 — no new step number.
§12.52 (semantic equality) folds into existing step 4.1 —
no new step number.

---

## What This Diff Does NOT Do

- Does NOT modify §12.23 / §12.29 canonical definition.
- Does NOT modify §12.16 hash algorithm.
- Does NOT modify any Drift Type enum value or add new ones.
- Does NOT introduce any concurrency primitive (lock,
  mutex, lease, semaphore).
- Does NOT alter any agent under `.claude/agents/*`.
- Does NOT alter any skill under `.claude/skills/{governance,
  api-contract, persistence, performance, distributed-systems,
  observability, ai-usability, architecture, evolution,
  testing}/*`.
- Does NOT touch `.claude/runtime/`, `.claude/memory/`, or
  `.claude/telemetry/`.
- Does NOT alter Stage gate predicates.
- Does NOT change Gate 1's literal `APPROVED MACRO PLAN`
  trigger.
- Does NOT alter authority order.
- Does NOT identify artifacts by filename for any v3.3.3
  validation step.
