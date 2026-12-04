# Multi-Agent Pipeline (Governed, Autonomous)

This document is the **authoritative execution topology**. It binds the
agent definitions under `.claude/agents/` to the stage gates in
`stage-gates.md`, the schemas in `contracts.md` and the policy in `autonomy.json`.

The **orchestrator** is the main Claude session, entered through the skill
`.claude/skills/multi-agent-governed-execution/SKILL.md`. It dispatches agents,
passes them their inputs, evaluates gates, and records state with
`.claude/orchestration/scripts/ctx.py`. Agents never call each other,
never evaluate gates, and never read `context.json`.

Authority order: **Constitution (CLAUDE.md §A–D, §B.1) > Skills (CLAUDE.md §J, §K) > this pipeline > contracts.md > autonomy.json > context.json (non-authoritative)**.

Two modes, chosen by `autonomy.json` `mode` (contracts §14):

- **autonomous** (default in this repository): specialist review panels plan, review and refine in loops and decide every technical matter; the user is asked **only for business-logic decisions** (CLAUDE.md §B.1) and for the few constitutional or environmental stops below; steps run in parallel worktrees; the run ends with a pull request that the maintainer merges.
- **manual**: the v4 pipeline (literal `APPROVED MACRO PLAN`, sequential steps, no PR). The rest of this file describes autonomous mode; manual-mode differences are marked *(manual)*.

```text
FeatureSpec ─► feature-start (worktree + branch)
  Stage 1    pipeline-architect ─► macro-planner ─► record
  Stage 1.1  ┌► panel-start(macro) ─► rev-* in parallel ─► panel-record ─► panel-close ─┐
             └── macro-reviewer ◄─ [review-synthesizer] ◄─────────── REVISE ◄──────────┘
             PASS ─► macro-approver ─► approve-macro --panel           (Gate 1)
  Stage 2    micro-planner ─► record ─► Gates 2, 3 ─► micro panel loop (reviser: micro-planner)
  Stage 3    waves: step-start ×N ─► implementer ─► tester (each in its worktree) ─► step (scope check, merge)
             └► verify-build after each wave
  Stage 4    auditor ‖ code panel ─► Gate 4 ─► qgs-gate (Gate 5)      ── findings ─► Remediation Loop
  Stage 5    output files ─► pr-author ─► deliver (Gate 6: push + PR)
Business-logic decision anywhere ─► ledger BD-n ─► ask the user ─► decision-record ─► resume.
Technical deadlock ─► arbitration (review-synthesizer) ─► binding ruling ─► resume.
```

---

## Every turn starts the same way

1. Run `python3 .claude/orchestration/scripts/ctx.py status` (in the feature worktree).
2. No context and the user gave a FeatureSpec:
   - autonomous: from the main checkout run `ctx.py feature-start --issue <n>` (a `Pipeline feature` issue, contracts §1) or `ctx.py feature-start --spec <file>`, then work **inside the printed worktree** (all later `ctx.py` calls use the worktree's copy: `python3 <worktree>/.claude/orchestration/scripts/ctx.py`). For several features in parallel, start one Claude Code session per feature worktree (`cd <worktree> && claude`), for example one Orca workspace each.
   - autonomous, worktree already created (e.g. by Orca, linked to the issue): inside it, `ctx.py init --issue <n>` (or `--spec <file>`); `init` adopts the worktree's branch and records its merge-base with the base branch as the run's base commit.
   - *(manual)* `ctx.py init --spec <file>`.
   - `FeatureSpecDrift` (exit 3): stop and ask the user whether to start over (`--reset`).
3. Run `ctx.py validate`; on any `PROBLEM`, report it and do not advance.
4. Follow the `next` line, and **keep going in the same turn** through every stage that needs no user input, until the run is `done` or something escalates.

**What goes to the user, and what does not.**

- **Business-logic decisions** (CLAUDE.md §B.1, contracts §15) are the only *design* questions the user answers. They reach the ledger from a reviewer's `business:` escalation, an arbitration `BUSINESS` ruling, `macro-approver`'s `## Business Decisions`, or an implementer/micro-planner `HALT: business decision` (record those with `ctx.py decision-add --file <output> --source <agent>`). `ctx.py` then exits 4 and blocks every forward command. Ask **all pending questions at once** (`ctx.py decisions` lists them), each with its options and recommendation — use the AskUserQuestion tool when available, recommended option first. Record each answer verbatim with `ctx.py decision-record --id BD-n --answer "<the user's words>"`; when none is pending, escalated panels reopen by themselves and the run continues in the same turn. If an answer changes an already approved plan, feed it to the reviser (`macro-reviewer`, or `micro-planner` remediation) as feedback.
- **Technical deadlocks are never the user's job.** `panel-close` returns `ARBITRATE`: dispatch `review-synthesizer` in arbitration mode with the round's report paths and the `blocking` list, save its `## Rulings`, and record them with `ctx.py panel-arbitrate`. The ruling is binding (contracts §12).
- **Stops that remain** (show the reason and report paths, then wait): a `constitutional:` escalation or L4; a finding still open after arbitration's extra round; the remediation-loop limit or an auditor `REJECT` beyond `rejectPolicy` (safety brakes against endless loops); a `DEGRADED` tier, a repeated scope or contract violation; Gate 5 `BLOCK` or a `deliver` failure (environment); a destructive action the pipeline does not define. The user may answer with feedback (`ctx.py panel-reset --phase <p> --reason "<decision>"`), `APPROVED MACRO PLAN`, or a stop.

**Dispatching agents.** Use the Agent tool, `subagent_type` = the agent's `name`. Pass every input listed under the agent's **Inputs**, state which gates have passed, and pass recorded artifacts **by path** (contracts §10.1), never pasted. Independent agents of the same step (all reviewers of a panel round; the auditor and the code panel; implementers of different steps of one wave) are dispatched **in one message**, so they run in parallel. Save every agent output that `ctx.py` consumes to a temp file first.

**Contract violations.** Validate every agent output against its contract. On a mismatch (or a `ctx.py` `ContractViolation`), re-dispatch the agent once with the violation message (contracts §9). A second violation escalates. Never repair an agent's output yourself.

---

## Review panels (shared by Stages 1.1, 2 and 4)

A panel round for phase `P` (`macro`, `micro`, `code`):

1. `ctx.py panel-start --phase P` — prints the round, the **subject** (plan hash or commit), the selected reviewers and their previous reports. Selection is deterministic from `autonomy.json` triggers (contracts §14).
2. Dispatch every listed reviewer **in parallel**. Each prompt contains: the phase, the subject verbatim, the FeatureSpec path, the artifact paths to review (plan file; for `code`, the worktree root and the base commit for `git diff <base>...HEAD`), the Micro Plan lineage for `code`, and the reviewer's own previous report path when listed.
3. `ctx.py panel-record --phase P --report <f1> --report <f2> …` — validates each report (contracts §11): subject, id prefixes, verdict consistency, every earlier OPEN finding re-reported.
4. `ctx.py panel-close --phase P` → JSON with `outcome`:
   - `PASS` — no OPEN BLOCKER/MAJOR. Continue the stage.
   - `REVISE` — if `synthesisRequired`, dispatch `review-synthesizer` with the round's report paths and the `blocking` list, and record its output with `ctx.py panel-synthesis` (a conflict it marks `UNRESOLVED` escalates). Then dispatch the phase's **reviser** with the synthesis path (or, with a single revising reviewer, its report path) as feedback, record the revised artifact, and start the next round. Revisers: `macro-reviewer` (macro), `micro-planner` in revise mode (micro), the Remediation Loop (code).
   - `ARBITRATE` — a blocking finding survived two revisions or the round limit was reached: arbitration (above), then continue with the outcome `panel-arbitrate` prints (`PASS`, `REVISE` with one extra round, or business decisions).
   - `ESCALATE` (exit 4) — `business:` escalations became ledger entries: ask the user, record the answers, the panel reopens. `constitutional:` or a deadlock after arbitration: stop.
   Every reviewer, reviser and approver prompt includes `DECISIONS` (the ledger path from `panel-start`).

Later rounds re-run only the reviewers that did not approve, the `always` reviewers and newly triggered ones (`panel.rerunApproved: false`). Advisory findings (MINOR/INFO) never block; they go to the PR.

---

## Stage 1 — Macro Planning

1. `pipeline-architect` — input: FeatureSpec path.
2. `macro-planner` — input: FeatureSpec path + architect output.
3. Validate against contracts §2, save, `ctx.py record-plan --kind macro --file <file>`.

Autonomous: continue directly with Stage 1.1. *(manual)* Show the plan and **HALT** at Gate 1.

## Stage 1.1 — Macro Review Loop

1. Panel rounds for `macro` (above). Reviser: `macro-reviewer`, input: the recorded plan path + the feedback (synthesis or report), verbatim. Record each revision with `record-plan --kind macro`.
2. On panel `PASS`: `macro-approver` — input: FeatureSpec path, plan path, version and hash (`ctx.py status`), the macro panel's final report paths, and its own earlier reports of this run. It is the constitutional check (change level, cardinal rules, scope), independent of the panel.
   - `APPROVE` → save the report → `ctx.py approve-macro --panel --report <report> --spec <FeatureSpec>` (Gate 1). `ctx.py` applies `autonomy.json` levels: `auto` passes, `draftPr` passes and marks the PR as needing the maintainer's ack, anything else escalates.
   - `REVISE` → its Required Revisions go to `macro-reviewer` as feedback; record; then a new panel round (the approver's revisions are re-checked by the panel).
   - `ESCALATE` → only for a constitutional problem: stop. Open business decisions in its `## Business Decisions` are recorded by `approve-macro --panel` itself (exit 4: ask the user, record, re-run `macro-approver`).

*(manual)* Gate 1 needs the user's literal `APPROVED MACRO PLAN`; feedback goes to `macro-reviewer`; `DELEGATE GATE 1` keeps working as described in `stage-gates.md`. In autonomous mode the user may still type `APPROVED MACRO PLAN` to approve the current plan directly (`ctx.py approve-macro`).

## Stage 2 — Micro Planning and Review

Precondition: Gate 1 PASS bound to the current Macro Plan.

1. `micro-planner` — input: approved Macro Plan path + FeatureSpec path + "Gate 1 passed". It plans `## Execution Steps` with `depends_on` so that independent work lands in parallel waves (contracts §3).
2. `record-plan --kind micro`; evaluate Gates 2 and 3 and record both with `ctx.py gate`.
3. Panel rounds for `micro`. Reviser: `micro-planner` in **revise mode** (input: current plan path + feedback path); then record, Gates 2 and 3 again, next round.
4. On `PASS`: `ctx.py advance --to implementation` (refused without P-micro PASS on this plan).

## Stage 3 — Implementation (parallel worktrees)

Preconditions: Gates 2, 3 and P-micro PASS on the current Micro Plan.

Loop until every step is merged:

1. `ctx.py waves` → `ready` steps (all dependencies merged).
2. For each ready step, up to `maxConcurrentSteps`: `ctx.py step-start --n X` → prints the step's **worktree** path and file list. A step with dependencies needs a green `verify-build` on the current HEAD first.
3. For each started step, in parallel across steps: `implementer` with the Micro Plan path, the step number, the worktree path and "Gates 2, 3 and the micro panel passed"; then `tester` in the same worktree with the implementer's summary. Save each implementer summary with `ctx.py save-artifact --name implementer-step-X` and each tester output with `--name tester-step-X`.
4. Per step, after both agents finished, apply the halt rules below; if none applies: `ctx.py step --n X` (scope check → commit → merge into the feature branch → worktree removed).
5. When the wave's steps are merged: `ctx.py verify-build` (add `--project <path>` for out-of-solution test projects the wave touched). `BUILD: FAILED` after a merge means two steps were not independent: treat it as a Stage 3 halt that needs re-planning.

Halt rules (checked per step after both agents have finished it):

- `implementer` returns `HALT` or `ERROR`.
- `implementer` returns `BUILD: FAILED`, unless every build error is in a file that the same step assigns to the `tester`; then run the `tester` and re-run the CI-form build in the step worktree (`dotnet restore src/Dsr.Architecture.sln`, then `dotnet build src/Dsr.Architecture.sln -c Release --no-restore -p:TreatWarningsAsErrors=true`, plus each out-of-solution test project the step touches, by path). Still failing → halt.
- `tester` returns `TESTS: FAILED` or any `DEGRADED` tier. A failing check is not a halt only when `## Expected Interim Failures` lists it with `step <= X < resolved_by_step`, where X is the current step. The `tester` reports such a check under `Interim failures (listed)` and the orchestrator, never the `tester`, applies this window. A listed check that still fails at or after its `resolved_by_step` halts.
- `ctx.py step` reports a **SCOPE VIOLATION**: re-dispatch the agent that wrote the stray file once, telling it to revert it (the worktree is kept); a second violation halts.
- Any agent output violates its contract (contracts §9).

A halt in autonomous mode is not the end: if the cause is inside the plan (a wrong file list, two steps that were not independent, a missing file), `ctx.py step-abandon` any open step and take the **Remediation Loop** (re-plan). An implementer `HALT: business decision` goes to the ledger (`decision-add`), the user answers, and the answer feeds the remediation plan. A `DEGRADED` tier or a repeated scope violation stops the run.

When every step is merged and `verify-build` is green on HEAD: `ctx.py advance --to governance`.

*(manual)* Steps run in place, in order; `ctx.py step --n X` after each.

## Stage 4 — Governance

Dispatch **in one message** (both are read-only):

- `auditor` — input: worktree path, base commit (`git.startCommit` from `ctx.py status`), the approved Macro Plan path, the Micro Plan lineage paths, the tester outputs (IEG Tier Mapping), and its previous report on re-invocation.
- the **code panel**: `ctx.py panel-start --phase code` first, then its reviewers (same inputs, plus the subject commit).

Then:

1. `panel-record` / `panel-close` for `code`.
2. Gate 4:
   - auditor `APPROVE` (or `CONDITIONAL_APPROVE` with every action `DONE`) **and** P-code `PASS` → save the report → `ctx.py gate --n 4 --result PASS --report <auditor-report.md>`.
   - otherwise → `ctx.py gate --n 4 --result HALT --report <auditor-report.md> --reason "<why>"` and take the **Remediation Loop** with the auditor's Required Actions (`AUD-<n>`) and the code panel's open findings (or the synthesis) as input. An auditor `REJECT` follows `rejectPolicy` (enforced by `ctx.py advance --to micro`).
3. After Gate 4 PASS: `ctx.py qgs-gate` (Gate 5). `READY` → `ctx.py advance --to delivery`. `NEEDS_REMEDIATION` → Remediation Loop with the `summary.md` failures as `G5-<n>`. `BLOCK` → HALT (environment problem, not a code problem).

*(manual)* Auditor only; Gate 5 PASS → `advance --to done`.

## Stage 5 — Delivery

1. Write the output files (`ctx.py render-log`, then the other three; contracts §10.6).
2. `pr-author` — input: FeatureSpec path, Macro Plan path, Micro Plan lineage paths, saved implementer/tester artifact paths, the Gate 1 approver report path, the auditor report path, the final panel report paths of each phase, Gate 5 `summary.md` path, and the maintainer-ack reasons from `ctx.py status`. Save its output.
3. `ctx.py deliver --body <pr.md>` (Gate 6): commits the output files, pushes the feature branch and opens the PR with `gh`. When the run needs the maintainer's ack, the PR carries the label set in `autonomy.json` `delivery.ackLabel`, and it is opened as a draft only if `delivery.draftWhenAckRequired` is `true`. It never merges.
4. Report the PR URL to the user. The feature worktree can be removed after merge with `git worktree remove <path>`.

## After the PR: feedback loop

When the run came from a GitHub issue, `deliver` adds `Closes #<issue>` to the PR body and notes the PR on the issue. Day-to-day usage with Orca and GitHub Issues: `MANUAL.md` (in this folder).

While the run's PR is open, the run can be reopened instead of starting over:

- **Failing checks or review comments:** `ctx.py reopen --from-pr`. It collects the checks that fail now (`CI-<n>`) and the reviews and comments written since the last delivery by `github.trustedAuthors` (`PR-<n>`), saves them as a PR feedback artifact, counts a remediation loop and returns to `micro`. Then: `micro-planner` in remediation mode with that artifact → Gates 2, 3 → micro panel → Stage 3 → Stage 4 → Stage 5. `deliver` updates the **same** PR (body, labels) and notes it on the issue. Comments by anyone else are counted and ignored. A comment that asks to change business behavior is the maintainer's decision already: apply it; if it changes scope or modules, take the Macro Plan path of the Remediation Loop.
- **Base branch moved or the PR has conflicts:** `ctx.py reopen --sync-base` merges the base branch into the feature branch. A clean merge returns to `governance` (auditor, code panel and Gate 5 re-verify the merged result, then `deliver`). A conflicting merge is aborted and left to the maintainer. Both flags together merge first, then remediate.

A merged or closed PR cannot be reopened; new work needs a new FeatureSpec.

---

## Remediation Loop

Used after a Gate 4 HALT, a Gate 5 `NEEDS_REMEDIATION`, a Stage 3 halt that needs re-planning, or when the user asks for fixes. Bounded by `remediationLoops` (`ctx.py` escalates past it).

- **Fix fits the approved Macro Plan** (same scope, same modules, no new public surface): `ctx.py advance --to micro --reason "<why>"`, run `micro-planner` in **remediation mode** with the findings, record the delta plan (with `## Remediation Of`, contracts §3), Gates 2 → 3 → micro panel (fresh round budget) → Stage 3 (only the delta's steps) → Stage 4 (the auditor and the code panel re-check every open item).
- **Fix changes scope, modules or public surface:** treat it as Macro Plan feedback: `macro-reviewer` with the findings, `record-plan --kind macro` (this revokes Gate 1), then Stage 1.1 again.
- **Gate 5 `BLOCK`, a constitutional escalation, or a `REJECT` under `rejectPolicy`:** HALT; the user decides. Business decisions are asked and the loop continues (above).

New work that is not a fix needs a new FeatureSpec.

---

## Efficiency rules

- Parallelise everything independent: panel reviewers, auditor ‖ code panel, steps of one wave.
- Pass paths, not content; keep reports compact (contracts §11 caps findings at 12).
- Re-run only reviewers that did not approve (`rerunApproved: false`); the constitutional checks (`macro-approver`, `auditor`) and the deterministic gates catch regressions in what they approved.
- After any context compaction, `ctx.py status` is the source of where you are; never reconstruct state from memory.

---

## Output Files (pipeline end only)

Written by the orchestrator in Stage 5 (autonomous) or after `advance --to done` (manual), from the sources in `contracts.md §10.6`. Each file gets one section per run between `<!-- run:<executionId> -->` and `<!-- /run:<executionId> -->` markers, appended after the existing content; files are never overwritten, and a re-run replaces only its own section:

- `docs/Claude/MultiAgent-ExecutionLog.md` — `ctx.py render-log`
- `docs/Claude/MultiAgent-Diffs.md`
- `docs/Claude/MultiAgent-GeneratedFiles.md`
- `docs/Claude/MultiAgent-SafetySummary.md`

No agent writes these files.

---

## Non-Bypass Invariants

- Stage skipping is forbidden; `ctx.py` rejects illegal transitions.
- Implicit approval is forbidden: Gate 1 passes only through the user's literal phrase or, in autonomous mode, through a converged panel plus `macro-approver` within `autonomy.json` levels, checked by `ctx.py`.
- Code generation before Gate 1 is forbidden.
- Code generation before a Micro Plan that passed Gates 2 and 3 (and, autonomous, its panel) is forbidden.
- No step merges with a file outside its plan row (`ctx.py step` scope check).
- Nothing merges into the base branch: the pipeline ends with a PR; the maintainer merges.
- The orchestrator MUST re-read `stage-gates.md` before each transition.
- `context.json` is edited only through `ctx.py`, and never influences a decision.
