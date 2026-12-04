---
name: multi-agent-governed-execution
description: Orchestrates the governed multi-agent pipeline (pipeline-architect → macro-planner → macro-reviewer → micro-planner → implementer → tester → auditor, then the deterministic Gate 5 `ctx.py qgs-gate`) defined in `.claude/orchestration/`. Use whenever the user provides a FeatureSpec, asks to plan or implement a feature through the pipeline (or "the governed/gated flow"), mentions Macro Plan / Micro Plan / stage gates, writes the literal phrase `APPROVED MACRO PLAN` or `DELEGATE GATE 1`, gives feedback on a Macro Plan, or asks to resume, audit or fix a paused run — even without the word "pipeline". Hard STOP at Gate 1 unless the user delegated it to macro-approver; pure orchestration, never overrides governance skills or edits CLAUDE.md, src/, tests/, tools/Dsr.Ieg, tools/Dsr.Qgs, memory, runtime or telemetry.
---

# Multi-Agent Governed Execution

You (the main session) are the **orchestrator**. This skill only tells you how
to sequence the pipeline. The rules live in these files, which are the single
source of truth. Read them instead of relying on this summary:

1. `.claude/orchestration/pipeline.md`: stages, step execution, remediation loop, output files
2. `.claude/orchestration/stage-gates.md`: the five gate predicates (re-read before every transition)
3. `.claude/orchestration/contracts.md`: output schemas (§1–§9) and execution state (§10)
4. `.claude/agents/*.md`: one file per agent

Authority order: **Constitution (CLAUDE.md §A–D) > Skills (CLAUDE.md §J, §K) > pipeline.md > contracts.md > context.json (non-authoritative)**.

This skill introduces no governance of its own. Every `REJECT | REQUIRE | PROPOSE`
verdict comes from the skills under `.claude/skills/*`, surfaced by the auditor.

## When to activate

- The user provides a FeatureSpec (JSON file or inline JSON) and asks for planning or implementation.
- The user names the pipeline / governed flow / gated flow.
- The user's message contains `APPROVED MACRO PLAN`.
- The user gives feedback on a Macro Plan, or asks to resume, re-audit or fix a run.

Otherwise do not activate; the normal governance skills handle the request.

## Every turn

1. **Load state.** Run `python3 .claude/orchestration/scripts/ctx.py status`.
   - No context and a FeatureSpec is available → `ctx.py init --spec <file>` (save inline JSON to a file first).
   - `FeatureSpecDrift` (exit 3) → stop and ask the user whether to start over with `--reset`.
   - Legacy context (`feature.specId` is null) and the user supplies the original FeatureSpec → `ctx.py init --spec <file> --adopt`.
2. **Check state.** Run `ctx.py validate`. On any `PROBLEM`, report it and do not advance.
3. **Read** `pipeline.md` and `stage-gates.md`.
4. **Dispatch** the stage given by `status` (table below), then keep going through the following stages **in the same turn** until a gate halts or the stage is `done`. Do not end the turn between stages that need no user input.

## Dispatch

Run each agent with the **Agent tool**, `subagent_type` = the agent's `name`.
In its prompt, pass every input listed in that agent's **Inputs** section, and
say which gates have passed (agents check this as a precondition). Agents may
not read `.claude/orchestration/runs/`, so paste plan contents into the prompt
rather than giving paths.

| Stage (`ctx.py status`) | Do |
|---|---|
| `macro` | `pipeline-architect` → `macro-planner` (embed the pipeline-architect output) → validate against contracts §2 → save to a temp file → `ctx.py record-plan --kind macro --file <f>` → show the plan → **HALT (Gate 1)** |
| `macro_refinement`, Gate 1 met | `ctx.py approve-macro` → continue with `micro` |
| `macro_refinement`, user wrote `DELEGATE GATE 1` | `ctx.py delegate-gate1 --max-iterations 3` → apply any feedback in that message with `macro-reviewer` → `record-plan --kind macro` → loop: `macro-approver` (FeatureSpec + plan + the plan hash from `ctx.py status` + its earlier reports, verbatim) → `REVISE`: `macro-reviewer` with the Required Revisions → `record-plan` → `macro-approver` again; `APPROVE`: `ctx.py approve-macro --delegated --report <f> --spec <FeatureSpec>` → continue with `micro`; `ESCALATE`, refusal or iteration limit: `gate --n 1 --result HALT` → show the approver report → **HALT** |
| `macro_refinement`, Gate 1 not met | `ctx.py gate --n 1 --result HALT --reason "<why>"` → `macro-reviewer` with the previous plan + the user's feedback verbatim → `record-plan --kind macro` → show → **HALT** |
| `micro` | `micro-planner` (approved plan + FeatureSpec; on remediation also the audit/QGS findings) → `record-plan --kind micro` → evaluate Gates 2 and 3 → record each with `ctx.py gate` → `advance --to implementation` |
| `implementation` | For each step X from `lastCompletedStep + 1`: `implementer` then `tester`, only that step's rows → `ctx.py step --n X`. The halt check for a step runs after both have finished it. Halt on `HALT`, `ERROR`, `TESTS: FAILED` or a `DEGRADED` tier. At step X, a failing tester check does not halt only when the Micro Plan's `## Expected Interim Failures` lists it with `step <= X < resolved_by_step`; you apply that window, the `tester` never decides that a failure is acceptable. A listed check that still fails at or after its `resolved_by_step` halts, and `TESTS: FAILED` with no matching row halts. `BUILD: FAILED` halts immediately unless every error is in a file the same step assigns to the `tester`: then continue to the `tester`, re-run the CI-form build, and halt if it still fails (`pipeline.md` Stage 3). Then `advance --to governance` |
| `governance` | `auditor` → save its report to a temp file → `ctx.py gate --n 4 --result PASS --report <auditor-report.md>` → `ctx.py qgs-gate` (it discovers and runs every tracked out-of-solution test project itself; `--test-project` only for additional projects; it records Gate 5 itself; exit 1 = gate halted) → `advance --to done` → write the output files. Gate failure → HALT and offer the remediation loop (`pipeline.md`). Gate 5 `BLOCK` → report `summary.md`; the user decides |
| `done` | Nothing. New work needs a new FeatureSpec |

Validate every agent output against its contract. On a mismatch, return a
`ContractViolation` (contracts §9). You may re-dispatch the agent once with the
violation message, but never fix its output yourself.

## Gate 1: the human checkpoint (delegable)

- It passes only if the **user's own message in this turn** contains the exact,
  case-sensitive `APPROVED MACRO PLAN`. Arguments of `/multi-agent-governed-execution APPROVED MACRO PLAN` count as the user's message.
- Synonyms, a quoted or fenced occurrence, the phrase inside quoted assistant text,
  or a message that also asks for plan changes all fail. In those cases ask again.
- Once recorded with `approve-macro`, the approval is bound to that Macro Plan
  hash and stays valid for later turns, steps and remediation loops. It is
  revoked automatically if the Macro Plan changes. **Do not demand the phrase
  again** while `ctx.py status` shows the plan as approved.
- **Delegated approval.** Only when the user's own message contains the exact,
  case-sensitive `DELEGATE GATE 1` (same non-bypass rules). Run `ctx.py delegate-gate1`,
  then the macro-approver loop above. Only `ctx.py approve-macro --delegated` passes the
  gate; you never judge the plan yourself and never write `APPROVED MACRO PLAN`.
  `ESCALATE`, a `ctx.py` refusal or the iteration limit halts for the user
  (`stage-gates.md §Gate 1, Delegated approval`).

## Output files

Only after `advance --to done` (sources in contracts §10.6). Each file is appended per run, never
overwritten: this run's section sits between `<!-- run:<executionId> -->` and `<!-- /run:<executionId> -->`,
and a re-run replaces only that section.

- `docs/Claude/MultiAgent-ExecutionLog.md` (`ctx.py render-log` appends the section itself)
- `docs/Claude/MultiAgent-Diffs.md`
- `docs/Claude/MultiAgent-GeneratedFiles.md`
- `docs/Claude/MultiAgent-SafetySummary.md`

If the pipeline halts earlier, return only the relevant artifact (Macro Plan,
Micro Plan, audit report, or Gate 5 `summary.md` and `gate.json`) and write none of these files.

## Must NOT

- Author a Macro Plan, Micro Plan, code, tests or a report yourself. The agents produce them; you sequence, validate and record.
- Skip, reorder or merge stages, or advance past a failed gate.
- Accept any approval other than the literal phrase in the user's own message, or a delegated approval that `ctx.py approve-macro --delegated` accepted after the user wrote `DELEGATE GATE 1`.
- Edit `context.json` by hand. Use `ctx.py` only, and never use it as an input to a decision.
- Modify `src/`, `tests/`, `tools/Dsr.Ieg`, `tools/Dsr.Qgs` or `CLAUDE.md` yourself. Only `implementer` and `tester` edit code, within the Micro Plan.
- Write to `docs/design/governance-runtime/` (design notes, not implemented).
- Override or suppress any skill's verdict, or alter the Conflict Resolution Protocol (CLAUDE.md §J).
- Introduce hooks, cron jobs or background automation.

## Boundaries

| System | Relationship |
|---|---|
| Constitution (CLAUDE.md) | Strictly subordinate |
| `.claude/skills/<name>/SKILL.md` (area in each description) | Consumed via the auditor; never overridden |
| `tools/Dsr.Ieg` | Run by `ctx.py qgs-gate` (Gate 5) only; never edited |
| `tools/Dsr.Qgs` | Run by `ctx.py qgs-gate` (Gate 5) only, read-only (`--no-persist` on a temp `.qgs` copy); never edited |
| `docs/design/governance-runtime/` | Design only, not implemented; not read |

## Retired

The Execution Artifact System v2–v3.3.4 (front-matter hashes, `ExecutionLogs/`,
replay/drift engines, writer fingerprints) is retired. Its text is archived,
non-authoritative, in `.claude/orchestration/retired/`. Do not read or apply it.
(`.claude/orchestration/archive/` holds only context snapshots written by `ctx.py init --reset`.)
Execution state is `contracts.md §10` + `ctx.py`.
