# Execution Artifact System v3.3.4 — Diffs

This document is a SUMMARY of the textual changes applied
in the v3.3.4 hardening pass. All changes are
**append-only**.

---

## Files Modified

| File                                                                                  | Change Class | Behavior |
|---------------------------------------------------------------------------------------|--------------|----------|
| `.claude/orchestration/contracts.md`                                                  | Append-only | Adds §§12.55–12.60 |
| `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`                | Append-only | Adds the `Execution Artifact System v3.3.4` section between the v3.3.3 closing block and `## Stage gates (why they matter)` |

## Files Created

| File                                                                  | Purpose                                      |
|-----------------------------------------------------------------------|----------------------------------------------|
| `docs/Claude/ExecutionArtifactSystem-v3.3.4-ExecutionLog.md`          | What was applied and why                     |
| `docs/Claude/ExecutionArtifactSystem-v3.3.4-Diffs.md`                 | This file (textual change summary)           |
| `docs/Claude/ExecutionArtifactSystem-v3.3.4-GeneratedFiles.md`        | Manifest of v3.3.4 outputs                   |
| `docs/Claude/ExecutionArtifactSystem-v3.3.4-SafetySummary.md`         | Non-interference and safety guarantees       |

## Files NOT Modified

The following files are explicitly untouched and preserve
v3.3.3 behavior:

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

Insertion point: end of file, immediately after the v3.3.3
closing line `Authority order is unchanged: …`. Six new
sections appended in order:

```diff
+ ## 12.55 MAX_DEPTH Freeze (v3.3.4, CRITICAL)
+ ## 12.56 executionId Uniqueness Window (v3.3.4, CRITICAL)
+ ## 12.57 Path Canonicalization (v3.3.4, CRITICAL)
+ ## 12.58 Schema Version Binding (v3.3.4, CRITICAL)
+ ## 12.59 v3.3.4 Validation Flow Extension (extends §12.53)
+ ## 12.60 v3.3.4 Output Files & Non-interference Invariant
```

No preceding section text is modified. Cross-references
into prior sections are read-only:

- §12.55 cites §12.47 (canonicalDomain depth bound).
- §12.56 cites §12.48 (executionId active-scope rule).
- §12.57 cites §12.50 (filesystem-independent identity).
- §12.58 cites §12.51 (schema hash binding).
- §12.59 cites §12.53 (validation flow extension).
- §12.60 cites §§12.55–12.58 (output and non-interference).

### Drift Type usage in the new sections (existing values only)

| Section  | Failure Path                                          | Drift Type        |
|----------|-------------------------------------------------------|-------------------|
| §12.55   | `MAX_DEPTH` absent on v3.3.4 artifact / context       | Context           |
| §12.55   | `MAX_DEPTH` mismatch (artifact ↔ context ↔ constant)  | Context           |
| §12.55   | Runtime configurability of `MAX_DEPTH`                | Context           |
| §12.56   | Duplicate `executionId` in persisted history window   | Replay Divergence |
| §12.56   | `executionId` reused on continuous write              | Replay Divergence |
| §12.57   | Path ambiguity (same canonicalPath, different triples) | Context          |
| §12.57   | Duplicate canonical paths (same triples)              | Binding           |
| §12.57   | Symlink escapes family directory or project root      | Context           |
| §12.57   | `canonicalPath` step order violated                   | Context           |
| §12.58   | `featureSpecSchemaVersion` mismatch (any pair)        | FeatureSpec Drift |
| §12.58   | `featureSpecSchemaVersion` missing on v3.3.4 artifact | Context           |
| §12.58   | Implicit / inferred `schemaVersion`                   | Context           |

**No new Drift Type enum value introduced.**

---

## Diff: SKILL.md

Insertion point: end of the v3.3.3 block, immediately
before `## Stage gates (why they matter)`. One new top-level
section added:

```diff
+ ## Execution Artifact System v3.3.4 (final closure: MAX_DEPTH freeze + executionId history-window uniqueness + path canonicalization + schema version binding)
+
+ ### MAX_DEPTH Freeze (CRITICAL)
+ ### executionId Uniqueness Window (CRITICAL)
+ ### Path Canonicalization (CRITICAL)
+ ### Schema Version Binding (CRITICAL)
+ ### v3.3.4 Validation Flow (extends §v3.3.3)
+ ### v3.3.4 Replay Validation Additions
+ ### v3.3.4 Invariants (MUST hold)
+ ### v3.3.4 Anti-Patterns (FORBIDDEN)
+ ### v3.3.4 Determinism Proof (sketch)
+ ### v3.3.4 Non-interference Invariant
```

The existing v3, v3.1, v3.2, v3.3, v3.3.1, v3.3.2, and
v3.3.3 sections are unchanged.

---

## Validation Flow Diff (§12.53 → §12.59)

```diff
   1.    Load context.json (READ).
   2.    v2 invariants.
   3.    hashAlgorithm consistency.
   4.    FeatureSpecHash compare — context AND iter 1 cross-check.
   4.1   FeatureSpec semantic stability validation (v3.3.2).
   4.2   FeatureSpec schema hash validation (v3.3.3).
+  4.3   Schema version validation.                       [NEW v3.3.4]
   5.    Drift checks.
   5.1   Canonical equivalence (declared, v3.3).
   5.2   Canonical equivalence test vector execution (v3.3.1).
   5.3   Canonical completeness validation (v3.3.2).
   5.4   Canonical domain boundary validation (v3.3.3).
+  5.5   MAX_DEPTH consistency validation.                [NEW v3.3.4]
   6.    Sequence continuity.
   6.1   Single-writer invariant (v3.3).
   6.2   Writer fingerprint (v3.3.1).
   6.3   writerInstanceId validation (v3.3.2).
   6.4   executionId uniqueness validation (v3.3.3).
+  6.5   executionId history uniqueness validation.       [NEW v3.3.4]
   7.    Stage FSM (by sequence).
   8.    Step sequence completeness.
   9.    Full-artifact hash.
   10.   Cohesion R1–R7 (v3.2 + v3.3).
   10.1  Iteration continuity per family (v3.3.1).
   10.2  Iteration uniqueness validation (v3.3.2).
   10.3  Filesystem-independent identity validation (v3.3.3).
+  10.4  Canonical path identity validation.              [NEW v3.3.4]
   11.   (Optional) Replay; numeric traversal.
   12.   Stage-driven dispatch.
```

Pre-existing step numbers, names, and ordering are
**unchanged**. The four new sub-steps are inserted between
existing sub-steps and never displace them.

---

## What This Diff Does NOT Do

- Does NOT modify §12.23 / §12.29 canonical definition.
- Does NOT reintroduce configurability to any
  canonical-domain parameter.
- Does NOT modify §12.16 hash algorithm.
- Does NOT modify any Drift Type enum value or add new
  ones.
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
- Does NOT depend on filesystem-native path behavior for
  identity decisions.
- Does NOT permit `executionId` reuse under any condition.
- Does NOT infer `schemaVersion` from any source other
  than `schemaDefinition.schemaVersion`.
