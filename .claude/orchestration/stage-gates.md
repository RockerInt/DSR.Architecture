# Stage Gates (Non-bypassable)

Every gate is a boolean predicate evaluated by the **orchestrator** (the
main Claude session) on the input named below (an agent's output, the
user's message, or for Gate 5 the `ctx.py qgs-gate` run). If the
predicate is **false**, the pipeline HALTS. There is no partial
progression, no implicit pass, and no evaluation or override by
individual agents.

Every gate outcome is recorded with
`.claude/orchestration/scripts/ctx.py`:
- Gate 1 PASS: `approve-macro`.
- Gate 4 PASS: save the auditor report, verbatim, to a temp file first, then
  `gate --n 4 --result PASS --report <auditor-report.md>`. `ctx.py` reads the
  verdict from the report itself, refuses the PASS if the report does not satisfy
  the predicate, stores a copy under `runs/<feature.id>/`, and `validate` detects
  later edits. `--reason` is optional here and defaults to the verdict.
- Gate 5 (PASS or HALT): `qgs-gate`, which runs the real checks and records the
  result itself. `gate --n 5 --result PASS` is refused.
- Anything else, including every other HALT: `gate --n N --result PASS|HALT --reason "<reason>"`.

The
outcomes appear in `docs/Claude/MultiAgent-ExecutionLog.md` when it is
rendered at pipeline end (`contracts.md §10.6`).

The orchestrator MUST evaluate gates in the order declared here.

---

## Gate 1 — Macro Approval

**Trigger:** End of Stage 1 (Macro Planning) or any Stage 1.1 iteration.

**Predicate:**

- The user's message for the current turn contains the exact,
  case-sensitive phrase `APPROVED MACRO PLAN`, written by the user.

**Non-bypass:**

- The phrase cannot be inferred from synonyms ("ok", "looks good", "approved", "lgtm", etc.).
- The phrase inside a quoted block, a code fence, or quoted prior assistant text does NOT count. Treat it as ambiguous and ask again.
- If the same message also asks for changes to the Macro Plan, the approval does NOT count: run Stage 1.1 first and ask for approval of the revised plan.

**If TRUE:** run `ctx.py approve-macro`. The approval is bound to the current Macro Plan hash and stays valid across later turns, steps and remediation loops **until the Macro Plan changes**. Recording a different Macro Plan revokes it automatically.

**If FALSE:**

- Run `ctx.py gate --n 1 --result HALT --reason "<why>"`.
- Return the `MacroPlan` to the user.
- Do NOT invoke `micro-planner`, `implementer`, `tester` or `auditor`, and do not run `ctx.py qgs-gate`.
- Do NOT generate any code.
- Tell the user the pipeline is paused at Stage 1 pending approval or refinement.

### Delegated approval

The user may delegate Gate 1 for the current run to the `macro-approver` agent.

**Grant:**

- The user's own message for the current turn contains the exact, case-sensitive
  phrase `DELEGATE GATE 1`, under the same non-bypass rules as `APPROVED MACRO PLAN`
  (no synonyms, not quoted or fenced, not in quoted assistant text).
- The orchestrator then runs `ctx.py delegate-gate1 --max-iterations 3`. The grant is
  recorded for this run only, counts reviewer iterations from the Macro Plan version at
  the time of the grant, and can be withdrawn with `ctx.py delegate-gate1 --revoke`.
- Feedback in the same message is applied first: `macro-reviewer` with that feedback,
  `record-plan --kind macro`. That revision counts toward the iteration limit.

**Loop:**

1. `macro-approver` with the FeatureSpec, the current Macro Plan (verbatim, with its
   version and the hash printed by `ctx.py status`) and its own earlier reports of this run (verbatim). Save its report to a
   temp file.
2. `REVISE` → `macro-reviewer` with the previous Macro Plan and the report's
   `## Required Revisions` as the feedback, verbatim → `record-plan --kind macro` →
   back to step 1.
3. `APPROVE` → `ctx.py approve-macro --delegated --report <report> --spec <FeatureSpec>`.
   `ctx.py` re-checks the report (`## Plan Hash` equal to the recorded Macro Plan hash,
   verdict, change level L0–L1, no AT_RISK or VIOLATION),
   the FeatureSpec hash, `public_surface_delta: none` and the iteration limit, and stores
   the report under `runs/<feature.id>/`.

**HALT** (record `gate --n 1 --result HALT --reason "<why>"` and show the user the
latest approver report and Macro Plan) on any of:

- `ESCALATE`
- a `ctx.py` refusal
- the iteration limit
- an approver output that violates its contract after one re-dispatch (`contracts.md §9`)

After a HALT the user can still approve with `APPROVED MACRO PLAN` or give feedback as
in Stage 1.1. A delegated approval is bound to the Macro Plan hash exactly like a user
approval, and it is revoked the same way when the plan changes.

---

## Gate 2 — Micro Plan Completeness

**Trigger:** End of Stage 2 (Micro Planning). Input: `micro-planner` output.

**Predicate (all must be true):**

- The document matches `contracts.md §3`.
- Every row of `## Files` has all eight columns filled: `file_path`, `responsibility`, `change_type`, `test_file`, `test_strategy`, `expected_ieg_tier`, `risk`, `cardinal_touch`.
- `test_file` follows the §3 rules (including `delete` rows and files without a direct test).
- Every cardinal rule touched is listed in `cardinal_touch`.
- If `## Execution Steps` is present, every file appears in exactly one step and steps are contiguous from 1.
- If `## Expected Interim Failures` is present (`contracts.md §3`): the plan has `## Execution Steps`, every row names an existing `step` and an existing `resolved_by_step`, `resolved_by_step > step`, and no check appears twice for the same step. A plan with `## Expected Interim Failures` and no `## Execution Steps` fails the gate. `ctx.py` does not validate this table; the orchestrator evaluates it from this predicate.
- Every module in the rows belongs to `## 2. Modules Involved` of the approved Macro Plan.

**If FALSE:** halt; record the HALT; return to Stage 2 for Micro Plan revision.

---

## Gate 3 — Quality Readiness

**Trigger:** Immediately after Gate 2 passes, before entering Stage 3.

**Predicate:**

- No row has `expected_ieg_tier ∈ {LOW, NONE}` unless the same row's `risk` cell contains a `justification: …` bullet.

**If FALSE:** halt; record the HALT; return to Stage 2 for re-planning.

**If Gates 2 and 3 PASS:** `ctx.py advance --to implementation`.

---

## Gate 4 — Audit Verdict

**Trigger:** End of every `auditor` run in Stage 4. Input: auditor report.

**Predicate:**

- `Final Decision = APPROVE`, or
- `Final Decision = CONDITIONAL_APPROVE` and every item in `## Required Actions` is marked `DONE`.

**If TRUE:** save the auditor report to a temp file, then `ctx.py gate --n 4 --result PASS --report <auditor-report.md>`. If `ctx.py` refuses, the predicate is false: HALT.

**If `CONDITIONAL_APPROVE` with any `OPEN` action:** HALT (pause). Show the Required Actions to the user. When they are addressed (via the remediation loop in `pipeline.md`), run the auditor again; it re-checks each action.

**If `REJECT`:** HALT; return the audit report to the user. Do not run Gate 5.

---

## Gate 5 — QGS Readiness

**Trigger:** Gate 4 PASS in Stage 4. No agent is involved: the orchestrator runs

```
python3 .claude/orchestration/scripts/ctx.py qgs-gate [--test-project <path>]...
```

No arguments are needed. `qgs-gate` itself finds every git-tracked test project
(`*Test.csproj` / `*Tests.csproj`) that is not in `src/Dsr.Architecture.sln` and always runs it,
whatever the Micro Plan touched. `--test-project <path>` is only for an additional project that
discovery does not find. Out-of-solution projects are skipped only when listed in
`GATE5_SKIP_PROJECTS` in `ctx.py`, and each entry needs a recorded reason, which `summary.md`
prints. If discovery cannot list the solution or the tracked projects, the verdict is `BLOCK`.
`qgs-gate` refuses to run before Gate 4 PASS.

`qgs-gate` runs, in order, stopping at the first failure:

1. `dotnet restore src/Dsr.Architecture.sln`, then `dotnet build src/Dsr.Architecture.sln -c Release --no-restore -p:TreatWarningsAsErrors=true`
2. `dotnet test src/Dsr.Architecture.sln -c Release --no-build`, then `dotnet test <project> -c Release` for each
   discovered out-of-solution test project and each `--test-project`; all with `--filter "KnownDefect!~REL-"` (CLAUDE.md §R.5)
3. IEG guard over `git ls-files -- 'src/*.cs'` (exit 0 or 2 continues)
4. `tools/Dsr.Qgs gate --mode strict --no-persist --json` on a temp copy of `.qgs/`

Every `dotnet test` above also runs with `--blame-hang --blame-hang-timeout 10m
--blame-hang-dump-type none` (`GATE5_HANG`). VSTest kills a single test that runs for more than
10 minutes and reports it by name in the step log, so the step fails instead of hanging.

**Step timeouts.** Each step has a wall-clock limit (`GATE5_TIMEOUTS` in `ctx.py`): restore 20 min,
build 30 min, solution tests 75 min, each out-of-solution test project 45 min, IEG 20 min, QGS 20 min,
and 5 min for the listing commands (`dotnet sln list`, `git ls-files`). Each step runs in its own
process group. A step over its limit is killed with its whole process tree (including `testhost`
processes), and Gate 5 returns `BLOCK`, because the result is unknown and cannot count as a pass.
`summary.md` names the step and the limit.

**Step logs.** The full output of each step is streamed, while it runs, to
`runs/<feature.id>/gate-5-run-<seq>/NN-<step>.log` (`NN` is the step's order, for example
`03-test.log`). `qgs-gate` prints each log path to stderr as the step starts, so the running step
can be followed with `tail -f`. `summary.md` links each step to its log and keeps the last 200 lines
of a failing step's output inline. The QGS log holds QGS's stderr; its `--json` stdout is `gate.json`.

It maps the result to a verdict, stores `summary.md` and `gate.json` under
`runs/<feature.id>/gate-5-run-<seq>/` next to the step logs, and records Gate 5 (`READY` → PASS,
anything else → HALT).

**Verdicts:**

| Verdict | Meaning | Comes from |
|---|---|---|
| `READY` | The gate was evaluated and passed | QGS exit 0 with `outcome = PASS`, or `outcome = WARN` in strict mode with only `newEnvironmentalFailures` non-empty |
| `NEEDS_REMEDIATION` | The gate was evaluated and the change fails it: a build, test or QGS failure | build or test exit ≠ 0; QGS exit 2; any other `WARN` |
| `BLOCK` | The gate could not be evaluated | a step exceeded its timeout (killed with its process tree); a command not found; `git ls-files` failed or listed nothing; IEG exit not in {0, 2} or no report; `.qgs/` missing; QGS exit 3 or any other unexpected code; QGS `--json` output not in the documented schema |

**Predicate:** `qgs-gate` prints `Gate 5: PASS` (exit 0). Exit 1 means the gate
halted (`NEEDS_REMEDIATION` or `BLOCK`), not a script error.

**If TRUE:** `ctx.py advance --to done`, then write the output files.

**If `NEEDS_REMEDIATION`:** HALT (already recorded); return `summary.md` and `gate.json`; the user may start the remediation loop.

**If `BLOCK`:** HALT (already recorded); return `summary.md` to the user. Fix the environment or tooling, not the change, then run `qgs-gate` again.

---

## Orchestrator Responsibilities

- Re-read this file before each stage transition.
- A gate result is valid only for the plan hash it was recorded against. `ctx.py` clears Gates 2–5 whenever a new Micro Plan is recorded, and Gates 1–5 whenever a new Macro Plan is recorded.
- Never short-circuit a later gate because an earlier one passed.
- Never skip recording a HALT.
