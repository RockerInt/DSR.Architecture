# Multi-Agent Pipeline (Governed)

This document is the **authoritative execution topology**. It binds the
agent definitions under `.claude/agents/` to the stage gates in
`stage-gates.md` and the schemas in `contracts.md`.

The **orchestrator** is the main Claude session, entered through the skill
`.claude/skills/multi-agent-governed-execution/SKILL.md`. It dispatches agents,
passes them their inputs, evaluates gates, and records state with
`.claude/orchestration/scripts/ctx.py`. Agents never call each other,
never evaluate gates, and never read `context.json`.

Authority order: **Constitution (CLAUDE.md §A–D) > Skills (CLAUDE.md §J, §K) > this pipeline > contracts.md > context.json (non-authoritative)**.

---

## Every turn starts the same way

1. Run `python3 .claude/orchestration/scripts/ctx.py status`.
2. If there is no context and the user gave a FeatureSpec, run `ctx.py init --spec <file>`. If `init` reports `FeatureSpecDrift`, stop and ask the user whether to start over (`--reset`).
3. Follow the `next` line for the current stage, as described below.

When dispatching an agent, pass in its prompt every input its file lists under **Inputs**, and state explicitly which gates have passed (agents check this as a precondition).

---

## Stage 1 — Macro Planning (STOP REQUIRED)

Agents, in order:

1. `pipeline-architect` — input: FeatureSpec
2. `macro-planner` — input: FeatureSpec + pipeline-architect output

Then:

- Validate the Macro Plan against `contracts.md §2`.
- Save it to a temporary file and run `ctx.py record-plan --kind macro --file <file>`.
- Show the Macro Plan to the user.

⚠️ **HARD STOP.** Gate 1 needs the user's next message. There is NO implicit continuation.

---

## Stage 1.1 — Manual Improvement Loop

Runs when the stage is `macro_refinement` and the user's message does not pass Gate 1.

- Agent: `macro-reviewer` (exclusive) — input: previous Macro Plan + the user's feedback, verbatim.
- Record the revised plan with `ctx.py record-plan --kind macro`.
- Show it and HALT again.

Exit: the user's message passes Gate 1 → `ctx.py approve-macro` → Stage 2.

**Delegated Gate 1.** When the user's own message contains `DELEGATE GATE 1`, run
`ctx.py delegate-gate1 --max-iterations 3`, apply any feedback in that message with
`macro-reviewer`, then loop `macro-approver` → (`REVISE`) `macro-reviewer` with the
report's Required Revisions → `record-plan --kind macro` → `macro-approver`.
`APPROVE` → `ctx.py approve-macro --delegated --report <report> --spec <FeatureSpec>` →
Stage 2, in the same turn. `ESCALATE`, a `ctx.py` refusal or the iteration limit → HALT
and show the approver report. Full rules: `stage-gates.md §Gate 1, Delegated approval`.

---

## Stage 2 — Micro Planning

Precondition: Gate 1 PASS bound to the current Macro Plan.

- Agent: `micro-planner` — input: approved Macro Plan + FeatureSpec, and a statement that Gate 1 passed.
- Record with `ctx.py record-plan --kind micro`.
- Evaluate Gate 2 and Gate 3, record both, then `ctx.py advance --to implementation`.

---

## Stage 3 — Implementation

Preconditions: Gates 2 and 3 PASS on the current Micro Plan.

Agents:

- `implementer` — edits the production files of the Micro Plan
- `tester` — edits/creates the test files of the Micro Plan

Order:

- **Without `## Execution Steps`:** one step. Run `implementer`, then `tester` (in parallel only when their file sets are disjoint and the tests do not depend on the new code).
- **With `## Execution Steps`:** for each step X = `lastCompletedStep + 1` …: dispatch `implementer` and `tester` with only that step's rows, then run `ctx.py step --n X`. A new user approval is NOT needed between steps.

Halt conditions (return to the user, do not advance). For a step, they are checked after BOTH `implementer` and `tester` have finished that step:

- `implementer` returns `HALT` or `ERROR`
- `implementer` returns `BUILD: FAILED`, unless every build error is in a file that the same step assigns to the `tester`. In that case the orchestrator continues to the `tester` for that step, then re-runs the CI-form build (`dotnet restore src/Dsr.Architecture.sln`, then `dotnet build src/Dsr.Architecture.sln -c Release --no-restore -p:TreatWarningsAsErrors=true`, plus each out-of-solution test project the step touches, by path). If the build still fails, halt. Any other build failure (an error in a file the step does not assign to the `tester`) halts immediately, without running the `tester`.
- `tester` returns `TESTS: FAILED` or any `DEGRADED` tier. A failing check is not a halt only when the Micro Plan's `## Expected Interim Failures` (`contracts.md §3`) lists it with `step <= X < resolved_by_step`, where X is the current step. The `tester` reports such a check under `Interim failures (listed)` and the orchestrator, never the `tester`, applies this window. A listed check that still fails at or after its `resolved_by_step` halts. `TESTS: FAILED` with no matching row halts as before
- any agent output violates its contract (`contracts.md §9`)

Record every step, including the single step of a plan without `## Execution Steps` (`ctx.py step --n 1`). When all steps are done: `ctx.py advance --to governance`.

If a halt needs a new Micro Plan (not a Macro Plan change), use `ctx.py advance --to micro` and continue through Gates 2 → 3 again; completed steps are reset.

---

## Stage 4 — Governance

Sequential, never in parallel:

1. `auditor`, with input: the full Stage 3 diff, the approved Macro Plan, the Micro Plan and the IEG Tier Mapping. Then **Gate 4**: save the report, verbatim, to a temp file, then `ctx.py gate --n 4 --result PASS --report <auditor-report.md>`. `ctx.py` reads the verdict from the report and refuses a PASS the report does not support; a refusal is a HALT. Failures are recorded with `--result HALT --reason "<why>"`.
2. Only after a Gate 4 PASS, **Gate 5**: `ctx.py qgs-gate`. It runs the solution tests plus every git-tracked test project outside the solution, which it discovers itself; `--test-project <path>` is only for additional projects, and skips live in `GATE5_SKIP_PROJECTS` in `ctx.py`, each with a reason. This is a deterministic run of build, tests, IEG and the QGS tool, with no agent (`stage-gates.md` Gate 5). It records PASS or HALT itself.

Gate 5 PASS → `ctx.py advance --to done` → write the output files.

---

## Remediation Loop

Used after Gate 4 `REJECT` / `CONDITIONAL_APPROVE` with open actions, after Gate 5 `NEEDS_REMEDIATION`, or when the user asks for fixes after an audit. It replaces ad-hoc "extra stages".

- **Fix fits the approved Macro Plan** (same scope, same modules, no new public surface): `ctx.py advance --to micro`, run `micro-planner` with the audit/QGS findings as extra input, record the new Micro Plan, and continue through Gates 2 → 3 → Stage 3 → Stage 4. Gate 1 is NOT asked again.
- **Fix changes scope, modules or public surface:** treat it as Macro Plan feedback. Run `macro-reviewer`, record the plan (this revokes the approval) and HALT at Gate 1.
- **Gate 5 `BLOCK` or a `REJECT` the user does not want to fix:** stop; the user decides.

New work that is not a fix needs a new FeatureSpec.

---

## Output Files (at pipeline end only)

Written by the orchestrator, only after `advance --to done` (sources in `contracts.md §10.6`). Each file gets one section per run between `<!-- run:<executionId> -->` and `<!-- /run:<executionId> -->` markers, appended after the existing content; files are never overwritten, and a re-run replaces only its own section:

- `docs/Claude/MultiAgent-ExecutionLog.md` — `ctx.py render-log`
- `docs/Claude/MultiAgent-Diffs.md`
- `docs/Claude/MultiAgent-GeneratedFiles.md`
- `docs/Claude/MultiAgent-SafetySummary.md`

No agent writes these files.

---

## Non-Bypass Invariants

- Stage skipping is forbidden; `ctx.py` rejects illegal transitions.
- Implicit approval is forbidden.
- Code generation before Gate 1 is forbidden.
- Code generation before a Micro Plan that passed Gates 2 and 3 is forbidden.
- The orchestrator MUST re-read `stage-gates.md` before each transition.
- `context.json` is edited only through `ctx.py`, and never influences a decision.
