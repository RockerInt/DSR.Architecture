# Execution Context — Generated Files

Inventory of every file created or modified by the Execution Context
implementation. The orchestration extension is intentionally small
and isolated.

---

## 1. Created

### 1.1 `.claude/orchestration/context.json`

- **Purpose:** Persistent, file-based state for the multi-agent
  pipeline. Enables resumability across turns.
- **Owner:** Orchestration skill (`multi-agent-governed-execution`).
- **Format:** JSON, rewritten whole-document per update.
- **Access pattern:** Read-write by the orchestrator only. Read-only to
  all other components (and only for audit — skills do not read it).
- **Lifecycle:** Initialized on first activation; reset on feature-hash
  mismatch; advanced through `macro → macro_refinement → micro →
  implementation → governance → done`.

### 1.2 `docs/Claude/ExecutionContext-ExecutionLog.md`

- **Purpose:** Narrative execution log for this change: objective,
  step-by-step reasoning, walkthroughs of the six resume scenarios,
  determinism audit, success-criteria check.

### 1.3 `docs/Claude/ExecutionContext-Diffs.md`

- **Purpose:** Diff-style summary of the two orchestration files
  changed and the one JSON file created.

### 1.4 `docs/Claude/ExecutionContext-GeneratedFiles.md`

- **Purpose:** This inventory.

### 1.5 `docs/Claude/ExecutionContext-SafetySummary.md`

- **Purpose:** Safety posture: what the context can do, what it cannot
  do, what it never touches, and how it fails safely.

---

## 2. Modified

### 2.1 `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`

- **Change type:** Additive.
- **What was added:** A new `## Execution Context Handling` section
  containing loading/validation procedure, the stage-driven dispatch
  table, ordered persistence points for each stage transition, and
  explicit safety rules.
- **What was NOT changed:** the existing meta-prompt block, the hard
  constraints, the non-interference rules, the output-file list, and
  every other section — all remain byte-identical.

### 2.2 `.claude/orchestration/contracts.md`

- **Change type:** Additive.
- **What was added:** A new `## 10. Execution Context` section
  covering: strict JSON schema (10.1), macro plan hash rules (10.2),
  micro plan hash rules (10.3), consistency rules (10.4), resume
  conditions (10.5), and the non-interference invariant (10.6).
- **What was NOT changed:** FeatureSpec, MacroPlan, MicroPlan,
  Implementer Output, Tester Output, Auditor Report, QGS Report
  schemas, and the gate-conditions cross-reference.

---

## 3. Not touched (verification checklist)

| Area                                   | Files                                                    |
|----------------------------------------|----------------------------------------------------------|
| Source tree                            | `src/**`                                                 |
| Tests                                  | `tests/**`                                               |
| IEG / QGS tools                        | `tools/Dsr.Ieg/**`, `tools/Dsr.Qgs/**`                   |
| Runtime (passive) layer                | `.claude/runtime/**`                                     |
| Memory (read-only) layer               | `.claude/memory/**`                                      |
| Telemetry                              | `.claude/telemetry/**`                                   |
| Constitution                           | `CLAUDE.md`                                              |
| Non-orchestration skills               | `.claude/skills/{governance, api-contract, persistence, performance, distributed-systems, observability, ai-usability, architecture, evolution, testing}/**` |
| Pipeline / stage-gates                 | `.claude/orchestration/pipeline.md`, `stage-gates.md`    |
| Agents                                 | `.claude/agents/**`                                      |

---

## 4. File roles at a glance

| File                                                              | Role        | Authority              |
|-------------------------------------------------------------------|-------------|------------------------|
| `.claude/orchestration/context.json`                              | State       | None (non-authoritative) |
| `.claude/orchestration/contracts.md` (§10)                         | Schema      | Schema-only            |
| `.claude/skills/orchestration/.../SKILL.md` (new section)         | Procedure   | Orchestration only     |
| `docs/Claude/ExecutionContext-*.md`                               | Documentation | None                 |
