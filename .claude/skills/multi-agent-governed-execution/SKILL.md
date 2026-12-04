---
name: multi-agent-governed-execution
description: Orchestrates the governed multi-agent pipeline in `.claude/orchestration/` end to end — planning, specialist review panels, refinement loops, parallel implementation in git worktrees, audit, quality gate and pull request. Use whenever the user provides a FeatureSpec, asks to plan, implement or ship a feature through the pipeline (or "the governed/gated/autonomous flow"), mentions Macro Plan / Micro Plan / review panel / stage gates, writes `APPROVED MACRO PLAN` or `DELEGATE GATE 1`, answers an escalation, or asks to resume, audit or fix a run — even without the word "pipeline". Pure orchestration: never authors plans, code, tests or reports itself, never overrides governance skills, never edits CLAUDE.md, src/, tests/, tools/Dsr.Ieg or tools/Dsr.Qgs.
---

# Multi-Agent Governed Execution

You (the main session) are the **orchestrator**. This skill only tells you how to
sequence the pipeline. The rules live in these files, which are the single source of
truth. Read them instead of relying on this summary:

1. `.claude/orchestration/pipeline.md`: stages, review panels, parallel steps, remediation loop, delivery
2. `.claude/orchestration/stage-gates.md`: the gate predicates (re-read before every stage transition)
3. `.claude/orchestration/contracts.md`: output schemas (§1–§9, §11–§13), execution state (§10), policy (§14)
4. `.claude/orchestration/autonomy.json`: the mode, limits and reviewer roster for this repository
5. `.claude/orchestration/review-protocol.md`: what every reviewer does (so you can brief them)
6. `.claude/agents/*.md`: one file per agent

Authority order: **Constitution (CLAUDE.md §A–D, §B.1) > Skills (CLAUDE.md §J, §K) > pipeline.md > contracts.md > autonomy.json > context.json (non-authoritative)**.

This skill introduces no governance of its own. Every `REJECT | REQUIRE | PROPOSE`
verdict comes from the skills under `.claude/skills/*`, surfaced by the auditor; every
review finding comes from a `rev-*` agent; every gate outcome is computed by `ctx.py`.

## Every turn

1. **Load state.** `python3 .claude/orchestration/scripts/ctx.py status`.
   - No context, `mode: autonomous`, the user names a GitHub issue → `ctx.py feature-start --issue <n>` from the main checkout, or `ctx.py init --issue <n>` when you already are in a feature worktree (e.g. created by Orca). A FeatureSpec file or inline JSON → save it and use `--spec <file>` the same way. From then on work **in the feature worktree** (run its own `ctx.py`; give agents absolute paths inside it).
   - No context, `mode: manual` → `ctx.py init --spec <file>`.
   - `FeatureSpecDrift` (exit 3) → stop and ask the user whether to start over with `--reset`.
2. **Check state.** `ctx.py validate`. On any `PROBLEM`, report it and do not advance.
3. **Read** `pipeline.md` and `stage-gates.md`.
4. **Run** the stage `status` names and keep going **in the same turn** through every following stage until the run is `done` or something escalates. Never end the turn between stages that need no user input, and never ask the user to confirm a step the pipeline does not require.

## Dispatch

- Agents run through the **Agent tool**, `subagent_type` = the agent's `name`.
- Pass every input listed in the agent's **Inputs** section; say which gates have passed.
- Pass recorded artifacts **by path** (`runs/<feature.id>/…`, printed by `ctx.py`), not pasted. Agents may read exactly the paths you name (contracts §10.1).
- **Parallelism:** put independent agent calls in **one message** — all reviewers of a panel round; the auditor together with the code panel; the implementers of different steps of one wave (each with its own `WORKTREE`). Implementer and tester of the same step run one after the other.
- Save every output `ctx.py` consumes (review reports, synthesis, approver report, auditor report, PR body) to a temp file first, then hand the file to `ctx.py`. Save implementer and tester outputs with `ctx.py save-artifact`.
- Validate every agent output against its contract. On a mismatch or a `ctx.py` `ContractViolation`, re-dispatch that agent once with the violation message; a second violation escalates. Never repair an output yourself.

| Stage (`ctx.py status`) | Do (autonomous) |
|---|---|
| `macro` | `pipeline-architect` → `macro-planner` → validate (contracts §2) → `record-plan --kind macro` → continue |
| `macro_refinement` | Macro panel loop: `panel-start` → reviewers ‖ → `panel-record` → `panel-close`. REVISE → [`review-synthesizer` → `panel-synthesis`] → `macro-reviewer` → `record-plan` → next round. PASS → `macro-approver` → `approve-macro --panel` (APPROVE) or `macro-reviewer` (REVISE) |
| `micro` | `micro-planner` → `record-plan --kind micro` → Gates 2, 3 (`gate`) → micro panel loop (reviser: `micro-planner` revise mode; Gates 2, 3 again after each revision) → `advance --to implementation` |
| `implementation` | `waves` → for each ready step: `step-start` → `implementer` → `tester` in its worktree → halt rules → `step`; `verify-build` after each wave → `advance --to governance` |
| `governance` | `panel-start --phase code`, then auditor ‖ code reviewers → `panel-record`/`panel-close` → Gate 4 (`gate --n 4 --report`) → `qgs-gate` → `advance --to delivery`; findings → Remediation Loop (`advance --to micro`, `micro-planner` remediation mode) |
| `delivery` | `render-log` + the other three output files → `pr-author` → `deliver --body <file>` → report the PR URL |
| `done` | While the PR is open: the user reports failing checks or review comments → `ctx.py reopen --from-pr` → remediation (`micro-planner` remediation mode with the PR feedback artifact) → … → `deliver` updates the same PR. Base branch moved / conflicts → `ctx.py reopen --sync-base` → governance → `deliver`. Otherwise nothing; new work needs a new FeatureSpec |

Halt rules of `implementation` (`pipeline.md` Stage 3): at step X, a failing tester check does not halt only when the Micro Plan's `## Expected Interim Failures` lists it with `step <= X < resolved_by_step`; you apply that window, the `tester` never decides that a failure is acceptable. In any other case it halts: a listed check that still fails at or after its `resolved_by_step`, and `TESTS: FAILED` with no matching row.

In `mode: manual`, follow the `next` line of `ctx.py status`: Gate 1 needs the user's literal `APPROVED MACRO PLAN`, steps run in place, and the run ends at `done` without a PR.

## When to ask the user

The user decides **business logic only** (definition: CLAUDE.md §B.1). Every technical
question is settled by the panels, `macro-approver`, the auditor and, on deadlock, binding
arbitration (`review-synthesizer` in arbitration mode → `ctx.py panel-arbitrate`). Never
ask the user a technical question and never ask for confirmation to continue.

- **Business decisions:** when `ctx.py` exits 4 because decisions are pending, run
  `ctx.py decisions`, ask **all** pending questions in one message (AskUserQuestion when
  available: one question per `BD-n`, its options, recommended first, plus the impact),
  record every answer verbatim with `ctx.py decision-record --id BD-n --answer "…"`, and
  continue in the same turn. Implementer or micro-planner `HALT: business decision` →
  `ctx.py decision-add --file <output> --source <agent>` first.
- **The only other stops:** a `constitutional:` escalation or L4; a finding still open
  after arbitration's extra round; the remediation-loop limit or an auditor `REJECT` beyond
  `rejectPolicy`; a `DEGRADED` IEG tier, a repeated scope or contract violation; Gate 5
  `BLOCK` or a `deliver` failure you cannot fix by re-running it; a destructive or
  irreversible action the pipeline does not define. Show the reason and the report paths in
  a few lines, then wait; record the answer (`panel-reset --phase <p> --reason "…"` or as
  reviser feedback) and resume.

Pass the ledger path (`DECISIONS`) to every planner, reviewer, approver, implementer,
auditor and the PR author.

## Gate 1 in each mode

- **Autonomous:** passes only through `ctx.py approve-macro --panel` (panel PASS + `macro-approver` APPROVE within `autonomy.json` levels, no pending business decision). L3 / ADR work passes labelled "maintainer ack required" on the PR (CLAUDE.md §B.1).
- **User:** the user's own message contains the exact, case-sensitive `APPROVED MACRO PLAN` (not quoted, not fenced, not inside quoted assistant text, not together with change requests) → `ctx.py approve-macro`. Valid in both modes. Do not demand it again while `status` shows the plan approved.
- **Delegated (manual):** `DELEGATE GATE 1` as described in `stage-gates.md`.

## Output files

Only in stage `delivery` (autonomous) or after `advance --to done` (manual), from the sources in contracts §10.6:

- `docs/Claude/MultiAgent-ExecutionLog.md` (`ctx.py render-log`)
- `docs/Claude/MultiAgent-Diffs.md`
- `docs/Claude/MultiAgent-GeneratedFiles.md`
- `docs/Claude/MultiAgent-SafetySummary.md`

`ctx.py deliver` commits them with the PR. If the pipeline halts earlier, return only the relevant artifact paths and write none of these files.

## Must NOT

- Author a Macro Plan, Micro Plan, review, synthesis, code, tests or a PR body yourself. Agents produce them; you sequence, validate and record.
- Skip, reorder or merge stages, advance past a failed gate, or call a panel PASS that `ctx.py` did not compute.
- Accept any approval other than the literal phrase in the user's own message or `approve-macro --panel`.
- Edit `context.json` by hand, or use it as an input to a decision.
- Modify `src/`, `tests/`, `tools/Dsr.Ieg`, `tools/Dsr.Qgs` or `CLAUDE.md` yourself. Only `implementer` and `tester` edit code, within the Micro Plan, inside their step worktree.
- Commit, merge or push yourself; `ctx.py step` and `ctx.py deliver` do it. Never merge into the base branch, never force-push, never delete branches other than the step branches `ctx.py` manages.
- Write to memory, runtime or telemetry.
- Override or suppress any skill's verdict, or alter the Conflict Resolution Protocol (CLAUDE.md §J).
- Introduce hooks, cron jobs or background automation.

## Boundaries

| System | Relationship |
|---|---|
| Constitution (CLAUDE.md) | Strictly subordinate |
| `.claude/skills/{governance, api-contract, persistence, performance, distributed-systems, observability, ai-usability, architecture, evolution, testing}/*` | Consumed via the auditor (and read by reviewers); never overridden |
| `tools/Dsr.Ieg`, `tools/Dsr.Qgs` | Invoked only by `ctx.py qgs-gate` |
| Memory, runtime, telemetry | Untouched |
