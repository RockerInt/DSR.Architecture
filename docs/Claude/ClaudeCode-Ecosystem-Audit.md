# Claude Code Ecosystem Audit — Dsr.Architecture

- Date: 2026-11-27
- Branch: `ClaudeRefactor` at `0c4a515`, plus uncommitted edits to `CLAUDE.md`, `.claude/agents/*`, `.claude/orchestration/*` and the pipeline `SKILL.md`; untracked `tests/CLAUDE.md`, `.claude/agents/explore.md`, `.claude/orchestration/{archive,scripts}/`.
- Phase: 1 (read-only). This file is the only file written. `.claude/orchestration/context.json` was read and copied, never written (SHA-1 `2b105987…` before and after).
- Documentation base: every "Doc" citation below is `https://code.claude.com/docs/en/<page>`. `docs.claude.com/en/docs/claude-code/*` redirects there (301).
- Secrets are masked to the first 4 characters.

## 1. Executive summary

**Status: AT_RISK.**

1. A provider API token is committed in two tracked files. The variable names are misspelled, so it currently does nothing. Correcting the spelling would route every session to a third-party endpoint.
2. 31 of 32 project skills, and the pipeline skill, are in locations Claude Code does not discover. The governance layer the constitution delegates to never loads.
3. A project agent named `Explore` replaces the built-in Explore. Execution confirmed it: the agent that ran had only Read, Grep and Glob. Unlike the built-in, it also loads the 532-line `CLAUDE.md` on every call.
4. The pipeline tool (`ctx.py`) is sound on hash binding, approval revocation, drift and tamper detection. On the real `context.json`, however, it lets Gates 4 and 5 pass against a missing micro plan and close the run as `done`. Gate 5 is a simulated score, unrelated to the real QGS tool.
5. There are no `deny` or `ask` permission rules at any level, and `CLAUDE.md` is 2.7× the documented size target and carries stale facts.

## 2. Inventory

Tracked means present in `git ls-files`.

| Path | Lines | Tracked | Purpose |
| --- | --- | --- | --- |
| `CLAUDE.md` | 532 | yes (modified) | Project constitution, commands, rules; always loaded |
| `tests/CLAUDE.md` | 180 | **no** | Testing rules K.1–K.7; loads on demand under `tests/` |
| `Old CLAUDE.md` | 214 | yes | Superseded constitution; not loaded |
| `~/.claude/CLAUDE.md` | 4 | user | Pointer to the graphify skill |
| `~/.claude/rules/ecc/**` | 77 files | user | Global coding rules. 10 `common/*` files (16 KB, about 4k tokens) load in every session; the rest are path-scoped |
| `CLAUDE.local.md`, `AGENTS.md`, `.claude/rules/` | — | — | Absent |
| `.claude/settings.json` | 7 | yes | Only an `env` block with a token (`sk-o****`) and misspelled `ANTROPIC_*` keys |
| `.claude/testsettings.json` | 7 | yes | Commented copy of the above, same token; not a settings file and not valid JSON |
| `.claude/settings.local.json` | 153 | ignored (global gitignore) | 144 `allow` rules; `enabledPlugins: {vercel: false}` |
| `~/.claude/settings.json` | — | user | `defaultMode: auto`, `model: opus`, 17 hook events, `statusLine` via `npx ccstatusline@2.2.6`, plugins `ponytail` and `vercel`, two extra marketplaces |
| `.mcp.json` | — | — | Absent. `claude mcp list`: claude.ai Claude Docs, claude.ai Google Drive, markitdown (user/connector scope), all connected |
| `.claude/agents/architect.md` | 81 | yes (mod.) | Pipeline Stage 1, opus, Read/Grep/Glob |
| `.claude/agents/macro-planner.md` | 78 | yes (mod.) | Stage 1, opus, Read/Grep/Glob |
| `.claude/agents/macro-reviewer.md` | 59 | yes (mod.) | Stage 1.1, opus, Read/Grep/Glob |
| `.claude/agents/micro-planner.md` | 76 | yes (mod.) | Stage 2, opus, Read/Grep/Glob |
| `.claude/agents/implementer.md` | 64 | yes (mod.) | Stage 3, sonnet, Read/Edit/Write/Grep/Glob/Bash |
| `.claude/agents/tester.md` | 62 | yes (mod.) | Stage 3, sonnet, Read/Edit/Write/Grep/Glob/Bash |
| `.claude/agents/auditor.md` | 74 | yes (mod.) | Stage 4, opus, Read/Grep/Glob/Bash |
| `.claude/agents/qgs-evaluator.md` | 98 | yes (mod.) | Stage 4, sonnet, Read/Grep/Glob; simulates the QGS score |
| `.claude/agents/explore.md` | 33 | **no** | `name: Explore`, sonnet, Read/Grep/Glob; overrides the built-in |
| `~/.claude/agents/*` | 13 files | user | Includes `architect.md`, shadowed by the project agent |
| `.claude/skills/<area>/<name>.md` | 31 files, about 2.7k lines | yes | Governance (23) and testing (8) rules. Not discoverable (H1) |
| `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md` | 112 | yes (mod.) | Pipeline orchestrator. Two levels deep (H1) |
| `.claude/commands/`, `.claude/output-styles/` | — | — | Absent |
| `.claude/orchestration/pipeline.md` | 133 | yes (mod.) | Stages, steps, remediation, outputs |
| `.claude/orchestration/stage-gates.md` | 114 | yes (mod.) | Gate 1–5 predicates |
| `.claude/orchestration/contracts.md` | 278 | yes (mod.) | Artifact schemas; §10 execution context v4 |
| `.claude/orchestration/context.json` | 449 | yes (mod.) | Live context: NATS run, stage `governance`, no gates recorded |
| `.claude/orchestration/scripts/ctx.py` | 530 | **no** | Context tool (Python 3.8+, stdlib only) |
| `.claude/orchestration/archive/*` | 2 files, 7,524 lines | **no** | Retired v2–v3.3.4 contracts and skill text |
| `.claude/runtime/*` | 6 files, 1,223 lines | yes | Decision engine, scoring, signal processing; not executed by anything |
| `.claude/memory/*` | 13 files | yes | Memory schemas, write-safety spec, simulated write log |
| `.claude/telemetry/*` | 3 files | yes | Telemetry spec; no logger exists |
| `skills.zip` | binary | yes | Older skill set; not loaded |

**Execution-based checks**
- `ctx.py validate` exits 0 with `OK`.
- `ctx.py status` reports: stage `governance`, macro plan v2 approved, micro plan v1, gates `none`.
- A full dry run in a temporary folder is in section 3.3.

## 3. Findings

### CRITICAL

**C1. Committed API token in shared settings.**
- **Location:** `.claude/settings.json:4` and `.claude/testsettings.json:4`. The value is `sk-o****`. It was introduced in local commits `2e5a943` and `a8aa3cd`, which no remote branch contains.
- **Evidence:** the keys are `ANTROPIC_BASE_URL`, `ANTROPIC_AUTH_TOKEN`, `ANTROPIC_API_KEY` and `ANTROPIC_MODEL`, with an OpenRouter base URL and model `openrouter/free`. `testsettings.json` is a fully commented copy of the same block.
- **Why it matters:**
  - The first push publishes the token.
  - `env` sets variables for every session and its subprocesses. Claude Code reads `ANTHROPIC_*` (with an H), so the misspelled block has no effect today.
  - Correcting the spelling would send all traffic, including repository content, to a third-party free endpoint.
  - The docs recommend `apiKeyHelper` for credentials, not `env`.
  - No documented page mentions a `testsettings.json`.
- **Fix:**
  1. Revoke the token at the provider.
  2. Delete the `env` block, and delete `.claude/testsettings.json`.
  3. Remove the two commits from local history before any push. This is a separate, explicitly approved step.
  4. Add a secret scan to CI.
- **Docs:** settings-reference, "`env`"; env-vars, "Variables"; settings, "Settings files and who they affect".

### HIGH

**H1. 32 of 32 project skills are outside documented skill locations.**
- **Location:**
  - `.claude/skills/<area>/<name>.md` (31 files)
  - `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`
  - Consumers: `.claude/agents/auditor.md:20` ("the `SKILL.md` of every relevant skill"), `CLAUDE.md:146-237, 345-432`, `tests/CLAUDE.md:161`
- **Evidence:**
  - The only documented layout is `.claude/skills/<skill-name>/SKILL.md`. Flat `.md` files are not documented. Two-level `<group>/<name>/SKILL.md` is not documented either; recursive scanning is documented for agents and rules, not for skills.
  - This session's skill listing contains no project skill.
- **Why it matters:**
  - Every Tier 0 enforcement in the constitution points at files that never load unless a model is told to open them.
  - The auditor is instructed to read files that do not exist.
- **Fix:** move each file to `.claude/skills/<name>/SKILL.md`.
  - Give the 8 testing skills unambiguous names, such as `testing-cache` rather than `cache`.
  - Merge `public-surface-diff` and `breaking-change-pipeline`, which genuinely duplicate each other. Keep the rest; three other claimed overlaps are complementary.
  - Keep each `description` under 1,536 characters, written as concrete triggers.
  - Update the references listed above.
- **Docs:** skills, "Choose where skills load", "Frontmatter reference", "Skill descriptions are cut short".

**H2. The project `Explore` agent replaces the built-in Explore.**
- **Location:** `.claude/agents/explore.md:2` (`name: Explore`).
- **Evidence:**
  - The docs say a project subagent named `Explore` overrides the built-in and keeps its own `model`.
  - In this audit, the Explore agent that ran reported its tools as "Read, Grep, Glob" — no Bash — which is the project definition.
  - The built-in Explore skips `CLAUDE.md`. A custom agent loads it unless `omitClaudeMd: true` is set, so every Explore call now carries about 5k tokens of constitution.
- **Why it matters:**
  - Explore is the most frequently delegated agent.
  - The override silently changes its context cost and tool set in every session in this repository, including sessions not using the pipeline.
- **Fix:** delete `explore.md`; the built-in already does this job with a better prompt. If a custom search agent is wanted, give it a different name and `omitClaudeMd: true`.
- **Docs:** sub-agents, "Built-in subagents" (Explore), "Choose the subagent scope", "Frontmatter reference" (`omitClaudeMd`).

**H3. Gate 5 is a simulated score, unrelated to the real quality gate.**
- **Location:**
  - `.claude/agents/qgs-evaluator.md:22-23,32-33,92` ("simulate", "never invoke")
  - pipeline `SKILL.md:104`
  - `stage-gates.md` Gate 5
- **Evidence:**
  - `CLAUDE.md:29` documents `dotnet run -c Release --project tools/Dsr.Qgs -- gate --mode non-strict`, and `qgs.yml:70` runs it.
  - The agent computes 100 minus penalties from an undefined T0–T2 mapping and returns READY, NEEDS_REMEDIATION or BLOCK.
- **Why it matters:**
  - A run can pass Gate 5 READY and still fail the real gate.
  - The existing `docs/Claude/MultiAgent-ExecutionLog.md` records "Gate 5 PASS (READY)" for code that does not compile.
- **Fix:**
  - Redefine Gate 5 as the exit code of the real QGS command, plus `dotnet build` and `dotnet test`, attached as output.
  - Delete `qgs-evaluator.md`, or reduce it to summarising that output.
- **Dependencies:** QGS currently fails on its committed data because all four suppressions have expired. Gate 5 will halt until QGS is repaired, which is the correct behaviour.

**H4. `ctx.py` lets the real run close as `done` with no micro plan, and offers no way back from Stage 3 to Stage 2.**
- **Location:** `ctx.py:185-188` (`gate_ok`), `:327-344` (`cmd_gate`), `:346-370` (`cmd_advance`); transitions at `:44-51`; `pipeline.md:82-86`.
- **Evidence:**
  - On a copy of the real `context.json` (`microPlan.hash: null`), `gate --n 4 --result PASS --reason x`, then `gate --n 5 … --reason y`, then `advance --to done` all exited 0 and reached stage `done`.
  - Gate reasons are free text.
  - `pipeline.md:82-86` says a failed Stage 3 step halts and re-plans, but `TRANSITIONS["implementation"]` has no `micro` target. The only routes are governance, or a new macro plan, which revokes approval.
  - `advance --to governance` does not check that all micro-plan steps were completed. The dry run advanced with 1 of 2 steps done.
- **Why it matters:** the tool is the only mechanical guarantee of the pipeline, and these gaps let a run be certified without a plan or with incomplete work.
- **Fix:**
  - Require a non-null micro-plan hash for gates 2–5 and for `advance --to done`.
  - Add the `implementation → micro` transition and document it in `contracts.md` §10.4.
  - Record the planned step count from the micro plan and check it before governance.
  - Reject `event` names that start with `gate_` (L3).

**H5. No `deny` or `ask` rules at any level; local allow-list is broad and stale.**
- **Location:** `.claude/settings.json` (no `permissions`), `.claude/settings.local.json`, `~/.claude/settings.json`.
- **Evidence:**
  - 144 `allow` rules. 36 reference `/Users/jjimenez/Documents/Code/…`, an old checkout path. 35 are one-off `scripts/run.py` notebook calls.
  - Broad rules: `Bash(dotnet:*)`, 39 `python3` rules including `Bash(python3:*)`, `Bash(cat:*)`, `Bash(cp:*)`, `Bash(find:*)`, `Bash(git clone:*)`, `Bash(git stash:*)`, `Read(//tmp/**)`.
  - No rule protects `.env`, keys, `.qgs/baseline.json` (which `CLAUDE.md:32` says must never be edited by hand), or `.claude/orchestration/context.json` (which `ctx.py` says must not be edited by hand).
  - The user-level `defaultMode` is `auto`, which uses a classifier and does not take effect from project or local settings.
- **Why it matters:**
  - `python3:*` and `dotnet:*` amount to unprompted arbitrary code execution.
  - The repository's "never edit by hand" rules have no mechanism.
- **Fix:** a committed `permissions` block in `.claude/settings.json`:
  - `allow`: `Bash(dotnet build *)`, `Bash(dotnet test *)`, `Bash(dotnet format *)`, `Bash(git status *)`, `Bash(git diff *)`, `Bash(git log *)`, `Bash(git show *)`, `Bash(python3 .claude/orchestration/scripts/ctx.py status)`, `Bash(python3 .claude/orchestration/scripts/ctx.py validate)`.
  - `ask`: `Edit(/src/Dsr.Architecture.Persistence.Abstractions/**)`, `Edit(/src/**/*.csproj)`, `Edit(/src/Directory.Build.props)`, `Edit(/DEPRECATIONS.md)`, `Bash(git push *)`.
  - `deny`: `Read(./.env)`, `Read(./.env.*)`, `Read(./**/*.pfx)`, `Read(./**/*.key)`, `Edit(/.qgs/baseline.json)`, `Edit(/.claude/orchestration/context.json)`, `Bash(git push --force *)`.
  - Then prune `settings.local.json` to personal additions only.
- **Docs:** permissions, "Manage permissions", "Read and Edit", "Wildcard patterns"; settings-reference, "`permissions.defaultMode`".

**H6. `CLAUDE.md` is oversized and carries stale or contradictory facts.**
- **Location:** `CLAUDE.md`, 532 lines and 20 KB (about 5k tokens, loaded in every session and in every custom subagent).
- **Evidence:**
  - `:39` says `.cursor/` holds stale workflow copies; it is empty.
  - `:347` says "23 skills, 9 concern areas"; there are 32 files in 11 folders, and `tests/CLAUDE.md:161` says "31 skills, 10 areas".
  - `:438` lists `Infrastructure.Caching -> Application` as debt; it is resolved.
  - `:441` says `IReadRepository` has 16 methods; it has 8.
  - `:33` names the baseline path without the `ApiCompat/` prefix used by `result-surface-freeze.yml:13,29`.
  - "Tier" means three different things: §B `:80-86` (T0 is hygiene, act autonomously), §D.1 `:151-198` (Tier 0 is an invariant, reject) and `tests/CLAUDE.md:145` (`[T0]` is an invariant).
  - Cardinal Rule 4 (`:125-127`) permits a new `IReadRepository` method under a condition; forbidden pattern F.4 (`:289`) bans it outright.
  - `:455-532` (about 78 lines) describe a runtime layer that nothing executes, and `:11` ("You are not a coding assistant") conflicts with the sample and test work in the solution.
- **Correction to earlier reports:** `Validator.Against` (`:266`) is valid. `ValidationCollector.Against` is a fluent property reached through `AggregateRoot.Validator`.
- **Why it matters:** the docs target is under 200 lines per `CLAUDE.md`, and stale facts in always-loaded context steer every session.
- **Fix:** see plan step 8. The criterion is that every statement is true, stated once, actionable, and tagged with its enforcement mechanism or marked advisory; a line count alone is not the goal.
- **Docs:** memory, "Write effective instructions", "How CLAUDE.md files load".

**H7. The published execution log contradicts the context, and re-rendering it would mislabel gates.**
- **Location:** `docs/Claude/MultiAgent-ExecutionLog.md:13-17`; `context.json`; `ctx.py:477-480`.
- **Evidence:**
  - The log says Gates 1–5 PASS. The context says stage `governance` with `gates: {}`.
  - `render-log --force` on a copy of the real context rendered `4. Gate 2_pass: HALT` and `5. Gate 3_pass: HALT`, because legacy events named `gate_N_pass` match the `gate_` prefix and carry no `result`.
- **Why it matters:** both records are wrong, in opposite directions, about the same run.
- **Fix:**
  - Decide the NATS run's fate: audit it, or `init --reset`.
  - Teach `render-log` the legacy event names, or migrate them.
  - Mark the existing log as pre-v4 and not tool-generated.

### MEDIUM

**M1. Ignored agent frontmatter fields.** `role`, `stage`, `produces` and `consumes` appear in all 8 pipeline agents (for example `architect.md:6-9`). The docs say unknown fields are silently ignored. They are harmless but suggest enforcement that does not exist. Keep them only if a tool reads them; otherwise move them into the body. *Doc: sub-agents, "Frontmatter reference".*

**M2. Verdict vocabulary and section references.**
- `BLOCK` is used by six skills (for example `governance/over-engineering-guard.md:35,68`) and by `qgs-evaluator`, with different meanings. It is not in the `CLAUDE.md` §J enum, which has REJECT, REQUIRE, PROPOSE and an undefined INFORM (`:498`).
- `context.json:287` holds the non-contract value `PASS_WITH_WARNINGS`.
- Wrong section references:
  - `auditor.md:18,26` cite "Evaluation Model in Section J"; it is in §D.1.
  - `qgs-evaluator.md:20` cites a Gate 5 predicate that belongs to Gate 4.
  - `qgs-evaluator.md:98` cites Step 3 for an agent conflict; that step is the veto table for skill layers.

**M3. Agents point at a moved section.** `tester.md:18,29-31,51` and `micro-planner.md:19` cite "`CLAUDE.md` Section K" (K.2, K.3, K.5). Root `CLAUDE.md:448` is now a stub, and the rules live in `tests/CLAUDE.md`, which loads only when files under `tests/` are read. A subagent spawned before that may never see them. Reference `tests/CLAUDE.md` explicitly. *Doc: memory, "How CLAUDE.md files load".*

**M4. Pipeline templates do not match the pipeline.**
- The micro-planner output template (`micro-planner.md:36-47`) has no `## Execution Steps`, so the per-step mode in `pipeline.md` and `SKILL.md:55` never activates.
- `tester.md:19` requires the implementer's output first, while `pipeline.md:77` and `tester.md:14` allow running in parallel.
- `SKILL.md:44` and `pipeline.md:23` pass "every input its file lists under **Inputs**", but `auditor.md` has no `## Inputs`.
- Remediation inputs (`SKILL.md:54`, `pipeline.md:105`) are not in `micro-planner.md`'s inputs.

**M5. User-level hooks and plugins act on this repository.** Not repository files, but they shape every session here.
- 17 hook events run an Orca integration with matcher `*`, including `PreToolUse`, `PostToolUse`, `PermissionRequest` and `SubagentStart`. Each has a 10-second timeout and forwards event payloads to `~/.orca/agent-hooks/claude-hook.cmd` when Orca variables are set. User hooks run in all projects and inside subagents.
- A second `Stop` hook plays a chime.
- The `ponytail` plugin injects a `SessionStart` instruction ("laziest solution… deletion over addition") that pulls against this repository's constitution and governance pipeline.
- **Fix:** scope or disable these per project (`.claude/settings.local.json` `enabledPlugins`; hook matchers), or add a precedence note to `CLAUDE.md`.
- *Docs: hooks, "Hook locations"; plugins/components, "When plugin hooks fire".*

**M6. Conflicts with global rules and the user `architect` agent.**
- The 10 always-loaded `~/.claude/rules/ecc/common/*.md` files (about 4k tokens) require 80% coverage, mandatory TDD, E2E tests, `gh search` before implementing, and camelCase naming. They also tell Claude to "use the **architect** agent" for architectural decisions.
- In this repository `architect` resolves to the project's Stage 1 pipeline agent: project agents (priority 3) beat user agents (priority 4). That agent is restricted to FeatureSpec input.
- **Fix:** rename the project agent (for example `pipeline-architect`), and add a five-line precedence note to `CLAUDE.md` stating which global rules do not apply to a .NET library.
- *Doc: sub-agents, "Choose the subagent scope".*

**M7. Model assignment.**
- All 9 agents declare `model` explicitly, so none relies on inheritance.
- Against the stated policy (Opus for planning and auditing; Sonnet for Explore, implementation and tests), one agent deviates: `qgs-evaluator` is an evaluation role on `sonnet`. This becomes moot if H3 removes the simulation.
- **Note:** a built-in Explore uses its own default model. The custom one forces `sonnet`, which matches the policy.

**M8. Unexecuted runtime, memory and telemetry layers.**
- **Location:** `.claude/runtime/*`, `.claude/memory/*`, `.claude/telemetry/*`; `CLAUDE.md:455-532`.
- **Evidence:** these layers state that nothing runs them (`hooks-intent.md:3-6`: "No hooks are installed"; `evaluation-log.md:3`: "No logger is implemented"). Yet `memory/.write-log.jsonl` holds 8 hand-made "rejected" entries from `usr-shadow-simulator`.
- **Fix:**
  - Move the coherent specs (decision engine, conflict resolution, schemas) to `docs/design/` marked *not implemented*.
  - Remove the simulated log and actor registry.
  - Remove the Runtime sections from always-loaded `CLAUDE.md`.

**M9. `tests/CLAUDE.md` is untracked and self-contradictory.**
- K.2.1 (`:37-38`) forbids `Guid.NewGuid()`, while K.2.5 (`:52-53`) requires it.
- K.2.10 allows the EF InMemory provider, while `governance/test-contract-enforcer.md:43` rule 2 forbids it.
- A clone gets the root stub pointing at a file that is not in the repository.

**M10. Pipeline artefacts and git.**
- `.claude/orchestration/runs/` is where `ctx.py` writes plan files; it is not ignored, so plan files will be committed. That is acceptable if intended, but decide.
- Context snapshots from `init --reset` go to `.claude/orchestration/archive/`, the same folder that holds the retired specification. Keep them in separate folders.

### LOW

- **L1.** `ctx.py event --name gate_5` writes an event that `render-log` prints as a gate (`ctx.py:387-405, 477-480`). Reproduced in the dry run: `18. Gate 5: HALT`.
- **L2.** `executionId` survives in v4 (`ctx.py:198,474`; `contracts.md:212`). The live value `exec-8b5e4a7c-…-eda-nats-v1` is not the documented uuid4 format. Legacy history events (`gate_2_pass`, `approval_phrase_received_for_step_N`) are not checked by `validate`.
- **L3. Broken references:**
  - `persistence/provider-convergence.md:43,80` requires an entry in `parity-gaps.md`, which does not exist.
  - `architecture/system-simplifier.md:102` cites an `/architecture-backlog` command; no `.claude/commands/` exists.
  - `implementer.md:18,33` cite `Directory.Build.props` without its `src/` path.
- **L4.** There is no `.mcp.json`. All three MCP servers come from user scope or claude.ai connectors, so none is project-specific. Google Drive and Claude Docs are available to every session here. No duplicate tools were found. Nothing .NET-specific is needed. *Doc: mcp, "Scope hierarchy and precedence", "Use MCP servers from claude.ai".*
- **L5.** `AGENTS.md` is absent. Claude Code reads it only when no `CLAUDE.md` exists, so a tool-neutral setup would be `AGENTS.md` imported by a one-line `CLAUDE.md` (`@AGENTS.md`). *Doc: memory, "AGENTS.md".*
- **L6.** The "no hooks" rule (`SKILL.md:95`, `CLAUDE.md:502`) forbids the cheapest real enforcement, such as a hook that runs `ctx.py validate` or a fast build on `Stop`. This is a decision to revisit, not a defect.

### Pending: interactive outputs not yet provided

`/context` and `/doctor` were provided on 2026-11-27 (see §5 and §8). `/status`, `/permissions`, `/hooks` and `/mcp` are still pending.

- `/context` confirms H1: the skill list (46 entries, ~8.4k tokens) contains no project skill.
- `/context` confirms H2: the project `Explore` (76 tokens) is listed instead of the built-in.
- `/doctor`: single native install at 2.1.332 (latest), all settings files parse, no broken or colliding agent definitions, user skill frontmatter valid, user `defaultMode: auto` not shadowed.

## 3.3 Pipeline dry run

Script: `scratchpad/ctx-dryrun.sh`, run in a temporary repository with `--orch-dir` and `--repo-dir`. The real context was not touched.

| Step | Expected per `SKILL.md` / `pipeline.md` | Result |
| --- | --- | --- |
| `status` with no context | Hint to run `init` | exit 0 |
| `init` with an incomplete spec | ContractViolation | exit 2, lists missing fields |
| `approve-macro` before a plan exists | Refused | exit 2 |
| `record-plan --kind micro` before Gate 1 | Refused | exit 2 |
| `record-plan --kind macro` | v1, stage `macro_refinement` | exit 0 |
| `gate --n 1 --result PASS` | Must use `approve-macro` | exit 2 |
| `approve-macro`, then record macro v2 | Approval revoked, stage back to refinement | exit 0, `approval_revoked` logged |
| `advance --to implementation` with a stale approval | Refused | exit 2 |
| Gate 2 and Gate 3 missing | Refused | exit 2 |
| `step --n 2` before step 1 | Refused | exit 2 |
| `advance --to governance` after 1 of 2 steps | Should be refused | **exit 0** (H4) |
| Gate 5 before Gate 4 | Refused | exit 2 |
| Gate 4 with reason "anything at all" | Should require evidence | **exit 0** (H4) |
| `event --name gate_5` | Should be refused | **exit 0**, rendered as a gate (L1) |
| `render-log` before `done` | Refused | exit 2 |
| `validate` after tampering with a plan file | Problem reported | exit 1 |
| `init` with a changed spec | FeatureSpecDrift | exit 3 |
| `init --reset` | Old context archived | exit 0 |

All subcommands and flags cited in `SKILL.md` and `pipeline.md` exist in `ctx.py`. `hash`, `event`, `step --note` and `render-log --out/--force` exist but no document mentions them.

## 4. Cross-file contradiction matrix

| Dimension | CLAUDE.md | SKILL.md | pipeline.md | stage-gates.md | contracts.md | ctx.py | Agents | Verdict |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Stage set | — | macro…done (`:49-57`) | Stages 1, 1.1, 2, 3, 4 | Gates 1–5 | §10.2, §10.4 | `:41-51` | `stage:` in frontmatter | Names consistent. **Contradiction:** `pipeline.md:82-86` re-plan from Stage 3 has no transition in `ctx.py` |
| Approval phrase | — | `APPROVED MACRO PLAN`, exact (`:65`) | Hard stop (`:40`) | Exact, case-sensitive, not quoted (`:25-32`) | §8, bound to hash | Not checked; reason string hard-coded (`:318`) | planners `:78`, `:59`, `:22` | Consistent. Enforcement is model judgement |
| Gate evaluator | — | Orchestrator | Orchestrator | Orchestrator, PASS/HALT | §8 | Records only, PASS/HALT | Architect PASS/AT_RISK/VIOLATION; auditor APPROVE/REJECT/COND; QGS READY/NEEDS_REMEDIATION/BLOCK | **Contradiction:** Gate 5 simulated (H3); gates bind to a null hash (H4) |
| QGS | `:29` run `tools/Dsr.Qgs` | `:104` simulate, never invoke | — | Gate 5 on QGS report | §7 | — | `qgs-evaluator:32-33,92` simulate | **Contradiction** (H3) |
| Output files | — | Only after `done` (`:76`) | At end (`:113-122`) | Log at end (`:12`) | §10.3 `runs/`, §10.6 | `render-log` refuses before `done` | Implementer "orchestrator appends" | Consistent. `SKILL.md:88` "never author a report" vs `contracts.md:276-278` (orchestrator writes Diffs/SafetySummary) is mild |
| Step mode | — | `step --n X` (`:55`) | Single step when none listed (`:77`) | — | §10.5 | No step-count check | micro-planner template lacks `## Execution Steps` | **Contradiction** (M4) |
| Tester ordering | — | — | Parallel allowed (`:77`) | — | — | — | `tester.md:19` requires implementer output first | **Contradiction** |
| Hooks | `:502` "no hooks" (runtime) | `:95` no hooks | — | — | — | — | — | Consistent. Project has none; user-level hooks still run (M5) |
| Verdict vocabulary | J: REJECT/REQUIRE/PROPOSE, APPROVE/REJECT/COND, INFORM undefined | REJECT/REQUIRE/PROPOSE | — | PASS/HALT | §6, §7 | PASS/HALT | Skills and QGS use BLOCK | **Contradiction** (M2) |
| Tier meaning | §B: T0 = hygiene; §D.1: Tier 0 = invariant | — | — | — | §6 T0–T2 mapping undefined | — | QGS: BLOCK on any T0 | **Contradiction** (H6, M2) |
| Section K | Stub (`:448`) | — | — | — | — | — | tester, micro-planner cite K.2–K.5 in `CLAUDE.md` | **Stale** (M3) |
| Model per role | Not stated | — | — | — | — | — | Opus: 5 planning/audit agents; Sonnet: implementer, tester, qgs-evaluator, Explore | Consistent with policy except `qgs-evaluator` (M7) |
| Authority order | Constitution > Skills > Runtime (`:473`) | Full order (`:17`) | Full order (`:13`) | — | "Defined once, in `pipeline.md`" (`:8`) | — | — | Minor duplication |

Retired-system terms outside `archive/`:
- `writerFingerprint`, `hashAlgorithm`, `ReplayReport`, `DriftReport`, `ExecutionArtifactSystem`, "contracts §11/§12" and "logical clock" have no live occurrences.
- `ExecutionLogs/` appears only in the historical note at `SKILL.md:109-112`.
- `executionId` and `fsync` are live v4 fields (L2).
- The `§11`/`§12` hits in `memory/*` are internal sections, unrelated to the retired contracts.

## 5. Context budget

Measured from file sizes at about 4 bytes per token. **Correction from `/context` (2026-11-27):** root `CLAUDE.md` is 7.7k tokens, not about 5k; memory files total 14k (the `ecc/common` rules are ~6.4k); the skill listing is 8.4k (46 entries, none from the project); custom agent descriptions 1.9k; MCP tools are deferred (4.9k if all loaded). The "Now" column below underestimates `CLAUDE.md` accordingly.

| Component | Now | After plan | Note |
| --- | --- | --- | --- |
| Root `CLAUDE.md` | about 5,000 | about 1,900 | 200-line target; runtime sections moved out |
| `~/.claude/CLAUDE.md` | about 60 | about 60 | — |
| `~/.claude/rules/ecc/common/*` (10 files) | about 4,000 | about 4,000, or less if made path-scoped | User-level; outside this repository's control |
| Project agent descriptions (9) | about 460 | about 400 | `Explore` removed |
| Project skill descriptions | 0 (not discovered) | about 2,000–3,000 | Real once H1 is fixed; within the 1%-of-context listing budget |
| `ponytail` SessionStart injection | about 700 | 0 if disabled for this repo | User plugin |
| **Measured subtotal** | **about 10,200** | **about 8,400–9,400** | Skills become active, which is the point |
| Per Explore call | about 5,000 extra (`CLAUDE.md` loaded) | 0 (built-in skips `CLAUDE.md`) | H2 |
| Per pipeline subagent call | about 5,000 (`CLAUDE.md`) | about 1,900 | Shorter `CLAUDE.md` |
| `tests/CLAUDE.md` (on demand) | about 2,300 | about 1,200 | After fixing M9 and trimming |

## 6. Quick wins (under 5 minutes each)

1. Revoke the token, then delete the `env` block in `.claude/settings.json` and delete `.claude/testsettings.json` (C1; history scrub is separate).
2. Delete `.claude/agents/explore.md` (H2).
3. Add the `deny` rules from H5 to `.claude/settings.json`.
4. Fix the five stale lines in `CLAUDE.md`: 33, 39, 347, 438, 441 (H6).
5. Fix the section references in `auditor.md:18,26`, `qgs-evaluator.md:20,98`, `tester.md:18,29-31,51` and `micro-planner.md:19` (M2, M3).
6. Resolve the two `tests/CLAUDE.md` contradictions with one scoping sentence each (M9).

## 7. Proposed change plan

Steps run in order; each can be applied and validated on its own.

| # | Change | Files | Validation after the change |
| --- | --- | --- | --- |
| 1 | Remove the secret (after you revoke it). History scrub is a separate decision | `.claude/settings.json`, `.claude/testsettings.json` (delete) | Grep for `sk-` finds nothing; settings parse as JSON |
| 2 | Permission baseline (allow, ask, deny) and prune of local rules | `.claude/settings.json`, `.claude/settings.local.json` | JSON valid; `/permissions` shows the rules |
| 3 | Remove the custom Explore | `.claude/agents/explore.md` (delete) | `/agents` shows the built-in Explore |
| 4 | Fix stale facts and section references | `CLAUDE.md`, `auditor.md`, `qgs-evaluator.md`, `tester.md`, `micro-planner.md`, `implementer.md`, `tests/CLAUDE.md` | Reference sweep finds no broken items |
| 5 | Make skills discoverable: move to `<name>/SKILL.md`, rename testing skills, merge the one duplicate pair, update references | `.claude/skills/**`, `CLAUDE.md` §D.1 and §J, `tests/CLAUDE.md:161`, `auditor.md:20`, `SKILL.md` | Skill listing in a new session shows them |
| 6 | Harden `ctx.py`: non-null micro hash for gates 2–5 and `done`; `implementation → micro`; step-count check; reject `gate_*` events; render legacy events | `scripts/ctx.py`, `contracts.md` §10.4–10.6, `pipeline.md` | Rerun the dry-run script with new negative cases; `validate` and `status` on the real context |
| 7 | Make Gate 5 real; remove or reduce `qgs-evaluator`; fix templates (Execution Steps, Inputs, tester ordering); unify verdict and tier vocabulary | `stage-gates.md`, `SKILL.md`, `pipeline.md`, `contracts.md` §6–7, agents, `CLAUDE.md` §B and §D.1 | Matrix in section 4 shows no contradictions |
| 8 | Rewrite `CLAUDE.md` to 200 lines or fewer: move runtime sections out, add a precedence note on global rules, rename project `architect` | `CLAUDE.md`, `docs/design/*` (new), `.claude/agents/architect.md` (rename) plus its references | `wc -l`; reference sweep; `/memory` |
| 9 | Track `tests/CLAUDE.md`; decide whether `runs/` is tracked; separate context archives from retired specification | `tests/CLAUDE.md`, `.gitignore`, `.claude/orchestration/archive/` | `git status` |
| 10 | Close or reset the NATS run and correct the existing log | `context.json` via `ctx.py` only, `docs/Claude/MultiAgent-ExecutionLog.md` | `ctx.py validate` |
| 11 | Optional: revisit the "no hooks" rule for a `Stop` hook running `ctx.py validate` and a fast build | `SKILL.md:95`, `CLAUDE.md:502`, `.claude/settings.json` | `/hooks` |
| — | User-level, outside this repository: Orca hook scope, `ponytail` for this repo, path-scoping the global `common` rules | `~/.claude/settings.json`, `~/.claude/rules/**` | — |

Phase 2 changes are applied only after the exact phrase **APPLY CHANGES**, one step at a time, with re-validation after each.

## 8. Phase 2 log (2026-11-27)

Authorised: `APPLY CHANGES 1, 2, 3 (modified), 4, 9`, plus verification only for 6. Nothing was committed.

| Step | Status | What changed | Validation |
| --- | --- | --- | --- |
| 1 | Applied (working tree). History scrub **awaiting confirmation** | `env` block removed from `.claude/settings.json`; `.claude/testsettings.json` deleted. Token revoked by the owner | Both settings files parse; 0 working-tree files contain the token; the only `ANTROPIC` mention left is prose in `docs/Claude/FullSpectrumReview.md:454`. History: the token is in `2e5a943` and `a8aa3cd` (and therefore in the 5 commits after them, all on local `ClaudeRefactor` only) |
| 2 | Applied | `.claude/settings.json`: 8 allow (`ctx.py *` instead of status/validate), 5 ask, 7 deny as in H5. `.claude/settings.local.json`: allow pruned 144 → 10 personal rules (backup in the session scratchpad); `enabledPlugins["ponytail@ponytail"] = false` | JSON valid; 0 stale `Documents/Code` rules. `/permissions` pending |
| 3 | Applied (modified) | `explore.md` kept as `Explore`, `model: sonnet`; added `Bash` to `tools`, `omitClaudeMd: true`, and a read-only Bash rule in the body | Frontmatter parses. `omitClaudeMd` verified in sub-agents "Frontmatter reference" (requires v2.1.271+; installed 2.1.332). `/agents` in a new session pending |
| 4 | Applied | `CLAUDE.md` `:33` `ApiCompat/` prefix, `:39` `.cursor/` claim removed, `:347` skill count, `:438` resolved debt removed, `:441` 8 methods; `tests/CLAUDE.md:161` count; section refs in `auditor.md` (D.1/J), `qgs-evaluator.md` (Gate 4; Gate-order rationale), `micro-planner.md` and `tester.md` (`tests/CLAUDE.md`); M4: `## Inputs` in `auditor.md`, `## Execution Steps` in the micro-planner template and rules, remediation inputs in `micro-planner.md`, tester ordering aligned with `pipeline.md:77`; L3 `src/Directory.Build.props` in `implementer.md`; `python` → `python3` in `SKILL.md:33` and `pipeline.md:19` | Reference sweep: 0 Section-K refs in agents, 0 bare `Directory.Build.props`, 0 stale facts; all agent frontmatter parses. Not changed: the `python` examples in the `ctx.py` docstring (`:11-24`), since `ctx.py` is owner-maintained |
| 6 | Verified (no edits) | — | Real context: `status` exit 0 (stage governance, gates none); `validate` **exit 1**: "stage governance requires a recorded Micro Plan (microPlan.hash is null)"; `context.json` hash unchanged. Original dry run: all expected refusals now hold (step beyond plan, Gate 5 before 4, forged `gate_5` event, `done` without Gate 5). Supplementary cases in `scratchpad/ctx-negatives.sh`: step gaps refused, step beyond plan refused, governance with 1 of 2 steps refused, `implementation → micro` allowed and resets steps, `gate_4`/`gate_9` events refused; on a copy of the real context Gate 4 and `done` are refused with a null micro hash, and `render-log --force` no longer labels `gate_N_pass` legacy events as gates. **Still open:** gate reasons remain free text (Gate 4 PASS with reason "anything at all" is accepted) |
| 9 | Applied in part. `git add` **awaiting confirmation** (runs together with the scrub) | Retired specifications moved from `orchestration/archive/` to `orchestration/retired/`; refs updated in `contracts.md:205` and `SKILL.md:111`; `archive/` now holds only `init --reset` snapshots. Decision recorded: `runs/` and `archive/` stay tracked (plan files are hash-bound from the tracked `context.json`), so `.gitignore` is unchanged | No live references to the old archive paths |

### Round 2 (2026-11-27): `APPLY CHANGES 8, then 5`

| Item | Status | What changed | Validation |
| --- | --- | --- | --- |
| C1 history scrub | **Dropped by the owner** | Token revoked; commits `2e5a943` and `a8aa3cd` stay as they are | — |
| Staging | Applied | `git add` of `.claude/agents/explore.md`, `.claude/orchestration/scripts/ctx.py`, `.claude/orchestration/retired/`, `tests/CLAUDE.md`. No commit | `git status` shows them as `A` |
| H5 gap | Applied | `ask` += `Bash(git -C *)` | JSON valid |
| Gate 4/5 `--report` docs | **Blocked** | Not changed: the `ctx.py` on disk (sha256 `7e7a72c3…`, 17:21) has no `--report` option and `gate` still requires `--reason`. It is identical to `~/claude-backup-2026-11-27/orchestration/scripts/ctx.py` | `grep -c -- --report` = 0 |
| 8.3 runtime layers (option b) | Applied | `.claude/runtime/`, `.claude/memory/`, `.claude/telemetry/` moved to `docs/design/governance-runtime/` with a NOT IMPLEMENTED `README.md`; `memory/.write-log.jsonl` and `memory/actor-registry.json` deleted; refs updated in `SKILL.md` (prohibitions, Boundaries) and `auditor.md` | No live `.claude/{runtime,memory,telemetry}` refs outside historical `docs/Claude/*` |
| 8.4 rename | Applied | `architect.md` → `pipeline-architect.md` (`name`, title, `role`); refs in `pipeline.md`, `contracts.md`, `SKILL.md`, `macro-planner.md` | Sweep clean; frontmatter parses. Not changed: `ctx.py:430` NEXT text "Run architect" (owner file) |
| 8.1, 8.2, 8.4 in `CLAUDE.md`; runtime sections | **Awaiting review** | Proposal in `scratchpad/CLAUDE.proposed.md` (532 → 477 lines; diff `scratchpad/CLAUDE.diff`) | — |
| 8.2 outside `CLAUDE.md` | No change needed | Every other T0–T2 use (auditor/contracts Tier Mapping, QGS, `tests/CLAUDE.md` `[T0]`, testing skills) already means enforcement severity; `breaking-change-pipeline` now cites L3 | grep |
| 5 skills | Applied | 31 skills at `.claude/skills/<name>/SKILL.md`; `public-surface-diff` merged into `breaking-change-pipeline` (IReadRepository count corrected 16 → 8); 8 `testing-*` renames; area as `Area — <area>.` prefix in each description (no `: ` so plain YAML stays valid); 8 testing descriptions quoted because they were not strict YAML; refs rewritten in `tests/CLAUDE.md` (K.7 table included), agents, orchestration docs and skills | Strict YAML parse of all 31; name = folder; descriptions 138–716 chars. **The skill list of this session now shows all 31 project skills (H1 resolved).** Old `area/name` paths remain only inside `docs/design/governance-runtime/` (noted in its README) and in the root `CLAUDE.md` until the proposal is written |

### Round 3 (2026-11-27): `APPLY CHANGES` (write `CLAUDE.md`, `--report` flow, stage)

| Item | Status | Validation |
| --- | --- | --- |
| `CLAUDE.md` written as proposed (532 → 477 lines) | Applied | Base unchanged since the reviewed diff; 0 old `area/name` skill paths left. The ≤200-line target is deferred by the owner |
| New `ctx.py` (sha256 `70d82201…`) | Verified | `grep -c -- '--report'` = 4 |
| `--report` flow documented | Applied | `stage-gates.md` (recording rules, Gate 4 and Gate 5 "If TRUE"), `pipeline.md` Stage 4, `SKILL.md` governance row, `contracts.md` §10.2 (`reportPath`/`reportHash`), §10.2 invariants, §10.3 storage. Each says to save the agent report to a temp file first. `contracts.md` §7 summary fixed: it put the verdict on the heading line, which the parser refuses (tested); the agent template puts it on the next line, which the parser accepts |
| Real context | `validate` exit 1, same single PROBLEM (null micro hash); `status` exit 0; `context.json` unchanged | |
| `ctx-negatives.sh` | All 9 cases unchanged and as expected | |
| `ctx-dryrun.sh` | Gate 4 with only `--reason` is now refused ("needs --report"), so the run stops in governance as intended | |
| `ctx-report-cases.sh` (new) | Without `--report` refused; REJECT refused; CONDITIONAL_APPROVE with OPEN refused, with all DONE accepted; NEEDS_REMEDIATION refused; READY accepted; HALT with `--reason` still works; tampering with a stored report makes `validate` exit 1 | |
| Staging | `git add -A .claude docs/design CLAUDE.md tests/CLAUDE.md`; no commit | 47 renames detected. Git pairs some files by similarity: `architect.md` shows as delete + new `pipeline-architect.md`, and the moved orchestrator `SKILL.md` shows as renamed to a `retired/` file. That is display only; git recomputes renames on every diff |

**Pending, not authorised yet:** `CLAUDE.md` ≤200 lines (deferred); 7, 10, 11; C1 item 4 (secret scan in CI). `~/claude-backup-2026-11-27/` still holds copies of the revoked token (`settings.json`, `testsettings.json`).

**Fallout of the changes:** with step 2, `Bash(git push *)` asks, but the docs state a prefix rule does not match `git -C . push …`. `Bash(git diff *)` and `Bash(git log *)` also allow `--output=<file>`, which writes files.
