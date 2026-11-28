# Execution Artifact System v3.3.2 — Diffs

This document is a SUMMARY of the textual changes applied
in the v3.3.2 hardening pass. All changes are
**append-only**.

---

## Files Modified

| File                                                                                  | Change Class | Behavior |
|---------------------------------------------------------------------------------------|--------------|----------|
| `.claude/orchestration/contracts.md`                                                  | Append-only | Adds §§12.41–12.46 |
| `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`                | Append-only | Adds the `Execution Artifact System v3.3.2` section between the v3.3.1 closing block and `## Stage gates (why they matter)` |

## Files Created

| File                                                                  | Purpose                                      |
|-----------------------------------------------------------------------|----------------------------------------------|
| `docs/Claude/ExecutionArtifactSystem-v3.3.2-ExecutionLog.md`          | What was applied and why                     |
| `docs/Claude/ExecutionArtifactSystem-v3.3.2-Diffs.md`                 | This file (textual change summary)           |
| `docs/Claude/ExecutionArtifactSystem-v3.3.2-GeneratedFiles.md`        | Manifest of v3.3.2 outputs                   |
| `docs/Claude/ExecutionArtifactSystem-v3.3.2-SafetySummary.md`         | Non-interference and safety guarantees       |

## Files NOT Modified

The following files are explicitly untouched and preserve
v3.3.1 behavior:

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

Insertion point: end of file, immediately after the v3.3.1
closing line `Authority order is unchanged: …`. Six new
sections appended in order:

```diff
+ ## 12.41 Canonical Completeness Invariant (v3.3.2, CRITICAL)
+ ## 12.42 Writer Instance Disambiguation (v3.3.2, CRITICAL)
+ ## 12.43 Iteration Uniqueness Invariant (v3.3.2, CRITICAL)
+ ## 12.44 FeatureSpec Semantic Stability (v3.3.2, CRITICAL)
+ ## 12.45 v3.3.2 Validation Flow Extension (extends §12.39)
+ ## 12.46 v3.3.2 Output Files & Non-interference Invariant
```

No preceding section text is modified. Cross-references
into prior sections are read-only:

- §12.41 cites §12.35 (test vector necessity).
- §12.42 cites §12.36 (fingerprint structure).
- §12.43 cites §12.38 (continuity), §12.17 (artifact hash).
- §12.44 cites §12.37 (binding hash).
- §12.45 cites §12.39 (validation flow).
- §12.46 cites §§12.41–12.44 (output and non-interference).

### Drift Type usage in the new sections (existing values only)

| Section  | Failure Path                                  | Drift Type        |
|----------|-----------------------------------------------|-------------------|
| §12.41   | Partial domain handling                       | Context           |
| §12.41   | Non-recursive canonicalization                | Hash              |
| §12.42   | `writerFingerprint` mismatch (instance)       | Replay Divergence |
| §12.42   | `writerInstanceId` omitted                    | Context           |
| §12.42   | `executionId` reused                          | Replay Divergence |
| §12.43   | Multiple artifacts at iteration N             | Binding           |
| §12.43   | Same N, different full-artifact hash          | Binding           |
| §12.43   | parentHash chain non-linear                   | Binding           |
| §12.44   | Schema violation                              | Context           |
| §12.44   | Implicit numeric coercion                     | FeatureSpec Drift |
| §12.44   | Lossy normalization                           | FeatureSpec Drift |

**No new Drift Type enum value introduced.**

---

## Diff: SKILL.md

Insertion point: end of the v3.3.1 block, immediately
before `## Stage gates (why they matter)`. One new top-level
section added:

```diff
+ ## Execution Artifact System v3.3.2 (formal-correctness hardening: canonical completeness + writer instance disambiguation + iteration uniqueness + FeatureSpec semantic stability)
+
+ ### Canonical Completeness Invariant (CRITICAL)
+ ### Writer Instance Disambiguation (CRITICAL)
+ ### Iteration Uniqueness Invariant (CRITICAL)
+ ### FeatureSpec Semantic Stability (CRITICAL)
+ ### v3.3.2 Validation Flow (extends §v3.3.1)
+ ### v3.3.2 Replay Validation Additions
+ ### v3.3.2 Invariants (MUST hold)
+ ### v3.3.2 Anti-Patterns (FORBIDDEN)
+ ### v3.3.2 Determinism Proof (sketch)
+ ### v3.3.2 Non-interference Invariant
```

The existing v3, v3.1, v3.2, v3.3, and v3.3.1 sections are
unchanged.

---

## Validation Flow Diff (§12.39 → §12.45)

```diff
   1.    Load context.json (READ).
   2.    v2 invariants.
   3.    hashAlgorithm consistency.
   4.    FeatureSpecHash compare — context AND iter 1 cross-check.
+  4.1   FeatureSpec semantic stability validation.       [NEW v3.3.2]
   5.    Drift checks.
   5.1   Canonical equivalence (declared, v3.3).
   5.2   Canonical equivalence test vector execution (v3.3.1).
+  5.3   Canonical completeness validation.               [NEW v3.3.2]
   6.    Sequence continuity.
   6.1   Single-writer invariant (v3.3).
   6.2   Writer fingerprint (v3.3.1).
+  6.3   writerInstanceId validation.                     [NEW v3.3.2]
   7.    Stage FSM (by sequence).
   8.    Step sequence completeness.
   9.    Full-artifact hash.
   10.   Cohesion R1–R7 (v3.2 + v3.3).
   10.1  Iteration continuity per family (v3.3.1).
+  10.2  Iteration uniqueness validation.                 [NEW v3.3.2]
   11.   (Optional) Replay; numeric traversal.
   12.   Stage-driven dispatch.
```

Pre-existing step numbers, names, and ordering are
**unchanged**. The four new sub-steps are inserted between
existing sub-steps and never displace them.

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
