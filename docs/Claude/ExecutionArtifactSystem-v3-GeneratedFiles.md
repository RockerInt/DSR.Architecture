# Execution Artifact System v3 — Generated Files Inventory

Complete inventory of files written, modified, or deliberately
left untouched by the v3 upgrade.

Authority order (preserved):
**Constitution > Skills > Runtime > IEG > QGS > Execution Context >
Artifacts > Replay / Drift Reports**.

---

## 1. Files Modified

| Path                                                                                            | Change Type | Sections Touched                                                              |
|-------------------------------------------------------------------------------------------------|-------------|-------------------------------------------------------------------------------|
| `.claude/orchestration/contracts.md`                                                            | append      | New `§12 Execution Artifact System v3` (subsections 12.1–12.15).              |
| `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`                          | append      | New `## Execution Artifact System v3 (hardening + replay/drift)` section.     |

**Modification scope:** specification only. Both files are
documentation / contract artifacts inside the orchestration
skill. No executable code is changed.

## 2. Files Created (governance documentation)

| Path                                                                          | Purpose                                                |
|-------------------------------------------------------------------------------|--------------------------------------------------------|
| `docs/Claude/ExecutionArtifactSystem-v3-ExecutionLog.md`                      | Execution log (this upgrade's stage trace).            |
| `docs/Claude/ExecutionArtifactSystem-v3-Diffs.md`                             | Surface-level diff summary.                            |
| `docs/Claude/ExecutionArtifactSystem-v3-GeneratedFiles.md`                    | This file — full inventory.                            |
| `docs/Claude/ExecutionArtifactSystem-v3-SafetySummary.md`                     | Invariant proofs and non-interference receipts.        |

## 3. Files Deliberately NOT Created (runtime outputs)

| Path                                                                          | Reason                                                                                                                                             |
|-------------------------------------------------------------------------------|----------------------------------------------------------------------------------------------------------------------------------------------------|
| `docs/Claude/ExecutionArtifactSystem-v3-ReplayReport.md`                      | Runtime output of §12.6 Replay Engine. Append-only, written on first replay. Pre-creating an empty file would falsely claim a replay was performed. |
| `docs/Claude/ExecutionArtifactSystem-v3-DriftReport.md`                       | Runtime output of §12.7 Diff Engine / §12.8 Drift Detection. Append-only, written on first drift event.                                            |

Schemas for both are fully specified in `contracts.md §12.11` and
`SKILL.md → "v3 Output Files"`.

## 4. Files Untouched (verified)

### Constitution

- `CLAUDE.md` — Constitution; out of scope for this skill.

### Orchestration

- `.claude/orchestration/pipeline.md` — Stages 1–4 unchanged.
- `.claude/orchestration/stage-gates.md` — Gates 1–5 unchanged;
  the literal Gate 1 phrase `APPROVED MACRO PLAN` is preserved.
- `.claude/orchestration/context.json` — Live state. Orchestrator
  migrates lazily on next persistence point per §12.5 backward
  compatibility clause. The current file remains in its
  pre-existing form.

### Agents

- `.claude/agents/architect.md`
- `.claude/agents/macro-planner.md`
- `.claude/agents/macro-reviewer.md`
- `.claude/agents/micro-planner.md`
- `.claude/agents/implementer.md`
- `.claude/agents/tester.md`
- `.claude/agents/auditor.md`
- `.claude/agents/qgs-evaluator.md`

### Skills (decision pillar — untouched)

- `.claude/skills/governance/*`
- `.claude/skills/api-contract/*`
- `.claude/skills/persistence/*`
- `.claude/skills/performance/*`
- `.claude/skills/distributed-systems/*`
- `.claude/skills/observability/*`
- `.claude/skills/ai-usability/*`
- `.claude/skills/architecture/*`
- `.claude/skills/evolution/*`
- `.claude/skills/testing/*`

### Authority layers

- `.claude/runtime/*` — passive-mode invariants preserved.
- `.claude/memory/*` — read-only with respect to this skill.
- `.claude/telemetry/*` — read-only with respect to this skill.

### Tooling

- `tools/Dsr.Ieg/*` — IEG engine not modified.
- `tools/Dsr.Qgs/*` — QGS engine not modified.

### Production framework

- `src/*` — not modified.
- `tests/*` — not modified.

## 5. Existing Execution Artifacts (pre-v3, untouched)

The current single-feature execution recorded in
`.claude/orchestration/context.json` remains untouched:

- `executionId: exec-8b5e4a7c-1e5a-4d2c-9f3e-eda-nats-v1`
- Feature: `NATS EDA Provider`
- Stage: `stage_6_production_readiness_complete`

The orchestrator will, on next persistence point, lazily upgrade
this entry to the v3 schema (compute `featureSpecHash`, initialize
`replay` block, set `schema`/`schemaVersion`). The existing
history array is preserved verbatim.

## 6. File Counts (summary)

| Category                                              | Count |
|-------------------------------------------------------|------:|
| Modified                                              |     2 |
| Created (governance docs)                             |     4 |
| Created (runtime outputs — not pre-created)           |     0 |
| Production code touched                               |     0 |
| Test code touched                                     |     0 |
| Decision skill files touched                          |     0 |
| Agent definition files touched                        |     0 |
| Constitution files touched                            |     0 |
| IEG / QGS engine files touched                        |     0 |
| Live `context.json` touched                           |     0 |
| Empty directories created                             |     0 |

## 7. Net Surface Delta

- Public API: `none`
- Wire protocol: `none`
- Decision pillar: `none`
- Stage gates: `none`
- Orchestration schema: **additive** (`§12` appended; v2 schema
  fields preserved; new `featureSpecHash` and `replay` fields
  appended to per-feature object).
- Runtime output paths: **additive** (two new optional paths
  reserved under `docs/Claude/`).
