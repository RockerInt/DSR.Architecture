# Agent I/O Contracts

This file is the authoritative schema reference for the multi-agent
pipeline. Every agent in `.claude/agents/` MUST emit outputs matching
the schemas below. The orchestrator MUST validate outputs against these
schemas before advancing stages.

Authority order is defined once, in `pipeline.md`.

Agents read only the section that concerns them (each agent file says
which). Sections are short on purpose.

---

## 1. FeatureSpec (input to pipeline)

Format: JSON object.

| Field | Type | Required |
|-------|------|----------|
| `id` | string — stable identifier | yes |
| `title` | string | yes |
| `summary` | string | yes |
| `acceptance_criteria` | array of string | yes |
| `out_of_scope` | array of string | no |
| `constraints.public_surface_delta` | `"none"` \| `"additive"` \| `"breaking"` | yes |
| `constraints.providers` | array of `"ef"` \| `"mongo"` \| `"dapper"` | no |
| `constraints.performance` | string or `null` | no |
| `references` | array of string | no |
| `issue` | integer — the GitHub issue the FeatureSpec came from (set by `ctx.py` for `--issue`) | no |
| `review_panel.include` / `review_panel.exclude` | array of reviewer names (§14) | no — forces a reviewer in or out of every panel; `always` reviewers cannot be excluded |

Example:

```json
{
  "id": "FS-0042",
  "title": "NATS EDA Provider",
  "summary": "Add a NATS transport with Kafka parity.",
  "acceptance_criteria": ["publish/consume round-trip", "DLQ on terminal failure"],
  "out_of_scope": ["Kafka provider changes"],
  "constraints": {
    "public_surface_delta": "additive",
    "providers": ["ef"],
    "performance": null
  },
  "references": []
}
```

Duplicate keys are invalid. `ctx.py init` rejects a FeatureSpec that misses a required field.

**From a GitHub issue.** `ctx.py feature-start --issue <n>` (or `init --issue <n>`) builds the FeatureSpec from an issue opened with the `Pipeline feature` form (`.github/ISSUE_TEMPLATE/pipeline-feature.yml`): each form section maps to one field (`FeatureSpec id` → `id`, issue title without its `[FS]:` prefix → `title`, one acceptance criterion / out-of-scope item / reference per line, checked providers, the dropdown → `constraints.public_surface_delta`); the issue URL is appended to `references` and `issue` is set. A hand-written issue may instead hold the whole FeatureSpec in a fenced json block. Only open issues whose author is in `autonomy.json` `github.trustedAuthors` are accepted: an issue is external text and never starts an autonomous run on its own.

---

## 2. MacroPlan (Stage 1 / 1.1 output)

Format: Markdown. Must contain these top-level sections verbatim, in this order:

1. `# Macro Plan`
2. `## 1. Feature Decomposition`
3. `## 2. Modules Involved`
4. `## 3. Data Flow`
5. `## 4. Risks`
   1. `### 4.1 Architecture Risks`
   2. `### 4.2 Testing Risks`
   3. `### 4.3 Governance Risks`
6. `## 5. Strategic Options`
7. `## 6. Recommended Path`
8. `## Architecture` — the `pipeline-architect` output, embedded verbatim
9. `## Revision Log` — required from the first Stage 1.1 iteration on. In autonomous mode every entry names the finding IDs (§11) it addresses, e.g. `- R2 — SA-1, QA-1: …`, and a finding the reviser declines is listed as `declined: <id> — <reason>`.

Validation rules:

- NO file paths beyond project names under `src/`
- NO code
- NO test names
- NO IEG tier text

---

## 3. MicroPlan (Stage 2 output)

Format: Markdown. Must contain:

- `# Micro Plan`
- A `## Files` table with one row per file:

| Column             | Type                                     | Required |
|--------------------|------------------------------------------|----------|
| `file_path`        | repo-relative string                     | yes      |
| `responsibility`   | string (one sentence)                    | yes      |
| `change_type`      | `new` / `modify` / `delete`              | yes      |
| `test_file`        | repo-relative string (see rules below)   | yes      |
| `test_strategy`    | `Unit` / `Integration` / `Conformance` / `Fuzz` / `Property` + rationale | yes |
| `expected_ieg_tier`| `HIGH` / `MEDIUM` / `LOW` / `NONE` + justification | yes |
| `risk`             | string or `None`                         | yes      |
| `cardinal_touch`   | list of `C.1`–`C.5`, or `None`           | yes      |

Rules:

- `test_file` for a file with no direct test (e.g. a `.csproj`): the test file that exercises it.
- `test_file` for `change_type = delete`: the test file being deleted, or `none — confirmed no tests exist`.
- `expected_ieg_tier` `LOW` or `NONE`: the same row's `risk` cell MUST contain a bullet `justification: …`.
- Rows sorted by `file_path`.

- Optional `## Execution Steps` section, when the work must land in several steps:

| step | file_paths | depends_on |
|------|------------|------------|
| 1    | `src/<Project>/A.cs`, `tests/<Project>.Tests/ATests.cs` | — |
| 2    | `src/<Project>/B.cs`, `tests/<Project>.Tests/BTests.cs` | — |
| 3    | `src/<Project>/C.cs`, `tests/<Project>.Tests/CTests.cs` | 1, 2 |

  If present, every `file_path` and every `test_file` (except `none — …`) appears in exactly one step, and steps are numbered 1, 2, 3… without gaps.
  `depends_on` lists earlier steps whose code this step needs (`—` for none). Steps whose dependencies are done form a **wave** and run in parallel, each in its own git worktree (`pipeline.md` Stage 3). Without the column, each step depends on the previous one (sequential). Two steps may share a wave only if neither needs the other's code to build or to pass its tests.

- Optional `## Expected Interim Failures` section, for a tester check that cannot pass in an early step because it depends on a later step:

| step | check | resolved_by_step |
|------|-------|------------------|
| 2    | `<test name, script check label or command>` | 3 |

  Columns:
  - `step`: the Execution Step in which the check is allowed to fail.
  - `check`: the exact check (a test name, a script check label or a command).
  - `resolved_by_step`: the step after which the check must pass.

  Rules:
  - The section is allowed only when `## Execution Steps` is present. Without it, the section must be absent.
  - `step` and `resolved_by_step` of every row name existing steps, and `resolved_by_step > step`.
  - One row per check and step.
  - A row never masks a failure in the files of its own step: the check must fail only because of a later step.
  - At step X the orchestrator halts on any failing tester check unless a row lists it with `step <= X < resolved_by_step` (`pipeline.md` Stage 3).
  - `resolved_by_step` must depend on `step`, directly or transitively, through `depends_on`.

- Optional `## Remediation Of` section, only in a remediation plan (`pipeline.md` Remediation Loop):

```
## Remediation Of
- base: micro-plan-v<N>
- findings: SEC-2, QA-4, AUD-1, G5-1
```

  A remediation plan is a **delta**: its `## Files` table holds only the files to change now. Every finding ID listed maps to at least one row (named in the row's `risk` cell as `fixes: <ids>`). Auditor Required Actions use the IDs `AUD-<n>` in their order in the report; Gate 5 failures use `G5-<n>`; after `ctx.py reopen --from-pr`, failing PR checks are `CI-<n>` and review feedback is `PR-<n>` (the saved `pr-feedback` artifact).

- `## Stage Gate Pre-Check` summarizing Gate 2 and Gate 3.

---

## 4. Implementer Output (Stage 3)

- File edits only, scoped to `MicroPlan.Files[*].file_path` (and to the current step's files when the plan has steps).
- A final message containing `## Implementer Summary` (one block per file) and `BUILD: OK | FAILED`.
- The implementer does NOT write `docs/Claude/MultiAgent-Diffs.md`. The orchestrator collects the summaries and writes that file at pipeline end (§10.6).

---

## 5. Tester Output (Stage 3)

- File edits scoped to `MicroPlan.Files[*].test_file` (and to the current step when the plan has steps).
- A `## IEG Tier Mapping` table:

| test_file | expected_tier | actual_tier | rationale |
|-----------|---------------|-------------|-----------|

  `actual_tier` is `DEGRADED` when it is lower than `expected_tier`.
- When the Micro Plan's `## Expected Interim Failures` lists a failing check for the current step: a list `Interim failures (listed)` with each check and its `resolved_by_step`. A listed check that passes is reported as passing.
- A final line `TESTS: PASSED` or `TESTS: FAILED` + failing test names. Any failure not listed for the current step makes the line `TESTS: FAILED`.

---

## 6. Auditor Report (Stage 4)

```
## Skill Decisions
| skill_name | decision | rule_cited |

## Conflicts
- <skill A> vs <skill B> — winner: <rule> (priority order: <n>)

## Tier Mapping
- T0: [...]
- T1: [...]
- T2: [...]

## Final Decision
APPROVE | REJECT | CONDITIONAL_APPROVE

## Required Actions
- <action> — status: OPEN | DONE     (or "None" if APPROVE)
```

The auditor checks touched files against the union of the Micro Plan lineage it is given (the base plan and every remediation delta since Gate 1).

---

## 7. QGS Result (Stage 4)

The QGS result is the tool's own `gate.json`, recorded by `ctx.py qgs-gate`. No agent writes or summarises it.

`qgs-gate` stores two files under `runs/<feature.id>/gate-5-run-<seq>/`:

- `gate.json`: stdout of `tools/Dsr.Qgs gate --mode strict --no-persist --json`, verbatim. All paths are repo-relative:
  ```
  { outcome: PASS|WARN|FAIL, mode: strict|non-strict, reasons: [string],
    counts: {high, medium, low, none, failures: int},
    regressions: { newNone: [string], downgrades: [{source, from, to}],
                   newGenuineFailures: [{source, kind, detail}],
                   newEnvironmentalFailures: [{source, kind, detail}] } }
  ```
  It is absent when the run stopped before the QGS step.
- `summary.md`: the verdict (`READY | NEEDS_REMEDIATION | BLOCK`), the reason, each command with its exit code, and the last 200 lines of output of any failed step. Its hash is recorded as Gate 5's `reportHash`.

QGS exit codes: `0` = PASS or WARN, `2` = evaluated FAIL, `3` = configuration error (nothing on stdout). The mapping to verdicts is in `stage-gates.md` Gate 5.

---

## 8. Gate Conditions (cross-reference)

All gates are evaluated by the **orchestrator**, using the source named in "Input". No agent evaluates a gate. Full predicates are in `stage-gates.md`.

| Gate | Input                 | Predicate (summary)                                         |
|------|-----------------------|-------------------------------------------------------------|
| 1    | user message          | Turn contains literal `APPROVED MACRO PLAN`, bound to the current macro plan hash |
| 1 (autonomous) | panel + `macro-approver` | P-macro PASS on the plan hash; approver `APPROVE`; change level in `levels.auto` or `levels.draftPr` (§14); no AT_RISK/VIOLATION; `public_surface_delta` not `halt` (`ctx.py approve-macro --panel`) |
| 1 (delegated) | `macro-approver` | User wrote literal `DELEGATE GATE 1` (`ctx.py delegate-gate1`); report `## Verdict` `APPROVE`, `## Change Level` L0–L1, no AT_RISK/VIOLATION, `public_surface_delta: none`, within the iteration limit (`ctx.py approve-macro --delegated`) |
| 2    | `micro-planner`       | MicroPlan schema complete (§3)                              |
| 3    | `micro-planner`       | No unjustified `LOW`/`NONE` IEG tiers                       |
| 4    | `auditor` + code panel | `APPROVE`, or `CONDITIONAL_APPROVE` with every action `DONE`; in autonomous mode also P-code PASS on HEAD |
| 5    | `ctx.py qgs-gate`     | `READY` (build, tests, IEG, QGS strict; §7)                 |
| 6    | `ctx.py deliver`      | Gates 4 and 5 PASS, no change after Gate 5 outside `docs/Claude/`, branch pushed, PR opened (autonomous mode) |
| P-macro / P-micro / P-code | review panel (§11) | `ctx.py panel-close` outcome `PASS` on the current subject (autonomous mode; required by Gate 1, by `advance --to implementation` and by Gate 4) |

---

## 9. Validation Errors

If any agent output fails its schema:

- Halt the pipeline.
- Return a `ContractViolation` message naming the agent, the expected schema section, and the observed deviation.
- Do NOT attempt auto-repair. Re-dispatching the same agent with the violation message is allowed once.

---

## 10. Execution Context

### 10.1 Purpose and non-authority

`.claude/orchestration/context.json` records where a feature is in the pipeline so that work can resume across turns, sessions, `/clear` and context compaction.

- It is **non-authoritative**: no agent, skill, gate predicate, IEG tier or QGS score may read it. Removing it must not change any decision.
- Only the orchestrator touches it, and only through `.claude/orchestration/scripts/ctx.py`. Never edit it by hand.
- **Artifacts are not state.** Agents may read a file under `runs/<feature.id>/` (a recorded plan, a review report, a synthesis, a saved artifact) only when the orchestrator names its exact path in the prompt. They never read `context.json`, `archive/`, other features' runs, or files they were not given. Passing paths instead of pasting content keeps the orchestrator's context small during long autonomous runs.
- In autonomous mode each feature runs in its own git worktree (`ctx.py feature-start`), so each worktree has its own `context.json` and `runs/`. Keep `context.json`, `runs/` and `archive/` out of git (`.gitignore`); `ctx.py` never commits them.
- The previous Execution Artifact System (v2 – v3.3.4) is retired; its text is kept, non-authoritative, in `retired/contracts-execution-artifacts-v2-v3.3.4.md`. `archive/` holds only context snapshots written by `ctx.py init --reset`.

### 10.2 Schema (`execution-context/v5`)

```json
{
  "schema": "execution-context/v5",
  "executionId": "exec-<uuid4>",
  "feature": { "id": "feat-<first12 sha256(FeatureSpec.id)>", "specId": "string", "name": "string", "specHash": "sha256" },
  "stage": "macro | macro_refinement | micro | implementation | governance | delivery | done",
  "macroPlan": { "version": 0, "hash": "sha256|null", "path": "string|null",
                 "approved": false, "approvedHash": "sha256|null", "approvedAt": "ISO-8601|null" },
  "microPlan": { "version": 0, "hash": "sha256|null", "path": "string|null", "parentMacroHash": "sha256|null",
                 "lineage": [ { "version": 1, "hash": "sha256", "path": "string", "remediation": false } ] },
  "progress": { "lastCompletedStep": 0, "completedSteps": [1, 2],
                "startedSteps": { "3": { "worktree": "abs path", "branch": "string", "base": "commit" } } },
  "panels": { "macro|micro|code": { "round": 2, "base": 0, "subject": "plan hash | commit", "reviewers": ["..."],
              "outcome": "OPEN_ROUND|PASS|REVISE|ESCALATE", "reports": {}, "latest": {}, "history": [], "synthesis": "path|null" } },
  "remediation": { "count": 0 },
  "build": { "commit": "sha", "result": "OK|FAILED" },
  "delivery": { "requiresAck": false, "ackReasons": [], "branch": "string", "prUrl": "string", "deliveredAt": "ISO-8601" },
  "decisions": [ { "id": "BD-1", "status": "PENDING|DECIDED", "question": "string", "source": "string",
                   "options": "string|null", "recommended": "string|null", "answer": "the maintainer's words" } ],
  "git": { "featureBranch": "string", "baseBranch": "string", "startCommit": "sha", "worktree": "abs path", "adopted": "bool" },
  "github": { "issue": 123, "url": "string", "author": "login" },
  "gates": { "<n>": { "result": "PASS|HALT", "planHash": "sha256|null", "sequence": 0, "reason": "string",
                      "commit": "sha (Gates 4-6)", "reportPath": "string", "reportHash": "sha256" } },
  "history": [ { "sequence": 1, "ts": "ISO-8601 UTC", "stage": "string", "event": "string", "...": "event fields" } ],
  "lastUpdated": "ISO-8601 UTC"
}
```

A v4 context is migrated in place on first load (`context_migrated` event).

Invariants (all enforced by `ctx.py`):

- `history` is append-only; `sequence` is 1, 2, 3… with no gaps. `ts` is informational only.
- `approved == true` only while `approvedHash == macroPlan.hash`. Recording a different macro plan revokes the approval and drops the micro and code panels.
- `microPlan.parentMacroHash == macroPlan.hash` before entering `implementation`.
- A plan whose canonical text is unchanged does not bump its version.
- Gates 2–6 can only be recorded, and only count as PASS, against a non-null Micro Plan hash.
- A panel outcome counts only for the subject it reviewed: the Macro Plan hash, the Micro Plan hash, or the feature branch HEAD (code panel, clean tree).
- Steps: `step-start --n X` requires every `depends_on` step completed and, when X has dependencies, a green `verify-build` on the current HEAD. `step --n X` refuses any changed file outside step X (**scope check**), commits the step, merges it into the feature branch (`--no-ff`) and removes its worktree. `advance --to governance` requires every step completed, no open worktree and (autonomous) a green `verify-build` on HEAD.
- A Gate 4 PASS requires `--report <file>`: `ctx.py` reads the verdict from it (`## Final Decision` is `APPROVE`, or `CONDITIONAL_APPROVE` with no `status: OPEN` action) and refuses otherwise. In autonomous mode it also requires P-code PASS on the same HEAD.
- Gate 5 is recorded only by `qgs-gate` (§7), on a clean tree at the Gate 4 commit. Gate 6 is recorded only by `deliver`.
- `advance --to micro` from `implementation` or `governance` counts one remediation loop; past `remediationLoops` it escalates (exit 4).
- While any business decision is `PENDING`, `ctx.py` refuses `panel-start`, Gate 1, `advance`, `step-start`, a Gate 4 PASS and `deliver` (exit 4).

### 10.3 Hashing and storage

- Plan hash = `sha256` of the canonical text: UTF-8 without BOM, NFC, LF line endings, no trailing whitespace, exactly one trailing LF.
- FeatureSpec hash = `sha256` of compact JSON with sorted keys, NFC strings, no NaN/Infinity. `init` stores the FeatureSpec at `runs/<feature.id>/feature-spec.json`.
- Stored under `.claude/orchestration/runs/<feature.id>/`: every plan version (`{macro|micro}-plan-v<N>.md`), every panel report (`panel-<phase>-r<round>-<reviewer>.md`) and synthesis, every Gate 1 approver report, Gate 4 PASS report, Gate 5 run (`gate-5-run-<seq>/`), `verify-build` logs (`build-<seq>/`), saved artifacts (`artifacts/<seq>-<name>.md`) and the PR body. `ctx.py validate` detects later edits to plans, gate reports and panel reports.
- `context.json` is written atomically: temp file in the same folder → flush → fsync → rename → fsync of the folder (skipped on Windows).

### 10.4 Stage transitions

```text
macro            → macro_refinement            (first Macro Plan recorded)
macro_refinement → micro                       (Gate 1 PASS)
micro            → implementation              (Gates 2 and 3 PASS; autonomous: P-micro PASS)
implementation   → governance                  (all steps merged; autonomous: green verify-build on HEAD)
governance       → delivery                    (autonomous: Gates 4 and 5 PASS)
governance       → done                        (manual: Gates 4 and 5 PASS)
delivery         → done                        (Gate 6 PASS, recorded by `deliver`)
implementation   → micro                       (re-plan after a Stage 3 halt; counts a remediation loop)
governance       → micro                       (remediation; counts a remediation loop)
micro | implementation | governance → macro_refinement   (Macro Plan changed; approval revoked)
done             → micro                       (`reopen --from-pr`: PR feedback; counts a remediation loop)
done             → governance                  (`reopen --sync-base` without feedback: re-verify after merging the base branch)
```

`reopen` works only while the run's PR is open, on the run's branch with a clean tree; a merged or closed PR means new work needs a new FeatureSpec. A conflicting merge of the base branch is aborted and left to the maintainer.

Any other transition is rejected. A different FeatureSpec (`specHash` mismatch) is a `FeatureSpecDrift`: `ctx.py init` refuses until it is re-run with `--reset`, which archives the old context to `archive/` and starts again at `macro`.

### 10.5 Resume

At the start of every turn, and after any context compaction, the orchestrator runs `ctx.py status` and follows its `next` line (it differs between manual and autonomous mode). Open panel rounds, open step worktrees and the last build are all in the state, so a run resumes exactly where it stopped.

If `context.json` is missing, unreadable or fails `ctx.py validate`, report the problems to the user and do not advance. Governance (Gates 1–6) is never relaxed because of context problems.

### 10.6 Output files (pipeline end only)

Written by the orchestrator in stage `delivery` (autonomous) or after `advance --to done` (manual), **appended per run, never overwritten**, and committed by `ctx.py deliver` as part of the PR.
Each run's content sits between `<!-- run:<executionId> -->` and `<!-- /run:<executionId> -->`;
a re-run of the same execution replaces only its own section, and everything outside the markers
(earlier runs, corrected historical records) is preserved byte for byte. `ctx.py render-log` does
this for the ExecutionLog; the orchestrator appends the other three files the same way.

| File | Source |
|------|--------|
| `docs/Claude/MultiAgent-ExecutionLog.md` | `ctx.py render-log` (history, including every gate as `Gate N: PASS|HALT — <reason>`) |
| `docs/Claude/MultiAgent-Diffs.md` | the saved `implementer-step-*` artifacts, in step order |
| `docs/Claude/MultiAgent-GeneratedFiles.md` | `new` rows of the Micro Plan lineage plus new test files |
| `docs/Claude/MultiAgent-SafetySummary.md` | Auditor Final Decision + Tier Mapping, panel outcomes and advisory findings, Gate 5 verdict and `gate.json` outcome/counts, maintainer-ack reasons |

---

## 11. Review Report (review panels, all phases)

Every `rev-*` agent returns exactly these sections, in this order, nothing before or after:

```
## Reviewer
<agent name, e.g. rev-security>

## Phase
macro | micro | code

## Subject
<the subject given in the prompt, verbatim: plan hash or commit>

## Verdict
APPROVE | REVISE | ESCALATE

## Findings
| id | severity | status | where | finding | required_change | rule |
|----|----------|--------|-------|---------|-----------------|------|
| SEC-1 | MAJOR | OPEN | §3 Data Flow | <what is wrong, with evidence> | <verifiable change> | <CLAUDE.md §, skill, OWASP id…> |
(or `None`)

## Escalation
- business: <question> — options: A) … / B) … — recommended: <A|B> — impact: <who sees what>
- constitutional: <reason>
- None
```
(exactly one of the three lines)

Rules (`ctx.py panel-record` enforces the mechanical ones):

- `id` = the reviewer's prefix from `autonomy.json` + `-<n>`, numbered from 1 per feature and never reused.
- `severity`: `BLOCKER` (violates a cardinal rule, a Tier 0 invariant, an acceptance criterion, or is a security/data-loss defect), `MAJOR` (a real defect or risk that must be fixed before the next stage), `MINOR` (should be fixed; does not block), `INFO` (observation).
- `status`: `OPEN`, `RESOLVED` (the revision fixed it), `WITHDRAWN` (the reviewer was wrong). From round 2 on, every finding the reviewer had `OPEN` appears again with its new status.
- Verdict: `REVISE` iff at least one `OPEN` `BLOCKER`/`MAJOR`; `APPROVE` iff none; `ESCALATE` only with a `business:` (an unsettled business-logic decision, CLAUDE.md §B.1, §15) or `constitutional:` (L4 / unavoidable cardinal-rule violation) escalation. Technical disagreement is never an escalation.
- No `|` inside a cell or the escalation text (it breaks the table).
- Anti-churn: from round 2 on, a **new** `BLOCKER`/`MAJOR` is allowed only for a problem the revision introduced or for a missed defect with concrete evidence (`where` points at it). Style preferences are `MINOR` at most.
- At most 12 findings per report; one finding per distinct problem; no finding without a `where`.

## 12. Consolidated Review (`review-synthesizer`)

Required when a panel round ends `REVISE` with two or more reviewers holding open blocking findings (`panel-close` prints `synthesisRequired`). Sections, in order:

```
## Required Revisions
| # | finding_ids | change | owner_section |
|---|-------------|--------|---------------|
| 1 | SA-1, DA-2 | <one verifiable change that resolves all listed findings> | <plan section / file> |

## Conflicts
- <id A> vs <id B> — winner: <rule> (CLAUDE.md §D priority <n>) — <why>
  (or `None`)

## Advisory
- <MINOR/INFO id> — <one line>   (or `None`)
```

Every `OPEN` `BLOCKER`/`MAJOR` id appears in `## Required Revisions` or as the loser of a `## Conflicts` line (`ctx.py panel-synthesis` refuses a synthesis that drops one). No silent merges: a row may group several ids only when one change resolves all of them.

### Arbitration (technical deadlock)

When `panel-close` returns `ARBITRATE` (a blocking finding survived two revisions, or the round limit was reached, with `technicalDeadlock = arbiter`), `review-synthesizer` in **arbitration mode** returns:

```
## Rulings
| finding_id | ruling | reason |
|------------|--------|--------|
| SA-3 | WAIVE | <why the cost of fixing outweighs the finding, citing CLAUDE.md §D priority> |
| QA-2 | ACCEPT | <why it must be fixed; the concrete change> |
| DA-1 | BUSINESS | <the business question behind the deadlock — options — recommendation> |
```

One row per open blocking id. `WAIVE` only for `MAJOR` findings that cite no cardinal rule or Tier 0 invariant (`ctx.py panel-arbitrate` refuses otherwise); waived findings stay listed in the PR. `ACCEPT` gives the reviser one extra round. `BUSINESS` adds a ledger entry and asks the maintainer. A finding still open after the extra round halts the run.

## 13. PR Body (`pr-author`)

Markdown. The first line is `# <title>` (Conventional Commits style, ≤ 72 chars). Then, in order:
`## Summary`, `## FeatureSpec`, `## Change Level and Compatibility` (affected packages, consumer surface, binary compatibility — CLAUDE.md §B Risk Management 2; maintainer-ack reasons when present), `## Changes` (per module, from the implementer summaries), `## Tests` (IEG tier mapping, interim failures resolved, KnownDefect traits removed), `## Governance` (auditor decision and skill table summary, panel rounds per phase, remediation loops, Gate 5 verdict), `## Business Decisions` (each ledger entry: question, the maintainer's answer, where it shaped the change), `## Advisory Findings` (open MINOR/INFO ids and waived findings with the arbitration reason, one line each), `## Rollback`, `## Reviewer Checklist`.
Facts only from the artifacts named in the prompt; no claim without a source artifact.

## 14. Autonomy Policy (`.claude/orchestration/autonomy.json`)

Committed in the repository; changing it is a maintainer decision. `ctx.py` reads it on every command.

| Key | Meaning |
|-----|---------|
| `mode` | `autonomous` (panels replace the user at Gate 1, worktrees, PR) or `manual` (pipeline as before: literal `APPROVED MACRO PLAN`). A missing file means `manual`. |
| `levels.auto` / `levels.draftPr` / `levels.halt` | CLAUDE.md §B levels. `auto`: proceed. `draftPr`: proceed; the run is marked as needing the maintainer's ack, so the PR carries `delivery.ackLabel` and is opened as a draft only if `delivery.draftWhenAckRequired` is `true` (CLAUDE.md §B.1). `halt`: Gate 1 escalates. Each level in exactly one list. |
| `publicSurfaceDelta` | `auto` / `draftPr` / `halt` per FeatureSpec `public_surface_delta`. |
| `rounds.{macro,micro,code}` | Panel rounds before escalation. |
| `remediationLoops` | `advance --to micro` loops from Stage 3/4 before escalation. |
| `rejectPolicy` | `remediate-once`: an auditor `REJECT` gets one automatic remediation loop whose Micro Plan must address every REJECT finding; a second `REJECT` halts. `halt`: every `REJECT` halts. |
| `parallel.worktrees` / `maxConcurrentSteps` / `worktreeRoot` | Step worktrees under `<repo>/<worktreeRoot>/` (added to `.git/info/exclude`). |
| `delivery.*` | Base branch, remote, branch prefix, whether to open the PR (`gh`), labels, ack label (`ackLabel`), whether a PR that needs the maintainer's ack is opened as a draft (`draftWhenAckRequired`). |
| `businessDecisions` | Must be `human`: business-logic decisions always go to the maintainer (CLAUDE.md §B.1). |
| `technicalDeadlock` | `arbiter`: a technical deadlock gets binding arbitration (§12); `escalate`: it goes to the maintainer. |
| `github.trustedAuthors` | GitHub logins whose issues may start a run and whose PR reviews and comments `reopen --from-pr` applies. Everyone else's text is counted and ignored. |
| `github.commentProgress` | Post short progress notes on the run's issue (start, pending business decisions, PR opened or updated, reopen). Best effort; never blocks. |
| `panel.rerunApproved` | `false`: later rounds re-run only reviewers that did not approve, `always` reviewers and newly triggered ones. |
| `panel.reviewers.<name>` | `prefix` (finding ids), `phases`, `always`, `triggers.{modules,keywords,paths}`. Selection is deterministic (`ctx.py panel-start`): a reviewer joins when `always`, when a keyword/module matches the FeatureSpec or `## 2. Modules Involved` at a word start, or when a path glob matches a planned or changed file. |

## 15. Business Decisions (ledger)

The definition of a business-logic decision is CLAUDE.md §B.1. Agents that can meet one
report it in a `## Business Decisions` table; `ctx.py` turns every `OPEN` row into a ledger
entry `BD-<n>` and stops the run (exit 4) until the maintainer answers.

```
## Business Decisions
| decision | settled_by | options | recommended |
|----------|------------|---------|-------------|
| <the question, one line> | OPEN | A) … ; B) … | A |
| <a decision the plan takes> | FeatureSpec AC-2 / BD-1 / REL-012 / ADR-REL-020 | - | - |
(or `None`)
```

- `settled_by` names what already decides it (an acceptance criterion, a ledger id, a
  DefectRegister entry for a §R.2 fix, an accepted ADR), or `OPEN`.
- Produced by: `macro-approver` (always, every report), an `implementer` HALT, a
  `micro-planner` that meets one; reviewers use `## Escalation` `business:` instead, and the
  arbiter uses the `BUSINESS` ruling.
- Commands: `ctx.py decision-add --file <f> --source <who>`, `ctx.py decision-record --id BD-n
  --answer "<the maintainer's words, verbatim>"`, `ctx.py decisions` (prints the ledger path).
- The ledger is written to `runs/<feature.id>/decisions.md` and passed by path (`DECISIONS`)
  to every planner, reviewer, approver, implementer, auditor and the PR author. Decided
  entries are binding for the whole run; an agent that disagrees with one escalates a new
  `business:` question, it never overrides the answer.
- When the last pending entry is answered, panels that escalated for business reasons
  reopen with a fresh round budget.
