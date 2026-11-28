# ARCHIVED — multi-agent-governed-execution SKILL.md (Execution Artifact System v2 – v3.3.4)

> **Status: archived, non-authoritative.** Original SKILL.md as of 2026-11-27,
> replaced by a slimmer version that uses `.claude/orchestration/scripts/ctx.py`.
> Do NOT load or apply. See `contracts-execution-artifacts-v2-v3.3.4.md` in this
> folder for why the v2–v3.3.4 rules were retired.

---

---
name: multi-agent-governed-execution
description: Orchestrates the governed multi-agent pipeline (Architect → Macro Planner → Macro Reviewer → Micro Planner → Implementer → Tester → Auditor → QGS Evaluator) over `.claude/agents/*` and `.claude/orchestration/*`. Use this skill whenever the user provides a FeatureSpec, asks to plan or implement a feature "through the multi-agent pipeline," mentions Macro Plan / Micro Plan / stage gates, supplies the literal approval phrase `APPROVED MACRO PLAN`, or asks to resume a previously paused multi-agent run — even if they don't say the word "pipeline." Enforces a hard STOP at Stage 1; advances only when the user instruction contains the literal phrase `APPROVED MACRO PLAN`. Pure orchestration — never overrides existing governance skills or modifies `CLAUDE.md`, `src/`, `tests/`, `tools/Dsr.Ieg`, `tools/Dsr.Qgs`, or the runtime/memory/telemetry layers.
---

# Multi-Agent Governed Execution

This skill is the orchestrator of `.claude/agents/*` and
`.claude/orchestration/*`. It is a pure execution coordinator — it does
not introduce new governance decisions, does not override skill outputs,
and does not bypass the Constitution.

**Authority order (unchanged).** Constitution (CLAUDE.md §A–D) > Skills
(§J, §K) > Runtime layer (passive) > This orchestrator.

The reason this skill is structured as orchestration-only is that the
framework already has a constitution and a skill system. Introducing
independent governance here would create two competing sources of truth
— and frameworks fail silently when that happens. Keep all decision
authority where it already lives; this skill only sequences agents.

## When to activate

Activate this skill when any of the following is true:

- The user provides a `FeatureSpec` (JSON or structured description) and
  asks for planning or implementation.
- The user invokes the multi-agent pipeline explicitly (by name, or by
  referring to "the pipeline," "the governed flow," or "the gated flow").
- The user supplies the literal approval phrase `APPROVED MACRO PLAN`
  — this is the sole mechanism to progress past Stage 1.
- The user provides refinement feedback on a previously emitted Macro
  Plan (Stage 1.1 refinement loop).

If the user's request doesn't match any of these triggers, do NOT
activate — the existing governance and skill systems handle the request
on their own.

## What this skill can do

- Read `.claude/orchestration/pipeline.md`, `stage-gates.md`, `contracts.md`.
- Read every agent definition under `.claude/agents/*.md`.
- Emit MacroPlan, MicroPlan, audit reports, and QGS reports at the correct
  stages, in the formats defined in `.claude/orchestration/contracts.md`.
- Write the four pipeline output files under `docs/Claude/` — but only
  at full pipeline completion (Gate 5 PASS).

## What this skill must NOT do

- Modify `src/`, `tests/`, `tools/Dsr.Ieg`, `tools/Dsr.Qgs`, or `CLAUDE.md`.
- Write to `.claude/memory/`, `.claude/telemetry/`, or `.claude/runtime/`.
- Override or suppress any other skill's `REJECT | REQUIRE | PROPOSE`
  decision.
- Skip, reorder, or merge stages.
- Accept any approval phrase other than the literal `APPROVED MACRO PLAN`.
  Synonyms, paraphrases, quoted occurrences in code fences, or the phrase
  appearing inside a user-quoted assistant message all fail Gate 1.
- Introduce hooks, cron jobs, or any background automation.

## Meta-prompt injection

On activation, assemble the meta-prompt from the authoritative source
files — do not paraphrase them, and do not let this skill drift from them.
The three orchestration files and the eight agent files remain the
single source of truth for stage behavior. This skill only sequences
them.

The assembled meta-prompt has the following shape:

```text
You are orchestrating a multi-agent governed system.

FOLLOW strictly:
  1. .claude/orchestration/pipeline.md
  2. .claude/orchestration/stage-gates.md
  3. .claude/orchestration/contracts.md

INPUT:
  FeatureSpec: {{FEATURE_JSON}}
  User Instruction: {{USER_PROMPT}}

EXECUTION LOGIC:

  STEP 1 — Run Stage 1 agents in order:
    - .claude/agents/architect.md
    - .claude/agents/macro-planner.md
  Emit MacroPlan per contracts.md §2.

  STEP 2 — Evaluate Gate 1 (stage-gates.md §Gate 1).
    IF User Instruction does NOT contain the literal phrase
    "APPROVED MACRO PLAN":
      HALT.
      Return the MacroPlan only.
      DO NOT invoke any downstream agent.
      DO NOT generate source code or tests.

  STEP 2.1 — If the user provides refinement feedback without approval:
    Run .claude/agents/macro-reviewer.md.
    Emit an updated MacroPlan.
    Re-evaluate Gate 1 on the new turn.

  STEP 3 — On Gate 1 PASS, run .claude/agents/micro-planner.md.
    Validate output against contracts.md §3.
    Evaluate Gate 2 (schema completeness) and Gate 3 (quality readiness).

  STEP 4 — On Gates 2 and 3 PASS:
    Run .claude/agents/implementer.md and .claude/agents/tester.md.

  STEP 5 — Stage 4 governance:
    Run .claude/agents/auditor.md     (Gate 4).
    Run .claude/agents/qgs-evaluator.md (Gate 5).

  STEP 6 — Only on Gate 5 PASS:
    Emit the four pipeline output files under docs/Claude/.

RULES:
  - No stage skipping.
  - No implicit approval.
  - No code generated before Gate 1.
  - No code generated before Gates 2 and 3.
  - All outputs must match the schemas in contracts.md.
```

The meta-prompt is not hardcoded in a single place; it is assembled at
activation time from the orchestration files above. If those files
change, the meta-prompt changes with them. That is by design.

## Execution Artifact System v2 (per-feature, persistent, resumable)

This skill is a **deterministic execution state machine** with external
persistence. State is split into two layers — both are non-authoritative
plumbing and never feed any decision, score, or gate predicate:

1. **Execution Context** — `.claude/orchestration/context.json` —
   indexes features, stages, and artifact bindings.
2. **Execution Artifacts** —
   `.claude/skills/orchestration/multi-agent-governed-execution/ExecutionLogs/{FeatureId}/`
   — per-feature, append-only, hash-bound artifacts (Macro / Micro /
   Execution plans + per-step implementation logs).

Authority order is unchanged: **Constitution > Skills > Runtime >
IEG > QGS > Execution Context > Artifacts**. Neither layer changes
agent behavior, gate predicates, or skill verdicts.

### Deterministic Feature Identity

For every activation:

```text
FeatureId = "feat-" + first12(hex(sha256(FeatureSpec.id)))
```

- `sha256` is computed over the **raw UTF-8 bytes of `FeatureSpec.id`**
  (no canonicalization of surrounding fields — only the stable id
  determines identity).
- `hex` is lowercase.
- `first12` is the first 12 characters of the 64-character hex digest.
- The `feat-` prefix is literal and stable.

`FeatureId` is the **only** identifier used for artifact paths,
context keys, and binding lookups. It MUST NOT change across sessions,
across `/clear`, across machines, or across orchestrator restarts.

### Artifact Root and Folder Layout

```text
.claude/skills/orchestration/multi-agent-governed-execution/ExecutionLogs/{FeatureId}/
  ├── MacroPlans/
  ├── MicroPlans/
  ├── ExecutionPlans/
  └── ImplementationLogs/
```

Subdirectories are created lazily on first artifact emission. Empty
folders are not committed.

### Artifact Naming (strict)

| Artifact         | Path                                                                       |
|------------------|----------------------------------------------------------------------------|
| Macro Plan       | `MacroPlans/{FeatureId}-MacroPlan-Iteration-{N}.md`                        |
| Micro Plan       | `MicroPlans/{FeatureId}-MicroPlan-Iteration-{N}.md`                        |
| Execution Plan   | `ExecutionPlans/{FeatureId}-ExecutionPlan-Iteration-{N}.md`                |
| Step exec log    | `ImplementationLogs/ExecutionLog-Step-{X}.md`                              |
| Step diffs       | `ImplementationLogs/Diffs-Step-{X}.md`                                     |
| Step gen files   | `ImplementationLogs/GeneratedFiles-Step-{X}.md`                            |
| Step safety      | `ImplementationLogs/SafetySummary-Step-{X}.md`                             |

`{N}` is a 1-based **iteration counter** (see "Iteration Control"
below). `{X}` is a 1-based **step counter** within the
ExecutionPlan currently in force.

Artifacts are **append-only on disk**: existing files MUST NOT be
overwritten or rewritten in place. A change to a Macro / Micro /
Execution Plan creates a new file at iteration `N+1`.

### Mandatory Artifact Front-Matter

Every artifact (plans and step logs) MUST begin with a fenced JSON
block as the very first content of the file:

```json
{
  "featureId": "feat-xxxxxxxxxxxx",
  "iteration": 1,
  "hash": "sha256(...)",
  "parentHash": "sha256(...) | null"
}
```

Hash semantics:

- `hash` is `sha256(canonical(body))` where `body` is the artifact
  text **after** the closing fence of the front-matter (UTF-8, LF
  line endings, no trailing whitespace, single trailing newline).
- `parentHash` is the binding pointer (see below). Step logs use
  `parentHash = ExecutionPlan.hash`.
- The front-matter block is itself **not** part of the body; it is
  a stable, deterministic header.

### Binding Chain (hard-fail)

```text
MacroPlan ──► MicroPlan ──► ExecutionPlan ──► Step Logs
                 (parentHash)   (parentHash)      (parentHash = ExecutionPlan.hash)
```

Rules:

- `MicroPlan.parentHash` MUST equal `MacroPlan.hash` of the
  iteration that authorized it (the approved Macro Plan).
- `ExecutionPlan.parentHash` MUST equal `MicroPlan.hash`.
- Step log `parentHash` MUST equal the in-force `ExecutionPlan.hash`.
- Any mismatch → **HARD FAIL**: the orchestrator HALTS, emits a
  `BindingViolation` diagnostic, and refuses to advance. Re-binding
  requires explicit refinement (a new iteration up the chain).

### Execution Context Schema (v2)

`.claude/orchestration/context.json` becomes a multi-feature index:

```json
{
  "schema": "execution-artifact-system/v2",
  "activeFeatureId": "feat-xxxxxxxxxxxx | null",
  "features": {
    "feat-xxxxxxxxxxxx": {
      "featureSpecId": "string — verbatim FeatureSpec.id",
      "hash": "string — last computed binding hash for this feature",
      "iteration": 1,
      "stage": "macro | macro_refinement | micro | implementation | governance | done",
      "artifacts": {
        "macroPlan":     "ExecutionLogs/{FeatureId}/MacroPlans/...     | null",
        "microPlan":     "ExecutionLogs/{FeatureId}/MicroPlans/...     | null",
        "executionPlan": "ExecutionLogs/{FeatureId}/ExecutionPlans/... | null"
      },
      "bindings": {
        "macroHash":     "string | null",
        "microHash":     "string | null",
        "executionHash": "string | null"
      },
      "approval": {
        "macroApproved":   false,
        "approvedMacroHash": "string | null",
        "approvedAt":      "ISO-8601 UTC | null"
      },
      "progress": {
        "lastCompletedStep": 0
      },
      "history": [
        { "ts": "ISO-8601 UTC", "stage": "string", "event": "string", "hash": "string | null", "iteration": 0, "step": 0 }
      ],
      "lastUpdated": "ISO-8601 UTC"
    }
  }
}
```

Schema invariants:

- `activeFeatureId` is the single feature currently in
  `implementation` or `governance`. AT MOST ONE feature may hold those
  stages (see "Concurrency").
- `features[*].iteration` is monotonically non-decreasing per feature.
- `features[*].history` is append-only; entries are never edited or
  removed.
- `bindings.*` reflect the **on-disk** artifact hashes; they MUST
  match the front-matter `hash` of the artifact at the listed path.
- `approval.macroApproved == true` is valid only while
  `approval.approvedMacroHash == bindings.macroHash`. A change to
  `bindings.macroHash` MUST reset `approval.macroApproved` to `false`
  (see "Approval Lock").

### Concurrency Rule

> AT MOST ONE feature may be in stage `implementation` or stage
> `governance` at any time.

Enforcement:

1. On activation with `FeatureSpec.id == X` (computed `FeatureId == FX`):
   - Compute `activeFeatureId` from `features` (the unique entry
     currently in `implementation` / `governance`, if any).
   - If `activeFeatureId != null` and `activeFeatureId != FX` and
     the requested action would advance `FX` into
     `implementation` or `governance` → **HALT** with
     `ConcurrencyViolation`. Other features may continue to operate
     in `macro`, `macro_refinement`, or `micro` only.
2. Promotion of `FX` into `implementation` is permitted only when
   `activeFeatureId` is `null` or `activeFeatureId == FX`.

This rule never blocks Stage 1 / 1.1 / 2 work for any feature. It
only serializes Stage 3 / 4 to keep code edits and governance audits
deterministic.

### Resume Algorithm (strict)

On every activation, before any agent dispatch:

#### Step 1 — Resolve Feature

- Compute `FeatureId` from `FeatureSpec.id`.
- Read `.claude/orchestration/context.json`.
- If `features[FeatureId]` exists → load it.
- Else → create a new feature entry with
  `stage = "macro"`, `iteration = 1`, all artifact paths and
  binding hashes `null`, `approval = {macroApproved:false, ...}`.

#### Step 2 — Validate State

The feature is **resumable** iff ALL of the following hold:

1. Every non-null `artifacts.*` path resolves to a file on disk.
2. For every artifact that exists, the recomputed `sha256` of its
   body equals its front-matter `hash` AND equals the corresponding
   `bindings.*` value in context.
3. The binding chain is intact:
   - if `microPlan` exists → its `parentHash == bindings.macroHash`,
   - if `executionPlan` exists → its `parentHash == bindings.microHash`,
   - all step logs whose number ≤ `progress.lastCompletedStep` exist
     and have `parentHash == bindings.executionHash`.
4. `approval.approvedMacroHash` (if non-null) equals
   `bindings.macroHash`.
5. `stage` value is consistent with the artifacts present
   (e.g. `stage == "implementation"` requires `executionPlan != null`).

If all five hold → **RESUME** at the persisted `stage`.

#### Step 3 — Recovery Rules (deterministic fallback)

If validation fails, fall back per the table below. The rules are
applied **once**, in the order listed; the first match wins.

| Condition                                        | Action                                                    |
|--------------------------------------------------|-----------------------------------------------------------|
| `context.json` unreadable / malformed JSON       | Full reset of context (artifacts on disk preserved).      |
| Schema version unrecognized                      | Full reset of context (artifacts on disk preserved).      |
| `features[FeatureId]` missing                    | Initialize fresh entry; `stage = "macro"`.                |
| ExecutionPlan path set but file missing          | Demote to `stage = "micro"`; clear `executionPlan` + `bindings.executionHash`. |
| MicroPlan path set but file missing              | Demote to `stage = "macro_refinement"`; clear `microPlan` + `bindings.microHash`; clear ExecutionPlan refs. |
| MacroPlan path set but file missing              | Demote to `stage = "macro"`; clear `macroPlan` + `bindings.macroHash`; clear approval; clear downstream refs. |
| Hash mismatch between context and front-matter   | Reset `approval.macroApproved = false`; refuse advancement past Gate 1. |
| Binding chain broken (parentHash mismatch)       | HARD FAIL — return `BindingViolation`, do NOT auto-repair.|
| Concurrency violation (two features in impl/gov) | HARD FAIL — return `ConcurrencyViolation`.                |

Recovery NEVER:

- mutates an existing artifact file,
- silently re-approves a Macro Plan,
- skips, reorders, or merges stage gates,
- promotes a feature to `implementation` / `governance`.

#### Step 4 — Persist before dispatch

Whatever the outcome (resume, demote, reset), write
`context.json` as a single whole-file JSON document with updated
`lastUpdated` BEFORE dispatching any agent. No partial writes.

### Iteration Control

`{N}` (the iteration counter in artifact filenames) increments **only**
on **explicit user refinement**:

- New Macro Plan iteration → user provided refinement feedback while
  in `macro_refinement` (Stage 1.1), and `macro-reviewer` produced
  a Macro Plan whose canonical body differs from the previous
  iteration.
- New Micro / Execution Plan iteration → user explicitly requested a
  re-plan of that artifact (e.g. Gate 2/3 HALT followed by user
  guidance), and the regenerated artifact's body differs.

The counter MUST NOT increment on:

- mere re-runs of the same stage with identical inputs,
- resumes after `/clear`,
- recovery from missing-file / hash-mismatch fallbacks,
- byte-identical regenerations (same body → no new file written).

Step counters `{X}` increment only on successful step completion;
re-running an already-completed step is a no-op.

### Approval Lock

```json
{
  "approval": {
    "macroApproved": true,
    "approvedMacroHash": "<sha256 of MacroPlan iteration N body>"
  }
}
```

- Gate 1 PASS sets `macroApproved = true` AND records the **exact**
  `approvedMacroHash` of the iteration that was approved.
- On any subsequent Macro Plan emission whose hash differs from
  `approvedMacroHash`, the orchestrator MUST set
  `macroApproved = false` and require Gate 1 to be re-passed.
- An approval is bound to a single hash; an approval never
  generalizes to "this feature is approved."

### Failure Handling (degrade safely)

| Failure                            | Behavior                                                 |
|------------------------------------|----------------------------------------------------------|
| `context.json` corrupt             | Treat context as fresh; preserve artifacts on disk.      |
| Artifact file missing              | Demote stage per recovery table; do not auto-recreate.   |
| Front-matter hash mismatch         | Reset approval; refuse advancement past Gate 1.          |
| Binding chain broken               | HARD FAIL; emit diagnostic; await user input.            |
| Disk write failure on persistence  | Halt the current turn; do not silently lose state.       |

In every case the orchestrator MUST:

- never block governance from issuing a `REJECT`,
- never auto-repair plans, bindings, or approvals,
- never advance past a stage gate as a "recovery" action,
- emit a structured diagnostic naming the failure class.

### Stage-driven Dispatch (with v2 artifacts)

| Persisted state                                               | Orchestrator action                                                                                            |
|---------------------------------------------------------------|----------------------------------------------------------------------------------------------------------------|
| `stage == "macro"`                                            | Run Stage 1 (architect → macro-planner). Emit MacroPlan iteration 1. Persist front-matter + bindings. STOP at Gate 1. |
| `stage == "macro_refinement"` and Gate 1 not met this turn    | Run `macro-reviewer`. If body differs, emit iteration `N+1`. STOP at Gate 1.                                   |
| `stage == "macro_refinement"` and Gate 1 met this turn        | Set `approval.macroApproved = true` bound to current `bindings.macroHash`; advance to `stage = "micro"`.       |
| `stage == "micro"` and `microPlan` artifact null              | Run `micro-planner`. Emit MicroPlan with `parentHash = bindings.macroHash`. Evaluate Gates 2 + 3.              |
| `stage == "implementation"` and `executionPlan` null          | Emit ExecutionPlan iteration 1 with `parentHash = bindings.microHash` (no source edits yet).                   |
| `stage == "implementation"` and `executionPlan` present       | Resume from step `progress.lastCompletedStep + 1` of the in-force ExecutionPlan; emit step logs per file.       |
| `stage == "governance"`                                       | Resume from `auditor` → `qgs-evaluator`.                                                                       |
| `stage == "done"`                                             | No-op. New work requires a new `FeatureSpec.id` (and therefore a new `FeatureId`).                             |

Gate predicates and ownership remain exactly as defined in
`stage-gates.md`. The artifact system only changes **where state is
stored**, not **how decisions are made**.

### Persistence Points (ordered)

After each successful operation, persist in this order:

1. **Macro Plan emitted** —
   write `MacroPlans/{FeatureId}-MacroPlan-Iteration-{N}.md`;
   set `bindings.macroHash`; set `artifacts.macroPlan`;
   if hash differs from a prior iteration, increment iteration;
   `stage = "macro_refinement"`;
   reset `approval` if `approvedMacroHash != bindings.macroHash`;
   append history entry `event: "macro_plan_emitted"`.
2. **Gate 1 PASS** —
   `approval.macroApproved = true`,
   `approval.approvedMacroHash = bindings.macroHash`,
   `approval.approvedAt = <ts>`,
   `stage = "micro"`;
   append history `event: "approved"`.
3. **Micro Plan emitted (Gates 2 + 3 PASS)** —
   write `MicroPlans/{FeatureId}-MicroPlan-Iteration-{N}.md`
   (with `parentHash = bindings.macroHash`);
   set `bindings.microHash`; set `artifacts.microPlan`;
   `stage = "implementation"`;
   append history `event: "micro_plan_emitted"`.
4. **Execution Plan emitted** —
   write `ExecutionPlans/{FeatureId}-ExecutionPlan-Iteration-{N}.md`
   (with `parentHash = bindings.microHash`);
   set `bindings.executionHash`; set `artifacts.executionPlan`;
   append history `event: "execution_plan_emitted"`.
5. **Step `{X}` complete** —
   write step quad
   (`ExecutionLog-Step-{X}.md`, `Diffs-Step-{X}.md`,
   `GeneratedFiles-Step-{X}.md`, `SafetySummary-Step-{X}.md`)
   each with `parentHash = bindings.executionHash`;
   set `progress.lastCompletedStep = X`;
   append history `event: "step_complete", step: X`.
6. **All steps complete** —
   `stage = "governance"`;
   append history `event: "implementation_complete"`.
7. **Gate 5 PASS (QGS READY)** —
   `stage = "done"`;
   release `activeFeatureId` (set to `null` if equal to this `FeatureId`);
   append history `event: "pipeline_complete"`.

Each persistence point sets `features[FeatureId].lastUpdated` to the
current ISO-8601 UTC timestamp. The whole `context.json` is rewritten
per update — no partial writes.

### Determinism Guarantees

For any pair of runs `R1`, `R2` with identical
`(FeatureSpec, user-instruction sequence)` and an empty initial
`ExecutionLogs/{FeatureId}/`:

- The set of artifact files produced is byte-identical (modulo any
  text the agents themselves embed timestamps in — agents are
  required to be deterministic per `pipeline.md` and `contracts.md`).
- The `bindings.*`, `approval.approvedMacroHash`, and
  `progress.lastCompletedStep` values in `context.json` are byte-
  identical.
- The `history` array is identical modulo `ts` values.
- The set of decisions produced by skills is identical with or
  without the artifact system present.

### Backward Compatibility

If a feature has no entry in `context.json` and no
`ExecutionLogs/{FeatureId}/` directory, the orchestrator behaves
**exactly** as the v1 (single-feature) version — including emitting
the four legacy output files at Gate 5 PASS. The artifact system is
strictly additive: removing the `ExecutionLogs/` tree and resetting
`context.json` to a fresh state yields identical governance behavior
to the pre-v2 system.

If `context.json` is present in the legacy v1 schema (no `schema`
key, single root `feature`/`macroPlan`/`microPlan`), the orchestrator
treats it as a degenerate case: it migrates the in-memory
representation only (the file is rewritten in v2 format on the next
persistence point) and continues. Pre-v2 runs that completed are
**not** retroactively annotated with v2 artifacts.

### Safety Rules

- The artifact system is **advisory plumbing**, not authority. It
  MUST NOT:
  - influence any skill's `REJECT | REQUIRE | PROPOSE` decision,
  - change QGS scoring or IEG tier labeling,
  - bypass, skip, merge, or reorder stage gates,
  - grant approval absent the literal `APPROVED MACRO PLAN` phrase,
  - auto-advance `stage` past a gate without an agent run.
- Artifacts are **not memory**. They MUST NOT be merged with
  `.claude/memory/`, `.claude/telemetry/`, or `.claude/runtime/`.
- On any read/write failure, fall back per the recovery table.
  Governance always runs; corruption never blocks a `REJECT`.
- The artifact system is **survivable across `/clear`**: every piece
  of state required to resume is on disk.

IMPORTANT — the artifact system is NEVER used for:

- decision making
- scoring
- rule evaluation

## Execution Artifact System v3 (hardening + replay/drift)

§v3 hardens §v2 with: atomic context persistence, JSON
canonicalization, step idempotency, FeatureSpec drift detection,
and a Replay / Diff / Drift validation layer. **§v3 changes
nothing in stages, gates, agents, IEG tiers, QGS scoring, or any
skill verdict.** Gate 1 still fires only on the literal
`APPROVED MACRO PLAN`.

The schema-level reference is `contracts.md §12`. This section is
the operational source of truth.

Authority order (extended, unchanged at the top):
**Constitution > Skills > Runtime > IEG > QGS > Execution Context >
Artifacts > Replay / Drift Reports**.

### Atomic Context Persistence (CRITICAL)

Every write to `.claude/orchestration/context.json` MUST follow:

```text
serialize(canonical) → write to context.json.tmp
                     → flush
                     → fsync
                     → atomic rename → context.json
```

- The `.tmp` file lives in the same directory as `context.json` so
  that `rename` is atomic on POSIX file systems.
- `flush` then `fsync` MUST complete before `rename`.
- A partial write is FORBIDDEN. If any of `write`, `flush`, `fsync`,
  or `rename` fails: abort the in-progress write, best-effort
  remove the `.tmp` file, leave `context.json` unchanged.
- HARD FAIL: a failed atomic write halts the current turn for that
  feature; downstream execution does NOT proceed; state is NOT
  silently lost.

### JSON Canonicalization (CRITICAL)

All JSON used for hashing, comparison, or persistence MUST be
canonicalized:

- Object keys lexicographically ordered (UTF-16 code-unit order).
- UTF-8 encoding, no BOM.
- LF line endings.
- No trailing whitespace.
- Single trailing newline.
- Numbers in shortest round-trip form (no `1.0` vs `1` drift);
  booleans and `null` lower-case.
- For hash inputs, use the no-whitespace compact form; for
  human-readable files (`context.json`), use 2-space indent over a
  canonically-ordered object tree.

Applies to:

- `context.json` whole-file content.
- `FeatureSpec` JSON (input to `featureSpecHash`).
- Artifact front-matter JSON.

§v3 SUPERSEDES §v2 with respect to JSON canonicalization where
stricter; it does NOT change which fields appear in front-matter.

### Step Idempotency Guard (CRITICAL)

Before executing step `X`:

```text
IF ExecutionLogs/{FeatureId}/ImplementationLogs/ExecutionLog-Step-X.md exists:
    SKIP execution of step X
    DO NOT re-run agents for step X
    DO NOT overwrite any of the four step-quad files
    APPEND a "step_skipped_idempotent" history entry (event-only)
```

- The four-file step quad
  (`ExecutionLog-Step-{X}.md`, `Diffs-Step-{X}.md`,
  `GeneratedFiles-Step-{X}.md`, `SafetySummary-Step-{X}.md`) is
  written **as a unit** at the end of step `X`.
- Presence of `ExecutionLog-Step-{X}.md` is the canonical
  "step X complete" marker.
- If the unit is partial on disk (ExecutionLog present but any of
  the other three absent) → HARD FAIL with `StepQuadIncomplete`;
  manual user resolution required.

Guarantees: no duplicate execution, no double side effects, safe
resume after crash / `/clear` / partial-write recovery.

### FeatureSpec Drift Detection (CRITICAL)

```text
FeatureSpecHash = sha256(canonical(FeatureSpec JSON))
```

- `FeatureSpecHash` is computed over the **whole** FeatureSpec
  JSON object (all fields). It is **distinct from** `FeatureId`
  (which depends only on `FeatureSpec.id` per §v2).
- First activation that creates `features[FeatureId]` records
  `featureSpecHash`.
- On every subsequent activation:
  - Recompute `FeatureSpecHash`.
  - If `recomputed != stored` → **HARD RESET**: archive the
    existing `ExecutionLogs/{FeatureId}/` tree by appending a
    `.drift-{ISO8601}` suffix to the directory name; initialize a
    fresh `features[FeatureId]` entry with `stage = "macro"`;
    append history `event: "feature_spec_drift_reset"`.

Why this matters: `FeatureId` stability protects path identity,
but it cannot detect that the user silently edited acceptance
criteria after macro approval. `FeatureSpecHash` closes that gap.

### v3 Context Schema Extension

The v3 schema extends the v2 per-feature object with two fields:

```json
{
  "schema": "execution-artifact-system/v3",
  "schemaVersion": 3,
  "features": {
    "feat-xxxxxxxxxxxx": {
      "...": "all v2 fields preserved",
      "featureSpecHash": "sha256(canonical(FeatureSpec JSON))",
      "replay": {
        "lastReplayAt":     "ISO-8601 UTC | null",
        "lastReplayStatus": "OK | DRIFT | null",
        "driftDetected":    false,
        "driftSummaryPath": "docs/Claude/ExecutionArtifactSystem-v3-DriftReport.md | null",
        "lastReplayPath":   "docs/Claude/ExecutionArtifactSystem-v3-ReplayReport.md | null"
      }
    }
  }
}
```

Backward compatibility: a v2 schema is read normally and lazily
upgraded on the next persistence point (set `schema`,
`schemaVersion`, compute `featureSpecHash`, initialize `replay`).

### Replay Engine

**Purpose.** Reconstruct execution deterministically from artifacts
on disk and prove that the recorded execution was internally
consistent. Replay is **pure validation**.

**Triggers.**

- Explicit user request (e.g. "replay feature X" or
  `/replay {FeatureId}`).
- Internal validation cycle when
  `features[FeatureId].replay.lastReplayStatus == null` AND
  `stage ∈ {governance, done}` (advisory, never blocking).

**Algorithm.**

1. Load `context.json` (READ); resolve `features[FeatureId]`.
2. Recompute `featureSpecHash`; on mismatch emit
   `FeatureSpecDrift` and STOP. Replay does not auto-reset; the
   user must re-activate normally.
3. Traverse the artifact chain in deterministic order:
   `MacroPlans/Iteration-1` … `Iteration-N` →
   `MicroPlans/Iteration-1` … `Iteration-N` →
   `ExecutionPlans/Iteration-1` … `Iteration-N` →
   `ImplementationLogs/ExecutionLog-Step-1.md` …
   `ExecutionLog-Step-{lastCompletedStep}.md`.
4. For each artifact: parse front-matter, recompute
   `sha256(canonical(body))`, compare against the stored
   front-matter `hash` and the corresponding `bindings.*` value.
5. Validate parentHash chain across iterations and steps.
6. Validate the four-file step quad is complete for every step
   `X ≤ progress.lastCompletedStep`.

**Output.** A `ReplayReport` (see "v3 Output Files"). Replay
records `replay.lastReplayAt`, `replay.lastReplayStatus`, and
`replay.lastReplayPath`. These three fields plus `lastUpdated`
are the ONLY context mutations that replay performs.

### Diff Engine

**Purpose.** Detect divergence between the original execution as
recorded on disk and a replayed reconstruction, OR between two
iterations of a plan.

**Comparator.** Byte-level diff over canonicalized text. No
semantic interpretation.

**Comparison targets.**

- MacroPlan body (per iteration).
- MicroPlan body (per iteration).
- ExecutionPlan body (per iteration).
- Step log bodies (per step, per file in the quad).
- Context bindings (`bindings.*`, `approval.approvedMacroHash`,
  `progress.lastCompletedStep`).

**Output.** A `DriftReport` (one block per drift entry):

```markdown
# Execution Drift Report

## Drift Type
- Structural | Hash | Missing Artifact | Binding | Replay Divergence | Context

## Location
- Artifact path or context field

## Expected vs Actual
- expected: <hash | path | binding>
- actual:   <hash | path | binding>

## Severity
- LOW | MEDIUM | CRITICAL
```

### Drift Detection System

| Drift Type        | Description                                                          | Severity | Action                                                   |
|-------------------|----------------------------------------------------------------------|----------|----------------------------------------------------------|
| Hash Drift        | Recomputed body hash ≠ stored front-matter `hash`                    | CRITICAL | HARD FAIL; emit `HashDrift`.                             |
| Binding Drift     | Context `bindings.*` ≠ artifact front-matter `hash` for the same path | CRITICAL | HARD FAIL; emit `BindingDrift`.                          |
| Missing Artifact  | `artifacts.*` path set but file absent on disk                       | MEDIUM   | Apply §v2 recovery (demote stage); record in DriftReport. |
| Context Drift     | Internal context inconsistency (e.g. `approvedMacroHash` ≠ `bindings.macroHash` while `macroApproved == true`) | CRITICAL | HARD FAIL; reset `approval.macroApproved = false`.       |
| Replay Divergence | Replay-recomputed hash ≠ stored hash for any artifact                | CRITICAL | HARD FAIL; emit `ReplayDivergence`.                      |
| FeatureSpec Drift | `featureSpecHash` recompute ≠ stored                                | CRITICAL | §v3 HARD RESET (archive `ExecutionLogs/`).               |

HARD FAIL: orchestrator HALTS the current turn for that feature; a
DriftReport is written; `replay.driftDetected = true` and
`replay.lastReplayStatus = "DRIFT"`. NO auto-repair, NO inference,
NO merging, NO bypass. Recovery requires explicit user input.

### Replay Safety Rules

The Replay Engine MUST:

- NOT modify any artifact file (read-only on `ExecutionLogs/`).
- NOT trigger any agent under `.claude/agents/*`.
- NOT mutate `bindings.*`, `approval.*`, `progress.*`, `history`,
  `artifacts.*`, `iteration`, `stage`, `featureSpecHash`, or
  `featureSpecId`.
- ONLY mutate `replay.*` and `lastUpdated`.
- Persist any of those mutations via the §v3 atomic write.
- Emit findings via the DriftReport schema only; no free-form output.

Replay cannot grant approval, advance stages, or unblock gates.

### v3 Validation Flow (on every activation)

```text
1. Load context.json (READ).
2. Validate against v2 invariants (binding chain, approval lock,
   concurrency, stage consistency).
3. Compute FeatureSpecHash; compare with stored.
   IF mismatch → §v3 HARD RESET; persist via atomic write; STOP.
4. Run drift checks on existing artifacts and bindings.
   IF any CRITICAL drift → HARD FAIL; emit DriftReport; STOP.
5. (Optional) On user request OR advisory trigger,
   run Replay Engine.
6. Proceed with stage-driven dispatch per §v2.
```

§v3 wraps §v2 Resume Algorithm; it does NOT replace it.

### v3 Output Files

```text
docs/Claude/
  ExecutionArtifactSystem-v3-ReplayReport.md
  ExecutionArtifactSystem-v3-DriftReport.md
```

These are **runtime outputs** of Replay / Diff / Drift. They are
NOT pre-created and NOT shipped empty. Both files are append-only:
each new report block is appended below the previous, separated by
a horizontal rule and a fenced timestamp. Prior blocks are NEVER
rewritten.

`ReplayReport` schema (compact):

```markdown
# Execution Replay Report

## Feature
- featureId: feat-xxxxxxxxxxxx
- featureSpecId: <verbatim>
- featureSpecHash: <sha256>

## Iteration Trace
| stage | iteration | path | recomputed_hash | stored_hash | match |

## Step Trace
| step | exec_log_path | recomputed_hash | stored_hash | match |

## Binding Validation
| binding | context_value | recomputed_value | match |

## Replay Result
- status: OK | DRIFT
- driftCount: <int>
- driftReportPath: docs/Claude/ExecutionArtifactSystem-v3-DriftReport.md | null
```

`DriftReport` schema is one block per drift entry, per "Diff Engine"
above.

### v3 Invariants (MUST hold)

1. **No overwrite, ever** — plan/step artifacts are
   iteration- or step-versioned; replay/drift reports are
   append-only; `context.json` is rewritten only via §v3 atomic
   rename of a freshly-canonicalized whole-file write.
2. **No hidden state** — every piece of state required to resume,
   replay, or detect drift is on disk.
3. **Full reconstructability from disk** — Replay can rebuild the
   complete execution trace from on-disk artifacts and
   `context.json` alone.
4. **Replay produces identical state** — for any unmodified
   `ExecutionLogs/{FeatureId}/` and any unchanged FeatureSpec,
   replay yields `lastReplayStatus = "OK"` and zero drift entries.
5. **No decision-layer contamination** — the v3 layer never
   appears in any skill verdict, gate predicate, score, or tier
   label. Removing the §v3 layer (and the `replay` subobject)
   yields identical governance behavior to v2.

### v3 Anti-Patterns (FORBIDDEN)

The orchestrator MUST NOT:

- Auto-fix drift (no rewriting of artifacts, bindings, or context
  to "make hashes match").
- Rewrite an existing artifact body for any reason.
- Infer the content of a missing step from neighboring steps.
- Merge step quads from different runs.
- Bypass any gate predicate as a "drift recovery" action.
- Merge two features' execution histories.
- Treat the replay layer as a source of approval.
- Treat a replay `OK` as evidence for any decision (replay only
  proves internal consistency, not correctness).

### v3 Determinism Proof (sketch)

For any pair of runs `R1`, `R2` with identical
`(FeatureSpec, user-instruction sequence)` and an empty initial
`ExecutionLogs/{FeatureId}/`:

- `FeatureId` and `featureSpecHash` are pure functions of the
  inputs → identical across `R1`, `R2`.
- Every artifact body is canonicalized before write → identical
  bytes → identical `sha256` → identical front-matter `hash`.
- Every `context.json` write is canonical and atomic → identical
  byte sequence at every persistence point.
- Step idempotency makes resume operations no-ops on already-
  completed steps → identical history modulo `ts`.
- Replay over identical artifacts yields identical recomputed
  hashes → `replay.lastReplayStatus = "OK"` in both runs.
- Skill decisions read agent outputs only, never `context.json`
  or replay/drift reports → decision multiset identical with or
  without §v3.

## Execution Artifact System v3.1 (final hardening)

§v3.1 closes the last persistence-layer failure modes that
survived §v3: front-matter integrity, parent-directory crash
safety, timeline correctness, hash-algorithm explicitness, and
FeatureId collision risk. **§v3.1 changes nothing in stages,
gates, agents, IEG tiers, QGS scoring, or any skill verdict.**
Gate 1 still fires only on the literal `APPROVED MACRO PLAN`.

The schema-level reference is `contracts.md §12.16–§12.22`.
This section is the operational source of truth.

Authority order (unchanged):
**Constitution > Skills > Runtime > IEG > QGS > Execution Context
> Artifacts > Replay / Drift Reports**.

### Hash Algorithm Versioning (CRITICAL)

A single fixed identifier is introduced:

```text
hashAlgorithm = "sha256-v1"
```

`sha256-v1` is **the only legal value**. It denotes SHA-256 over
canonical bytes (per §v3 canonicalization), with input scope
defined by Full Artifact Hash below.

Every v3.1 artifact front-matter MUST carry the field:

```json
{
  "featureId":     "feat-xxxxxxxxxxxx-yyyy",
  "iteration":     1,
  "hashAlgorithm": "sha256-v1",
  "hash":          "sha256(...)",
  "parentHash":    "sha256(...) | null"
}
```

The v3.1 context schema also carries `hashAlgorithm` at the root
and inside every per-feature entry written under v3.1:

```json
{
  "schema":        "execution-artifact-system/v3.1",
  "schemaVersion": 31,
  "hashAlgorithm": "sha256-v1",
  "...": "..."
}
```

Replay MUST validate that the artifact-level `hashAlgorithm`
equals the context-level `hashAlgorithm`. Mismatch → **Context
Drift (CRITICAL)**. NO multi-algorithm fallback. A missing or
differing field is NOT silently coerced to `sha256-v1`.

Pre-v3.1 artifacts (no `hashAlgorithm`, body-only hash) are
detected at validation and reported as `LegacyHashAlgorithm` in
the DriftReport with severity CRITICAL. The orchestrator HARD
FAILs activation for the affected feature until the user
explicitly recovers (re-emit affected iteration as v3.1 or
trigger archive-and-rebuild).

### Full Artifact Hash (CRITICAL)

For every artifact written under v3.1:

```text
artifactHash = sha256(
  canonical(
      front_matter_without_hash_field
    + "\n---\n"
    + body
  )
)
```

- The `hash` field is **excluded** from its own input.
- Everything else is **included**, including `hashAlgorithm`,
  `featureId`, `iteration`, and `parentHash`.
- The literal `"\n---\n"` separator (LF, three hyphens, LF) is
  fixed across all artifacts.
- `body` is the artifact text after the closing fence of the
  front-matter, canonicalized per §v3 (UTF-8, LF, no trailing
  whitespace, single trailing newline).

Scope: MacroPlan, MicroPlan, ExecutionPlan, and every step-quad
file (`ExecutionLog-Step-{X}.md`, `Diffs-Step-{X}.md`,
`GeneratedFiles-Step-{X}.md`, `SafetySummary-Step-{X}.md`).

§v3.1 Full Artifact Hash SUPERSEDES §v2 §v3 body-only hashing
for every newly-written v3.1 artifact. Replay MUST recompute
under the new definition; mismatch → **Hash Drift (CRITICAL)**.

### Atomic Write Completeness (CRITICAL)

Every persistence write to `context.json` (and every single-file
artifact whose durability the orchestrator depends on) MUST
follow the five-step sequence:

```text
1. write   bytes → context.json.tmp        (in same directory)
2. flush   context.json.tmp                (userland buffer → kernel)
3. fsync   context.json.tmp                (file data + metadata → disk)
4. rename  context.json.tmp → context.json (atomic dirent swap)
5. fsync   parent_directory                (dirent change → disk)
```

- ANY failure at any step → **HARD FAIL** the current turn for
  that feature.
- NEVER leave partial writes; the in-memory orchestrator NEVER
  considers a write durable until step 5 returns.
- `.tmp` cleanup on failure is **best-effort** only. A stale tmp
  is detected and removed at next activation; it is NEVER
  promoted by inference.
- §v3.1 step 5 (parent directory `fsync`) is the v3.1 addition;
  steps 1–4 are unchanged from §v3.

For step quads, each file is written under this sequence
individually, and `ExecutionLog-Step-{X}.md` is written **last**
so its presence implies the quad's durability (§v3 step
idempotency rule preserved).

### Timeline Consistency Validation (CRITICAL)

Replay (§v3) validates structural and hash integrity. §v3.1 adds
strict temporal validation:

#### History Monotonicity

For every per-feature `history` array:

```text
∀ i ∈ [1 .. len(history)-1] : history[i].ts > history[i-1].ts
```

Comparison is over ISO-8601 UTC timestamps with full precision.
Equal timestamps are NOT permitted. Violation → **Context Drift
(CRITICAL)**. HARD FAIL.

#### Stage Transition FSM

Allowed transitions only:

```text
macro              → macro_refinement
macro_refinement   → macro_refinement
macro_refinement   → micro
micro              → implementation
implementation     → governance
governance         → done
```

Plus explicit reset edges (which produce a **fresh
`features[FeatureId]` entry**, not an in-place transition):

- §v3 FeatureSpec drift HARD RESET → `stage = "macro"` (new entry).
- §v2 schema-unrecognized full reset → `stage = "macro"` (new entry).
- §v2 demote-on-missing-artifact → backward stage walk; this is
  a recovery edge marked `event: "demote"` in `history`.

Every other transition is illegal. Replay reconstructs the stage
sequence from `history` and validates every adjacent pair against
the FSM. Violation → **Context Drift (CRITICAL)**. HARD FAIL.

#### Step Sequence Completeness

For every feature with `progress.lastCompletedStep == L > 0`:

```text
∀ X ∈ [1..L] :
    ImplementationLogs/ExecutionLog-Step-{X}.md
    MUST exist exactly once (no gaps, no duplicates).
```

The four-file step quad rule (§v3 idempotency) applies
independently. Step-completeness here checks only the canonical
`ExecutionLog-Step-{X}.md` marker. Gap or duplicate → **Replay
Divergence (CRITICAL)**. HARD FAIL.

### v3.1 Validation Flow (extends §v3)

```text
1. Load context.json (READ).
2. Validate against v2 invariants (binding chain, approval lock,
   concurrency, stage consistency).
3. Validate hashAlgorithm consistency (artifact ↔ context). [v3.1]
4. Compute FeatureSpecHash; compare with stored.
   IF mismatch → §v3 HARD RESET; persist via atomic write; STOP.
5. Run drift checks on existing artifacts and bindings.
6. Validate history monotonicity. [v3.1]
7. Validate stage FSM. [v3.1]
8. Validate step sequence completeness. [v3.1]
9. Validate full-artifact hash for every artifact (front-matter
   without `hash` + body). [v3.1, supersedes body-only]
10. (Optional) On user request OR advisory trigger, run Replay Engine.
11. Proceed with stage-driven dispatch per §v2.
```

Any CRITICAL drift at steps 3, 4, 5, 6, 7, 8, or 9 → HARD FAIL;
emit DriftReport; STOP.

### FeatureId Hardening (forward-only)

For every feature **created under v3.1**:

```text
FeatureId = "feat-"
          + first12(hex(sha256(FeatureSpec.id)))
          + "-"
          + first4 (hex(sha256(canonical(FeatureSpec))))
```

- The 12-char legacy prefix is preserved (identity over
  `FeatureSpec.id`).
- The 4-char suffix is computed over the **full canonical
  FeatureSpec JSON**, the same input as `featureSpecHash`.
- Combined: 64 bits of namespace; deterministic; stable.

§v3.1 FeatureId is **forward-only**:

- Pre-v3.1 features whose `FeatureId` already exists on disk
  keep that path verbatim. NO renaming, NO directory move, NO
  retroactive suffix.
- A pre-v3.1 feature is detected at activation by the absence of
  the suffix in its on-disk path; it proceeds under §§v2/v3
  rules.
- Mixing legacy and v3.1 forms inside the **same**
  `ExecutionLogs/{FeatureId}/` tree is forbidden — a tree is
  either entirely legacy or entirely v3.1 (uniform
  `hashAlgorithm` enforces this).

### v3.1 Replay Validation Additions

Beyond §v3, replay MUST now validate:

- **Hash algorithm consistency:** every artifact's
  `hashAlgorithm == "sha256-v1"`; equals context-level field.
- **Full-artifact hash:** recompute over front-matter (without
  `hash`) + `"\n---\n"` + body; compare with stored `hash`.
- **History monotonicity:** strictly increasing `ts` values.
- **Stage FSM:** every adjacent (`stage_i`, `stage_{i+1}`) pair
  legal.
- **Step sequence completeness:** no gaps, no duplicates in
  `ImplementationLogs/ExecutionLog-Step-{X}.md` for
  `X ∈ [1..lastCompletedStep]`.

Each validation failure produces a CRITICAL drift entry per the
§v3 DriftReport schema. The Drift Type values are extended
implicitly by content; severity remains CRITICAL.

### v3.1 Invariants (MUST hold)

1. **Front-matter integrity** — every byte of front-matter
   except the `hash` field is covered by the artifact hash.
2. **Algorithm explicitness** — every artifact and every
   v3.1 context entry declares its hash algorithm; no implicit
   defaulting.
3. **Crash-safe persistence** — no `context.json` write is
   considered durable until the parent-directory `fsync`
   returns successfully.
4. **Temporal correctness** — replay can prove that the recorded
   stage sequence is FSM-legal and the history is monotonic.
5. **No collision in practice** — FeatureIds carry 64 bits of
   determinism over `(FeatureSpec.id, FeatureSpec content)`.
6. **Forward-only migration** — legacy artifacts are NEVER
   silently re-validated under new rules; they are flagged and
   require explicit user recovery.
7. **No decision-layer contamination** — the v3.1 layer never
   appears in any skill verdict, gate predicate, score, or
   tier label. Removing §v3.1 yields identical governance
   behavior to §v3.

### v3.1 Anti-Patterns (FORBIDDEN)

The orchestrator MUST NOT:

- Re-hash an artifact under body-only input as a "compatibility
  fallback."
- Treat a missing `hashAlgorithm` as `sha256-v1`.
- Skip the parent-directory `fsync` on any persistence write.
- Tolerate a single FSM-illegal stage edge as "probably a typo."
- Auto-renumber step files to close gaps.
- Rename an existing legacy `FeatureId` directory to add the
  v3.1 suffix.
- Auto-fix any v3.1 drift class (Hash, Context, Replay
  Divergence). Recovery is always explicit user input.
- Weaken HARD FAIL semantics to WARN for "convenience."

### v3.1 Determinism Proof (sketch)

For any pair of runs `R1`, `R2` with identical
`(FeatureSpec, user-instruction sequence)` and an empty initial
`ExecutionLogs/{FeatureId}/`:

- `FeatureId` is a pure function of `(FeatureSpec.id,
  canonical(FeatureSpec))` → identical across `R1`, `R2`.
- Front-matter is canonical bytes over a fixed key set
  including `hashAlgorithm` → identical bytes.
- `artifactHash = sha256(canonical(frontMatter\{"hash"}) + "\n---\n" + body)`
  is a pure function of canonical inputs → identical bytes →
  identical digest.
- Every `context.json` write is canonical and atomic with
  parent-fsync → identical durable byte sequence.
- Step idempotency makes resume operations no-ops on already-
  completed steps → identical history modulo `ts`.
- Replay recomputes the full-artifact hash, validates the FSM,
  validates monotonicity, and validates step sequence —
  identical outcome on identical input.
- Skill decisions read agent outputs only, never `context.json`
  or replay/drift reports → decision multiset identical with or
  without §v3.1.

### v3.1 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`, the
multiset of skill decisions, gate verdicts, IEG tier labels, and
QGS scores produced with §v3.1 present equals the multiset
produced with §v3.1 absent (assuming §v3 is otherwise present).
The §v3.1 hardening is a pure persistence-and-validation
strengthening; it never enters the decision pillar.

## Execution Artifact System v3.2 (deterministic canonicalization + logical clock + artifact cohesion)

§v3.2 closes three residual gaps that survived §v3.1:
canonicalization ambiguity, timestamp-based ordering
instability, and absence of artifact-graph cohesion validation.
**§v3.2 changes nothing in stages, gates, agents, IEG tiers,
QGS scoring, or any skill verdict.** Gate 1 still fires only on
the literal `APPROVED MACRO PLAN`.

The schema-level reference is `contracts.md §12.23–§12.28`.
This section is the operational source of truth.

Authority order (unchanged):
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

### Canonical Function — Strict Definition (CRITICAL)

The canonical function is pinned to a single byte-deterministic
specification. For every JSON value `J`:

- **Encoding.** UTF-8, no BOM. Line endings are LF (`0x0A`)
  only. The output ends with exactly one trailing LF. No line
  ends in whitespace before the LF.
- **Object keys.** Sorted lexicographically over the **UTF-8
  byte representation** of the key (NOT UTF-16 code-unit order).
  Duplicate keys in input → reject. §v3.2 SUPERSEDES §v3
  reference to UTF-16 ordering.
- **Whitespace.** Hash-input form: NO insignificant whitespace
  outside JSON string literals. Human-readable form
  (`context.json` on disk): two-space indent per nesting
  level, one key-value pair per line, no trailing whitespace,
  one LF at EOF. **Hashing always uses the hash-input form.**
- **Numbers.** Integers without leading `+`, decimal point, or
  exponent. `-0` serialized as `0`. Floats in shortest
  round-trip IEEE-754 form (no trailing zeros, no leading zero
  before fractional `.`, no exponent unless |value| < 1e-6 or
  >= 1e21, in which case lowercase `e` form). `NaN` /
  `±Infinity` / locale separators FORBIDDEN. Decimal separator
  is always `.`.
- **Strings.** Per RFC 8259 with shortest standard escape for
  `"`, `\`, and U+0000–U+001F (`\"`, `\\`, `\b`, `\f`, `\n`,
  `\r`, `\t`, or lowercase `\uXXXX`). All other code points
  emitted literally in UTF-8 (NEVER `\uXXXX`-escaped).
  Lone surrogates FORBIDDEN. Strings are normalized to **NFC**
  before serialization.
- **Booleans / null / arrays.** `true` / `false` / `null`
  lowercase. Array element order preserved verbatim.

**Determinism guarantee.** `canonical(J)` produces a single,
byte-identical UTF-8 sequence on every conforming
implementation, every OS, every runtime, every language. A
non-conforming implementation MUST NOT be used in the v3.2
pipeline.

**Scope.**

- `featureSpecHash = sha256(canonical(FeatureSpec JSON))`.
- `artifactHash` per §v3.1 §12.17, with front-matter JSON in
  §v3.2 hash-input form.
- All context-fragment hashing.
- Artifact body canonicalization (UTF-8, LF, no trailing
  whitespace, single trailing newline).

**Forbidden.** Relying on a runtime's default `JSON.stringify`
/ `json.dumps` / `Newtonsoft.Json` output as canonical.
Locale-dependent number formatting. Trailing zeros for human
readability. Escaping non-ASCII printable characters. CRLF.
BOM under any circumstance.

### Logical Clock for History Ordering (CRITICAL)

Every per-feature `history` entry written under v3.2 carries
an integer `sequence` field:

```json
{
  "ts":        "ISO-8601 UTC",
  "sequence":  42,
  "stage":     "string",
  "event":     "string",
  "hash":      "string | null",
  "iteration": 0,
  "step":      0
}
```

Rules:

- `sequence` is an integer ≥ 1, strictly +1 increment per
  append. The first history entry of any feature has
  `sequence = 1`.
- `sequence` is the **PRIMARY** ordering mechanism for
  replay, drift detection, and FSM reconstruction.
- `ts` is **INFORMATIONAL ONLY** under v3.2: never used for
  ordering, monotonicity, or FSM reconstruction. It may be
  displayed; no decision logic reads it.
- A demote, a drift reset, or a step-skipped-idempotent event
  still gets the next `sequence` value. There is no "silent"
  history append that bypasses the counter.
- §v3.2 SUPERSEDES §v3.1 history monotonicity (which used `ts`
  as the validating predicate). The validating predicate
  under v3.2 is `sequence` strict +1 increment.

**Validation.**

```text
∀ i ∈ [1 .. len(history) - 1] :
    history[i].sequence == history[i-1].sequence + 1
```

- Gap in `sequence` → **Replay Divergence (CRITICAL)**.
  HARD FAIL.
- Duplicate `sequence` → **Replay Divergence (CRITICAL)**.
  HARD FAIL.
- Missing `sequence` field on any v3.2 entry →
  **Context Drift (CRITICAL)**. HARD FAIL.

**Replay reads `stage` values in the order given by
`sequence`, NOT by `ts`.**

`sequence` is a persistence-layer construct only. It MUST
NOT influence any skill verdict, gate predicate, score, or
tier label. Removing the field from every v3.2 history entry
yields identical governance behavior.

### Artifact Cohesion Validation (CRITICAL)

For every `ExecutionLogs/{FeatureId}/` tree, the following
MUST hold simultaneously:

**R1 — Uniform FeatureId.** Every artifact's front-matter
`featureId` equals the directory's `{FeatureId}`. No
cross-feature contamination.

**R2 — Contiguous iterations.** For each plan family
(MacroPlans, MicroPlans, ExecutionPlans), the set of
on-disk iteration numbers MUST equal `{1, 2, …, max}` —
1-based, no gaps. Empty family directories are vacuously OK.

**R3 — No orphan artifacts.**

- A MicroPlan whose `parentHash` does not resolve to an
  on-disk MacroPlan in the same tree is an orphan.
- An ExecutionPlan whose `parentHash` does not resolve to an
  on-disk MicroPlan in the same tree is an orphan.
- A step log whose `parentHash` does not resolve to an
  on-disk ExecutionPlan in the same tree (AND match
  `bindings.executionHash` at write time) is an orphan.

**R4 — Step-log binding exactness.** Every step log's
`parentHash` MUST equal exactly one ExecutionPlan iteration
hash on disk in the same tree. Cross-plan contamination
(step log bound to a superseded ExecutionPlan iteration when
the active plan is newer) is FORBIDDEN.

**R5 — Directory purity.** No file under
`ExecutionLogs/{FeatureId}/` may carry a `featureId` other
than `{FeatureId}` in its front-matter. No subdirectory may
contain artifacts belonging to a different feature.
Mixed-feature directories are FORBIDDEN. Drift-archived
directories matching the `{FeatureId}.drift-{ISO8601}/`
name pattern are excluded from this check.

**R6 — Step quad cohesion.** For every step number `X`,
the four quad files share the same `parentHash` and
`featureId`. A divergent `parentHash` within the same quad →
**Binding Drift (CRITICAL)**.

**Severity.** Every cohesion violation is **CRITICAL**. HARD
FAIL. NO auto-repair, NO inference, NO orphan rebinding.

| Violation | DriftReport Drift Type |
|-----------|------------------------|
| R1, R5    | Context                |
| R2        | Missing Artifact       |
| R3, R4, R6 | Binding               |

**Recovery.** Always explicit user input. Either:

- emit a fresh iteration up the chain (new front-matter
  hash, new bindings) — orphans remain on disk as historical
  residue per §v3.1 append-only rule but are no longer the
  active binding, OR
- re-activate with a fresh FeatureSpec, archiving the entire
  `ExecutionLogs/{FeatureId}/` tree per §v3 HARD RESET.

### v3.2 Validation Flow (extends §v3.1)

```text
1.  Load context.json (READ).
2.  Validate against v2 invariants.
3.  Validate hashAlgorithm consistency (artifact ↔ context).
4.  Compute FeatureSpecHash; compare with stored.
    IF mismatch → §v3 HARD RESET; persist via atomic write; STOP.
5.  Run drift checks on existing artifacts and bindings.
6.  Validate sequence continuity (§v3.2). [REPLACES ts ordering]
7.  Validate stage FSM (reads stages by sequence).
8.  Validate step sequence completeness.
9.  Validate full-artifact hash (front-matter without `hash`
    + body) for every artifact.
10. Validate artifact cohesion (R1–R6, §v3.2). [NEW]
11. (Optional) On user request OR advisory trigger, run
    Replay Engine (cohesion + sequence checks included).
12. Proceed with stage-driven dispatch per §v2.
```

Any CRITICAL drift at steps 3–10 → HARD FAIL; emit
`DriftReport`; STOP.

**Order is fixed.** Each step assumes the previous held.
Cohesion is last among validations because it is the most
expensive (graph-level) and only meaningful after all
per-artifact checks pass.

### v3.2 Replay Validation Additions

Beyond §v3.1, replay MUST validate:

- **Sequence continuity** — strict +1 increment across the
  history array; no gaps, no duplicates.
- **FSM by sequence** — stage transitions reconstructed in
  the order given by `sequence`, not by `ts`.
- **Cohesion R1–R6** — every rule, every artifact, every
  iteration in the tree.

Each failure produces a CRITICAL drift entry per the §v3
DriftReport schema. No new Drift Type enum value is
introduced; cohesion violations map onto existing values
(Context, Missing Artifact, Binding) per the table above.

### v3.2 Invariants (MUST hold)

1. **Canonical determinism** — `canonical(J)` produces a
   single byte-identical UTF-8 sequence across all
   conforming implementations. No runtime-default JSON
   serializer is acceptable.
2. **Logical-clock authority** — `sequence` is the sole
   ordering authority for history; `ts` is informational.
3. **Sequence continuity** — every per-feature `history`
   array is a strict +1 increment sequence from 1 to N.
4. **Graph cohesion** — every `ExecutionLogs/{FeatureId}/`
   tree satisfies R1–R6 simultaneously.
5. **No decision-layer contamination** — none of canonical,
   sequence, or cohesion ever appears in a skill verdict,
   gate predicate, score, or tier label.

### v3.2 Anti-Patterns (FORBIDDEN)

The orchestrator MUST NOT:

- Re-define existing v3 / v3.1 hash logic (§v3.2 only
  tightens canonicalization scope; it does not alter which
  fields are hashed).
- Modify any v3.1 rule (§v3.2 supersedes §v3.1
  monotonicity-by-`ts` and §v3.1 UTF-16 key ordering only;
  every other v3.1 rule is preserved verbatim).
- Treat `ts` as authority for ordering anywhere.
- Auto-fix sequence gaps or duplicates by renumbering.
- Auto-fill iteration gaps to satisfy R2.
- Auto-rebind orphan artifacts to the nearest live parent.
- Rename or move artifacts across feature trees to "fix"
  R1 / R5 violations.
- Infer missing artifacts from neighboring iterations.
- Weaken any HARD FAIL semantics to WARN for "convenience."

### v3.2 Determinism Proof (sketch)

For any pair of runs `R1`, `R2` with identical
`(FeatureSpec, user-instruction sequence)` and an empty
initial `ExecutionLogs/{FeatureId}/`:

- `canonical(input)` produces byte-identical UTF-8 across
  `R1`, `R2` by §v3.2 specification.
- `featureSpecHash` and every `artifactHash` are pure
  functions of canonical inputs → identical digest across
  `R1`, `R2`.
- Every history entry receives a deterministic `sequence`
  via strict +1 increment from a fresh feature start →
  identical `sequence` series across `R1`, `R2` (modulo
  `ts`, which is non-authoritative).
- FSM reconstruction reads `stage` by `sequence` → identical
  FSM trace across `R1`, `R2`.
- Cohesion (R1–R6) is a graph-level pure function of the
  on-disk artifact set → identical verdict across `R1`, `R2`.
- Skill decisions read agent outputs only, never
  `context.json`, `sequence`, or cohesion verdicts →
  decision multiset identical with or without §v3.2.

### v3.2 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`, the
multiset of skill decisions, gate verdicts, IEG tier labels,
and QGS scores produced with §v3.2 present equals the
multiset produced with §v3.2 absent (assuming §v3.1 is
otherwise present). The §v3.2 hardening is a strict
canonicalization-and-cohesion strengthening; it never enters
the decision pillar.

Concretely:

- The canonical function tightens hash determinism — it
  changes which inputs are accepted as canonical, but does
  not alter which decisions skills emit on canonical inputs.
- The logical clock replaces `ts` as the ordering authority
  — it changes which traces validate, but not which
  decisions skills emit on validating traces.
- Cohesion adds a graph-level structural check — it rejects
  malformed artifact trees, but does not alter which
  decisions skills emit on well-formed trees.

Removing §v3.2 yields identical governance behavior to
§v3.1, assuming all artifacts under inspection were already
canonical, sequence-coherent, and graph-cohesive.

## Execution Artifact System v3.3 (canonical equivalence + single-writer + R7 + deterministic traversal)

§v3.3 closes four residual formal-consistency gaps that
survived §v3.2: canonical equivalence, single-writer
guarantees, FeatureSpec semantic consistency at the cohesion
layer, and deterministic traversal in replay. **§v3.3 changes
nothing in stages, gates, agents, IEG tiers, QGS scoring, or
any skill verdict.** Gate 1 still fires only on the literal
`APPROVED MACRO PLAN`. **No new Drift Type enum value is
introduced.**

The schema-level reference is `contracts.md §12.29–§12.34`.
This section is the operational source of truth.

Authority order (unchanged):
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

### Canonical Equivalence Invariant (CRITICAL)

For any two JSON values `J1`, `J2`:

```text
If J1 ≡ J2 under RFC 8259 semantic equivalence,
then canonical(J1) == canonical(J2)
       (byte-identical UTF-8 sequence).
```

Implications (mandatory, satisfied by §v3.2 §12.23):

- **Numeric normalization.** `1 ≡ 1.0 ≡ 1.000 ≡ 1e0` →
  identical canonical form (integers without decimal /
  exponent; floats in shortest IEEE-754 round-trip).
- **Object key ordering.** Insertion-order variance is
  eliminated by UTF-8 byte-order key sort.
- **String normalization.** NFD vs NFC vs mixed → collapsed
  via NFC normalization. Equivalent escape vs literal forms
  collapse via shortest-escape policy.

§v3.3 is an **invariant over §v3.2 §12.23**, not a
redefinition. It clarifies the contract that §12.23's rules
already imply.

A non-conforming implementation (any pair of equivalent
inputs producing different canonical bytes) → **Hash Drift
(CRITICAL)**. HARD FAIL.

**Forbidden.** Treating §v3.3 canonical equivalence as a
relaxation of §v3.2 (it is strictly a tightening). Using a
serializer that produces different bytes for
`{"a":1,"b":2}` vs `{"b":2,"a":1}`, or `1` vs `1.0`, or NFD
vs NFC strings.

### Single-Writer Invariant (CRITICAL)

For every `FeatureId`, AT MOST ONE active writer may append
to:

- the per-feature entry `context.json#features[FeatureId]`,
- any path under `ExecutionLogs/{FeatureId}/`.

Concurrent write attempts to the same `FeatureId` are
FORBIDDEN.

This is a **logical invariant**, not a runtime
synchronization feature. v3.3 introduces NO locks, NO file-
based mutexes, NO advisory locking, NO leases. Enforcement
is by detection at validation time.

**Detection signals** (mapped to existing Drift Types):

| Signal                                                | Drift Type        |
|-------------------------------------------------------|-------------------|
| Duplicate `sequence`                                  | Replay Divergence |
| Out-of-order `sequence` append                        | Replay Divergence |
| Conflicting step quad `parentHash`                    | Binding           |
| Duplicate step file for same step `X`                 | Replay Divergence |

All single-writer detections → **HARD FAIL**. NO auto-repair,
NO last-writer-wins, NO concurrent-merge.

**Recovery.** Always explicit user input: identify and
disable the second writer; either accept the persisted
history as-of the latest consistent `sequence` (without
deleting on-disk artifacts; append-only §v3 §12.13 holds) OR
re-activate with a fresh FeatureSpec (§v3 HARD RESET).

**Forbidden.** Locks, file-mutexes, leases, or any runtime
concurrency primitive. Last-writer-wins. Auto-merge of two
divergent histories.

### R7 — FeatureSpec Consistency (CRITICAL)

Extends §v3.2 R1–R6 cohesion rules. The §v3.3 cohesion set
is **R1–R7**.

**R7.** For every artifact in `ExecutionLogs/{FeatureId}/`:

- Each plan artifact (Macro / Micro / ExecutionPlan) and
  each step quad file's front-matter MUST carry a
  `featureSpecHash` field.
- All `featureSpecHash` values across the tree MUST resolve
  to a single value, and that value MUST equal
  `features[FeatureId].featureSpecHash` in `context.json`.

**v3.3 Front-matter shape** (mandatory):

```json
{
  "featureId":       "feat-xxxxxxxxxxxx-yyyy",
  "iteration":       1,
  "hashAlgorithm":   "sha256-v1",
  "featureSpecHash": "sha256(...)",
  "hash":            "sha256(...)",
  "parentHash":      "sha256(...) | null"
}
```

The `hash` field is excluded from its own input per §v3.1
§12.17.2. `featureSpecHash` IS included (full-artifact
hash), so any tampering with the spec-hash claim is itself a
**Hash Drift (CRITICAL)**.

**Validation mapping:**

| Condition                                              | Drift Type | Severity |
|--------------------------------------------------------|------------|----------|
| `featureSpecHash` field missing on any v3.3 artifact   | Context    | CRITICAL |
| Mixed `featureSpecHash` values in one tree             | Context    | CRITICAL |
| Tree spec-hash ≠ `context.featureSpecHash`             | Context    | CRITICAL |

**Forward-only migration.** Pre-v3.3 artifacts (no
`featureSpecHash` front-matter) are flagged as Context Drift
(CRITICAL). Recovery: re-emit affected iteration under v3.3
OR archive-and-rebuild via fresh FeatureSpec activation.

**Forbidden.** Auto-rebinding. Recomputing
`featureSpecHash` from the live FeatureSpec and silently
writing it onto an existing artifact.

### Deterministic Traversal Invariant (CRITICAL)

Replay traversal MUST follow explicit numeric ordering:

| Family                | Ordering                                           |
|-----------------------|----------------------------------------------------|
| MacroPlans            | by `iteration` ASC (numeric, NOT lexicographic)    |
| MicroPlans            | by `iteration` ASC (numeric)                       |
| ExecutionPlans        | by `iteration` ASC (numeric)                       |
| ImplementationLogs    | by step index `X` ASC (numeric)                    |

Numeric: `Iteration-2 < Iteration-10`, NOT lexicographic
`Iteration-10 < Iteration-2`.

**Source of truth.** Iteration / step number from the
filename pattern, cross-checked against front-matter
`iteration` field. Mismatch → **Context Drift (CRITICAL)**.

**Forbidden.** Filesystem enumeration order (`glob`,
`readdir`, `ls`, OS directory listing). Lexicographic string
ordering. `mtime` / `ctime` / `atime` / inode metadata.
Insertion order from non-order-preserving runtime data
structures.

**Replay traversal procedure:**

1. Enumerate files in each family directory.
2. Parse iteration / step number from filename.
3. Sort numerically (ascending).
4. Verify R2 / step continuity.
5. Read front-matter and cross-check the number.

Any departure → non-conforming; non-deterministic replay
output. Detection via R2 / §v3.1 §12.19.4 / filename-vs-
front-matter mismatch.

### v3.3 Validation Flow (extends §v3.2)

```text
1.   Load context.json (READ).
2.   Validate against v2 invariants.
3.   Validate hashAlgorithm consistency.
4.   Compute FeatureSpecHash; compare with stored.
5.   Run drift checks on existing artifacts and bindings.
5.1  Validate canonical equivalence (v3.3).        [NEW]
6.   Validate sequence continuity (v3.2).
6.1  Validate single-writer invariant (v3.3).      [NEW]
7.   Validate stage FSM (reads stages by sequence).
8.   Validate step sequence completeness.
9.   Validate full-artifact hash.
10.  Validate artifact cohesion (R1–R7, v3.2 + v3.3). [MODIFIED]
11.  (Optional) Run Replay Engine; traversal MUST follow
     v3.3 deterministic ordering.                   [MODIFIED]
12.  Proceed with stage-driven dispatch per v2.
```

Any CRITICAL drift at steps 3–10 → HARD FAIL; emit
`DriftReport`; STOP.

### v3.3 Replay Validation Additions

Beyond §v3.2, replay MUST:

- Verify the `canonical(...)` implementation passes the
  equivalence test vector (§v3.3 canonical equivalence).
- Detect single-writer violations from the existing
  `sequence` array and step quad set (§v3.3 single-writer).
- Validate R7 in addition to R1–R6 (§v3.3 R7).
- Traverse all four artifact families in numeric order
  (§v3.3 deterministic traversal).

Each failure produces a CRITICAL drift entry per the §v3
DriftReport schema. **No new Drift Type enum value is
introduced.**

### v3.3 Invariants (MUST hold)

1. **Canonical equivalence** — semantic equivalence under
   RFC 8259 implies canonical byte equality.
2. **Single-writer** — at most one active writer per
   FeatureId; violations detected, never auto-resolved.
3. **R7 FeatureSpec consistency** — all artifacts in a tree
   share a single `featureSpecHash` matching the context.
4. **Deterministic traversal** — replay ordering is numeric
   over `iteration` / step number; never filesystem-native.
5. **No decision-layer contamination** — none of v3.3
   appears in any skill verdict, gate predicate, score, or
   tier label.

### v3.3 Anti-Patterns (FORBIDDEN)

The orchestrator MUST NOT:

- Introduce locks, file-mutexes, leases, or any runtime
  concurrency primitive.
- Modify the hash algorithm (§v3.1 `sha256-v1` is unchanged).
- Redefine canonicalization rules (§v3.2 §12.23 is
  unchanged; v3.3 only adds the equivalence invariant).
- Introduce a new Drift Type enum value.
- Rely on timestamps for ordering anywhere.
- Auto-repair canonical-equivalence failures.
- Auto-resolve single-writer conflicts.
- Auto-rebind R7 violations.
- Use filesystem enumeration order for replay traversal.

### v3.3 Determinism Proof (sketch)

For any pair of runs `R1`, `R2` with identical
`(FeatureSpec, user-instruction sequence)` and identical
on-disk artifacts:

- Canonical equivalence guarantees that any pair of
  equivalent inputs hashes identically across `R1`, `R2`.
- Single-writer detection is a pure function of the on-disk
  history array → identical verdict across `R1`, `R2`.
- R7 is a pure function of the on-disk artifact set's
  `featureSpecHash` values → identical verdict.
- Deterministic traversal pins replay ordering to numeric
  `iteration` / step values → identical traversal sequence
  across filesystems.
- Skill decisions read agent outputs only, never v3.3
  fields → decision multiset identical with or without
  §v3.3.

### v3.3 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`,
the multiset of skill decisions, gate verdicts, IEG tier
labels, and QGS scores produced with §v3.3 present equals
the multiset produced with §v3.3 absent (assuming §v3.2 is
otherwise present). The §v3.3 hardening is a strict
formal-consistency strengthening; it never enters the
decision pillar.

Removing §v3.3 yields identical governance behavior to
§v3.2, assuming all artifacts under inspection were already
canonically-equivalent, single-writer-coherent,
spec-consistent, and traversal-ordered.

## Execution Artifact System v3.3.1 (enforcement: canonical execution + writer fingerprint + spec binding + iteration continuity)

§v3.3.1 closes four enforcement gaps in §v3.3: rules that
were **declared** as invariants but not actively executed.
**§v3.3.1 changes nothing in stages, gates, agents, IEG
tiers, QGS scoring, or any skill verdict.** Gate 1 still
fires only on the literal `APPROVED MACRO PLAN`. **No new
Drift Type enum value is introduced.**

The schema-level reference is `contracts.md §12.35–§12.40`.
This section is the operational source of truth.

Authority order (unchanged):
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

### Canonical Validation Execution (CRITICAL)

Step 5.2 of the v3.3.1 validation flow MUST actively
execute the canonical equivalence test vector. **Not
optional. Not advisory.**

The test vector MUST include, at minimum:

- **Numeric equivalence.** `(1, 1.0)`, `(1, 1e0)`,
  `(0.1, 1e-1)` — each pair canonicalizes to byte-identical
  output.
- **Key ordering variance.** `({"a":1,"b":2}, {"b":2,"a":1})`
  — canonicalizes to byte-identical output.
- **Unicode normalization.** A NFD vs NFC pair for the same
  Unicode string (e.g. `"é"` as `U+0065 U+0301` vs
  `U+00E9`) — canonicalizes to byte-identical output.

Failure conditions:

| Condition                                  | Drift Type | Severity |
|--------------------------------------------|------------|----------|
| Step 5.2 not executed at all               | Context    | CRITICAL |
| Test vector mismatch on any required pair  | Hash       | CRITICAL |

Both → HARD FAIL.

**Forbidden.** Treating §v3.3.1 step 5.2 as advisory.
Subsetting required pairs. Conditionally skipping execution.
Caching the test-vector outcome across runs (per-activation
execution required).

### Writer Fingerprint Invariant (CRITICAL)

Each execution of the orchestrator for a given `FeatureId`
MUST bind to a single writer fingerprint:

```text
writerFingerprint = sha256(canonical(
  {
    "runtimeId": "string — process / runtime instance id",
    "sessionId": "string — orchestrator session id"
  }
))
```

- `runtimeId` and `sessionId` MUST be stable for the
  lifetime of any contiguous write sequence and MUST change
  between independent runtime / session boundaries.
- The exact source is implementation-dependent (process
  start UUID, container ID, CLI invocation UUID, etc.); the
  contract is stability-within-session and
  uniqueness-across-sessions.

**Persistence.** Per-feature context entry adds:

```json
{
  "writerFingerprint": "string — sha256 hex"
}
```

- Set on the first persistence point of a feature
  (typically Macro Plan iteration 1 emission).
- MUST remain constant across the entire `sequence`
  history.
- Every subsequent persistence point MUST verify recomputed
  == stored.

**Validation (step 6.2).** Recompute fingerprint; compare
with stored. Mismatch → **Replay Divergence (CRITICAL)**.
Missing field on v3.3.1 entry → **Context (CRITICAL)**.
Both → HARD FAIL.

**Recovery.** Always explicit user input — disable the
second writer; either accept persisted history or trigger
fresh-FeatureSpec HARD RESET.

**Forbidden.** Locks, file-mutexes, leases, or any runtime
concurrency primitive (writerFingerprint is detection, NOT
synchronization). Recomputing the fingerprint from a stable
seed shared across writers. Insufficient-entropy fingerprint
sources. Silent overwrite on mismatch.

§v3.3.1 EXTENDS §v3.3 single-writer invariant: the four
existing detection signals remain authoritative; the
fingerprint adds a fifth signal that catches silent
interleaving.

### FeatureSpec Binding (CRITICAL)

```text
features[FeatureId].featureSpecHash
  ==
  sha256(canonical(FeatureSpec used to generate
                   MacroPlan iteration 1))
```

Rules:

- Set on first persistence point that authors MacroPlan
  iteration 1.
- **Frozen** thereafter: no recomputation, no update, no
  recompute-and-rewrite path.
- Cryptographically bound to the spec that authored the
  trace, not the spec currently in hand.

**Three-way cross-check** (validation step 4):

1. Recompute `current = sha256(canonical(currentFeatureSpec))`.
2. Read `stored = features[FeatureId].featureSpecHash`.
3. Read `iter1.featureSpecHash` from MacroPlan iteration 1
   front-matter.
4. Validate:
   - `iter1.featureSpecHash == stored` (else FeatureSpec
     Drift CRITICAL).
   - `current == stored` (else §v3 §12.4 HARD RESET).

**Cryptographic binding.** §v3.1 full-artifact hash covers
the front-matter `featureSpecHash` field, so any tampering
produces Hash Drift. The three-way cross-check (context ↔
iter 1 front-matter ↔ recomputed) makes silent rewrite
detectable.

**Forbidden.** Recomputing `featureSpecHash` after iter 1
exists and silently writing onto context. Skipping the
iter-1-vs-context cross-check. Weakening HARD FAIL to WARN
on `featureSpecHash` mismatch. Bypassing §v3 §12.4 HARD
RESET on drift.

§v3.3.1 SUPERSEDES §v3.3 R7 with respect to **origin
binding**: R7 ensures uniformity within a tree; §v3.3.1
ensures the uniform value is bound to the spec that
generated iteration 1. Both rules remain in force.

### Iteration Continuity Invariant (CRITICAL)

For every plan family in `ExecutionLogs/{FeatureId}/`
(MacroPlans, MicroPlans, ExecutionPlans):

```text
S_family = { N : artifact named
                 {FeatureId}-{Family}-Iteration-{N}.md
                 exists }
S_family == {1, 2, ..., max(S_family)}  (1-based, contiguous)
```

Empty families are vacuously satisfied. **Independent
validation step (10.1)**, run AFTER cohesion (step 10) so
that an implementation skipping §v3.2 R2 inside cohesion
still hits this gate.

Validation procedure:

1. Enumerate filenames in each family directory.
2. Parse iteration numbers from filename pattern.
3. Build set S of distinct numbers.
4. Verify `S == {1..max(S)}`.
5. Cross-check filename N == front-matter `iteration`
   (already required by §v3.3 §12.32.3; reaffirmed).

Mapping (existing Drift Types):

| Condition                                       | Drift Type | Severity |
|-------------------------------------------------|------------|----------|
| Missing iteration in family (gap)               | Context    | CRITICAL |
| Duplicate iteration filename                    | Context    | CRITICAL |
| Filename ↔ front-matter iteration mismatch      | Context    | CRITICAL |

All → HARD FAIL.

**Forbidden.** Auto-renumbering iterations. Auto-deleting
duplicate iteration files. Tolerating a single-iteration
gap as "probably an in-progress refinement."

§v3.3.1 EXTENDS §v3.2 R2 with an independent validation
gate. §v3.2 R2 remains in force inside cohesion validation;
§v3.3.1 step 10.1 ensures continuity is checked even if R2
is skipped.

### v3.3.1 Validation Flow (extends §v3.3)

```text
1.    Load context.json (READ).
2.    v2 invariants.
3.    hashAlgorithm consistency.
4.    FeatureSpecHash compare — context AND iter 1 cross-check.
                                                       [STRENGTHENED]
5.    Drift checks.
5.1   Canonical equivalence (declared, v3.3).
5.2   Canonical equivalence test vector execution (v3.3.1).
                                                       [NEW]
6.    Sequence continuity.
6.1   Single-writer invariant (v3.3).
6.2   Writer fingerprint (v3.3.1).                     [NEW]
7.    Stage FSM (by sequence).
8.    Step sequence completeness.
9.    Full-artifact hash.
10.   Cohesion R1–R7 (v3.2 + v3.3).
10.1  Iteration continuity per family (v3.3.1).        [NEW]
11.   (Optional) Replay; numeric traversal.
12.   Stage-driven dispatch.
```

Any CRITICAL drift at steps 3, 4, 5, 5.1, 5.2, 6, 6.1, 6.2,
7, 8, 9, 10, or 10.1 → HARD FAIL; emit `DriftReport`; STOP.

### v3.3.1 Replay Validation Additions

Beyond §v3.3, replay MUST:

- Execute the canonical equivalence test vector (step 5.2).
- Verify writerFingerprint stability across the persisted
  sequence (step 6.2).
- Cross-check `featureSpecHash` between context and
  MacroPlan iteration 1 front-matter (step 4).
- Validate iteration continuity per plan family
  (step 10.1).

Each failure produces a CRITICAL drift entry per the §v3
DriftReport schema. **No new Drift Type enum value is
introduced.**

### v3.3.1 Invariants (MUST hold)

1. **Canonical execution** — step 5.2 actively executes a
   test vector covering numeric, key-order, and Unicode
   normalization equivalence on every activation.
2. **Writer fingerprint stability** — `writerFingerprint`
   is set once and verified on every subsequent persistence
   point.
3. **FeatureSpec origin binding** — `featureSpecHash` is
   frozen at MacroPlan iter 1 emission and three-way
   cross-checked thereafter.
4. **Iteration continuity gate** — independent validation
   ensures plan families are contiguous from 1 to N.
5. **No decision-layer contamination** — none of v3.3.1
   appears in any skill verdict, gate predicate, score, or
   tier label.

### v3.3.1 Anti-Patterns (FORBIDDEN)

The orchestrator MUST NOT:

- Introduce locks, file-mutexes, leases, or any runtime
  concurrency primitive.
- Change the hash algorithm (§v3.1 `sha256-v1` unchanged).
- Modify canonicalization definition (§v3.2 §12.23 and
  §v3.3 §12.29 unchanged; v3.3.1 only adds enforcement).
- Introduce new Drift Type enum values.
- Auto-repair canonical, fingerprint, spec-binding, or
  continuity violations.
- Use timestamps for ordering anywhere.
- Read v3.3.1 fields from any agent or skill.
- Subset or skip the canonical-equivalence test vector.
- Recompute and silently rewrite `featureSpecHash` after
  iter 1 exists.
- Tolerate a single fingerprint mismatch as "probably
  benign restart."

### v3.3.1 Determinism Proof (sketch)

For any pair of runs `R1`, `R2` with identical
`(FeatureSpec, user-instruction sequence)` and identical
on-disk artifacts (same `runtimeId`, same `sessionId` is
NOT required across `R1` and `R2`; the fingerprint check
runs only WITHIN a sequence, not ACROSS independent runs):

- Canonical execution (step 5.2) on identical inputs
  yields identical pass/fail across runs.
- writerFingerprint comparison reads only the persisted
  history sequence; identical persisted history →
  identical pass verdict.
- FeatureSpec binding compares identical inputs (same
  FeatureSpec, same iter 1 front-matter) → identical
  verdict.
- Iteration continuity is a pure function of the on-disk
  filename set → identical verdict.
- Skill decisions read agent outputs only, never v3.3.1
  fields → decision multiset identical with or without
  §v3.3.1.

### v3.3.1 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`,
the multiset of skill decisions, gate verdicts, IEG tier
labels, and QGS scores produced with §v3.3.1 present
equals the multiset produced with §v3.3.1 absent (assuming
§v3.3 is otherwise present). The §v3.3.1 hardening is a
strict execution-enforcement strengthening; it never
enters the decision pillar.

Removing §v3.3.1 yields identical governance behavior to
§v3.3, assuming all artifacts under inspection were
already canonically-equivalent, single-writer-coherent,
spec-bound, and iteration-contiguous.

## Execution Artifact System v3.3.2 (formal-correctness hardening: canonical completeness + writer instance disambiguation + iteration uniqueness + FeatureSpec semantic stability)

§v3.3.2 is the **formal-correctness hardening** over
§v3.3.1. It is **append-only**, **non-disruptive**, and
**fully removable**. It modifies NO prior invariant,
adds NO new Drift Type, introduces NO locks or
coordination primitives, and reads NO field from any
agent or skill.

The corresponding constitutional anchor lives in
`.claude/orchestration/contracts.md §§12.41–12.46`. Authority
order remains:
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

### Canonical Completeness Invariant (CRITICAL)

`canonical()` MUST be:

- total over the valid JSON domain,
- recursively closed,
- invariant under numeric normalization (IEEE-754 edge
  cases including `-0`), arbitrary key permutations,
  nested object structures, and Unicode normalization
  (NFD/NFC).

The §v3.3.1 test vector is **necessary but not sufficient**.
A conforming implementation MUST satisfy completeness as a
property, not merely pass the fixed pairs.

| Failure                                       | Drift Type | Severity |
|-----------------------------------------------|------------|----------|
| Partial domain handling                       | Context    | CRITICAL |
| Non-recursive canonicalization                | Hash       | CRITICAL |

**Forbidden:** relying solely on test-vector coverage;
shallow canonicalization that handles only top-level keys
or values.

### Writer Instance Disambiguation (CRITICAL)

`writerFingerprint` is extended to embed an instance-level
identifier that distinguishes coordinated writers within
the same `(runtimeId, sessionId)`:

```text
writerInstanceId = sha256(runtimeId + sessionId + executionId)

writerFingerprint = sha256(canonical({
  "runtimeId":        "...",
  "sessionId":        "...",
  "writerInstanceId": "..."
}))
```

Rules:

- `writerInstanceId` MUST be unique per execution.
- `writerFingerprint` MUST remain constant across the
  feature `sequence` history.
- A mismatch on a subsequent persistence point → Replay
  Divergence (CRITICAL); HARD FAIL.

**No locks. No mutexes. No leases.** Detection extends
§v3.3.1 with instance-level entropy and closes the
"same-session multi-writer" silent-interleaving path.

| Failure                                              | Drift Type        |
|------------------------------------------------------|-------------------|
| `writerFingerprint` mismatch (instance-disambiguated) | Replay Divergence |
| `writerInstanceId` omitted from fingerprint input    | Context           |
| `executionId` reused across concurrent writers       | Replay Divergence |

**Forbidden:** reuse of `executionId` across concurrent
writers; omission of `writerInstanceId`; stable seed
shared across writers.

### Iteration Uniqueness Invariant (CRITICAL)

For each iteration `N` in any plan family:

- exactly ONE artifact MUST exist for iteration N,
- exactly ONE full-artifact hash MUST represent iteration
  N,
- the parentHash chain MUST be linear (no fork, no merge,
  no DAG).

This is an independent gate above §v3.3.1 continuity:
continuity ensures no gaps; uniqueness ensures no
branches. A tree may be contiguous yet still violate
uniqueness if an iteration was forked.

| Failure                                              | Drift Type | Severity |
|------------------------------------------------------|------------|----------|
| Multiple artifacts at iteration N                    | Binding    | CRITICAL |
| Same iteration N, different full-artifact hash       | Binding    | CRITICAL |
| parentHash chain non-linear (fork or merge)          | Binding    | CRITICAL |

**Forbidden:** parallel iteration branches; duplicate
iteration files with different content; merge nodes;
auto-resolution of forks (detection-only, recovery is
explicit user input).

### FeatureSpec Semantic Stability (CRITICAL)

FeatureSpec MUST satisfy:

- strongly-typed schema,
- no implicit numeric coercion (`1 ≠ 1.0` unless schema
  explicitly defines them as equivalent),
- no lossy normalization,
- no string/number equivalence at semantic-bearing
  positions,
- structural equality MUST imply semantic equality.

Hash equality (§v3.3.1 §12.37) is **necessary but not
sufficient** for semantic equivalence. §v3.3.2 closes the
gap by promoting the binding from "hash-equal" to
"hash-equal AND semantically equivalent."

| Failure                                              | Drift Type        | Severity |
|------------------------------------------------------|-------------------|----------|
| FeatureSpec schema violation                         | Context           | CRITICAL |
| Implicit numeric coercion accepted                   | FeatureSpec Drift | CRITICAL |
| Lossy normalization (string/number collapsed)        | FeatureSpec Drift | CRITICAL |

**Forbidden:** treating hash equality as sufficient
evidence of semantic equivalence; permitting implicit
numeric coercion; permitting string/number equivalence at
semantic-bearing positions; permitting lossy Unicode
normalization that collapses semantically distinct
codepoint sequences.

### v3.3.2 Validation Flow (extends §v3.3.1)

```text
1.    Load context.json (READ).
2.    v2 invariants.
3.    hashAlgorithm consistency.
4.    FeatureSpecHash compare — context AND iter 1 cross-check.
4.1   FeatureSpec semantic stability validation.       [NEW v3.3.2]
5.    Drift checks.
5.1   Canonical equivalence (declared, v3.3).
5.2   Canonical equivalence test vector execution (v3.3.1).
5.3   Canonical completeness validation.               [NEW v3.3.2]
6.    Sequence continuity.
6.1   Single-writer invariant (v3.3).
6.2   Writer fingerprint (v3.3.1).
6.3   writerInstanceId validation.                     [NEW v3.3.2]
7.    Stage FSM (by sequence).
8.    Step sequence completeness.
9.    Full-artifact hash.
10.   Cohesion R1–R7 (v3.2 + v3.3).
10.1  Iteration continuity per family (v3.3.1).
10.2  Iteration uniqueness validation.                 [NEW v3.3.2]
11.   (Optional) Replay; numeric traversal.
12.   Stage-driven dispatch.
```

Any CRITICAL drift at steps 4.1, 5.3, 6.3, or 10.2
→ HARD FAIL; emit `DriftReport`; STOP.

### v3.3.2 Replay Validation Additions

Beyond §v3.3.1, replay MUST:

- Confirm `canonical()` is total, recursively closed, and
  invariant over the four properties of §12.41.2 (step 5.3).
- Verify `writerInstanceId` participates in the persisted
  `writerFingerprint` (step 6.3).
- Verify iteration uniqueness and parentHash linearity
  per family (step 10.2).
- Verify FeatureSpec semantic stability against the
  declared schema (step 4.1).

Each failure produces a CRITICAL drift entry per the §v3
DriftReport schema. **No new Drift Type enum value is
introduced.**

### v3.3.2 Invariants (MUST hold)

1. **Canonical completeness** — `canonical()` is total,
   recursively closed, and invariant under numeric,
   key-ordering, nested-structure, and Unicode
   normalization. Test vector is necessary, not sufficient.
2. **Writer instance disambiguation** — `writerFingerprint`
   embeds `writerInstanceId`, eliminating same-session
   multi-writer ambiguity without locks.
3. **Iteration uniqueness + linearity** — every iteration
   N has exactly one artifact and one hash; parentHash
   chain is strictly linear.
4. **FeatureSpec semantic stability** — schema is
   strongly-typed; no implicit coercion; no lossy
   normalization; structural equality implies semantic
   equality.
5. **No decision-layer contamination** — none of v3.3.2
   appears in any skill verdict, gate predicate, score, or
   tier label.

### v3.3.2 Anti-Patterns (FORBIDDEN)

The orchestrator MUST NOT:

- Modify the canonical definition (§12.23 / §12.29
  unchanged; v3.3.2 only adds completeness as a property).
- Change the hash algorithm (§v3.1 `sha256-v1` unchanged).
- Introduce locks, file-mutexes, leases, or any runtime
  concurrency primitive.
- Introduce new Drift Type enum values.
- Auto-repair completeness, instance-disambiguation,
  uniqueness, or semantic-stability violations.
- Reuse `executionId` across concurrent writers.
- Tolerate forked iterations as "alternative explorations."
- Treat hash equality alone as proof of semantic
  equivalence.
- Rely solely on the §v3.3.1 test vector to claim
  canonical correctness.

### v3.3.2 Determinism Proof (sketch)

For any pair of runs `R1`, `R2` with identical
`(FeatureSpec, user-instruction sequence)` and identical
on-disk artifacts:

- Canonical completeness (step 5.3) is a property
  inspection of the implementation contract; identical
  implementations → identical pass/fail.
- `writerInstanceId` participation in the persisted
  fingerprint is verified against on-disk state;
  identical persisted history → identical verdict.
- Iteration uniqueness reads only filename set and
  full-artifact hashes (§v3.1 §12.17) → pure function of
  on-disk state.
- FeatureSpec semantic stability is a schema-level check
  against an immutable schema declaration → deterministic.
- Skill decisions read agent outputs only, never v3.3.2
  fields → decision multiset identical with or without
  §v3.3.2.

### v3.3.2 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`,
the multiset of skill decisions, gate verdicts, IEG tier
labels, and QGS scores produced with §v3.3.2 present
equals the multiset produced with §v3.3.2 absent (assuming
§v3.3.1 is otherwise present). The §v3.3.2 hardening is a
strict execution-enforcement strengthening; it never
enters the decision pillar.

Removing §v3.3.2 yields identical governance behavior to
§v3.3.1, assuming all artifacts under inspection were
already canonically-complete, instance-disambiguated,
iteration-unique, and semantically-stable.

## Execution Artifact System v3.3.3 (formal-correctness hardening: canonical closure boundary + execution identity + writer identity strengthening + filesystem-independent identity + schema binding + semantic equality)

§v3.3.3 is the **formal-correctness hardening** over
§v3.3.2. It is **append-only**, **non-disruptive**, and
**fully removable**. It modifies NO prior invariant,
adds NO new Drift Type, introduces NO locks or
coordination primitives, and reads NO field from any
agent or skill.

The corresponding constitutional anchor lives in
`.claude/orchestration/contracts.md §§12.47–12.54`.
Authority order remains:
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

### Canonical Closure Boundary (CRITICAL)

`canonical()` is REQUIRED to be total **only within
`canonicalDomain`**:

```text
canonicalDomain = JSON subset satisfying:

- finite depth ≤ MAX_DEPTH (configurable, default fixed)
- numeric domain = IEEE-754 finite numbers ONLY
  (NaN, ±Infinity FORBIDDEN)
- string domain = valid UTF-8, normalized to NFC
- object keys = unique, non-empty, valid UTF-8
- no cyclic structures (implicit)
```

Inputs outside `canonicalDomain` are **rejected at
validation time** as Context (CRITICAL). `MAX_DEPTH` MUST
be a fixed, implementation-declared constant; variation
across activations is FORBIDDEN.

### Execution Identity Hardening (CRITICAL)

```text
executionId MUST satisfy:

- UUID v4 OR sha256-based deterministic ID
- entropy ≥ 122 bits
- unique per execution
- not reused across active feature scope
```

Duplicate `executionId` across active features → Replay
Divergence (CRITICAL). Insufficient entropy → Context
(CRITICAL). Validation step 6.4.

### Writer Identity Strengthening (CRITICAL)

`writerFingerprint` is extended to include `executionId`
directly in the canonical input (in addition to the
transitive cover via `writerInstanceId`):

```text
writerInstanceId = sha256(runtimeId + sessionId + executionId)

writerFingerprint = sha256(canonical({
  "runtimeId":        "...",
  "sessionId":        "...",
  "executionId":      "...",
  "writerInstanceId": "..."
}))
```

Omission of `executionId` from the input → Context
(CRITICAL). Fingerprint mismatch on recompute → Replay
Divergence (CRITICAL). Both → HARD FAIL.

### Filesystem-Independent Iteration Uniqueness (CRITICAL)

Artifact identity is an abstract triple, derived from
**parsed front-matter**, NOT from filename:

```text
artifactIdentity = (featureId, planType, iteration)
```

Filename, path, casing, symlink state, hard-link state,
and Unicode normalization form of the filename MUST NOT
affect identity resolution. Directory enumeration MUST
normalize entries case-insensitively.

| Failure                                              | Drift Type | Severity |
|------------------------------------------------------|------------|----------|
| Multiple artifacts with same artifactIdentity        | Binding    | CRITICAL |
| Symlink escapes family directory                     | Context    | CRITICAL |
| Case-fold ambiguity in directory entries             | Context    | CRITICAL |
| Filename ↔ front-matter inconsistency                | Context    | CRITICAL |

**Forbidden:** identifying artifacts by filename only;
trusting filesystem case-sensitivity to disambiguate
identity; following symlinks beyond the family directory.

### FeatureSpec Schema Binding (CRITICAL)

```text
featureSpecSchemaHash = sha256(canonical(schemaDefinition))
```

Three-way binding (per artifact):

```text
context.featureSpecSchemaHash
  ==
  MacroPlan(iter=1).front-matter.featureSpecSchemaHash
  ==
  sha256(canonical(currentSchemaDefinition))
```

Mismatch → FeatureSpec Drift (CRITICAL). Missing field on
v3.3.3 artifact → Context (CRITICAL). Both → HARD FAIL.
Validation step 4.2.

### Semantic Equality Constraint (CRITICAL)

```text
semanticEquality(specA, specB) holds iff:

- specA.featureSpecSchemaHash == specB.featureSpecSchemaHash
- types at every semantic position match exactly
- no implicit coercion at any position
```

Explicit rules:

```text
1 ≠ 1.0 unless schema explicitly defines equivalence.
"1" ≠ 1 always.
"é" (NFD) ≠ "é" (NFC) at semantic positions where the
  schema does not declare Unicode-normalized equality.
```

Violation → FeatureSpec Drift (CRITICAL); HARD FAIL.
Enforced as part of step 4.1.

### v3.3.3 Validation Flow (extends §v3.3.2)

```text
1.    Load context.json (READ).
2.    v2 invariants.
3.    hashAlgorithm consistency.
4.    FeatureSpecHash compare — context AND iter 1 cross-check.
4.1   FeatureSpec semantic stability validation (v3.3.2).
4.2   FeatureSpec schema hash validation.              [NEW v3.3.3]
5.    Drift checks.
5.1   Canonical equivalence (declared, v3.3).
5.2   Canonical equivalence test vector execution (v3.3.1).
5.3   Canonical completeness validation (v3.3.2).
5.4   Canonical domain boundary validation.            [NEW v3.3.3]
6.    Sequence continuity.
6.1   Single-writer invariant (v3.3).
6.2   Writer fingerprint (v3.3.1).
6.3   writerInstanceId validation (v3.3.2).
6.4   executionId uniqueness validation.               [NEW v3.3.3]
7.    Stage FSM (by sequence).
8.    Step sequence completeness.
9.    Full-artifact hash.
10.   Cohesion R1–R7 (v3.2 + v3.3).
10.1  Iteration continuity per family (v3.3.1).
10.2  Iteration uniqueness validation (v3.3.2).
10.3  Filesystem-independent identity validation.      [NEW v3.3.3]
11.   (Optional) Replay; numeric traversal.
12.   Stage-driven dispatch.
```

Any CRITICAL drift at steps 4.2, 5.4, 6.4, or 10.3
→ HARD FAIL; emit `DriftReport`; STOP.

### v3.3.3 Replay Validation Additions

Beyond §v3.3.2, replay MUST:

- Verify every `canonical()` input was inside
  `canonicalDomain` (step 5.4).
- Verify `executionId` entropy and active-scope
  uniqueness (step 6.4).
- Verify `writerFingerprint` includes `executionId`
  directly in its canonical input.
- Resolve artifact identity from front-matter triples,
  not filenames (step 10.3).
- Verify `featureSpecSchemaHash` three-way binding (step
  4.2).
- Verify formal semantic equality at every comparison
  point (folds into step 4.1).

Each failure produces a CRITICAL drift entry per the §v3
DriftReport schema. **No new Drift Type enum value is
introduced.**

### v3.3.3 Invariants (MUST hold)

1. **Canonical closure** — `canonical()` totality is
   bounded to `canonicalDomain`; inputs outside the
   domain are explicitly rejected.
2. **Execution identity** — `executionId` carries
   ≥ 122 bits of entropy and is globally unique across
   the active feature scope.
3. **Writer identity strengthening** — `executionId`
   appears directly in `writerFingerprint` canonical
   input, alongside `writerInstanceId`.
4. **Filesystem-independent identity** — artifact
   identity is the front-matter triple
   `(featureId, planType, iteration)`, never the
   filename.
5. **Schema binding** — `featureSpecSchemaHash` binds
   the FeatureSpec to its schema in a three-way
   cross-check.
6. **Formal semantic equality** — semantic equality is
   schema-anchored, type-exact, and coercion-free.
7. **No decision-layer contamination** — none of v3.3.3
   appears in any skill verdict, gate predicate, score,
   or tier label.

### v3.3.3 Anti-Patterns (FORBIDDEN)

The orchestrator MUST NOT:

- Modify the canonical definition (§12.23 / §12.29
  unchanged; v3.3.3 only adds the closure boundary).
- Change the hash algorithm (§v3.1 `sha256-v1` unchanged).
- Introduce locks, file-mutexes, leases, or any runtime
  concurrency primitive.
- Introduce new Drift Type enum values.
- Auto-repair canonical-domain, execution-identity,
  writer-identity, filesystem-identity, schema-binding,
  or semantic-equality violations.
- Treat `MAX_DEPTH` as variable per activation.
- Generate `executionId` from a low-entropy or shared
  seed.
- Identify artifacts by filename pattern.
- Allow schema evolution to flow silently into an
  existing feature trace (§12.4 HARD RESET path applies).
- Treat `1` and `1.0` as equivalent without explicit
  schema declaration.

### v3.3.3 Determinism Proof (sketch)

For any pair of runs `R1`, `R2` with identical
`(FeatureSpec, schemaDefinition, user-instruction
sequence)` and identical on-disk artifacts:

- Canonical domain check (step 5.4) is a property
  inspection of the input set; identical inputs →
  identical pass/fail.
- `executionId` uniqueness reads only the persisted
  active-scope `executionIds` set; identical persisted
  state → identical verdict.
- `writerFingerprint` recompute over the four-tuple is a
  pure hash of declared inputs → deterministic.
- Filesystem-independent identity reads parsed
  front-matter (deterministic over identical content)
  → identical multiset.
- Schema binding compares three hashes over identical
  inputs → identical verdict.
- Formal semantic equality is a schema-anchored
  type-exact comparison over identical schema +
  inputs → identical verdict.
- Skill decisions read agent outputs only, never v3.3.3
  fields → decision multiset identical with or without
  §v3.3.3.

### v3.3.3 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`,
the multiset of skill decisions, gate verdicts, IEG tier
labels, and QGS scores produced with §v3.3.3 present
equals the multiset produced with §v3.3.3 absent (assuming
§v3.3.2 is otherwise present). The §v3.3.3 hardening is a
strict execution-enforcement strengthening; it never
enters the decision pillar.

Removing §v3.3.3 yields identical governance behavior to
§v3.3.2, assuming all artifacts under inspection were
already in `canonicalDomain`, execution-identity-unique,
four-tuple-fingerprinted, filesystem-independent,
schema-anchored, and semantically-equal under formal
definition.

## Execution Artifact System v3.3.4 (final closure: MAX_DEPTH freeze + executionId history-window uniqueness + path canonicalization + schema version binding)

§v3.3.4 is the **final-closure hardening** over §v3.3.3.
It is **append-only**, **non-disruptive**, and **fully
removable**. It modifies NO prior invariant, adds NO new
Drift Type, introduces NO locks or coordination
primitives, and reads NO field from any agent or skill.

The corresponding constitutional anchor lives in
`.claude/orchestration/contracts.md §§12.55–12.60`.
Authority order remains:
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

### MAX_DEPTH Freeze (CRITICAL)

```text
MAX_DEPTH = 64
```

Globally fixed. Part of the canonical definition under
§§12.23 / §12.29 / §12.41 / §12.47. NOT
implementation-declared, NOT runtime-configurable, NOT
per-deploy. Identical across every execution and every
persisted artifact.

| Failure                                              | Drift Type | Severity |
|------------------------------------------------------|------------|----------|
| `MAX_DEPTH` absent on v3.3.4 artifact / context      | Context    | CRITICAL |
| `MAX_DEPTH` mismatch (artifact ↔ context ↔ constant) | Context    | CRITICAL |
| Runtime configurability of `MAX_DEPTH`               | Context    | CRITICAL |

**Forbidden:** treating `MAX_DEPTH` as configurable;
declaring `MAX_DEPTH` outside `contracts.md`; varying it
across implementations of the same contract; silently
raising it to accept deeply-nested input.

### executionId Uniqueness Window (CRITICAL)

`executionId` MUST be unique across the **active feature
scope** AND the **persisted history window** (the
all-time multiset of every `executionId` ever recorded in
`context.json`, including terminated and demoted
features).

The §v3.3.3 §12.48.3 continuous-write reuse exception is
**dropped**; under v3.3.4 every persistence point uses a
fresh `executionId`. The composite four-tuple becomes
per-persistence-point unique by `executionId` rotation.

| Failure                                                | Drift Type        | Severity |
|--------------------------------------------------------|-------------------|----------|
| Duplicate `executionId` in persisted history window    | Replay Divergence | CRITICAL |
| `executionId` reused on continuous write               | Replay Divergence | CRITICAL |

**Forbidden:** reusing `executionId` across history under
any condition; treating terminated features as
out-of-scope for uniqueness; pruning historical records
to recycle values.

### Path Canonicalization (CRITICAL)

```text
canonicalPath(path):

1. resolve symlinks → absolute path
   (reject if any link escapes project root or family dir)
2. normalize Unicode → NFC
3. normalize casing → case-insensitive comparison key
4. remove redundant segments (./, ../)
```

The output is the **comparison key** for artifact
identity and directory enumeration. On-disk case is
preserved; the case-fold is applied only at comparison
time.

| Failure                                                | Drift Type | Severity |
|--------------------------------------------------------|------------|----------|
| Path ambiguity (same canonicalPath, different triples) | Context    | CRITICAL |
| Duplicate canonical paths (same triples)               | Binding    | CRITICAL |
| Symlink escapes family directory or project root       | Context    | CRITICAL |
| `canonicalPath` step order violated                    | Context    | CRITICAL |

**Forbidden:** depending on filesystem-native path
behavior for identity; reordering the resolution steps;
skipping symlink resolution under "trusted-path"
assumptions.

### Schema Version Binding (CRITICAL)

`schemaDefinition` MUST include an explicit, immutable
`schemaVersion` identifier (e.g. `"FeatureSpec/v1"`),
recorded explicitly alongside `featureSpecSchemaHash`:

```text
context.featureSpecSchemaVersion
  ==
  MacroPlan(iter=1).front-matter.featureSpecSchemaVersion
  ==
  recomputed(currentSchemaDefinition.schemaVersion)
```

Both the §v3.3.3 hash binding (§12.51) AND the v3.3.4
version binding (§12.58) MUST hold. Either failing →
FeatureSpec Drift (CRITICAL); HARD FAIL.

| Failure                                                | Drift Type        | Severity |
|--------------------------------------------------------|-------------------|----------|
| `featureSpecSchemaVersion` mismatch (any pair)         | FeatureSpec Drift | CRITICAL |
| `featureSpecSchemaVersion` missing on v3.3.4 artifact  | Context           | CRITICAL |
| Implicit / inferred `schemaVersion`                    | Context           | CRITICAL |

**Forbidden:** inferring `schemaVersion` from runtime
defaults, filename patterns, or context heuristics;
allowing `schemaVersion` to evolve silently within a
trace; treating the version as derivable from the hash
alone.

### v3.3.4 Validation Flow (extends §v3.3.3)

```text
1.    Load context.json (READ).
2.    v2 invariants.
3.    hashAlgorithm consistency.
4.    FeatureSpecHash compare — context AND iter 1 cross-check.
4.1   FeatureSpec semantic stability validation (v3.3.2).
4.2   FeatureSpec schema hash validation (v3.3.3).
4.3   Schema version validation.                       [NEW v3.3.4]
5.    Drift checks.
5.1   Canonical equivalence (declared, v3.3).
5.2   Canonical equivalence test vector execution (v3.3.1).
5.3   Canonical completeness validation (v3.3.2).
5.4   Canonical domain boundary validation (v3.3.3).
5.5   MAX_DEPTH consistency validation.                [NEW v3.3.4]
6.    Sequence continuity.
6.1   Single-writer invariant (v3.3).
6.2   Writer fingerprint (v3.3.1).
6.3   writerInstanceId validation (v3.3.2).
6.4   executionId uniqueness validation (v3.3.3).
6.5   executionId history uniqueness validation.       [NEW v3.3.4]
7.    Stage FSM (by sequence).
8.    Step sequence completeness.
9.    Full-artifact hash.
10.   Cohesion R1–R7 (v3.2 + v3.3).
10.1  Iteration continuity per family (v3.3.1).
10.2  Iteration uniqueness validation (v3.3.2).
10.3  Filesystem-independent identity validation (v3.3.3).
10.4  Canonical path identity validation.              [NEW v3.3.4]
11.   (Optional) Replay; numeric traversal.
12.   Stage-driven dispatch.
```

Any CRITICAL drift at steps 4.3, 5.5, 6.5, or 10.4
→ HARD FAIL; emit `DriftReport`; STOP.

### v3.3.4 Replay Validation Additions

Beyond §v3.3.3, replay MUST:

- Verify `MAX_DEPTH == 64` across context, every
  artifact, and the canonical-domain verdicts (step 5.5).
- Verify `executionId` uniqueness across the full
  persisted history window, not just active features
  (step 6.5).
- Resolve every artifact path via `canonicalPath()` and
  verify identity using its output as the comparison
  key (step 10.4).
- Verify `featureSpecSchemaVersion` three-way binding
  alongside the existing hash binding (step 4.3).

Each failure produces a CRITICAL drift entry per the §v3
DriftReport schema. **No new Drift Type enum value is
introduced.**

### v3.3.4 Invariants (MUST hold)

1. **MAX_DEPTH globally fixed** — `MAX_DEPTH = 64`,
   identical across every execution, every implementation,
   and every persisted artifact.
2. **History-window executionId uniqueness** —
   `executionId` is unique across the full persisted
   history window, including terminated and demoted
   features.
3. **Canonical path resolution** — artifact identity uses
   `canonicalPath()` as its comparison key; filesystem
   normalization form, casing, symlinks, and redundant
   segments do not affect identity.
4. **Schema version anchor** — `featureSpecSchemaVersion`
   provides an explicit, immutable parallel anchor to
   `featureSpecSchemaHash`; both bindings are enforced.
5. **No decision-layer contamination** — none of v3.3.4
   appears in any skill verdict, gate predicate, score,
   or tier label.

### v3.3.4 Anti-Patterns (FORBIDDEN)

The orchestrator MUST NOT:

- Reintroduce configurability to `MAX_DEPTH` or any
  parameter of `canonicalDomain`.
- Modify the `canonical()` implementation (§12.23 /
  §12.29 unchanged; v3.3.4 only fixes a parameter).
- Change the hash algorithm (§v3.1 `sha256-v1` unchanged).
- Introduce locks, file-mutexes, leases, or any runtime
  concurrency primitive.
- Introduce new Drift Type enum values.
- Allow `executionId` reuse under any condition.
- Depend on filesystem-native path behavior for
  identity decisions.
- Infer `schemaVersion` implicitly.
- Treat the version anchor as derivable from the hash
  anchor.
- Auto-repair `MAX_DEPTH`, history-uniqueness,
  canonical-path, or schema-version violations.

### v3.3.4 Determinism Proof (sketch)

For any pair of runs `R1`, `R2` with identical
`(FeatureSpec, schemaDefinition, user-instruction
sequence)` and identical on-disk artifacts:

- `MAX_DEPTH` is the global constant `64`; identical
  inputs → identical pass/fail. Determinism is now
  guaranteed across implementations, not only within.
- `executionId` history uniqueness reads the persisted
  history multiset; identical state → identical verdict.
- `canonicalPath()` is a pure function of the input
  path string and on-disk symlink topology; identical
  filesystem state → identical comparison keys.
- Schema version binding compares immutable strings
  over identical inputs → identical verdict.
- Skill decisions read agent outputs only, never v3.3.4
  fields → decision multiset identical with or without
  §v3.3.4.

### v3.3.4 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`,
the multiset of skill decisions, gate verdicts, IEG tier
labels, and QGS scores produced with §v3.3.4 present
equals the multiset produced with §v3.3.4 absent (assuming
§v3.3.3 is otherwise present). The §v3.3.4 hardening is a
strict execution-enforcement strengthening; it never
enters the decision pillar.

Removing §v3.3.4 yields identical governance behavior to
§v3.3.3, assuming all artifacts under inspection were
already `MAX_DEPTH`-consistent, history-unique on
`executionId`, canonical-path-resolved, and
schema-version-anchored.

## Stage gates (why they matter)

Stage gates exist because the cost of a wrong Stage 3+ action (production
edits, test churn, governance REJECTs) is far greater than the cost of
a paused pipeline. Gate 1 in particular — the `APPROVED MACRO PLAN`
phrase — is the human-in-the-loop checkpoint. It is intentionally
literal and case-sensitive so it cannot be satisfied by conversational
drift or accidental approval.

| Gate | Owner          | Summary predicate                                      |
|------|----------------|--------------------------------------------------------|
| 1    | Orchestrator   | Turn contains literal `APPROVED MACRO PLAN`            |
| 2    | Orchestrator   | MicroPlan schema complete (every file entry filled)    |
| 3    | Orchestrator   | No unjustified `LOW`/`NONE` IEG tiers                   |
| 4    | Auditor        | Final Decision ∈ {APPROVE, CONDITIONAL_APPROVE}        |
| 5    | QGS Evaluator  | Final Recommendation = READY                            |

For the full predicates and halt behavior, see
`.claude/orchestration/stage-gates.md` — that file is authoritative.

## Hard constraints

1. **Stage 1 STOP is absolute.** If `APPROVED MACRO PLAN` is absent from
   the current user instruction, return the MacroPlan and halt. No
   exceptions, no inference, no "obviously approved."
2. **No in-skill governance decisions.** All `REJECT | REQUIRE | PROPOSE`
   verdicts originate from skills under `.claude/skills/*` and are
   surfaced via the Auditor agent. This skill does not produce its own.
3. **Runtime-layer passivity preserved.** The invariants in
   CLAUDE.md §"Runtime Passive Mode" hold: this skill does not feed
   the decision engine, does not merge skill findings, and does not
   alter skill decisions.
4. **Memory and telemetry are read-only from here.** No writes to
   `.claude/memory/` or `.claude/telemetry/` from any path this skill
   controls.
5. **Determinism.** For an identical `FeatureSpec` + user instruction,
   the multiset of agent outputs at each stage is identical. No
   time-sensitive or random content.

## Detection and dispatch

1. Trigger: user provides a FeatureSpec, names the pipeline, or supplies
   the literal phrase `APPROVED MACRO PLAN`.
2. Load context: read `.claude/orchestration/pipeline.md`,
   `stage-gates.md`, `contracts.md`, and the relevant agent files.
3. Dispatch: invoke the first stage whose pre-conditions are satisfied
   and whose gates are unmet for the current input.
4. Gate evaluation: for each stage boundary, evaluate the corresponding
   gate in `stage-gates.md` and HALT on failure.
5. Emit output: produce structured output matching `contracts.md`.

## Non-interference rules

- Do not override or alter any skill under `.claude/skills/{governance,
  api-contract, persistence, performance, distributed-systems,
  observability, ai-usability, architecture, evolution, testing}/*`.
- Do not alter the Conflict Resolution Protocol (CLAUDE.md §J Step 1–5).
- Do not alter the passive-mode invariant of the runtime layer.
- Do not write to `.claude/memory/` or `.claude/telemetry/`.

## Boundaries with existing systems

| System                        | Relationship                                            |
|-------------------------------|---------------------------------------------------------|
| Constitution (CLAUDE.md)      | Strictly subordinate                                    |
| `.claude/skills/governance/*` | Consumed (via Auditor); never overridden                |
| `.claude/skills/testing/*`    | Consumed (via Auditor); never overridden                |
| `tools/Dsr.Ieg`               | Referenced for tier labeling only; never invoked        |
| `tools/Dsr.Qgs`               | Simulated by QGS Evaluator; never invoked               |
| `.claude/runtime/`            | Untouched; passive-mode invariants preserved            |
| `.claude/memory/`             | Untouched                                               |
| `.claude/telemetry/`          | Untouched                                               |

## Output files

Only at final pipeline completion (Gate 5 PASS):

- `docs/Claude/MultiAgent-ExecutionLog.md`
- `docs/Claude/MultiAgent-Diffs.md`
- `docs/Claude/MultiAgent-GeneratedFiles.md`
- `docs/Claude/MultiAgent-SafetySummary.md`

If the pipeline halts at any earlier gate, only the relevant
intermediate artifact (MacroPlan, MicroPlan, or audit report) is
returned; no output files are written.
