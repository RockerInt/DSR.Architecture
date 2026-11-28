# Execution Artifact System v3.1 — Surface Diff Summary

Documentation-only diff. No `src/`, `tests/`, `.claude/agents/`,
`.claude/skills/governance/`, `.claude/skills/api-contract/`,
`.claude/skills/persistence/`, `.claude/skills/performance/`,
`.claude/skills/distributed-systems/`, `.claude/skills/observability/`,
`.claude/skills/ai-usability/`, `.claude/skills/architecture/`,
`.claude/skills/evolution/`, or `.claude/skills/testing/` files
are touched. Stage gates and pipeline are unchanged.

---

## 1. `.claude/orchestration/contracts.md`

**Change type:** append-only (no edits to §§1–11 or §§12.1–12.15).

| Added subsection                              | Purpose                                                                       |
|------------------------------------------------|-------------------------------------------------------------------------------|
| `§12.16 Hash Algorithm Versioning`             | Introduces `hashAlgorithm = "sha256-v1"` at front-matter and context level.   |
| `§12.16.5 Legacy v3 Artifact Detection`        | Pre-v3.1 artifacts (no field, body-only hash) → CRITICAL Context Drift.       |
| `§12.17 Full Artifact Hash`                    | Hash input expanded to front-matter (without `hash`) + `"\n---\n"` + body.   |
| `§12.17.4 Replay Validation`                   | Replay recomputes under new definition; mismatch → Hash Drift (CRITICAL).     |
| `§12.18 Atomic Write Completeness`             | Adds parent-directory `fsync` (step 5); ANY-step failure → HARD FAIL.         |
| `§12.19 Timeline Consistency Validation`       | Replay validates history monotonicity, stage FSM, step sequence completeness. |
| `§12.19.5 v3.1 Validation Flow`                | Extends §12.10 with three new strict validation steps.                        |
| `§12.20 FeatureId Hardening`                   | New 4-char suffix `first4(sha256(canonical(FeatureSpec)))`; forward-only.     |
| `§12.21 v3.1 Output Files`                     | Lists the four governance docs created (no runtime outputs added).            |
| `§12.22 v3.1 Non-interference Invariant`       | Decision-multiset equality with/without §12.16–§12.20.                        |

**Sections unchanged:** §§1–11 (FeatureSpec, MacroPlan, MicroPlan,
Implementer / Tester output, Auditor / QGS, Gate Conditions,
Validation Errors, Execution Context, Execution Artifact System
v2), §§12.1–12.15 (Atomic Context Persistence, JSON
Canonicalization, Step Idempotency, FeatureSpec Drift, v3 Schema,
Replay Engine, Diff Engine, Drift Detection, Replay Safety,
Validation Flow, v3 Outputs, v3 Invariants, v3 Anti-Patterns,
v3 Non-interference Invariant, v3 Authority Order).

---

## 2. `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`

**Change type:** append-only (the v3 section is preserved verbatim).

| Added section                                    | Purpose                                                                       |
|--------------------------------------------------|-------------------------------------------------------------------------------|
| `## Execution Artifact System v3.1 (final hardening)` | Operational source of truth for v3.1.                                    |
| `### Hash Algorithm Versioning (CRITICAL)`       | Mirrors `contracts.md §12.16`.                                                |
| `### Full Artifact Hash (CRITICAL)`              | Mirrors `contracts.md §12.17`.                                                |
| `### Atomic Write Completeness (CRITICAL)`       | Mirrors `contracts.md §12.18`.                                                |
| `### Timeline Consistency Validation (CRITICAL)` | Mirrors `contracts.md §12.19` (monotonicity, FSM, step completeness).         |
| `### v3.1 Validation Flow (extends §v3)`         | The 11-step extended validation flow.                                         |
| `### FeatureId Hardening (forward-only)`         | Mirrors `contracts.md §12.20`.                                                |
| `### v3.1 Replay Validation Additions`           | Five new replay-time checks.                                                  |
| `### v3.1 Invariants (MUST hold)`                | Seven invariants strengthening §v3's five.                                    |
| `### v3.1 Anti-Patterns (FORBIDDEN)`             | Eight new prohibitions.                                                       |
| `### v3.1 Determinism Proof (sketch)`            | Per-input pure-function chain over canonical bytes.                           |
| `### v3.1 Non-interference Invariant`            | Skill / gate / score multiset equality.                                       |

**Sections unchanged:** the entire pre-existing skill body
(activation triggers, capabilities, prohibitions, meta-prompt
injection, Execution Artifact System v2, Execution Artifact
System v3, stage gates, hard constraints, detection and dispatch,
non-interference rules, boundaries, output files).

---

## 3. `.claude/orchestration/context.json`

**Change type:** none (file is live state; not touched by this
hardening pass).

The orchestrator will lazily upgrade the live `context.json` on
the next persistence point per the v3 backward-compatibility
clause; the v3.1 upgrade adds `hashAlgorithm = "sha256-v1"` at
the root and per feature on the same lazy persistence point. No
synchronous edit is performed in this pass.

---

## 4. New `docs/Claude/` files

| Path                                                                  | Type                  | Purpose                                          |
|-----------------------------------------------------------------------|-----------------------|--------------------------------------------------|
| `docs/Claude/ExecutionArtifactSystem-v3.1-ExecutionLog.md`            | governance doc        | Stage trace of the v3.1 hardening pass.         |
| `docs/Claude/ExecutionArtifactSystem-v3.1-Diffs.md`                   | governance doc (this) | Surface-level diff summary.                     |
| `docs/Claude/ExecutionArtifactSystem-v3.1-GeneratedFiles.md`          | governance doc        | Full file inventory.                            |
| `docs/Claude/ExecutionArtifactSystem-v3.1-SafetySummary.md`           | governance doc        | Invariant proofs and non-interference receipts. |

No new runtime outputs are pre-created. The v3 runtime outputs
(`ExecutionArtifactSystem-v3-ReplayReport.md`,
`ExecutionArtifactSystem-v3-DriftReport.md`) remain
written-on-first-use per §12.11.

---

## 5. Net Surface Delta

| Surface                              | Delta                                                              |
|--------------------------------------|--------------------------------------------------------------------|
| Public API (`Dsr.Architecture`)      | none                                                               |
| Wire protocol                        | none                                                               |
| Decision pillar (skills)             | none                                                               |
| Stage gates                          | none                                                               |
| Pipeline                             | none                                                               |
| Agents (`.claude/agents/*`)          | none                                                               |
| Orchestration schema                 | additive (5 new front-matter / context fields, all forward-only)   |
| Hashing scheme                       | strengthened (front-matter coverage; algorithm explicit)           |
| Persistence sequence                 | extended (parent-directory fsync added)                            |
| Replay validation                    | extended (FSM, monotonicity, step completeness, full-artifact hash)|
| FeatureId formula                    | forward-only namespace extension (12 → 16 hex chars, +`-` separator) |
| Runtime output paths                 | none added                                                         |

---

## 6. Backward Compatibility

- A v3 context (`schema = "execution-artifact-system/v3"`) is read
  normally by a v3.1-aware orchestrator. On the next persistence
  point, it is lazily upgraded by adding `hashAlgorithm` and
  bumping `schema` to `execution-artifact-system/v3.1` and
  `schemaVersion` to `31`.
- A pre-v3.1 feature whose `ExecutionLogs/{FeatureId}/` tree
  exists on disk keeps its legacy 12-char `FeatureId`. NO
  rename. NO retroactive suffix. The orchestrator detects the
  legacy form by absence of the `-yyyy` suffix in the directory
  name.
- Removing `§12.16–§12.22` from `contracts.md` and the v3.1
  section from `SKILL.md` yields identical governance behavior
  to v3. The v3.1 layer is strictly additive.

---

## 7. Authority Order

```text
Constitution > Skills > Runtime > IEG > QGS
            > Execution Context > Artifacts > Replay / Drift Reports
```

The v3.1 hardening sits at the "Artifacts / Replay / Drift" tier
and below. It cannot override any layer above it. Removing it
yields identical governance behavior.
