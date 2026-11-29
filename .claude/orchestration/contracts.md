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
9. `## Revision Log` — required from the first Stage 1.1 iteration on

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

| step | file_paths |
|------|------------|
| 1    | `src/<Project>/A.cs`, `tests/<Project>.Tests/ATests.cs` |

  If present, every `file_path` and every `test_file` (except `none — …`) appears in exactly one step, and steps are numbered 1, 2, 3… without gaps.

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
| 1 (delegated) | `macro-approver` | User wrote literal `DELEGATE GATE 1` (`ctx.py delegate-gate1`); report `## Verdict` `APPROVE`, `## Change Level` L0–L1, no AT_RISK/VIOLATION, `public_surface_delta: none`, within the iteration limit (`ctx.py approve-macro --delegated`) |
| 2    | `micro-planner`       | MicroPlan schema complete (§3)                              |
| 3    | `micro-planner`       | No unjustified `LOW`/`NONE` IEG tiers                       |
| 4    | `auditor`             | `APPROVE`, or `CONDITIONAL_APPROVE` with every action `DONE`|
| 5    | `ctx.py qgs-gate`     | `READY` (build, tests, IEG, QGS strict; §7)                 |

---

## 9. Validation Errors

If any agent output fails its schema:

- Halt the pipeline.
- Return a `ContractViolation` message naming the agent, the expected schema section, and the observed deviation.
- Do NOT attempt auto-repair. Re-dispatching the same agent with the violation message is allowed once.

---

## 10. Execution Context

### 10.1 Purpose and non-authority

`.claude/orchestration/context.json` records where a feature is in the pipeline so that work can resume across turns, sessions and `/clear`.

- It is **non-authoritative**: no agent, skill, gate predicate, IEG tier or QGS score may read it. Removing it must not change any decision.
- Only the orchestrator touches it, and only through `.claude/orchestration/scripts/ctx.py`. Never edit it by hand.
- The previous Execution Artifact System (v2 – v3.3.4) is retired; its text is kept, non-authoritative, in `retired/contracts-execution-artifacts-v2-v3.3.4.md`. `archive/` holds only context snapshots written by `ctx.py init --reset`.

### 10.2 Schema (`execution-context/v4`)

```json
{
  "schema": "execution-context/v4",
  "executionId": "exec-<uuid4>",
  "feature": { "id": "feat-<first12 sha256(FeatureSpec.id)>", "specId": "string", "name": "string", "specHash": "sha256" },
  "stage": "macro | macro_refinement | micro | implementation | governance | done",
  "macroPlan": { "version": 0, "hash": "sha256|null", "path": "string|null",
                 "approved": false, "approvedHash": "sha256|null", "approvedAt": "ISO-8601|null" },
  "microPlan": { "version": 0, "hash": "sha256|null", "path": "string|null", "parentMacroHash": "sha256|null" },
  "progress": { "lastCompletedStep": 0 },
  "gates": { "<n>": { "result": "PASS|HALT", "planHash": "sha256|null", "sequence": 0, "reason": "string",
                      "reportPath": "string (Gate 4 PASS; every Gate 5 run)", "reportHash": "sha256 (same)" } },
  "history": [ { "sequence": 1, "ts": "ISO-8601 UTC", "stage": "string", "event": "string", "...": "event fields" } ],
  "legacy": { "...": "optional, informational only" },
  "lastUpdated": "ISO-8601 UTC"
}
```

Invariants (all enforced by `ctx.py`):

- `history` is append-only; `sequence` is 1, 2, 3… with no gaps. `ts` is informational only.
- `approved == true` only while `approvedHash == macroPlan.hash`. Recording a different macro plan revokes the approval.
- `microPlan.parentMacroHash == macroPlan.hash` before entering `implementation`.
- A plan whose canonical text is unchanged does not bump its version.
- Gates 2–5 can only be recorded, and only count as PASS, against a non-null Micro Plan hash.
- `step --n X` requires X = last + 1 and X ≤ the number of steps in the recorded Micro Plan (1 if it has no `## Execution Steps`); `advance --to governance` requires all of them.
- Free-form `event` names cannot start with `gate_` or reuse a reserved event name.
- A Gate 4 PASS requires `--report <file>`: the orchestrator first saves the auditor report (§6), verbatim, to a temp file. `ctx.py` reads the verdict from it (`## Final Decision` is `APPROVE`, or `CONDITIONAL_APPROVE` with no `status: OPEN` action) and refuses otherwise. `--reason` is optional and defaults to the verdict.
- Gate 5 is recorded only by `qgs-gate` (§7), as PASS or HALT. It requires stage `governance`, a recorded Micro Plan and Gate 4 PASS on it. `gate --n 5 --result PASS` is refused.

### 10.3 Hashing and storage

- Plan hash = `sha256` of the canonical text: UTF-8 without BOM, NFC, LF line endings, no trailing whitespace, exactly one trailing LF.
- FeatureSpec hash = `sha256` of compact JSON with sorted keys, NFC strings, no NaN/Infinity.
- Every recorded plan version is stored at `.claude/orchestration/runs/<feature.id>/{macro|micro}-plan-v<N>.md`, and every Gate 4 PASS report at `runs/<feature.id>/gate-4-report-<seq>.md`, and every Gate 5 run at `runs/<feature.id>/gate-5-run-<seq>/{summary.md,gate.json}`. `ctx.py validate` detects later edits to plans, Gate 4 reports and Gate 5 `summary.md`.
- `context.json` is written atomically: temp file in the same folder → flush → fsync → rename → fsync of the folder (skipped on Windows).

### 10.4 Stage transitions

```text
macro            → macro_refinement            (first Macro Plan recorded)
macro_refinement → micro                       (Gate 1 PASS)
micro            → implementation              (Gates 2 and 3 PASS on the current Micro Plan)
implementation   → governance
governance       → done                        (Gates 4 and 5 PASS)
implementation   → micro                       (re-plan after a Stage 3 halt; completed steps reset)
governance       → micro                       (remediation: new Micro Plan, same approved Macro Plan)
micro | implementation | governance → macro_refinement   (Macro Plan changed; approval revoked)
```

Any other transition is rejected. A different FeatureSpec (`specHash` mismatch) is a `FeatureSpecDrift`: `ctx.py init` refuses until it is re-run with `--reset`, which archives the old context to `archive/` and starts again at `macro`.

### 10.5 Resume

At the start of every turn the orchestrator runs `ctx.py status` and follows its `next` line:

| `stage`            | Resume point |
|--------------------|--------------|
| `macro`            | Run pipeline-architect + macro-planner; record; HALT at Gate 1 |
| `macro_refinement` | Approval phrase present → `approve-macro`; otherwise macro-reviewer; record; HALT |
| `micro`            | Run micro-planner; record; Gates 2 and 3; advance |
| `implementation`   | Resume at step `lastCompletedStep + 1` |
| `governance`       | auditor → Gate 4 → `ctx.py qgs-gate` (Gate 5) → `advance --to done` |
| `done`             | Nothing; new work needs a new FeatureSpec |

If `context.json` is missing, unreadable or fails `ctx.py validate`, report the problems to the user and do not advance. Governance (Gates 1–5) is never relaxed because of context problems.

### 10.6 Output files (pipeline end only)

Written by the orchestrator after `advance --to done`, **appended per run, never overwritten**.
Each run's content sits between `<!-- run:<executionId> -->` and `<!-- /run:<executionId> -->`;
a re-run of the same execution replaces only its own section, and everything outside the markers
(earlier runs, corrected historical records) is preserved byte for byte. `ctx.py render-log` does
this for the ExecutionLog; the orchestrator appends the other three files the same way.

| File | Source |
|------|--------|
| `docs/Claude/MultiAgent-ExecutionLog.md` | `ctx.py render-log` (history, including every gate as `Gate N: PASS|HALT — <reason>`) |
| `docs/Claude/MultiAgent-Diffs.md` | the `## Implementer Summary` blocks, in step order |
| `docs/Claude/MultiAgent-GeneratedFiles.md` | `new` rows of the Micro Plan plus new test files |
| `docs/Claude/MultiAgent-SafetySummary.md` | Auditor Final Decision + Tier Mapping, Gate 5 verdict and `gate.json` outcome/counts |
