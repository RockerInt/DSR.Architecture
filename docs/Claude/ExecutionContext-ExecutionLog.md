# Execution Context — Execution Log

**Feature:** Semi-Autonomous Development System with Execution Context Memory
**Date (UTC):** 2026-04-21
**Scope:** Orchestration layer only (`.claude/orchestration/**`,
`.claude/skills/orchestration/**`). Source tree, tools, runtime, memory,
telemetry, CLAUDE.md, and all non-orchestration skills are untouched.
**Authority order (unchanged):** Constitution (CLAUDE.md §A–D) > Skills
(§J, §K) > Runtime layer (passive) > Orchestrator > Execution Context.

---

## 1. Objective Recap

Extend the existing multi-agent governed pipeline with a persistent,
deterministic, file-based Execution Context that:

- Enables resumable multi-agent execution across turns.
- Preserves the absolute human-in-the-loop gate (`APPROVED MACRO PLAN`).
- Maintains strict stage gating.
- Does **not** influence decisions, scoring, or governance outputs.

## 2. Governance Preservation Ledger

Verified untouched in this change:

| Path / File                                        | Status     |
|----------------------------------------------------|------------|
| `src/**`                                           | Untouched  |
| `tests/**`                                         | Untouched  |
| `tools/Dsr.Ieg/**`                                 | Untouched  |
| `tools/Dsr.Qgs/**`                                 | Untouched  |
| `.claude/runtime/**`                               | Untouched  |
| `.claude/memory/**`                                | Untouched  |
| `.claude/telemetry/**`                             | Untouched  |
| `CLAUDE.md`                                        | Untouched  |
| `.claude/skills/**` (except orchestration skill)   | Untouched  |
| `.claude/orchestration/pipeline.md`                | Untouched  |
| `.claude/orchestration/stage-gates.md`             | Untouched  |

Modified / created (orchestration extension only):

| Path                                                                                | Action   |
|-------------------------------------------------------------------------------------|----------|
| `.claude/orchestration/context.json`                                                | CREATED  |
| `.claude/orchestration/contracts.md`                                                | MODIFIED |
| `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`              | MODIFIED |
| `docs/Claude/ExecutionContext-ExecutionLog.md`                                      | CREATED  |
| `docs/Claude/ExecutionContext-Diffs.md`                                             | CREATED  |
| `docs/Claude/ExecutionContext-GeneratedFiles.md`                                    | CREATED  |
| `docs/Claude/ExecutionContext-SafetySummary.md`                                     | CREATED  |

## 3. Step-by-Step Execution

### Step 1 — Inventory of current orchestration surface

Read:

- `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`
- `.claude/orchestration/contracts.md`
- `.claude/orchestration/pipeline.md`
- Directory listing of `.claude/orchestration/` and `.claude/skills/orchestration/`

Confirmed the pre-existing pipeline is stage-gated (Gates 1–5) with a hard
STOP at Stage 1 and a literal approval phrase. No existing state file,
execution ID, or resume mechanism was present — the pipeline was
stateless across turns.

### Step 2 — Design: state-only, non-authoritative

Chose a file-based Execution Context with:

- One JSON document at `.claude/orchestration/context.json`.
- Whole-document rewrite semantics per update (no partial writes; no
  append-to-file corruption risk beyond the atomicity of the writer).
- An append-only `history` array inside the document for audit.
- SHA-256 hashes over canonical forms of FeatureSpec, MacroPlan, and
  MicroPlan for tamper detection and resume validity.
- Stage enum aligned with pipeline stages (`macro`, `macro_refinement`,
  `micro`, `implementation`, `governance`, `done`).

Explicitly rejected:

- Embedding context state into `.claude/memory/` — would violate the
  passive-mode invariant and risk cross-pillar leakage.
- Encoding approval decisions in context — approval remains the literal
  phrase; context only *records* that a past turn approved a specific
  MacroPlan hash.
- Any mechanism that allows skills or scoring to read context as input.

### Step 3 — Implementation

1. Created `.claude/orchestration/context.json` with a neutral
   uninitialized record (`executionId: null`, `stage: "macro"`,
   `macroPlan.approved: false`, empty `history`).
2. Extended the orchestration skill's `SKILL.md` with a new section
   `## Execution Context Handling` covering loading, validation, stage
   dispatch table, persistence points, and safety rules. The pre-existing
   constraints and meta-prompt assembly remain in force.
3. Extended `contracts.md` with a new `## 10. Execution Context` section
   covering schema, macro/micro plan hash rules, consistency rules,
   resume conditions, and the non-interference invariant.

### Step 4 — Validation walkthrough (dry run, no code executed)

**Case A — First run, no context:**
- Loader creates fresh in-memory context, allocates `executionId`,
  records `feature.hash`.
- Stage 1 agents emit MacroPlan → hash computed → version = 1 → stage
  set to `macro_refinement` → history appended → persisted.
- Gate 1 evaluated: user turn lacks `APPROVED MACRO PLAN` → HALT.
- No downstream agent runs. No code emitted. ✅

**Case B — Approval on next turn:**
- Context loaded, feature hash matches.
- User instruction contains `APPROVED MACRO PLAN`.
- Orchestrator flips `macroPlan.approved = true`, advances `stage` to
  `micro`, appends `approved` history entry, persists.
- Micro-planner runs. Gates 2/3 evaluated. On PASS, `microPlan.hash`
  stored, `microPlan.generated = true`, `stage = "implementation"`. ✅

**Case C — Resume mid-implementation:**
- Next turn loads context with `stage == "implementation"`.
- Skips Stages 1–2 dispatch; resumes implementer + tester directly.
- On completion advances to `governance`, runs auditor + QGS evaluator.
- Gate 5 PASS → `stage = "done"` → standard pipeline output files emitted. ✅

**Case D — FeatureSpec changed (hash mismatch):**
- Loader detects `feature.hash` mismatch, resets context, allocates new
  `executionId`, clears history and plan fields, persists.
- Behaves as Case A. Prior run's artifacts are not referenced. ✅

**Case E — Corrupted `context.json`:**
- Loader catches JSON parse error or schema violation.
- Falls back to fresh in-memory context. Governance is not blocked; the
  pipeline proceeds as Case A. A history entry noting the recovery is
  written once the new context is persisted. ✅

**Case F — MacroPlan edited post-approval:**
- User types `APPROVED MACRO PLAN` then on the next turn provides
  refinement feedback that changes the plan text.
- New hash != `macroPlan.hash` → `version` increments, `approved` reset
  to `false`, `stage` reverts to `macro_refinement`. Gate 1 must be
  re-passed. Approval is hash-bound, not plan-bound. ✅

## 4. Non-Interference Verification

The Execution Context is consumed by the orchestrator only, and only for
stage dispatch. It never enters:

- The skill-decision pipeline (`REJECT | REQUIRE | PROPOSE | INFORM`).
- The QGS scoring function or any of its sub-dimensions.
- The IEG v2 tier labeling logic.
- The Conflict Resolution Protocol (CLAUDE.md §J Step 1–5).
- The passive runtime layer's scoring or annotation channels.

Removing `.claude/orchestration/context.json` and the two new doc
sections would restore exactly the previous orchestration behavior: a
non-resumable, stateless pipeline with identical gates and identical
decisions.

## 5. Anti-Patterns Avoided

| Anti-pattern                                       | How avoided                                                          |
|----------------------------------------------------|----------------------------------------------------------------------|
| Using context as a memory system                   | Context is scoped to one execution and one FeatureSpec; never cross-feature. |
| Inferring approval from context                    | `approved` only flips on the literal phrase in the **current** turn. |
| Auto-advancing stages                              | Advancement requires an agent run; context records the outcome.      |
| Modifying the decision pipeline                    | No skill reads context; no scoring reads context.                    |
| Merging context with `.claude/memory/`             | Separate path, separate lifecycle, documented non-interference.      |
| Hidden behavior                                    | All state changes are logged in `history` and visible in the JSON.   |

## 6. Determinism Audit

For identical `(FeatureSpec, user-instruction-sequence)` inputs:

- `executionId` differs (UUID). Every other field is deterministic.
- `feature.hash`, `macroPlan.hash`, `microPlan.hash` are identical.
- `macroPlan.version`, `stage`, `approved` are identical.
- `history` events are identical in order and content; only `ts`
  values differ.
- No skill output changes.

Determinism is therefore preserved modulo wall-clock timestamps and the
execution UUID — both are non-semantic.

## 7. Success Criteria Check

- [x] System is resumable via persistent context.
- [x] Human control remains absolute (Gate 1 unchanged; approval is
      hash-bound and literal).
- [x] Governance is unchanged (no skill edits; no decision path touched).
- [x] Determinism is preserved (content-addressed hashes; append-only
      history).
- [x] No hidden behavior: every state transition is observable in
      `context.json`.
