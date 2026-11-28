# ARCHIVED — Execution Artifact System v2 – v3.3.4

> **Status: archived, non-authoritative.** This is the original text of
> `contracts.md` §§10–12, removed on 2026-11-27. It is kept for reference only.
> Agents and the orchestrator MUST NOT read or apply it. The authoritative
> execution-state contract is now `contracts.md §10`, implemented by
> `.claude/orchestration/scripts/ctx.py`.
>
> Reasons it was retired:
> - §12.36 (fingerprint constant across history) contradicts §12.49 + §12.56
>   (fingerprint includes an `executionId` that must change at every persistence
>   point) → every validation would HARD FAIL.
> - `sessionId` inside the fingerprint makes every resume after `/clear` or in a
>   new session a HARD FAIL, contradicting §12.3.
> - §12.20 makes `FeatureId` depend on the whole FeatureSpec, so §12.4 drift
>   detection can never fire on the same `FeatureId`.
> - fsync of directories, NFC normalization, entropy checks, etc. cannot be
>   performed reliably by an LLM without a tool; the useful parts now live in
>   `ctx.py`.

---

## 10. Execution Context (`.claude/orchestration/context.json`)

The Execution Context is a file-based, append-safe state record
maintained by the orchestrator. It enables resumability across turns
and is **strictly non-authoritative**: it tracks stage transitions
only. It MUST NOT influence any skill decision, any QGS score, any
IEG tier label, or any stage gate predicate.

### 10.1 Schema (strict)

```json
{
  "executionId": "exec-<uuid-v4>",
  "feature": {
    "name": "string",
    "hash": "sha256 hex of canonical(FeatureSpec)"
  },
  "stage": "macro | macro_refinement | micro | implementation | governance | done",
  "macroPlan": {
    "version": 0,
    "hash": "sha256 hex | null",
    "approved": false
  },
  "microPlan": {
    "generated": false,
    "hash": "sha256 hex | null"
  },
  "history": [
    { "ts": "ISO-8601 UTC", "stage": "string", "event": "string", "hash": "string | null", "version": 0 }
  ],
  "lastUpdated": "ISO-8601 UTC"
}
```

Required invariants:

- `executionId` is allocated once per execution, never rewritten unless
  a feature-hash mismatch forces a reset.
- `stage` values are exactly the enum above; no free-form values.
- `macroPlan.version` is monotonically non-decreasing per execution.
- `history` is append-only; entries are never edited or removed.

### 10.2 Macro Plan hash rules

- `macroPlan.hash = sha256(canonical(MacroPlan markdown))`, where
  `canonical` is a byte-level normalization: UTF-8, LF line endings,
  no trailing whitespace, single trailing newline.
- On every MacroPlan emission (Stage 1 or Stage 1.1), the orchestrator:
  1. Computes the new hash.
  2. If `hash == macroPlan.hash`, the plan is unchanged — `version`
     does NOT increment and no `macro_plan_emitted` history entry is
     added. This preserves determinism for identical inputs.
  3. If `hash != macroPlan.hash`, increments `version` by 1, replaces
     `macroPlan.hash`, appends a history entry, and sets
     `stage = "macro_refinement"`.
- A Gate 1 approval applies to **exactly one** `macroPlan.hash`. If
  the plan hash changes after approval (e.g., the user supplies
  refinement feedback after typing `APPROVED MACRO PLAN`),
  `macroPlan.approved` MUST be reset to `false` and Gate 1 must be
  re-passed on the new hash.

### 10.3 MicroPlan hash rules

- `microPlan.hash = sha256(canonical(MicroPlan markdown))` using the
  same canonicalization as §10.2.
- `microPlan.generated = true` is set only after Gates 2 and 3 PASS.
- Re-generating a MicroPlan (e.g., after failed governance) overwrites
  `microPlan.hash` and appends a new history entry; it does NOT append
  past MicroPlan hashes as an array.

### 10.4 Context consistency rules

1. **Feature binding.** The context belongs to exactly one
   `FeatureSpec`, identified by `feature.hash`. On activation with a
   different feature hash, the context MUST be reset (new
   `executionId`, all stage fields zeroed, `history` cleared).
2. **Approval binding.** `macroPlan.approved == true` is only valid
   when paired with the `macroPlan.hash` that was approved. A hash
   change invalidates the approval (§10.2).
3. **Stage monotonicity.** Forward transitions only, with two
   exceptions:
   - MacroPlan refinement may leave `stage` at `macro_refinement`.
   - A feature-hash mismatch resets the entire context.
4. **History determinism.** For identical `FeatureSpec` and identical
   user-instruction sequence, the history log is identical modulo
   `ts` values.
5. **Non-authority.** No skill, gate, score, or decision may read from
   `context.json` as input. Skills see the agent outputs directly.

### 10.5 Resume conditions

Given a loaded, validated context, the orchestrator resumes according
to the persisted `stage`:

| Persisted state                                             | Resume point                                              |
|-------------------------------------------------------------|-----------------------------------------------------------|
| `stage == "macro"`                                          | Run architect + macro-planner. HALT at Gate 1.            |
| `stage == "macro_refinement"` and Gate 1 not met this turn  | Run macro-reviewer against user feedback. HALT at Gate 1. |
| `stage == "macro_refinement"` and Gate 1 met this turn      | Flip `macroPlan.approved = true`, advance to Stage 2.     |
| `stage == "micro"` and `microPlan.generated == false`       | Run micro-planner. Evaluate Gates 2 and 3.                |
| `stage == "implementation"`                                 | Resume from implementer + tester (disjoint file sets).    |
| `stage == "governance"`                                     | Resume from auditor → qgs-evaluator.                      |
| `stage == "done"`                                           | No further action. New work requires a new FeatureSpec.   |

Resume failures (missing, corrupt, or schema-invalid context) MUST
fall back to a fresh execution. Governance is never blocked by
context corruption.

### 10.6 Non-interference invariant

For any change `C` and any user-instruction sequence `S`, the set of
skill decisions produced with `context.json` present equals the set
produced with `context.json` absent. The Execution Context is a pure
state-tracking layer; removing it yields identical governance
behavior.

---

## 11. Execution Artifact System v2 (per-feature)

§10 above describes the **legacy single-feature** Execution Context.
§11 describes the **v2 per-feature artifact system** that supersedes
§10 at the persistence layer while preserving every gate, decision,
and skill verdict described elsewhere.

The v2 system is fully specified in
`.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`
under "Execution Artifact System v2". §11 is the authoritative
**schema** reference; the SKILL.md section is the authoritative
**behavior** reference. They MUST agree; on conflict, the SKILL is
governing because it is the operational source of truth.

### 11.1 Deterministic Feature Identity

```text
FeatureId = "feat-" + first12(hex(sha256(FeatureSpec.id)))
```

- Hashing input is the **raw UTF-8 bytes of `FeatureSpec.id`**.
- `hex` is lowercase; `first12` is the first 12 characters of the
  64-char digest.
- `FeatureId` is stable across sessions and is the only identifier
  used for artifact paths, context keys, and binding lookups.

### 11.2 Folder Structure

```text
.claude/skills/orchestration/multi-agent-governed-execution/ExecutionLogs/{FeatureId}/
  ├── MacroPlans/
  ├── MicroPlans/
  ├── ExecutionPlans/
  └── ImplementationLogs/
```

### 11.3 Artifact Naming (strict)

| Artifact         | Path (under `ExecutionLogs/{FeatureId}/`)                                   |
|------------------|-----------------------------------------------------------------------------|
| Macro Plan       | `MacroPlans/{FeatureId}-MacroPlan-Iteration-{N}.md`                         |
| Micro Plan       | `MicroPlans/{FeatureId}-MicroPlan-Iteration-{N}.md`                         |
| Execution Plan   | `ExecutionPlans/{FeatureId}-ExecutionPlan-Iteration-{N}.md`                 |
| Step exec log    | `ImplementationLogs/ExecutionLog-Step-{X}.md`                               |
| Step diffs       | `ImplementationLogs/Diffs-Step-{X}.md`                                      |
| Step gen files   | `ImplementationLogs/GeneratedFiles-Step-{X}.md`                             |
| Step safety      | `ImplementationLogs/SafetySummary-Step-{X}.md`                              |

`{N}` is a 1-based iteration counter; `{X}` is a 1-based step counter.

### 11.4 Mandatory Front-Matter

Every artifact begins with a fenced JSON block as the first content:

```json
{
  "featureId": "feat-xxxxxxxxxxxx",
  "iteration": 1,
  "hash": "sha256(...)",
  "parentHash": "sha256(...) | null"
}
```

Hash semantics:

- `hash = sha256(canonical(body))` over the artifact text **after**
  the closing fence of the front-matter block.
- `canonical` = UTF-8, LF line endings, no trailing whitespace,
  single trailing newline.
- `parentHash` is the binding pointer per §11.5.

### 11.5 Binding Chain

```text
MacroPlan ──► MicroPlan ──► ExecutionPlan ──► Step Logs
                 (parentHash)   (parentHash)      (parentHash = ExecutionPlan.hash)
```

- `MicroPlan.parentHash == MacroPlan.hash` of the approved iteration.
- `ExecutionPlan.parentHash == MicroPlan.hash`.
- Step log `parentHash == ExecutionPlan.hash` of the in-force iteration.
- Mismatch → HARD FAIL: emit `BindingViolation`, halt, await user
  input. NO auto-repair.

### 11.6 v2 Context Schema

```json
{
  "schema": "execution-artifact-system/v2",
  "activeFeatureId": "feat-xxxxxxxxxxxx | null",
  "features": {
    "feat-xxxxxxxxxxxx": {
      "featureSpecId":  "string — verbatim FeatureSpec.id",
      "hash":           "string — last computed binding hash",
      "iteration":      1,
      "stage":          "macro | macro_refinement | micro | implementation | governance | done",
      "artifacts": {
        "macroPlan":     "string | null",
        "microPlan":     "string | null",
        "executionPlan": "string | null"
      },
      "bindings": {
        "macroHash":     "string | null",
        "microHash":     "string | null",
        "executionHash": "string | null"
      },
      "approval": {
        "macroApproved":     false,
        "approvedMacroHash": "string | null",
        "approvedAt":        "ISO-8601 UTC | null"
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

Required invariants:

- `activeFeatureId` is `null` or names the unique feature in
  `implementation` / `governance`.
- `iteration` is monotonically non-decreasing per feature.
- `history` is append-only.
- `bindings.*` MUST equal the front-matter `hash` of the artifact at
  the listed `artifacts.*` path.
- `approval.macroApproved == true` ⇒
  `approval.approvedMacroHash == bindings.macroHash`.

### 11.7 Concurrency Rule

> AT MOST ONE feature may be in stage `implementation` or stage
> `governance` at any time.

Other features may operate concurrently in `macro`,
`macro_refinement`, or `micro`. Promotion of a second feature into
`implementation` is rejected with `ConcurrencyViolation` until the
active feature reaches `done`.

### 11.8 Iteration Control

The iteration counter `{N}` increments only on:

- explicit user refinement that produces a Macro / Micro / Execution
  Plan whose canonical body differs from the previous iteration.

The counter MUST NOT increment on:

- re-runs of the same stage with identical inputs,
- resumes after `/clear`,
- recovery from missing-file or hash-mismatch fallbacks,
- byte-identical regenerations.

Step counter `{X}` increments only on successful step completion.

### 11.9 Approval Lock

Gate 1 PASS sets `approval.macroApproved = true` AND records the
exact `approvedMacroHash`. Any subsequent Macro Plan whose hash
differs from `approvedMacroHash` MUST reset
`approval.macroApproved = false` and require Gate 1 to be re-passed.

### 11.10 Recovery Rules

| Condition                                        | Action                                                    |
|--------------------------------------------------|-----------------------------------------------------------|
| `context.json` unreadable / malformed JSON       | Full reset of context (artifacts on disk preserved).      |
| Schema version unrecognized                      | Full reset of context (artifacts on disk preserved).      |
| `features[FeatureId]` missing                    | Initialize fresh entry; `stage = "macro"`.                |
| ExecutionPlan path set but file missing          | Demote to `stage = "micro"`; clear `executionPlan` + `bindings.executionHash`. |
| MicroPlan path set but file missing              | Demote to `stage = "macro_refinement"`; clear MicroPlan + ExecutionPlan refs. |
| MacroPlan path set but file missing              | Demote to `stage = "macro"`; clear approval; clear downstream refs. |
| Hash mismatch context vs. front-matter           | Reset `approval.macroApproved = false`; refuse advancement past Gate 1. |
| Binding chain broken (parentHash mismatch)       | HARD FAIL — return `BindingViolation`.                    |
| Concurrency violation                            | HARD FAIL — return `ConcurrencyViolation`.                |

Recovery NEVER mutates an existing artifact, silently re-approves a
plan, or advances past a stage gate.

### 11.11 Backward Compatibility

If `features[FeatureId]` does not exist and no
`ExecutionLogs/{FeatureId}/` directory exists, the orchestrator
behaves exactly as the §10 single-feature version. Removing
`ExecutionLogs/` and resetting `context.json` yields identical
governance behavior.

### 11.12 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`, the multiset
of skill decisions produced with the v2 artifact system present
equals the multiset produced with it absent. Artifacts and per-feature
context are pure state-tracking; they never enter the decision pillar.

---

## 12. Execution Artifact System v3 (deterministic, replayable, drift-detecting)

§12 hardens §11. It adds atomic persistence, canonicalization,
idempotency, FeatureSpec drift detection, a Replay Engine, a Diff
Engine, and a Drift Detection System. **§12 changes nothing in
§§1–11.8 (decision contracts) and changes nothing in `stage-gates.md`,
`pipeline.md`, or any agent under `.claude/agents/*`.** Gate 1 still
fires only on the literal `APPROVED MACRO PLAN`.

The full operational behavior lives in
`.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`
under "Execution Artifact System v3". §12 is the authoritative
**schema** reference; the SKILL is the authoritative **behavior**
reference. They MUST agree; on conflict, the SKILL governs.

Authority order (extended, unchanged at the top):
**Constitution > Skills > Runtime > IEG > QGS > Execution Context >
Artifacts > Replay / Drift Reports**.

### 12.1 Atomic Context Persistence (CRITICAL)

Every write to `.claude/orchestration/context.json` MUST follow:

```text
serialize(canonical) → write to context.json.tmp
                     → flush
                     → fsync
                     → atomic rename → context.json
```

Rules:

- The temp file MUST live in the same directory as `context.json`
  so that `rename` is atomic on POSIX file systems.
- `flush` and `fsync` MUST complete before `rename`.
- Partial writes are FORBIDDEN: if any of `write`, `flush`, `fsync`,
  or `rename` fails, the in-progress write is aborted. The tmp file
  is removed on best-effort and the original `context.json` is
  unchanged.
- HALT condition: a failed atomic write HARD FAILs the current turn.
  The orchestrator does NOT proceed with downstream execution and
  does NOT silently lose state.

### 12.2 JSON Canonicalization (CRITICAL)

All JSON used for hashing, comparison, or persistence MUST be
canonicalized before bytes are written or hashed:

- Object keys ordered lexicographically (UTF-16 code-unit order is
  the canonical ordering — same as JavaScript `Array.prototype.sort`
  on string keys).
- UTF-8 encoding, no BOM.
- LF line endings only (`\n`).
- No trailing whitespace on any line.
- Single trailing newline at end of file.
- No insignificant whitespace inside JSON (use 2-space indent for
  human-readable files; for hash inputs, use the no-whitespace
  compact form).
- Numbers serialized in shortest round-trip form (no `1.0` vs `1`
  drift); booleans and `null` lower-case.

Applies to:

- `context.json` (file content + per-feature substructures hashed
  individually).
- `FeatureSpec` JSON (input to `featureSpecHash`).
- Artifact front-matter JSON (the fenced block at the top of every
  artifact under `ExecutionLogs/{FeatureId}/`).

§12.2 SUPERSEDES §11.4 with respect to JSON canonicalization rules
where they are stricter; it does NOT change which fields appear in
front-matter (`featureId`, `iteration`, `hash`, `parentHash`).

### 12.3 Step Idempotency Guard (CRITICAL)

Before executing step `X`:

```text
IF ExecutionLogs/{FeatureId}/ImplementationLogs/ExecutionLog-Step-X.md exists:
    SKIP execution of step X
    DO NOT re-run agents for step X
    DO NOT overwrite any of the step X artifact quad
    LOG a "step_skipped_idempotent" history entry (event-only; no state mutation)
```

Guarantees:

- No duplicate execution.
- No double side effects.
- Safe resume after crash, `/clear`, or partial-write recovery.
- The four-file step quad
  (`ExecutionLog-Step-{X}.md`, `Diffs-Step-{X}.md`,
  `GeneratedFiles-Step-{X}.md`, `SafetySummary-Step-{X}.md`) is
  written **as a unit** at the end of step `X`. Presence of
  `ExecutionLog-Step-{X}.md` is the canonical "step X complete"
  marker for idempotency. If the unit is partial on disk
  (ExecutionLog present but one or more of the other three absent)
  → HARD FAIL with `StepQuadIncomplete`; manual user resolution.

### 12.4 FeatureSpec Drift Detection (CRITICAL)

```text
FeatureSpecHash = sha256(canonical(FeatureSpec JSON))
```

Where `canonical(...)` is §12.2.

Rules:

- `FeatureSpecHash` is computed over the **whole** FeatureSpec
  JSON object (all fields), not just `id`. This is **distinct
  from** `FeatureId` (which depends only on `FeatureSpec.id`,
  per §11.1).
- The first activation that creates `features[FeatureId]` records
  `featureSpecHash`.
- On every subsequent activation:
  - Recompute `FeatureSpecHash` from the supplied FeatureSpec.
  - If `recomputed != stored` → **HARD RESET**: archive (do not
    delete) the existing `ExecutionLogs/{FeatureId}/` tree by
    appending a `.drift-{ISO8601}` suffix to the directory name,
    initialize a fresh `features[FeatureId]` entry with
    `stage = "macro"`, and append `event: "feature_spec_drift_reset"`.

Why distinct from FeatureId:

- `FeatureId` stability ensures path identity across sessions.
- `FeatureSpecHash` stability ensures the **content** of the
  FeatureSpec has not silently changed (e.g. acceptance criteria
  edited after macro approval).

### 12.5 v3 Context Schema (extends §11.6)

Adds `featureSpecHash` and `replay` to each feature entry; adds
`schemaVersion`:

```json
{
  "schema": "execution-artifact-system/v3",
  "schemaVersion": 3,
  "activeFeatureId": "feat-xxxxxxxxxxxx | null",
  "features": {
    "feat-xxxxxxxxxxxx": {
      "featureSpecId":   "string — verbatim FeatureSpec.id",
      "featureSpecHash": "string — sha256(canonical(FeatureSpec JSON))",
      "hash":            "string — last computed binding hash",
      "iteration":       1,
      "stage":           "macro | macro_refinement | micro | implementation | governance | done",
      "artifacts":       { "macroPlan": "string|null", "microPlan": "string|null", "executionPlan": "string|null" },
      "bindings":        { "macroHash": "string|null", "microHash": "string|null", "executionHash": "string|null" },
      "approval":        { "macroApproved": false, "approvedMacroHash": "string|null", "approvedAt": "ISO|null" },
      "progress":        { "lastCompletedStep": 0 },
      "replay": {
        "lastReplayAt":     "ISO-8601 UTC | null",
        "lastReplayStatus": "OK | DRIFT | null",
        "driftDetected":    false,
        "driftSummaryPath": "docs/Claude/ExecutionArtifactSystem-v3-DriftReport.md | null",
        "lastReplayPath":   "docs/Claude/ExecutionArtifactSystem-v3-ReplayReport.md | null"
      },
      "history":     [ { "ts": "ISO", "stage": "string", "event": "string", "hash": "string|null", "iteration": 0, "step": 0 } ],
      "lastUpdated": "ISO-8601 UTC"
    }
  }
}
```

Backward compatibility:

- `schema == "execution-artifact-system/v2"` is read as
  v2 and lazily upgraded on the next persistence point. Upgrade
  steps:
  1. Set `schema = "execution-artifact-system/v3"`,
     `schemaVersion = 3`.
  2. For each feature, compute and set `featureSpecHash` from the
     supplied FeatureSpec.
  3. Initialize `replay` block with `null`/`false` defaults.
  4. Persist via §12.1 atomic write.

- A `schemaVersion < 3` field with `schema == ".../v3"` is treated
  as corrupt → §11.10 recovery applies (full context reset; on-disk
  artifacts preserved).

### 12.6 Replay Engine

**Purpose.** Reconstruct execution deterministically from artifacts
on disk and prove that the recorded execution was internally
consistent.

**Triggers.**

- Explicit user request (e.g. "replay feature X" or
  `/replay {FeatureId}`).
- Internal validation cycle invoked by the orchestrator at activation
  when `features[FeatureId].replay.lastReplayStatus == null` AND
  `stage ∈ {governance, done}` (advisory — never blocking).

Replay is a **pure validation** mode (§12.9). It MUST NOT trigger
any agent dispatch and MUST NOT write to any artifact.

**Algorithm.**

1. Load `context.json` (read-only); resolve `features[FeatureId]`.
2. Recompute `featureSpecHash`; if mismatch → emit
   `FeatureSpecDrift` and STOP (do NOT auto-reset; the user must
   re-activate normally to trigger §12.4 reset).
3. Traverse the artifact chain in deterministic order:
   `MacroPlans/Iteration-1` … `Iteration-N` →
   `MicroPlans/Iteration-1` … `Iteration-N` →
   `ExecutionPlans/Iteration-1` … `Iteration-N` →
   `ImplementationLogs/ExecutionLog-Step-1.md` …
   `ExecutionLog-Step-{lastCompletedStep}.md`.
4. For each artifact: parse front-matter, recompute
   `sha256(canonical(body))`, compare with stored front-matter
   `hash` and with the corresponding `bindings.*` value in context.
5. Validate parentHash chain across iterations and step logs.
6. Validate the four-file step quad is complete for every step
   `X ≤ progress.lastCompletedStep`.

**Output.** A `ReplayReport` (see §12.11). The Replay Engine
records the result in `replay.lastReplayAt`, `replay.lastReplayStatus`,
and `replay.lastReplayPath`. These three fields are the ONLY context
mutations that replay performs.

### 12.7 Diff Engine

**Purpose.** Detect divergence between the original execution as
recorded on disk and a replayed reconstruction, OR between two
iterations of a plan.

**Comparison targets** (canonical-byte equality):

- MacroPlan body (per iteration).
- MicroPlan body (per iteration).
- ExecutionPlan body (per iteration).
- Step log bodies (per step, per file in the quad).
- Context bindings (`bindings.*`, `approval.approvedMacroHash`,
  `progress.lastCompletedStep`).

**Comparator.** Byte-level diff over canonicalized text (§12.2).
No semantic / structural interpretation; raw bytes only.

**Output.** A `DriftReport` (see §12.11). Each entry uses:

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

Severity mapping is fixed by §12.8.

### 12.8 Drift Detection System

| Drift Type        | Description                                          | Severity | Action                                               |
|-------------------|------------------------------------------------------|----------|------------------------------------------------------|
| Hash Drift        | Artifact body's recomputed hash ≠ stored front-matter `hash` | CRITICAL | HARD FAIL; emit `HashDrift` in DriftReport.         |
| Binding Drift     | Context `bindings.*` ≠ artifact front-matter `hash` for the same path | CRITICAL | HARD FAIL; emit `BindingDrift`.                     |
| Missing Artifact  | `artifacts.*` path set but file absent on disk       | MEDIUM   | Apply §11.10 recovery rules (demote stage); record in DriftReport. |
| Context Drift     | Internal context inconsistency (e.g. `approval.approvedMacroHash` ≠ `bindings.macroHash` while `macroApproved == true`) | CRITICAL | HARD FAIL; reset `approval.macroApproved = false`. |
| Replay Divergence | Replay-recomputed hash ≠ stored hash for any artifact | CRITICAL | HARD FAIL; emit `ReplayDivergence`.                 |
| FeatureSpec Drift | `featureSpecHash` recompute ≠ stored                | CRITICAL | §12.4 HARD RESET (archive `ExecutionLogs/`).        |

HARD FAIL semantics:

- The orchestrator HALTS the current turn for that feature.
- A `DriftReport` is written.
- `replay.driftDetected = true` and `replay.lastReplayStatus = "DRIFT"`.
- NO auto-repair, NO inference, NO merging, NO bypass.
- Recovery requires explicit user input. The user may either
  (a) re-emit the drifted iteration as a refinement (new iteration,
  new front-matter `hash`, new binding) or
  (b) accept the drift by re-activating with a fresh FeatureSpec
  (which may trigger §12.4 reset if the spec content changed).

### 12.9 Replay Safety Rules

The Replay Engine MUST:

- NOT modify any artifact file (read-only on `ExecutionLogs/`).
- NOT trigger any agent under `.claude/agents/*`.
- NOT mutate `bindings.*`, `approval.*`, `progress.*`, `history`,
  `artifacts.*`, `iteration`, `stage`, `featureSpecHash`, or
  `featureSpecId`.
- ONLY mutate `replay.lastReplayAt`, `replay.lastReplayStatus`,
  `replay.driftDetected`, `replay.driftSummaryPath`,
  `replay.lastReplayPath`, and `lastUpdated`.
- Persist any of those mutations via §12.1 atomic write.
- Emit findings via the §12.7 DriftReport schema only; no
  free-form output.

Replay is **pure validation**. It cannot grant approval, advance
stages, or unblock gates.

### 12.10 v3 Validation Flow (on every activation)

```text
1. Load context.json (READ).
2. Validate against §11 invariants (binding chain, approval lock,
   concurrency, stage consistency).
3. Compute FeatureSpecHash; compare with stored (§12.4).
   IF mismatch → §12.4 HARD RESET; persist via §12.1; STOP.
4. Run drift checks (§12.8) on existing artifacts and bindings.
   IF any CRITICAL drift → HARD FAIL; emit DriftReport; STOP.
5. (Optional) On user request OR advisory trigger (§12.6),
   run Replay Engine.
6. Proceed with stage-driven dispatch per §11.
```

§12.10 wraps `§11 Resume Algorithm`; it does NOT replace it.

### 12.11 v3 Output Files

```text
docs/Claude/
  ExecutionArtifactSystem-v3-ReplayReport.md
  ExecutionArtifactSystem-v3-DriftReport.md
```

These are **runtime outputs** of §12.6 / §12.7 / §12.8. They are
NOT pre-created and NOT shipped empty.

`ReplayReport` schema:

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

`DriftReport` schema is per §12.7 (one block per drift entry).

Both files are append-only across activations: each new
report block is appended below the previous, separated by a
horizontal rule and a fenced timestamp. No prior block is ever
rewritten.

### 12.12 v3 Invariants

1. **No overwrite, ever** — plan / step artifacts are
   iteration- or step-versioned; replay/drift reports are
   append-only; `context.json` is rewritten only via §12.1 atomic
   rename of a freshly-canonicalized whole-file write.
2. **No hidden state** — every piece of state required to resume,
   replay, or detect drift is on disk under `.claude/orchestration/`
   or `ExecutionLogs/{FeatureId}/`.
3. **Full reconstructability from disk** — Replay can rebuild the
   complete execution trace using only on-disk artifacts and
   `context.json`.
4. **Replay produces identical state** — for any unmodified
   `ExecutionLogs/{FeatureId}/` and any unchanged FeatureSpec,
   replay yields `lastReplayStatus = "OK"` and zero drift entries.
5. **No decision-layer contamination** — the v3 layer never
   appears in any skill, gate predicate, score, or tier label.
   Removing §12 (and the `replay` subobject) yields identical
   governance behavior to the v2 system.

### 12.13 v3 Anti-Patterns (FORBIDDEN)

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

### 12.14 v3 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`, the
multiset of skill decisions, gate verdicts, IEG tier labels, and
QGS scores produced with §12 (Replay/Drift/atomic-write/canonical/
idempotency/FeatureSpecHash) present equals the multiset produced
with §12 absent. The v3 hardening is a pure persistence-layer
upgrade and a pure validation overlay; it never enters the
decision pillar.

### 12.15 Authority Order (extended)

```text
Constitution > Skills > Runtime > IEG > QGS
            > Execution Context > Artifacts > Replay / Drift Reports
```

The replay/drift layer sits **strictly below** every authority above
it. A higher layer overrides it on any conflict; no conflict can
arise because replay/drift are read-only with respect to decisions.

---

## 12.16 Hash Algorithm Versioning (v3.1, CRITICAL)

§12.16–§12.20 are the **v3.1 hardening additions** to §12. They
close persistence-layer failure modes that survived v3:
front-matter integrity, parent-directory crash safety, timeline
correctness, and FeatureId collision risk. They change NOTHING in
§§1–11, in §§12.1–12.15 decision semantics, in `stage-gates.md`,
in `pipeline.md`, or in any agent under `.claude/agents/*`. Gate 1
still fires only on the literal `APPROVED MACRO PLAN`.

The v3.1 layer is a strict superset of v3: every v3 invariant
(§12.12) still holds; v3.1 adds invariants on top. The
non-interference guarantee (§12.14) is preserved.

### 12.16.1 Algorithm Identifier

A single fixed identifier is introduced:

```text
hashAlgorithm = "sha256-v1"
```

`sha256-v1` is **the only legal value** under v3.1. It denotes:

- Hash function: `SHA-256` (FIPS 180-4) over canonical bytes.
- Canonicalization: §12.2 (UTF-8, LF, no BOM, no trailing
  whitespace, single trailing newline; lexicographic key order
  for JSON; compact form for hash inputs).
- Hash input scope: per §12.17 (full artifact = front-matter
  without `hash` field + body) for artifacts;
  `sha256(canonical(FeatureSpec JSON))` for `featureSpecHash`;
  `sha256(canonical(FeatureSpec.id raw UTF-8 bytes))` for the
  first segment of `FeatureId` (§11.1 / §12.20).

### 12.16.2 Front-Matter Field

Every v3.1 artifact front-matter block MUST carry the field:

```json
{
  "featureId":     "feat-xxxxxxxxxxxx-yyyy",
  "iteration":     1,
  "hashAlgorithm": "sha256-v1",
  "hash":          "sha256(...)",
  "parentHash":    "sha256(...) | null"
}
```

- `hashAlgorithm` is **mandatory** on MacroPlan, MicroPlan,
  ExecutionPlan, and every step-quad file written under v3.1.
- The field is included in the hash input (§12.17). The `hash`
  field is excluded from its own input.

### 12.16.3 Context Field

The v3.1 context schema adds a top-level `hashAlgorithm` field:

```json
{
  "schema":        "execution-artifact-system/v3.1",
  "schemaVersion": 31,
  "hashAlgorithm": "sha256-v1",
  "activeFeatureId": "...",
  "features": { "...": { "...": "..." } }
}
```

Rules:

- `hashAlgorithm` is mandatory at the context root.
- `hashAlgorithm` is mandatory inside every per-feature entry
  produced under v3.1 (mirrored at the feature level so per-feature
  archives are self-describing).
- The Replay Engine MUST validate that the artifact-level
  `hashAlgorithm` equals the context-level `hashAlgorithm`. A
  mismatch is a **Context Drift (CRITICAL)** event per §12.8.

### 12.16.4 No Multi-Algorithm Fallback

The Replay Engine MUST NOT:

- accept any value other than `sha256-v1`,
- attempt body-only re-hashing as a "compatibility fallback,"
- silently treat a missing `hashAlgorithm` field as `sha256-v1`,
- try alternative canonicalizations to "make hashes match."

A missing or differing `hashAlgorithm` is a **Context Drift
(CRITICAL)** event. The only valid recoveries are:
(a) the user re-emits the affected iteration as a new iteration
under v3.1 (new `hash`, new front-matter), or (b) the user
triggers an explicit reset (archive-and-rebuild), which on a
FeatureSpec change is the §12.4 HARD RESET path.

### 12.16.5 Legacy v3 Artifact Detection

Artifacts written under §§12.1–12.15 (pre-v3.1) lack the
`hashAlgorithm` field and were hashed as `sha256(canonical(body))`
with no front-matter coverage. On v3.1 activation:

- Such artifacts are detected at the validation step of the v3.1
  flow (§12.19 below extends §12.10).
- They are reported as `LegacyHashAlgorithm` entries in the
  `DriftReport` with severity **CRITICAL** (Context Drift class).
- The orchestrator HARD FAILs activation for that feature until
  the user triggers an explicit recovery action.

This is intentional: silent dual-mode hashing would defeat the
integrity guarantee. The transition cost is bounded — only
features with on-disk pre-v3.1 artifacts are affected.

---

## 12.17 Full Artifact Hash (v3.1, CRITICAL)

### 12.17.1 Problem (closed)

§11.4 / §12 defined `hash = sha256(canonical(body))`. That input
covers the artifact body only. It does NOT detect tampering of:

- `featureId` in front-matter (binding redirect),
- `iteration` in front-matter (replay-order swap),
- `parentHash` in front-matter (chain forgery),
- `hashAlgorithm` in front-matter (algorithm downgrade).

A fully reconstructable execution trace requires every byte of
the front-matter (except `hash` itself) to be covered.

### 12.17.2 New Definition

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

Where:

- `front_matter_without_hash_field` is the canonical JSON
  serialization of the front-matter object **with the `hash` key
  removed** (all other keys present and lexicographically
  ordered, compact form per §12.2).
- The literal separator `"\n---\n"` is fixed (LF + three hyphens
  + LF) and stable across all artifacts.
- `body` is the artifact text after the closing fence of the
  front-matter block, canonicalized per §12.2 (UTF-8, LF, no
  trailing whitespace, single trailing newline).

`hash` is **excluded** from its own hash input. **Everything else
is included**, including `hashAlgorithm`, `featureId`,
`iteration`, and `parentHash`.

### 12.17.3 Scope

§12.17 applies to every v3.1 artifact:

- `MacroPlans/{FeatureId}-MacroPlan-Iteration-{N}.md`
- `MicroPlans/{FeatureId}-MicroPlan-Iteration-{N}.md`
- `ExecutionPlans/{FeatureId}-ExecutionPlan-Iteration-{N}.md`
- `ImplementationLogs/ExecutionLog-Step-{X}.md`
- `ImplementationLogs/Diffs-Step-{X}.md`
- `ImplementationLogs/GeneratedFiles-Step-{X}.md`
- `ImplementationLogs/SafetySummary-Step-{X}.md`

§12.17 SUPERSEDES §11.4 and §12.2's hash-input scope where they
disagree. Canonicalization rules (§12.2) are unchanged.

### 12.17.4 Replay Validation

For every artifact encountered during replay:

1. Read raw bytes; parse front-matter JSON.
2. Reject if `hashAlgorithm != "sha256-v1"` (§12.16.4).
3. Compute `expected = sha256(canonical(frontMatter \ {"hash"}) + "\n---\n" + canonical(body))`.
4. Compare `expected` with the stored `hash`.
5. Mismatch → emit `HashDrift` (CRITICAL) per §12.8. HARD FAIL.

The Replay Engine MUST NOT recompute the hash with body-only
input as a fallback (§12.16.4).

### 12.17.5 Forbidden

- Hashing without first stripping the `hash` field.
- Hashing the front-matter and body as separate values and
  concatenating digests (the input is a single canonical byte
  stream).
- Re-ordering the front-matter / body composition (the literal
  separator and order are fixed in §12.17.2).

---

## 12.18 Atomic Write Completeness (v3.1, CRITICAL)

### 12.18.1 Problem (closed)

§12.1 defined the persistence sequence as
`tmp → flush → fsync → rename`. That is correct on POSIX file
systems for the **file** but does NOT guarantee the **rename
itself** is durable across crashes. After `rename`, the directory
entry change is in the parent directory's metadata, which is
itself buffered. A power loss between `rename` and the parent
directory's flush can lose the rename, leaving `context.json` at
the previous version while the in-memory orchestrator believes
the new version is durable.

### 12.18.2 New Sequence

Every write to `context.json` (or any single-file artifact whose
durability the orchestrator relies on for resume correctness)
MUST follow:

```text
1. write   bytes → context.json.tmp        (in same directory)
2. flush   context.json.tmp                (userland buffer → kernel)
3. fsync   context.json.tmp                (file data + metadata → disk)
4. rename  context.json.tmp → context.json (atomic dirent swap)
5. fsync   parent_directory                (dirent change → disk)
```

Rules:

- Every step MUST complete successfully before the next begins.
- The `.tmp` file MUST live in the same directory as the target
  so the rename is atomic on the same filesystem.
- The parent directory `fsync` (step 5) is required even when
  the OS appears to flush directories implicitly.
- ANY failure at any step → **HARD FAIL** the current turn for
  that feature. Downstream execution does NOT proceed. State is
  NOT silently considered durable.
- `.tmp` cleanup on failure is **best-effort**: a stale
  `context.json.tmp` is detected at next activation and removed
  before the next write attempt. A stale tmp is NEVER promoted
  by inference.

§12.18 EXTENDS §12.1: the four-step v3 sequence is preserved as
the prefix; the v3.1 addition is **step 5** and the formal HARD
FAIL semantics around any-step failure.

### 12.18.3 Scope

`context.json` is the primary target. The same rule applies to
any single-file artifact that the orchestrator treats as a
durability anchor. Step quads remain a four-file unit (§12.3);
each file in the quad is written under §12.18 individually, and
the quad's "complete" marker (`ExecutionLog-Step-{X}.md`) is
written **last** so its presence implies the quad's durability.

### 12.18.4 Forbidden

- Skipping the parent-directory `fsync`.
- Renaming before `fsync` of the tmp file.
- Returning success to the orchestrator before step 5 returns.
- Auto-recovering from a partial-write by re-attempting
  silently; failures surface as HARD FAIL.

---

## 12.19 Timeline Consistency Validation (v3.1, CRITICAL)

### 12.19.1 Problem (closed)

Replay (§12.6) validates structural and hash integrity but does
NOT validate **temporal correctness**. Three classes of timeline
corruption could survive v3:

- `history` entries out of chronological order,
- illegal stage transitions persisted in `history`,
- step logs missing or duplicated in the
  `ImplementationLogs/` sequence.

### 12.19.2 History Monotonicity

For every per-feature `history` array:

```text
∀ i ∈ [1 .. len(history) - 1] :
    history[i].ts > history[i-1].ts        (strictly increasing)
```

Comparison is over ISO-8601 UTC timestamps with full precision
(seconds + sub-second component if present). Equal timestamps
are NOT permitted; if two events occur in the same second, the
orchestrator MUST disambiguate with sub-second precision before
appending.

Violation → **Context Drift (CRITICAL)** per §12.8. HARD FAIL.

### 12.19.3 Stage Transition FSM

The set of legal stage transitions is fixed:

```text
macro              → macro_refinement
macro_refinement   → macro_refinement
macro_refinement   → micro
micro              → implementation
implementation     → governance
governance         → done
```

Plus the explicit reset edges (which produce a fresh
`features[FeatureId]` entry, not an in-place transition):

- §12.4 FeatureSpec drift HARD RESET → `stage = "macro"` on a
  new entry,
- §11.10 schema-unrecognized full reset → `stage = "macro"` on
  a new entry,
- §11.10 demote-on-missing-artifact → `stage` walks **backward**
  to the deepest stage whose artifact still exists; this is a
  recovery edge, not a forward transition, and MUST be marked
  `event: "demote"` in `history`.

Every other transition is illegal. Replay MUST reconstruct the
sequence of `stage` values from the `history` array (filtering
on stage-changing events) and validate every adjacent pair
against the FSM.

Violation → **Context Drift (CRITICAL)** per §12.8. HARD FAIL.

### 12.19.4 Step Sequence Completeness

For every feature with `progress.lastCompletedStep == L > 0`:

```text
∀ X ∈ [1 .. L] :
    ExecutionLogs/{FeatureId}/ImplementationLogs/ExecutionLog-Step-{X}.md
    MUST exist exactly once.
```

- No gaps: `ExecutionLog-Step-{X}.md` MUST exist for every
  `X ∈ [1..L]`.
- No duplicates: there MUST be exactly one file per step
  number; duplicate step numbers (e.g. via legacy archives in
  the same directory) are forbidden.
- The four-file step quad rule (§12.3) applies independently;
  step-completeness here checks only the canonical
  `ExecutionLog-Step-{X}.md` marker.

Gap or duplicate → **Replay Divergence (CRITICAL)** per §12.8.
HARD FAIL.

### 12.19.5 v3.1 Validation Flow

§12.10 is extended (not replaced). New ordered steps:

```text
1. Load context.json (READ).
2. Validate against §11 invariants.
3. Validate hashAlgorithm consistency (§12.16). [NEW v3.1]
4. Compute FeatureSpecHash; compare with stored (§12.4).
5. Run drift checks (§12.8) on existing artifacts and bindings.
6. Validate timeline consistency (§12.19.2 + §12.19.3 + §12.19.4). [NEW v3.1]
7. Validate full-artifact hash for every artifact (§12.17). [NEW v3.1, supersedes body-only check]
8. (Optional) On user request OR advisory trigger, run Replay Engine.
9. Proceed with stage-driven dispatch per §11.
```

Any CRITICAL drift at steps 3, 4, 5, 6, or 7 → HARD FAIL; emit
`DriftReport`; STOP.

### 12.19.6 Forbidden

- Skipping monotonicity checks for "legacy" entries.
- Tolerating a single illegal stage edge as "probably a typo."
- Auto-renumbering step files to close gaps.
- Inferring missing step content from neighboring steps.

---

## 12.20 FeatureId Hardening (v3.1)

### 12.20.1 Problem (closed)

§11.1 defined `FeatureId = "feat-" + first12(hex(sha256(FeatureSpec.id)))`.
The 48-bit prefix is collision-resistant in practice but not
collision-free, and it depends only on `FeatureSpec.id` — two
features sharing an `id` (intentionally or accidentally) collide
on the same path.

### 12.20.2 New Definition (forward-only)

For every feature created under v3.1:

```text
FeatureId = "feat-"
          + first12(hex(sha256(FeatureSpec.id)))           # legacy prefix
          + "-"
          + first4 (hex(sha256(canonical(FeatureSpec))))    # v3.1 suffix
```

Where:

- The legacy 12-char prefix is unchanged (preserves identity
  semantics for `FeatureSpec.id`).
- `canonical(FeatureSpec)` is the full FeatureSpec JSON
  canonicalized per §12.2 (the same input as `featureSpecHash`).
- `first4(hex(...))` is the first 4 lowercase hex characters of
  the SHA-256 digest (16 bits).
- The `"-"` separator is literal.
- Hex is lowercase end-to-end.

Combined collision resistance: 64 bits of namespace, deterministic
and stable over `(FeatureSpec.id, FeatureSpec content)`.

### 12.20.3 Stability

- For a fixed `FeatureSpec`, the v3.1 `FeatureId` is a pure
  function of `FeatureSpec.id` and the canonical FeatureSpec
  bytes. It NEVER changes across sessions, machines, `/clear`,
  or orchestrator restarts.
- A change to **any field** of the FeatureSpec other than `id`
  changes the suffix → produces a different `FeatureId`. This
  composes with §12.4 FeatureSpec drift detection: a mid-flight
  edit of acceptance criteria yields both a new `featureSpecHash`
  AND a new `FeatureId`, ensuring the new state cannot
  accidentally inherit the old artifact tree.

### 12.20.4 Forward-Only Migration

§12.20 is **forward-only**. Pre-v3.1 features whose
`FeatureId` already exists on disk under the legacy 12-char form
keep that path verbatim.

- No artifact is renamed.
- No directory is moved.
- No retroactive suffix is computed.

A pre-v3.1 feature is detected at activation when:
`FeatureId` (legacy form) ∈ on-disk `ExecutionLogs/` directory
listing AND there is no v3.1 entry for the same feature.

For such a feature, the orchestrator treats the legacy
`FeatureId` as authoritative and proceeds under §11–§12.15 rules.
Mixing v3.1 and pre-v3.1 artifacts inside the **same**
`ExecutionLogs/{FeatureId}/` tree is forbidden; if any artifact
in the tree carries `hashAlgorithm: sha256-v1`, every artifact
in the tree MUST carry it (§12.16.5 enforces this).

### 12.20.5 Path Mapping

```text
.claude/skills/orchestration/multi-agent-governed-execution/ExecutionLogs/
  └── feat-{first12}-{first4}/                  (v3.1)
      ├── MacroPlans/
      ├── MicroPlans/
      ├── ExecutionPlans/
      └── ImplementationLogs/

  └── feat-{first12}/                            (pre-v3.1, legacy)
      ├── MacroPlans/
      ├── MicroPlans/
      ├── ExecutionPlans/
      └── ImplementationLogs/
```

Both forms can coexist in the `ExecutionLogs/` root. Each
individual `{FeatureId}` directory uses exactly one form.

### 12.20.6 Forbidden

- Computing the v3.1 suffix over anything other than the
  full canonical FeatureSpec.
- Truncating to fewer than 4 suffix characters.
- Mixing legacy and v3.1 forms inside one feature's tree.
- Renaming an existing legacy `FeatureId` directory to add a
  suffix (would violate §12.13 "no overwrite, ever").

---

## 12.21 v3.1 Output Files

The v3.1 hardening adds four governance-documentation files
under `docs/Claude/`:

```text
docs/Claude/
  ExecutionArtifactSystem-v3.1-ExecutionLog.md
  ExecutionArtifactSystem-v3.1-Diffs.md
  ExecutionArtifactSystem-v3.1-GeneratedFiles.md
  ExecutionArtifactSystem-v3.1-SafetySummary.md
```

These are pre-existing-style documentation artifacts (consistent
with the v2 / v3 governance-doc set). They are NOT runtime
outputs and do NOT pre-create the v3 runtime outputs
(`ExecutionArtifactSystem-v3-ReplayReport.md`,
`ExecutionArtifactSystem-v3-DriftReport.md`), which remain
written-on-first-use per §12.11.

## 12.22 v3.1 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`, the
multiset of skill decisions, gate verdicts, IEG tier labels, and
QGS scores produced with §12.16–§12.20 present equals the
multiset produced with §12.16–§12.20 absent (assuming §§12.1–12.15
are otherwise present). The v3.1 layer is a strict persistence-
and-validation hardening; it never enters the decision pillar.

Authority order is unchanged:
**Constitution > Skills > Runtime > IEG > QGS > Execution Context
> Artifacts > Replay / Drift Reports**.

---

## 12.23 Canonical Function — Strict Definition (v3.2, CRITICAL)

§12.23–§12.28 are the **v3.2 hardening additions**. They close
three residual non-determinism / structural-integrity gaps that
survived v3.1: canonicalization ambiguity, timestamp-based
ordering instability, and absence of artifact-graph cohesion
validation. They change NOTHING in §§1–11, in §§12.1–12.22
decision semantics, in `stage-gates.md`, in `pipeline.md`, or in
any agent under `.claude/agents/*`. Gate 1 still fires only on
the literal `APPROVED MACRO PLAN`.

The v3.2 layer is a strict superset of v3.1: every prior
invariant still holds; v3.2 adds invariants on top. The
non-interference guarantee (§12.22) is preserved (§12.28).

### 12.23.1 Problem (closed)

§12.2 and §v3 referred to "canonical" form via a list of rules
(UTF-8, LF, lexicographic key order, etc.) but did NOT pin the
function down to a single byte-deterministic implementation
specification. Cross-environment hash drift remained possible
because of:

- ambiguous numeric serialization (e.g. `1.0` vs `1`,
  exponent forms, locale-dependent decimal separators),
- ambiguous string escaping (e.g. `\u0041` vs `A`),
- ambiguous Unicode normalization,
- ambiguous handling of trailing whitespace inside string
  values vs at end of file.

### 12.23.2 Strict Canonical Function

For every JSON value `J` and every byte-stream input, the
canonical function is defined by the following rules. **Every
rule is mandatory; every rule applies in the listed order.**

**Encoding**

- Output is UTF-8.
- No BOM (U+FEFF MUST NOT appear at offset 0).
- Line endings are LF (`0x0A`) only. CR (`0x0D`) MUST NOT
  appear except as a literal character inside a JSON string,
  in which case it MUST be escaped as `\r`.
- The output ends with exactly one trailing LF.
- No line in the output ends with whitespace before the LF.

**Object keys**

- Keys are sorted lexicographically by **byte order over the
  UTF-8 encoding** of the key (NOT UTF-16 code-unit order).
- Duplicate keys are FORBIDDEN; a JSON object with two equal
  keys is invalid input → reject.
- §12.23 SUPERSEDES §12.2's reference to UTF-16 ordering: v3.2
  fixes the ordering to UTF-8 byte order to remove
  language-runtime variance.

**Whitespace**

- Hash-input form: NO insignificant whitespace anywhere
  outside JSON string literals. No spaces after `:` or `,`.
- Human-readable form (e.g. `context.json` on disk): exactly
  two-space indent per nesting level; one key-value pair per
  line; no trailing whitespace; one LF at end of file.
- The HASH input is always the hash-input form. The
  human-readable form is for display ONLY and is NEVER hashed.

**Numbers**

- Integers serialize without a leading `+`, without a decimal
  point, and without an exponent. Negative zero (`-0`) MUST be
  serialized as `0`.
- Floats serialize in shortest round-trip form per IEEE-754
  double-precision (no trailing zeros after the decimal
  point; no leading zero before a fractional `.`; no
  exponent form unless the absolute value is `< 1e-6` or
  `>= 1e21`, in which case the lowercase `e` form
  is used with no leading zero in the exponent).
- `NaN`, `+Infinity`, `-Infinity` are FORBIDDEN.
- Locale-dependent decimal separators are FORBIDDEN; the
  decimal separator is always `.`.

**Strings**

- Strings are JSON strings per RFC 8259, with the following
  fixed escape policy:
  - `"`, `\`, and control characters `U+0000`–`U+001F` MUST
    be escaped using the shortest standard escape
    (`\"`, `\\`, `\b`, `\f`, `\n`, `\r`, `\t`, or `\uXXXX`
    where `XXXX` is lowercase hex).
  - All other code points are emitted **literally** in UTF-8.
    They are NEVER `\uXXXX`-escaped.
  - `\uXXXX` hex digits are lowercase.
  - Surrogate pairs are emitted as the corresponding
    code-point in UTF-8; lone surrogates are FORBIDDEN.
- Unicode normalization is **NFC**. Any input string is
  normalized to NFC before serialization. This eliminates
  composed-vs-decomposed drift.

**Booleans / null / arrays**

- `true`, `false`, `null` lowercase.
- Array element order is preserved verbatim from the input.
  No sorting, no deduplication.

**Determinism guarantee**

```text
canonical(J) MUST produce a single, byte-identical UTF-8
sequence on every conforming implementation, every OS, every
runtime, and every language. Any implementation that yields
a different byte sequence for the same logical input is
NON-CONFORMING and MUST NOT be used in the v3.2 pipeline.
```

### 12.23.3 Scope

§12.23 applies to every input that is hashed under v3.2:

- `featureSpecHash` — `sha256(canonical(FeatureSpec JSON))`.
- `artifactHash` — per §12.17, where the front-matter JSON
  serialization uses §12.23 canonical hash-input form.
- Context hashing (any future point where `context.json`
  fragments are hashed for binding or replay validation).
- All artifact body canonicalization (UTF-8, LF, no trailing
  whitespace, single trailing newline — unchanged from §v3,
  but §12.23.2 "Encoding" rules apply uniformly).

§12.23 SUPERSEDES §12.2 and §v3 canonicalization references
where they are weaker; it does NOT change which fields appear
in front-matter or the binding chain.

### 12.23.4 Forbidden

- Relying on a runtime's default `JSON.stringify` /
  `json.dumps` / `Newtonsoft.Json` output as canonical.
- Using locale-dependent number formatting.
- Emitting numeric trailing zeros for human readability.
- Escaping non-ASCII printable characters.
- Mixing CRLF and LF line endings.
- Emitting a BOM under any circumstance.

---

## 12.24 Logical Clock for History Ordering (v3.2, CRITICAL)

### 12.24.1 Problem (closed)

§12.19.2 enforced history monotonicity over ISO-8601 `ts`
values. `ts` is unreliable as the authority for ordering:

- system clocks drift between sessions and machines,
- two activations within the same wall-clock second can
  produce equal `ts` (sub-second precision is
  implementation-dependent),
- a clock skew event can produce non-monotonic `ts` even on
  a single machine,
- `ts` is informational metadata, not a causality record.

### 12.24.2 Sequence Field

Every per-feature `history` entry written under v3.2 MUST
carry an integer `sequence` field:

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

- `sequence` is an integer ≥ 1.
- Within a single per-feature `history` array, `sequence` is
  **strictly increasing** across consecutive entries. No
  gaps, no duplicates, no resets.
- `sequence = N` means "the Nth event ever appended to this
  feature's history." It is incremented by exactly 1 on
  every append.
- `sequence` is the **PRIMARY** ordering mechanism for
  replay, drift detection, and FSM reconstruction.
- `ts` is **INFORMATIONAL ONLY** under v3.2. It MUST NOT be
  used for ordering, monotonicity validation, or FSM
  reconstruction. It MAY be displayed to a human reader, but
  no decision logic of any kind reads `ts`.

### 12.24.3 Validation (replaces §12.19.2)

For every per-feature `history` array under v3.2:

```text
∀ i ∈ [1 .. len(history) - 1] :
    history[i].sequence == history[i-1].sequence + 1
```

- Strict +1 increment (MANDATORY). Gaps in `sequence` are
  FORBIDDEN.
- Duplicate `sequence` values are FORBIDDEN.
- The first history entry of any feature has `sequence = 1`.
- A demote, a drift reset, or an idempotent skip-event still
  appends a history entry with the next `sequence` value;
  there is no "silent" history append that bypasses the
  counter.

§12.24 SUPERSEDES §12.19.2 with respect to the **authority**
for monotonicity. The text "ts strictly increasing" in §12.19.2
is no longer the validating predicate under v3.2; the
validating predicate is `sequence` strict +1 increment per
§12.24.3. `ts` continues to be recorded for human display
but is non-authoritative.

### 12.24.4 Replay Validation

Replay (§12.6) MUST validate, in this order:

1. `sequence` continuity: every adjacent pair of history
   entries satisfies `sequence_{i+1} == sequence_i + 1`.
2. No duplicate `sequence` values across the entire array.
3. FSM reconstruction (§12.19.3) reads `stage` values in the
   order given by `sequence`, NOT by `ts`.

Violations:

- Gap in `sequence` (e.g. `..., 7, 9, ...`) →
  **Replay Divergence (CRITICAL)** per §12.8. HARD FAIL.
- Duplicate `sequence` (e.g. `..., 7, 7, ...`) →
  **Replay Divergence (CRITICAL)** per §12.8. HARD FAIL.
- `sequence` field missing on any v3.2 entry →
  **Context Drift (CRITICAL)** per §12.8. HARD FAIL.

### 12.24.5 Effect on Decisions

`sequence` is an ordering construct over the persistence and
validation pillars only. It MUST NOT:

- influence any skill verdict,
- influence any gate predicate,
- influence any QGS score or IEG tier label,
- be readable by any agent under `.claude/agents/*`.

Removing the `sequence` field from every v3.2 history entry
yields identical governance behavior (the persistence layer
becomes weaker, but the decision pillar is unaffected).

### 12.24.6 Forbidden

- Using `ts` as the ordering authority anywhere in v3.2 logic.
- Allowing equal `sequence` values to coexist in one
  history array.
- Resetting `sequence` mid-feature (the counter monotonically
  grows from 1 until the feature reaches `done` or is reset
  via §12.4 HARD RESET — and HARD RESET produces a fresh
  `features[FeatureId]` entry whose history starts at
  `sequence = 1`).
- Inferring a missing `sequence` value from neighboring
  entries.

---

## 12.25 Artifact Cohesion Validation (v3.2, CRITICAL)

### 12.25.1 Problem (closed)

§v2 and §v3 validate hash integrity per artifact and binding
parentage per chain link. They do NOT validate the
**graph-level cohesion** of the artifact set as a whole:

- two features' artifacts could in principle share a directory
  (cross-feature contamination),
- iteration numbers could be non-contiguous (a `MacroPlan-Iteration-3.md`
  on disk with no `Iteration-2.md`),
- a child artifact could exist without its parent (e.g. a
  MicroPlan with no MacroPlan in the same tree),
- a step log could carry a `parentHash` that matches one
  ExecutionPlan in the tree while sitting in a feature whose
  active ExecutionPlan is a different one.

### 12.25.2 Cohesion Rules

For every `ExecutionLogs/{FeatureId}/` tree, the following
MUST hold simultaneously:

**R1 — Uniform FeatureId.** Every artifact's
front-matter `featureId` MUST equal the directory's
`{FeatureId}`. Cross-feature contamination is FORBIDDEN.

**R2 — Contiguous iterations.** For each plan family
(MacroPlans, MicroPlans, ExecutionPlans):

```text
Let S = { iteration N : a file named
                       {FeatureId}-{Family}-Iteration-{N}.md
                       exists in the family directory }
S MUST equal {1, 2, ..., max(S)}  (1-based, no gaps).
```

If the family directory is empty, `S = ∅` and R2 is
vacuously satisfied.

**R3 — No orphan artifacts.**

- A MicroPlan iteration `M` is **bound** to the MacroPlan
  iteration whose `hash` equals `MicroPlan.parentHash`.
  That MacroPlan MUST exist on disk in the same feature
  tree. A MicroPlan whose `parentHash` cannot be resolved to
  an on-disk MacroPlan in the same tree is an **orphan**.
- An ExecutionPlan iteration `K` is bound to the MicroPlan
  iteration whose `hash` equals `ExecutionPlan.parentHash`.
  That MicroPlan MUST exist on disk in the same feature
  tree. Otherwise: **orphan**.
- A step log `Step-{X}` is bound to the ExecutionPlan
  iteration whose `hash` equals the step log's `parentHash`.
  That ExecutionPlan MUST exist on disk in the same feature
  tree AND MUST be the ExecutionPlan iteration referenced by
  `bindings.executionHash` at the time the step was written.
  Otherwise: **orphan**.

Orphan artifacts → **CRITICAL** per §12.25.3.

**R4 — Step-log binding exactness.** For every step log file
in `ImplementationLogs/`:

```text
step.parentHash MUST equal exactly one ExecutionPlan iteration
hash on disk in the same feature tree.
```

Cross-plan contamination (a step log whose `parentHash` matches
an old, superseded ExecutionPlan iteration when the active
plan is a newer iteration) is FORBIDDEN. Recovery requires
explicit user input — typically a new ExecutionPlan iteration
that re-binds the step.

**R5 — Directory purity.** No file under
`ExecutionLogs/{FeatureId}/` MAY carry a `featureId` other
than `{FeatureId}` in its front-matter. No subdirectory of
`ExecutionLogs/{FeatureId}/` MAY contain artifacts belonging
to a different feature. Mixed-feature directories are
FORBIDDEN; archived directories produced by §12.4 HARD RESET
(`{FeatureId}.drift-{ISO8601}/`) are excluded from this
check by name pattern.

**R6 — Step quad cohesion.** For every step number `X`
present in `ImplementationLogs/`, the four-file quad rule
(§12.3) is checked at the cohesion stage in addition to the
existing per-step idempotency check. Specifically:

- If `ExecutionLog-Step-{X}.md` exists, the other three
  files (`Diffs-Step-{X}.md`, `GeneratedFiles-Step-{X}.md`,
  `SafetySummary-Step-{X}.md`) MUST exist and MUST share the
  same `parentHash` and `featureId` as the ExecutionLog.
- A partial quad → `StepQuadIncomplete` (existing §12.3
  HARD FAIL semantics).
- A divergent `parentHash` within the same step quad →
  **Binding Drift (CRITICAL)** per §12.8. HARD FAIL.

### 12.25.3 Severity Mapping

| Cohesion Violation                        | Severity | DriftReport Drift Type |
|-------------------------------------------|----------|------------------------|
| R1 — non-uniform `featureId` in tree      | CRITICAL | Context                |
| R2 — missing iteration in plan family     | CRITICAL | Missing Artifact       |
| R3 — orphan MicroPlan / ExecutionPlan / step log | CRITICAL | Binding         |
| R4 — step log bound to non-active plan    | CRITICAL | Binding                |
| R5 — directory purity violation           | CRITICAL | Context                |
| R6 — divergent quad `parentHash`          | CRITICAL | Binding                |

All cohesion violations → HARD FAIL. NO auto-repair, NO
inference, NO orphan rebinding. Recovery is always explicit
user input (see §12.25.5).

### 12.25.4 Replay Cohesion Check

The Replay Engine (§12.6) gains a cohesion-validation step,
performed AFTER hash and binding validation and AFTER FSM
validation but BEFORE the "OK" verdict can be emitted:

```text
1. Hash validation       (§v3 + §12.17 full-artifact hash)
2. Binding validation    (§v2 parentHash chain)
3. Sequence validation   (§12.24, replaces ts ordering)
4. FSM validation        (§12.19.3, reads stages by sequence)
5. Cohesion validation   (§12.25, R1–R6)  [NEW v3.2]
6. Step completeness     (§12.19.4)
```

Order is fixed. A failure at any step short-circuits the
remaining steps for that feature and emits a DriftReport.

§12.25 SUPERSEDES the "Replay validation" portions of §v3
and §v3.1 only by ADDING the cohesion step; existing
validation steps are unchanged.

### 12.25.5 Recovery

Cohesion violations are NEVER auto-repaired:

- No artifact is silently rewritten to "fix" a `featureId`
  mismatch.
- No iteration file is silently created to "fill" an R2 gap.
- No step log is silently re-bound to a different
  ExecutionPlan.

The user MAY recover by either:

- emitting a fresh iteration up the chain (a new MacroPlan,
  MicroPlan, or ExecutionPlan iteration with a new front-
  matter hash and new bindings), at which point the orphan
  is left in place as historical residue (artifacts are
  append-only per §12.13) but is no longer the active
  binding, OR
- re-activating with a fresh FeatureSpec (which may trigger
  §12.4 HARD RESET if FeatureSpec content changed),
  archiving the entire `ExecutionLogs/{FeatureId}/` tree.

### 12.25.6 Forbidden

- Auto-rebinding orphan artifacts to the nearest live parent.
- Renumbering iterations to close R2 gaps.
- Merging two features' execution histories under a single
  `{FeatureId}` directory.
- Silently moving an artifact across feature trees.
- Treating a cross-plan step log as a "soft" warning.

---

## 12.26 v3.2 Validation Flow (extends §12.19.5)

§12.19.5 is extended (not replaced). The full v3.2 ordered
flow on every activation is:

```text
1.  Load context.json (READ).
2.  Validate against §11 invariants (binding chain,
    approval lock, concurrency, stage consistency).
3.  Validate hashAlgorithm consistency (§12.16). [v3.1]
4.  Compute FeatureSpecHash; compare with stored (§12.4).
5.  Run drift checks (§12.8) on existing artifacts and
    bindings.
6.  Validate sequence continuity (§12.24).        [v3.2, REPLACES ts ordering]
7.  Validate stage FSM (§12.19.3, reads by sequence).
8.  Validate step sequence completeness (§12.19.4).
9.  Validate full-artifact hash (§12.17).         [v3.1, supersedes body-only]
10. Validate artifact cohesion (§12.25, R1–R6).   [v3.2, NEW]
11. (Optional) On user request OR advisory trigger,
    run Replay Engine.
12. Proceed with stage-driven dispatch per §11.
```

Any CRITICAL drift at steps 3, 4, 5, 6, 7, 8, 9, or 10 →
HARD FAIL; emit `DriftReport`; STOP.

### 12.26.1 Validation Order Rationale

Order is fixed because each step assumes the previous step
held:

- Hash algorithm before any hash recomputation.
- FeatureSpec drift before any cohesion check (a HARD RESET
  invalidates the whole tree, so cohesion need not run).
- Sequence continuity before FSM (FSM walks `history`
  ordered by sequence; a broken sequence makes FSM
  meaningless).
- Step completeness before full-artifact hash (cheaper
  scan first).
- Cohesion last because it is the most expensive (graph-level)
  and only meaningful after all per-artifact integrity
  checks pass.

### 12.26.2 Replay vs. Activation

Steps 6 and 10 (sequence + cohesion) are run on every
activation as part of the validation flow. Replay (step 11)
re-runs them as a read-only verification cycle and emits a
`ReplayReport`.

The cost of running cohesion on every activation is bounded
by `O(num artifacts × num iterations)`; for the framework's
expected workloads (single-digit features, double-digit
iterations, double-digit steps) this is negligible.

---

## 12.27 v3.2 Output Files

The v3.2 hardening adds four governance-documentation files
under `docs/Claude/`:

```text
docs/Claude/
  ExecutionArtifactSystem-v3.2-ExecutionLog.md
  ExecutionArtifactSystem-v3.2-Diffs.md
  ExecutionArtifactSystem-v3.2-GeneratedFiles.md
  ExecutionArtifactSystem-v3.2-SafetySummary.md
```

These are documentation artifacts (consistent with the v2 /
v3 / v3.1 governance-doc set). They are NOT runtime outputs.
They do NOT pre-create the v3 runtime outputs
(`ExecutionArtifactSystem-v3-ReplayReport.md`,
`ExecutionArtifactSystem-v3-DriftReport.md`), which remain
written-on-first-use per §12.11.

The runtime drift reports continue to use the §12.7 schema;
new v3.2 cohesion violations are emitted as additional
DriftReport blocks under existing Drift Type values per
§12.25.3 (no new Drift Type enum value is introduced — the
existing `Context | Hash | Missing Artifact | Binding |
Replay Divergence` set is sufficient).

---

## 12.28 v3.2 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`, the
multiset of skill decisions, gate verdicts, IEG tier labels,
and QGS scores produced with §12.23–§12.27 present equals the
multiset produced with §12.23–§12.27 absent (assuming
§§12.1–12.22 are otherwise present). The v3.2 layer is a
strict canonicalization-and-cohesion hardening; it never
enters the decision pillar.

Concretely:

- §12.23 (canonical function) tightens hash determinism — it
  changes which inputs are accepted as canonical, but does
  not alter which decisions skills emit on canonical inputs.
- §12.24 (sequence) replaces `ts` as ordering authority — it
  changes which traces validate, but does not alter which
  decisions skills emit on validating traces.
- §12.25 (cohesion) adds a graph-level structural check — it
  rejects malformed artifact trees, but does not alter which
  decisions skills emit on well-formed trees.

Removing §§12.23–12.27 yields identical governance behavior
to v3.1 (assuming all artifacts under inspection were already
canonical, sequence-coherent, and graph-cohesive — i.e., the
v3.2 rules were not relied on as a load-bearing structural
guarantee).

Authority order is unchanged:
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

---

## 12.29 Canonical Equivalence Invariant (v3.3, CRITICAL)

§12.29–§12.33 are the **v3.3 hardening additions**. They close
four residual formal-consistency gaps that survived v3.2:
canonical equivalence, single-writer guarantees, FeatureSpec
semantic consistency at the cohesion layer, and deterministic
traversal in replay. They change NOTHING in §§1–11, in
§§12.1–12.28 decision semantics, in `stage-gates.md`, in
`pipeline.md`, or in any agent under `.claude/agents/*`.
Gate 1 still fires only on the literal `APPROVED MACRO PLAN`.

The v3.3 layer is a strict superset of v3.2. Every prior
invariant still holds; v3.3 adds invariants on top. The
non-interference guarantee (§12.28) is preserved (§12.34).
**No new Drift Type enum value is introduced.** All v3.3
violations map onto existing values
(`Hash | Binding | Missing Artifact | Context | Replay
Divergence`).

### 12.29.1 Problem (closed)

§12.23 (canonical function) guarantees byte-determinism for
a given input value, but does NOT explicitly guarantee that
two semantically-equivalent inputs (under RFC 8259) produce
the same canonical bytes. Without this guarantee, two
serializers that both pass §12.23 in isolation could still
produce different hashes for inputs that JSON considers
equivalent (e.g. `1` vs `1.0`, NFD vs NFC strings, distinct
key insertion orders).

### 12.29.2 Invariant

For any two JSON values `J1` and `J2`:

```text
If J1 ≡ J2 under RFC 8259 semantic equivalence,
then canonical(J1) == canonical(J2)
       (byte-identical UTF-8 sequence).
```

RFC 8259 semantic equivalence is defined as:

- Object equality: same set of keys, with semantically equal
  values per key. Object key insertion order is NOT semantic.
- Array equality: same length, with semantically equal
  elements at each index (order IS semantic).
- Number equality: same mathematical value under IEEE-754
  double precision. Lexical form is NOT semantic.
- String equality: same Unicode code-point sequence after
  Unicode normalization. Encoding form (escape vs literal,
  composed vs decomposed) is NOT semantic.
- Boolean / null equality: trivial.

### 12.29.3 Implications (mandatory)

To satisfy §12.29.2 the §12.23 canonical function MUST
collapse the following equivalence classes to a single
canonical form:

- **Numeric normalization.** `1 ≡ 1.0 ≡ 1.000 ≡ 1e0`. All
  collapse to a single canonical numeric serialization
  (integers without decimal/exponent; floats in shortest
  IEEE-754 round-trip form per §12.23.2).
- **Object key ordering.** Insertion-order variance is
  eliminated by the UTF-8 byte-order key sort (§12.23.2).
- **String normalization.** NFD vs NFC vs mixed encodings
  collapse via NFC normalization (§12.23.2). Equivalent
  escape vs literal forms collapse via the shortest-escape
  policy (§12.23.2).

§12.29 is an **invariant over §12.23**, not a redefinition
of §12.23. It clarifies the contract that §12.23's rules
already imply, and pins down the test that any conforming
implementation must satisfy.

### 12.29.4 Validation

A `canonical(...)` implementation that fails §12.29.2 for any
input pair is **non-conforming** and MUST NOT be used in the
v3.3 pipeline. The Replay Engine MAY use a curated equivalence
test vector (e.g. `{"a":1,"b":2}` vs `{"b":2,"a":1}`;
`1.0` vs `1`; `"\u00e9"` vs `"é"` after NFC) to verify the
implementation; failure of any vector is reported as
`HashDrift` (CRITICAL) per §12.8.

### 12.29.5 Forbidden

- Treating §12.29 as a relaxation of §12.23 (it is strictly
  a tightening).
- Using a serializer that produces different bytes for
  `{"a":1,"b":2}` and `{"b":2,"a":1}`.
- Using a serializer that produces different bytes for `1`
  and `1.0`.
- Using a serializer that produces different bytes for an
  NFD string and its NFC equivalent.

---

## 12.30 Single-Writer Invariant (v3.3, CRITICAL)

### 12.30.1 Problem (closed)

§12.24 (logical clock) assumes a single writer per feature
but does NOT formally state the assumption. Concurrent
writers (two orchestrator instances, two manual edits, a
crashed process resuming alongside a fresh one) could
produce conflicting `sequence` values, duplicate appends,
or partial step quads.

### 12.30.2 Invariant

For every `FeatureId`, AT MOST ONE active writer may append
to:

- the per-feature entry `context.json#features[FeatureId]`,
- any path under `ExecutionLogs/{FeatureId}/`.

Concurrent write attempts to the same `FeatureId` are
FORBIDDEN.

This is a **logical invariant**, not a runtime
synchronization feature. v3.3 introduces NO locks, NO file-
based mutexes, NO advisory locking, NO leases. The invariant
is enforced by detection at validation time (§12.30.3); a
violation is reported, not prevented at the syscall level.

### 12.30.3 Detection

A single-writer violation is detected when any of the
following occurs during validation or replay:

- Two history entries claim the same `sequence` value
  (duplicate sequence — already CRITICAL per §12.24).
- A history entry's `sequence` is less than the maximum
  observed `sequence` in the array (out-of-order append).
- A step quad on disk has a `parentHash` that does not match
  `bindings.executionHash` AND another quad for the same step
  number exists with a different `parentHash` (concurrent
  writes against different active ExecutionPlans).
- `progress.lastCompletedStep == L` but two distinct files
  named `ExecutionLog-Step-{X}.md` exist for some `X ≤ L`
  (a duplicate-write race condition).

Detection mapping to existing Drift Types:

| Detection                               | Drift Type        |
|-----------------------------------------|-------------------|
| Duplicate `sequence`                    | Replay Divergence |
| Out-of-order `sequence` append          | Replay Divergence |
| Conflicting step quad `parentHash`      | Binding           |
| Duplicate step file for same step `X`   | Replay Divergence |

All single-writer detections → **HARD FAIL** per §12.8. NO
auto-repair, NO last-writer-wins, NO concurrent-merge.

### 12.30.4 Recovery

Recovery is always explicit user input:

- Identify and disable the second writer.
- Either accept the persisted history as-of the latest
  consistent `sequence` value (truncate forward by NOT
  promoting any later inconsistent state — but do NOT delete
  on-disk artifacts; append-only rule §12.13 holds), OR
- re-activate with a fresh FeatureSpec to trigger §12.4
  HARD RESET (archive `ExecutionLogs/{FeatureId}/`).

The orchestrator MUST NOT silently merge two divergent
write streams.

### 12.30.5 Forbidden

- Introducing locks, file-mutexes, leases, or any runtime
  concurrency primitive.
- Treating a duplicate `sequence` as "probably benign retry"
  and silently dropping one entry.
- Last-writer-wins resolution of conflicting step quads.
- Auto-merging two writers' divergent histories.

---

## 12.31 R7 — FeatureSpec Consistency (v3.3, CRITICAL)

### 12.31.1 Problem (closed)

§12.25 cohesion rules R1–R6 validate **structural** integrity
of an artifact tree (uniform `featureId`, contiguous
iterations, no orphans, etc.) but do NOT validate that every
artifact in the tree was produced from the **same**
FeatureSpec content. A drift event combined with a
partially-archived tree could leave artifacts in the active
tree whose `featureSpecHash` no longer matches the live
spec, even though their `featureId` field is uniform.

### 12.31.2 Rule (extends §12.25)

**R7 — FeatureSpec Consistency.** For every artifact in
`ExecutionLogs/{FeatureId}/`:

- MacroPlan, MicroPlan, ExecutionPlan: each artifact's
  front-matter MUST carry a `featureSpecHash` field whose
  value is the canonical FeatureSpec hash (per §12.4) at
  the time the artifact was written.
- Step logs: each step quad file's front-matter MUST carry
  a `featureSpecHash` matching the ExecutionPlan iteration
  to which it is bound (via `parentHash`).
- All artifact `featureSpecHash` values across the tree
  MUST resolve to a single value, and that value MUST equal
  `features[FeatureId].featureSpecHash` in `context.json`.

**R7.1 — Mandatory front-matter field.** Under v3.3, every
artifact front-matter MUST include the `featureSpecHash`
field. The v3.3 front-matter shape is:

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

The `hash` field continues to be excluded from its own input
per §12.17.2. The `featureSpecHash` field IS included in the
hash input (via §12.17 full-artifact hash), so any tampering
with the spec-hash claim is itself a **Hash Drift (CRITICAL)**.

### 12.31.3 Validation

R7 is checked during the cohesion stage of the validation
flow. Specifically:

```text
1. For each plan artifact and each step quad file:
   read front-matter; require `featureSpecHash` present.
2. Collect distinct `featureSpecHash` values across the
   entire tree into set H.
3. R7 holds iff |H| == 1 AND H == {features[FeatureId].featureSpecHash}.
```

Violation mapping:

| Condition                                              | Drift Type | Severity |
|--------------------------------------------------------|------------|----------|
| `featureSpecHash` field missing on any v3.3 artifact   | Context    | CRITICAL |
| `\|H\| > 1` (mixed spec hashes in one tree)            | Context    | CRITICAL |
| `H != {context featureSpecHash}`                       | Context    | CRITICAL |

All R7 violations → **HARD FAIL**. NO auto-rebinding, NO
silent resolution. Recovery per §12.25.5.

### 12.31.4 Forward-only Migration

R7.1 is forward-only. Pre-v3.3 artifacts written under v2,
v3, v3.1, or v3.2 lack the `featureSpecHash` front-matter
field. They are detected at validation and flagged as
**Context Drift (CRITICAL)** per the table above. Recovery
options follow §12.16.5 / §12.25.5: re-emit the affected
iteration under v3.3 (new front-matter, new hash) OR trigger
archive-and-rebuild (fresh FeatureSpec activation, §12.4
HARD RESET on content change).

§12.31 SUPERSEDES §12.25 with respect to the rule count
(now R1–R7) and the front-matter shape (adds
`featureSpecHash`); every other §12.25 rule is preserved
verbatim.

### 12.31.5 Forbidden

- Auto-rebinding artifacts whose `featureSpecHash` differs
  from the context value.
- Recomputing `featureSpecHash` from the live FeatureSpec
  and silently writing it onto an existing artifact's
  front-matter.
- Treating mixed spec hashes as "probably a partial
  archive" and tolerating them.

---

## 12.32 Deterministic Traversal Invariant (v3.3, CRITICAL)

### 12.32.1 Problem (closed)

§12.6 Replay traverses the artifact chain "in deterministic
order" but does not pin the order to a programmatic
specification. An implementation that uses filesystem
enumeration (`readdir`, `glob`, OS directory listing) would
produce different orders on different filesystems (ext4 vs
APFS vs NTFS, sorted vs unsorted directory entries), making
replay non-deterministic across machines.

### 12.32.2 Invariant

Replay traversal MUST follow an explicit numeric ordering:

| Family                | Ordering                                           |
|-----------------------|----------------------------------------------------|
| MacroPlans            | by `iteration` ASC (numeric, NOT lexicographic)    |
| MicroPlans            | by `iteration` ASC (numeric)                       |
| ExecutionPlans        | by `iteration` ASC (numeric)                       |
| ImplementationLogs    | by step index `X` ASC (numeric)                    |

Numeric ordering means `Iteration-2 < Iteration-10`, NOT the
lexicographic order in which `Iteration-10 < Iteration-2`.

### 12.32.3 Source of Truth

The iteration / step number used for ordering is read from
the artifact's **filename** (`Iteration-{N}` or `Step-{X}`)
AND cross-checked against the front-matter `iteration` field.
A mismatch between filename number and front-matter number
is a **Context Drift (CRITICAL)**.

### 12.32.4 Forbidden

- Using `glob`, `readdir`, `ls`, OS directory enumeration
  order, or any filesystem-native ordering as the traversal
  source.
- Using lexicographic string ordering of filenames.
- Using `mtime`, `ctime`, `atime`, or any inode metadata as
  an ordering signal.
- Using insertion order in any data structure that does not
  preserve numeric ordering across runtimes.

### 12.32.5 Validation

Replay MUST construct the traversal sequence by:

1. Enumerating all files in each family directory.
2. Parsing the iteration / step number from the filename
   pattern.
3. Sorting numerically (ascending).
4. Verifying `iteration` continuity (R2 from §12.25).
5. Verifying step continuity (§12.19.4).
6. Reading front-matter and cross-checking the number.

Any departure from this sequence is a non-conforming
implementation and produces non-deterministic replay output.
Detection at the validation step is via R2 / §12.19.4 / §12.32.3
(filename-vs-front-matter mismatch).

---

## 12.33 v3.3 Validation Flow (extends §12.26)

§12.26 is extended (not replaced). The v3.3 ordered flow on
every activation is:

```text
1.   Load context.json (READ).
2.   Validate against §11 invariants.
3.   Validate hashAlgorithm consistency (§12.16).
4.   Compute FeatureSpecHash; compare with stored (§12.4).
5.   Run drift checks (§12.8) on existing artifacts and
     bindings.
5.1  Validate canonical equivalence (§12.29).        [NEW v3.3]
6.   Validate sequence continuity (§12.24).
6.1  Validate single-writer invariant (§12.30).      [NEW v3.3]
7.   Validate stage FSM (§12.19.3).
8.   Validate step sequence completeness (§12.19.4).
9.   Validate full-artifact hash (§12.17).
10.  Validate artifact cohesion (R1–R7, §12.25 + §12.31).
                                                     [MODIFIED v3.3]
11.  (Optional) Run Replay Engine; traversal MUST follow
     §12.32 deterministic ordering.                  [MODIFIED v3.3]
12.  Proceed with stage-driven dispatch per §11.
```

Any CRITICAL drift at steps 3, 4, 5, 5.1, 6, 6.1, 7, 8, 9,
or 10 → HARD FAIL; emit `DriftReport`; STOP.

### 12.33.1 Order Rationale

- Step 5.1 (canonical equivalence) runs after structural
  drift (step 5) because equivalence checks are meaningless
  on a tree that already failed hash integrity.
- Step 6.1 (single-writer) runs immediately after sequence
  continuity (step 6) because the detection signals
  (duplicate / out-of-order `sequence`) are inferred from
  the same array.
- Step 10 cohesion now includes R7 (FeatureSpec consistency)
  and remains the most expensive validation, retained at
  step 10.
- Step 11 replay traversal is pinned to numeric ordering;
  no other replay logic changes.

---

## 12.34 v3.3 Output Files & Non-interference Invariant

### 12.34.1 Output Files

The v3.3 hardening adds four governance-documentation files
under `docs/Claude/`:

```text
docs/Claude/
  ExecutionArtifactSystem-v3.3-ExecutionLog.md
  ExecutionArtifactSystem-v3.3-Diffs.md
  ExecutionArtifactSystem-v3.3-GeneratedFiles.md
  ExecutionArtifactSystem-v3.3-SafetySummary.md
```

These are documentation artifacts, consistent with the v2 /
v3 / v3.1 / v3.2 governance-doc set. They are NOT runtime
outputs. They do NOT pre-create the v3 runtime outputs.

**No new Drift Type enum value is introduced.** All v3.3
violations map onto existing values per §12.29 / §12.30 /
§12.31 / §12.32.

### 12.34.2 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`,
the multiset of skill decisions, gate verdicts, IEG tier
labels, and QGS scores produced with §§12.29–12.33 present
equals the multiset produced with §§12.29–12.33 absent
(assuming §§12.1–12.28 are otherwise present). The v3.3
layer is a strict formal-consistency hardening; it never
enters the decision pillar.

Concretely:

- §12.29 (canonical equivalence) is an invariant over
  §12.23; it does not alter which decisions skills emit on
  conforming canonical inputs.
- §12.30 (single-writer) is a detection-only invariant; it
  does not introduce locks or alter agent dispatch.
- §12.31 (R7) is a cohesion extension; it adds a structural
  check, not a decision input.
- §12.32 (deterministic traversal) is a replay-ordering
  pin; it does not alter which artifacts replay validates
  or which decisions skills emit.

Removing §§12.29–12.33 yields identical governance behavior
to v3.2 (assuming all artifacts under inspection were
already canonically-equivalent, single-writer-coherent,
spec-consistent, and traversal-ordered — i.e., the v3.3
rules were not relied on as a load-bearing structural
guarantee).

Authority order is unchanged:
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

---

## 12.35 Canonical Validation Requirement (v3.3.1, CRITICAL)

§12.35–§12.39 are the **v3.3.1 enforcement additions**. They
do NOT redesign any v3.3 rule, NOT modify any existing
invariant, NOT remove any rule, NOT introduce new abstraction
layers, and NOT introduce new Drift Type enum values. They
add **execution-level enforcement** for four declared-but-
not-actively-enforced invariants from v3.3:

1. canonical equivalence (declared in §12.29, now executed),
2. single-writer (declared in §12.30, now fingerprinted),
3. FeatureSpecHash origin (declared in §12.4 / §12.31, now
   cryptographically bound to MacroPlan iteration 1),
4. iteration continuity (declared in §12.25 R2, now
   independently validated under §12.32 traversal).

§12.35–§12.39 change NOTHING in §§1–11, in §§12.1–12.34
decision semantics, in `stage-gates.md`, in `pipeline.md`,
or in any agent under `.claude/agents/*`. Gate 1 still fires
only on the literal `APPROVED MACRO PLAN`.

### 12.35.1 Problem (closed)

§12.29 (canonical equivalence) is a **declared** invariant.
Validation flow §12.33 step 5.1 lists "validate canonical
equivalence (v3.3)" but does NOT mandate execution of an
equivalence test vector. A conforming implementation could
parse the rule and skip the check.

### 12.35.2 Requirement

At least one canonical equivalence test vector MUST be
executed during validation (§12.33 step 5.1). Execution is
mandatory; not optional, not advisory.

The test vector MUST include, at minimum:

- **Numeric equivalence.** A pair `(1, 1.0)` AND a pair
  `(1, 1e0)` AND a pair `(0.1, 1e-1)`. Each pair MUST
  canonicalize to byte-identical UTF-8 output.
- **Key ordering variance.** A pair
  `({"a":1,"b":2}, {"b":2,"a":1})`. MUST canonicalize to
  byte-identical output.
- **Unicode normalization.** A pair where one element is
  NFD-encoded and the other is NFC-encoded for the same
  Unicode string (e.g. `"é"` as `U+0065 U+0301` vs
  `U+00E9`). MUST canonicalize to byte-identical output.

The test vector is fixed by §12.35.2 above; implementations
MAY include additional pairs but MUST NOT remove or weaken
any of the listed pairs.

### 12.35.3 Failure Conditions

| Condition                                     | Drift Type | Severity |
|-----------------------------------------------|------------|----------|
| Validation step 5.1 not executed at all       | Context    | CRITICAL |
| Test vector mismatch on any required pair     | Hash       | CRITICAL |

Both → HARD FAIL per §12.8. Recovery requires the
implementation to be replaced with one that executes the
test vector and passes every required pair.

### 12.35.4 Forbidden

- Treating §12.35 as advisory.
- Subsetting the required pairs.
- Conditionally skipping execution based on environment
  flags, optimization levels, or run mode.
- Caching the test-vector outcome across runs (the test
  vector MUST be executed on every activation; the cost is
  negligible and the determinism guarantee depends on per-
  activation execution).

§12.35 SUPERSEDES §12.33 step 5.1's "(Optional)" connotation
where any implementation reading prior text concluded the
check could be skipped; the step is mandatory under v3.3.1.

---

## 12.36 Writer Fingerprint Invariant (v3.3.1, CRITICAL)

### 12.36.1 Problem (closed)

§12.30 (single-writer invariant) detects observable
violations (duplicate `sequence`, conflicting step quad
`parentHash`, etc.) but does NOT detect **silent
interleaving** — two writers that coordinate on `sequence`
counter assignment but produce semantically inconsistent
artifacts could pass §12.30 detection. The invariant is
declared but not cryptographically witnessed.

### 12.36.2 Definition

Each execution of the orchestrator for a given `FeatureId`
MUST bind to a single writer fingerprint:

```text
writerFingerprint = sha256(canonical(
  {
    "runtimeId": "string — process / runtime instance identifier",
    "sessionId": "string — orchestrator session identifier"
  }
))
```

Where:

- `runtimeId` is a string stable for the lifetime of the
  orchestrator runtime instance (e.g. process start UUID,
  container ID, OS process group).
- `sessionId` is a string stable for the lifetime of the
  orchestrator session (e.g. CLI invocation UUID, REPL
  session token).
- `canonical(...)` is §12.23 / §12.29.
- `sha256` produces lowercase hex per §12.16.

The exact source of `runtimeId` and `sessionId` is
implementation-dependent. The contract is: both strings MUST
remain stable for the duration of any contiguous write
sequence to a feature, and they MUST change between
independent runtime / session boundaries.

### 12.36.3 Persistence

The v3.3.1 context schema adds a per-feature field:

```json
{
  "features": {
    "feat-xxxxxxxxxxxx-yyyy": {
      "...": "all v3.3 fields preserved",
      "writerFingerprint": "string — sha256 hex"
    }
  }
}
```

Rules:

- `writerFingerprint` is set on the FIRST persistence point
  of a feature (the first context write that creates the
  per-feature entry, typically the Macro Plan iteration 1
  emission).
- `writerFingerprint` MUST remain constant across the entire
  `sequence` history of the feature. Every subsequent
  persistence point MUST verify that the recomputed
  fingerprint equals the stored value.
- A change in `runtimeId` or `sessionId` between two
  persistence points means a new writer is attempting to
  append to an existing feature's history; this is a
  single-writer violation.

### 12.36.4 Validation

At validation step 6.2 (added by §12.39):

```text
1. Recompute writerFingerprint = sha256(canonical({
     "runtimeId": current_runtimeId,
     "sessionId": current_sessionId
   }))
2. If features[FeatureId].writerFingerprint is null:
     this is the first write; set it on next persistence.
   Else:
     if recomputed != stored → Replay Divergence (CRITICAL).
     HARD FAIL.
```

Mapping to existing Drift Types:

| Condition                                            | Drift Type        |
|------------------------------------------------------|-------------------|
| `writerFingerprint` mismatch                         | Replay Divergence |
| `writerFingerprint` field missing on v3.3.1 entry    | Context           |

Both → HARD FAIL.

### 12.36.5 Recovery

Single-writer violations are NEVER auto-resolved. Recovery
options follow §12.30.4:

- Identify and disable the second writer.
- Either accept the persisted history at the latest
  consistent state (without truncating on-disk artifacts;
  append-only §12.13 holds), OR
- re-activate with a fresh FeatureSpec to trigger §12.4
  HARD RESET.

### 12.36.6 Forbidden

- Introducing locks, file-mutexes, leases, or any runtime
  concurrency primitive (writer fingerprint is a detection
  mechanism, NOT a synchronization mechanism).
- Recomputing `writerFingerprint` from a stable seed shared
  across writers (would defeat detection).
- Using a fingerprint with insufficient entropy
  (`runtimeId` and `sessionId` MUST be distinct strings per
  independent run; reusing constants is non-conforming).
- Treating fingerprint mismatch as "probably benign restart"
  and silently overwriting the stored value.

§12.36 EXTENDS §12.30 by adding a cryptographic witness for
the single-writer invariant. §12.30's existing detection
signals remain authoritative; §12.36 adds a fifth signal
(fingerprint mismatch) that catches silent interleaving
which the other four signals miss.

---

## 12.37 FeatureSpec Binding Invariant (v3.3.1, CRITICAL)

### 12.37.1 Problem (closed)

§12.4 defines `FeatureSpecHash = sha256(canonical(FeatureSpec
JSON))` and §12.31 R7 validates that all artifacts in a tree
share a single `featureSpecHash` matching the context value.
Neither rule formally binds the stored `featureSpecHash` to
the FeatureSpec that **originally generated** MacroPlan
iteration 1. A subsequent edit to the FeatureSpec content
followed by a context-only update would produce a tree where
R7 passes (uniform value, matching context) but the value no
longer reflects the FeatureSpec that authored the trace.

### 12.37.2 Invariant

For every feature created under v3.3.1:

```text
features[FeatureId].featureSpecHash
  ==
  sha256(canonical(FeatureSpec used to generate MacroPlan iteration 1))
```

Rules:

- `featureSpecHash` is computed and stored on the **first
  persistence point** that authors MacroPlan iteration 1 of
  the feature.
- After MacroPlan iteration 1 is written, `featureSpecHash`
  is **frozen**: NO recomputation, NO update, NO
  recomputation-and-rewrite path is permitted.
- Any subsequent activation that detects a recomputed
  `FeatureSpecHash != stored` triggers §12.4 HARD RESET
  (existing behavior; v3.3.1 reaffirms it).
- The stored value MUST be cryptographically bound to the
  spec that created the trace, not to the spec currently in
  hand.

### 12.37.3 Validation (extends §12.33 step 4)

At validation step 4:

```text
1. Recompute current = sha256(canonical(currentFeatureSpec)).
2. Read stored = features[FeatureId].featureSpecHash.
3. If stored is null AND no MacroPlan iteration 1 exists:
     this is the first activation; current is set on next persist.
   Else if MacroPlan iteration 1 exists:
     read iter1.featureSpecHash from MacroPlan iteration 1
     front-matter.
     If iter1.featureSpecHash != stored → FeatureSpec Drift (CRITICAL).
     If current != stored → §12.4 HARD RESET.
   Else (stored set but iteration 1 missing):
     §11.10 demote-on-missing-artifact path applies.
```

Mapping to existing Drift Types:

| Condition                                                            | Drift Type          |
|----------------------------------------------------------------------|---------------------|
| MacroPlan iter 1 `featureSpecHash` ≠ context `featureSpecHash`       | FeatureSpec Drift   |
| Recomputed current spec hash ≠ stored                                | FeatureSpec Drift   |
| `featureSpecHash` recomputed and rewritten silently                  | Context             |

All → HARD FAIL or HARD RESET per existing semantics.

### 12.37.4 Cryptographic Binding

The binding is two-way:

- The **context** stores `featureSpecHash` as the canonical
  origin claim.
- The **MacroPlan iteration 1 artifact** stores the same
  value in its front-matter `featureSpecHash` field
  (introduced under §12.31 R7.1).
- The **artifact hash** (§12.17 full-artifact hash) covers
  the front-matter `featureSpecHash`, so any tampering
  produces Hash Drift.
- The **context value** is cross-checked against the
  iteration 1 front-matter at every activation (§12.37.3).

This three-way cross-check (context ↔ iter 1 front-matter ↔
recomputed) makes silent rewrite of `featureSpecHash`
detectable.

### 12.37.5 Forbidden

- Recomputing `featureSpecHash` from the live FeatureSpec
  after MacroPlan iteration 1 exists, and silently writing
  it onto the context.
- Skipping the iter-1-vs-context cross-check.
- Treating a `featureSpecHash` mismatch as "probably a spec
  evolution" and weakening HARD FAIL to WARN.
- Bypassing §12.4 HARD RESET when `featureSpecHash` drift
  is detected.

§12.37 SUPERSEDES §12.31 R7 with respect to **origin
binding**: R7 ensures uniformity within a tree;
§12.37 ensures the uniform value is cryptographically
bound to the spec that generated iteration 1. Both rules
remain in force.

---

## 12.38 Iteration Continuity Invariant (v3.3.1, CRITICAL)

### 12.38.1 Problem (closed)

§12.25 R2 defines contiguous iterations as a cohesion rule.
§12.32 (deterministic traversal) pins traversal to numeric
ASC ordering but does NOT independently validate continuity.
A tree with non-contiguous iterations could pass numeric
traversal (each iteration found is processed in order) yet
silently skip a missing iteration if R2 validation is not
executed in lockstep.

### 12.38.2 Invariant

For every plan family in `ExecutionLogs/{FeatureId}/`
(MacroPlans, MicroPlans, ExecutionPlans):

```text
Let S_family = { N : artifact named
                     {FeatureId}-{Family}-Iteration-{N}.md
                     exists in the family directory }

S_family MUST equal {1, 2, ..., max(S_family)}
                    (1-based, contiguous, no gaps,
                     no duplicates).
```

If `S_family` is empty, the rule is vacuously satisfied.

§12.38 REAFFIRMS §12.25 R2 and adds an **independent
validation step** that runs AFTER cohesion validation, so
that an implementation skipping R2 still encounters
continuity validation as a separate gate.

### 12.38.3 Validation (added at §12.33 step 10.1)

After cohesion (step 10) and before optional replay
(step 11), the validation flow runs:

```text
1. For each plan family directory:
   a. Enumerate file names.
   b. Parse iteration numbers from filename pattern
      {FeatureId}-{Family}-Iteration-{N}.md.
   c. Build set S of distinct iteration numbers.
   d. Verify S == {1, 2, ..., max(S)}:
      - missing N in [1..max(S)] → Context Drift (CRITICAL).
      - duplicate N (same file present twice) → Context
        Drift (CRITICAL).
   e. Cross-check filename N == front-matter `iteration`
      for each artifact (already required by §12.32.3;
      reaffirmed here).
```

Mapping to existing Drift Types:

| Condition                                       | Drift Type | Severity |
|-------------------------------------------------|------------|----------|
| Missing iteration in family (gap)               | Context    | CRITICAL |
| Duplicate iteration filename                    | Context    | CRITICAL |
| Filename ↔ front-matter iteration mismatch      | Context    | CRITICAL |

All → HARD FAIL.

### 12.38.4 Step Sequence (separate)

Step continuity (§12.19.4) is unchanged. §12.38 covers plan
family iterations only; step quads have their own
completeness rule.

### 12.38.5 Forbidden

- Auto-renumbering iterations to close gaps.
- Auto-deleting one of two duplicate iteration files (the
  rule is detection-only; recovery is explicit user input).
- Tolerating a single-iteration gap as "probably an
  in-progress refinement."

§12.38 EXTENDS §12.25 R2 by adding an independent
validation gate. §12.25 R2 remains in force as part of
cohesion validation; §12.38 ensures continuity is checked
even if a non-conforming implementation skips R2.

---

## 12.39 v3.3.1 Validation Flow (extends §12.33)

§12.33 is extended (not replaced). The v3.3.1 ordered flow
on every activation is:

```text
1.    Load context.json (READ).
2.    Validate against §11 invariants.
3.    Validate hashAlgorithm consistency (§12.16).
4.    Compute FeatureSpecHash; cross-check with context
      AND with MacroPlan iteration 1 front-matter (§12.37).
                                                      [STRENGTHENED v3.3.1]
5.    Run drift checks (§12.8) on existing artifacts and
      bindings.
5.1   Validate canonical equivalence — declared (§12.29).
5.2   Execute canonical equivalence test vector (§12.35).
                                                      [NEW v3.3.1]
6.    Validate sequence continuity (§12.24).
6.1   Validate single-writer invariant (§12.30).
6.2   Validate writerFingerprint (§12.36).            [NEW v3.3.1]
7.    Validate stage FSM (§12.19.3).
8.    Validate step sequence completeness (§12.19.4).
9.    Validate full-artifact hash (§12.17).
10.   Validate artifact cohesion (R1–R7, §12.25 + §12.31).
10.1  Validate iteration continuity per family (§12.38).
                                                      [NEW v3.3.1]
11.   (Optional) Run Replay Engine; traversal MUST follow
      §12.32 deterministic ordering.
12.   Proceed with stage-driven dispatch per §11.
```

Any CRITICAL drift at steps 3, 4, 5, 5.1, 5.2, 6, 6.1, 6.2,
7, 8, 9, 10, or 10.1 → HARD FAIL; emit `DriftReport`; STOP.

### 12.39.1 Order Rationale

- Step 5.2 (canonical execution) runs immediately after
  the declared check (5.1) so the executable witness is
  paired with the rule it enforces.
- Step 6.2 (writer fingerprint) runs immediately after the
  observable single-writer signals (6.1) so the
  cryptographic witness extends the same enforcement layer.
- Step 10.1 (iteration continuity) runs after cohesion (10)
  as an independent backstop; even if a non-conforming
  implementation skips R2 inside cohesion, step 10.1
  provides a separate gate.
- Step 4 strengthens existing FeatureSpec drift detection
  by adding the iter-1 cross-check; it does NOT add a new
  step number.

---

## 12.40 v3.3.1 Output Files & Non-interference Invariant

### 12.40.1 Output Files

The v3.3.1 hardening adds four governance-documentation
files under `docs/Claude/`:

```text
docs/Claude/
  ExecutionArtifactSystem-v3.3.1-ExecutionLog.md
  ExecutionArtifactSystem-v3.3.1-Diffs.md
  ExecutionArtifactSystem-v3.3.1-GeneratedFiles.md
  ExecutionArtifactSystem-v3.3.1-SafetySummary.md
```

These are documentation artifacts. **No new Drift Type enum
value is introduced.** All v3.3.1 violations map onto
existing values per §12.35.3 / §12.36.4 / §12.37.3 /
§12.38.3.

### 12.40.2 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`,
the multiset of skill decisions, gate verdicts, IEG tier
labels, and QGS scores produced with §§12.35–12.39 present
equals the multiset produced with §§12.35–12.39 absent
(assuming §§12.1–12.34 are otherwise present). The v3.3.1
layer is a strict execution-enforcement strengthening; it
never enters the decision pillar.

Concretely:

- §12.35 (canonical execution) makes the §12.29 invariant
  actively enforceable; it does not alter which decisions
  skills emit on conforming implementations.
- §12.36 (writer fingerprint) makes the §12.30 invariant
  cryptographically witnessed; it does not introduce
  locks or alter agent dispatch.
- §12.37 (FeatureSpec binding) cross-binds the stored hash
  to MacroPlan iter 1; it does not alter which decisions
  skills emit on consistent traces.
- §12.38 (iteration continuity) adds an independent
  validation gate; it does not alter which decisions
  skills emit on contiguous iteration sets.

Removing §§12.35–12.39 yields identical governance
behavior to v3.3 (assuming all artifacts under inspection
were already canonically-equivalent, single-writer-coherent,
spec-bound, and iteration-contiguous).

Authority order is unchanged:
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

---

## 12.41 Canonical Completeness Invariant (v3.3.2, CRITICAL)

§§12.41–12.46 are the **v3.3.2 hardening additions**. They
do NOT redesign any prior rule, NOT modify any existing
invariant, NOT remove any rule, NOT introduce new
abstraction layers, NOT add locks or coordination
primitives, and NOT introduce new Drift Type enum values.
They strengthen four formal-correctness gaps left open by
v3.3.1:

1. canonical equivalence test vector (§12.35) is necessary
   but not sufficient to prove canonical correctness over
   the full JSON domain,
2. writerFingerprint (§12.36) does not disambiguate
   multiple writers within the same session,
3. iteration continuity (§12.38) detects gaps but does not
   forbid forked / branched iteration graphs sharing the
   same N,
4. FeatureSpec binding (§12.37) ensures hash equality but
   does not guarantee semantic equivalence of structurally
   distinct but hash-equal specs.

§§12.41–12.46 change NOTHING in §§1–11, in §§12.1–12.40
decision semantics, in `stage-gates.md`, in `pipeline.md`,
or in any agent under `.claude/agents/*`. Gate 1 still
fires only on the literal `APPROVED MACRO PLAN`.

### 12.41.1 Problem (closed)

§12.35 mandates execution of a fixed test vector covering
numeric, key-ordering, and Unicode normalization
equivalence. A conforming implementation that passes the
test vector could nevertheless fail on inputs OUTSIDE the
vector (e.g. deeply nested objects, IEEE-754 negative zero,
permutations not enumerated in the vector). The test vector
is necessary; it is NOT sufficient.

### 12.41.2 Requirement

```text
canonical() MUST be:

- total over the valid JSON domain
- recursively closed
- invariant under:
  - numeric normalization (IEEE-754 edge cases, including -0)
  - object key ordering (arbitrary permutations)
  - nested object structures
  - Unicode normalization (NFD/NFC)

Test vector (§12.35) is:
- necessary but NOT sufficient

Failure modes:
- partial domain handling           → Context (CRITICAL)
- non-recursive canonicalization    → Hash (CRITICAL)

Forbidden:
- relying solely on test vector coverage
- shallow canonicalization
```

### 12.41.3 Validation (added at §12.39 step 5.3)

After §12.35 test-vector execution (step 5.2), the
validation flow runs:

```text
1. Confirm canonical() is declared total over the JSON
   domain (text-level inspection of the implementation
   contract is sufficient; the rule is a property
   declaration, not a runtime probe).
2. Confirm recursive closure: any nested object / array
   produced by canonical() is itself canonical.
3. Confirm invariance under each of the four properties
   listed in §12.41.2 by spot-checking at least one
   non-vector input per property:
   - one numeric edge case beyond the vector
     (e.g. IEEE-754 -0 → "0"),
   - one key permutation beyond the vector
     (e.g. three-key permutation),
   - one nested structure beyond the vector
     (e.g. object containing array containing object),
   - one Unicode pair beyond the vector
     (e.g. compatibility-decomposable codepoint).
```

Mapping to existing Drift Types:

| Condition                                         | Drift Type | Severity |
|---------------------------------------------------|------------|----------|
| Partial domain handling (input outside coverage)  | Context    | CRITICAL |
| Non-recursive canonicalization                    | Hash       | CRITICAL |

Both → HARD FAIL.

### 12.41.4 Forbidden

- Relying solely on §12.35 test vector coverage as proof of
  canonical correctness.
- Shallow canonicalization that handles only top-level
  keys / values.
- Treating "passes the test vector" as equivalent to
  "complete over the JSON domain."

§12.41 EXTENDS §12.35 by promoting the test vector from
"executed" to "executed AND known-complete." §12.35's
required pairs remain in force; §12.41 adds the
completeness obligation.

---

## 12.42 Writer Instance Disambiguation (v3.3.2, CRITICAL)

### 12.42.1 Problem (closed)

§12.36 defines `writerFingerprint = sha256(canonical({
runtimeId, sessionId }))`. Within a single session a single
runtime may spawn two coordinated writers (e.g. two
in-process orchestrators sharing a session token). The
existing fingerprint hashes identical inputs from both
writers, producing identical fingerprints, and silent
interleaving on the same `sessionId` survives §12.36
detection.

### 12.42.2 Definition (extends §12.36.2)

Each execution of the orchestrator for a given `FeatureId`
MUST bind to a single writer **instance** identifier, and
the fingerprint MUST include it:

```text
writerInstanceId = sha256(runtimeId + sessionId + executionId)

writerFingerprint = sha256(canonical({
  "runtimeId":        "...",
  "sessionId":        "...",
  "writerInstanceId": "..."
}))
```

Where:

- `runtimeId` and `sessionId` are as defined in §12.36.2.
- `executionId` is a string unique per execution of the
  orchestrator (e.g. per-invocation UUID, per-stage
  activation token). The exact source is
  implementation-dependent.
- `+` denotes string concatenation prior to the outer
  `sha256`. The order is fixed:
  `runtimeId`, then `sessionId`, then `executionId`.
- `canonical(...)` is §12.23 / §12.29 (and recursively
  closed per §12.41).
- `sha256` produces lowercase hex per §12.16.

### 12.42.3 Rules

- `writerInstanceId` MUST be unique per execution.
- `writerFingerprint` MUST remain constant across the entire
  feature `sequence` history (per §12.36.3, reaffirmed).
- Two concurrent writers in the same `(runtimeId,
  sessionId)` MUST produce distinct `writerInstanceId`
  values, and therefore distinct `writerFingerprint`
  values, and therefore at least one MUST fail the §12.36.4
  recompute check on its second persistence point.

### 12.42.4 Validation (added at §12.39 step 6.3)

After §12.36 fingerprint check (step 6.2), the validation
flow runs:

```text
1. Recompute writerInstanceId = sha256(
     current_runtimeId + current_sessionId + current_executionId).
2. Recompute writerFingerprint per §12.42.2.
3. Read stored = features[FeatureId].writerFingerprint.
4. If stored is null:
     this is the first write; the new fingerprint
     (which now embeds writerInstanceId) is set on next persistence.
   Else:
     if recomputed != stored → Replay Divergence (CRITICAL).
     HARD FAIL.
```

Mapping to existing Drift Types:

| Condition                                              | Drift Type        |
|--------------------------------------------------------|-------------------|
| `writerFingerprint` mismatch (instance disambiguated)  | Replay Divergence |
| `writerInstanceId` omitted from fingerprint input      | Context           |
| `executionId` reused across concurrent writers         | Replay Divergence |

All → HARD FAIL.

### 12.42.5 Forbidden

- Reuse of `executionId` across concurrent writers.
- Omission of `writerInstanceId` from the fingerprint
  input.
- Recomputing `writerInstanceId` from a stable seed shared
  across writers (would defeat detection).
- Introducing locks, file-mutexes, leases, or any runtime
  concurrency primitive (writer-instance disambiguation is
  a detection mechanism, NOT a synchronization mechanism).

§12.42 EXTENDS §12.36 by adding instance-level entropy to
the existing fingerprint. §12.36's existing detection
signals remain authoritative; §12.42 closes the
"same-session multi-writer" silent-interleaving path.

---

## 12.43 Iteration Uniqueness Invariant (v3.3.2, CRITICAL)

### 12.43.1 Problem (closed)

§12.38 (iteration continuity) ensures the iteration set is
contiguous from 1 to N with no gaps. It does NOT forbid
**branched iteration graphs** in which two artifacts share
the same iteration N with distinct content (e.g. a forked
re-run that produced an alternative iteration 3 alongside
the canonical iteration 3). Continuity is satisfied; the
graph is no longer linear.

### 12.43.2 Invariant

For each iteration `N` in any plan family:

```text
- exactly ONE artifact MUST exist for iteration N
- exactly ONE hash MUST represent iteration N
- the parentHash chain MUST be linear
  (no fork, no merge, no DAG).
```

If the family directory is empty, the rule is vacuously
satisfied.

§12.43 REAFFIRMS §12.38 (continuity) and adds **uniqueness
+ linearity** as a separate gate. A tree may be contiguous
yet still violate §12.43 if an iteration has been forked.

### 12.43.3 Validation (added at §12.39 step 10.2)

After §12.38 continuity check (step 10.1), the validation
flow runs:

```text
1. For each plan family directory:
   a. Enumerate file names.
   b. Parse iteration numbers per §12.38.3.
   c. For each iteration N present in the family:
      - count artifacts whose filename pattern resolves to N,
      - count distinct full-artifact hashes (§12.17) over
        those artifacts,
      - REQUIRE: count_artifacts(N) == 1
                 AND count_distinct_hashes(N) == 1.
   d. For the family parentHash chain:
      - REQUIRE: every iteration ≥ 2 has exactly one parent,
        and that parent is the unique iteration N-1 artifact
        (no DAG, no merge node).
```

Mapping to existing Drift Types:

| Condition                                              | Drift Type | Severity |
|--------------------------------------------------------|------------|----------|
| Multiple artifacts at iteration N                      | Binding    | CRITICAL |
| Same iteration N, different full-artifact hash         | Binding    | CRITICAL |
| parentHash chain non-linear (fork or merge)            | Binding    | CRITICAL |

All → HARD FAIL.

### 12.43.4 Forbidden

- Parallel iteration branches (forked re-runs).
- Duplicate iteration files with different content.
- Merging two parentHash predecessors at any iteration.
- Auto-resolving forks by deleting one of the duplicates
  (the rule is detection-only; recovery is explicit user
  input per §12.36.5 / §12.38.5 patterns).

§12.43 EXTENDS §12.38 by adding linearity to continuity.
§12.38's continuity-as-no-gaps guarantee remains in force;
§12.43 ensures the contiguous chain is also a single line,
not a graph.

---

## 12.44 FeatureSpec Semantic Stability (v3.3.2, CRITICAL)

### 12.44.1 Problem (closed)

§12.37 enforces that `featureSpecHash` is frozen at
MacroPlan iteration 1 and three-way cross-checked
thereafter. Hash equality is necessary but does NOT
guarantee **semantic equivalence**: two structurally
identical FeatureSpec JSON inputs can yield identical
hashes while encoding semantically distinct intents if the
schema permits implicit numeric coercion, lossy
normalization, or string/number ambiguity.

### 12.44.2 Requirement

FeatureSpec MUST satisfy:

```text
- strongly-typed schema
- no implicit numeric coercion
- no lossy normalization

Constraints:
- 1 ≠ 1.0 unless explicitly defined by schema
- string/number equivalence forbidden
- structural equality MUST imply semantic equality

Validation:
- schema violation                  → Context (CRITICAL)
- ambiguous numeric representation  → FeatureSpec Drift (CRITICAL)

Note:
hash equality does NOT guarantee semantic equivalence
unless §12.44 holds.
```

### 12.44.3 Validation (added at §12.39 step 4.1)

After §12.37 three-way cross-check (step 4), the validation
flow runs:

```text
1. Verify FeatureSpec conforms to its declared schema
   (strongly-typed, no untyped fields, no permissive
   "any" / "unknown" branches in semantic-bearing positions).
2. Verify no implicit numeric coercion: integer fields
   declared `int` MUST reject `1.0` even if the value is
   mathematically integral; float fields declared `float`
   MUST reject `1` unless the schema explicitly permits
   integer-to-float promotion.
3. Verify no lossy normalization: schema MUST NOT collapse
   semantically distinct values to the same canonical form
   (e.g. `"1"` and `1` MUST remain distinct unless the
   schema explicitly defines them as equivalent).
4. If any check fails:
   - schema violation                  → Context (CRITICAL).
   - ambiguous numeric representation  → FeatureSpec Drift (CRITICAL).
   HARD FAIL.
```

Mapping to existing Drift Types:

| Condition                                              | Drift Type        | Severity |
|--------------------------------------------------------|-------------------|----------|
| FeatureSpec schema violation                           | Context           | CRITICAL |
| Implicit numeric coercion accepted                     | FeatureSpec Drift | CRITICAL |
| Lossy normalization (string/number collapsed)          | FeatureSpec Drift | CRITICAL |

All → HARD FAIL.

### 12.44.4 Relationship to §12.37

§12.37 binds the stored `featureSpecHash` to the FeatureSpec
that authored MacroPlan iteration 1. §12.44 ensures that
the FeatureSpec **content** itself is semantically
unambiguous, so that the binding hash actually witnesses a
single semantic intent. Together:

- §12.37 → "the hash is bound to the right spec"
- §12.44 → "the spec is semantically unambiguous"

Hash equality (§12.37) AND semantic stability (§12.44)
together imply semantic equivalence. Either alone does
not.

### 12.44.5 Forbidden

- Treating hash equality as sufficient evidence of
  semantic equivalence.
- Permitting implicit numeric coercion in the FeatureSpec
  schema.
- Permitting string/number equivalence at any position
  whose semantic interpretation differs by type.
- Permitting lossy Unicode normalization that collapses
  semantically distinct codepoint sequences.

§12.44 EXTENDS §12.37 by promoting the binding from
"hash-equal" to "hash-equal AND semantically equivalent."
§12.37 remains in force; §12.44 removes the residual
ambiguity that hash equality alone could mask.

---

## 12.45 v3.3.2 Validation Flow Extension (extends §12.39)

§12.39 is extended (not replaced). The v3.3.2 ordered flow
inserts four sub-steps that run alongside their parent
checks:

```text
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
10.   Cohesion R1–R7 (v3.2 + v3.3).
10.1  Iteration continuity per family (v3.3.1).
10.2  Iteration uniqueness validation.                 [NEW v3.3.2]
```

Any CRITICAL drift at steps 4.1, 5.3, 6.3, or 10.2
→ HARD FAIL; emit `DriftReport`; STOP.

### 12.45.1 Order Rationale

- Step 4.1 (semantic stability) runs immediately after the
  three-way `featureSpecHash` cross-check (4) so the
  semantic guarantee is paired with the binding it
  qualifies.
- Step 5.3 (completeness) runs immediately after test-vector
  execution (5.2) so the "necessary but not sufficient"
  gap is closed in the same logical group.
- Step 6.3 (instance disambiguation) runs immediately after
  fingerprint comparison (6.2) so the same-session
  multi-writer signal extends the same enforcement layer.
- Step 10.2 (uniqueness) runs immediately after continuity
  (10.1) as an independent backstop; even if a tree is
  contiguous, step 10.2 catches forked iterations that
  share an N.

---

## 12.46 v3.3.2 Output Files & Non-interference Invariant

### 12.46.1 Output Files

The v3.3.2 hardening adds four governance-documentation
files under `docs/Claude/`:

```text
docs/Claude/
  ExecutionArtifactSystem-v3.3.2-ExecutionLog.md
  ExecutionArtifactSystem-v3.3.2-Diffs.md
  ExecutionArtifactSystem-v3.3.2-GeneratedFiles.md
  ExecutionArtifactSystem-v3.3.2-SafetySummary.md
```

These are documentation artifacts. **No new Drift Type enum
value is introduced.** All v3.3.2 violations map onto
existing values per §12.41.3 / §12.42.4 / §12.43.3 /
§12.44.3.

### 12.46.2 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`,
the multiset of skill decisions, gate verdicts, IEG tier
labels, and QGS scores produced with §§12.41–12.45 present
equals the multiset produced with §§12.41–12.45 absent
(assuming §§12.1–12.40 are otherwise present). The v3.3.2
layer is a strict execution-enforcement strengthening; it
never enters the decision pillar.

Concretely:

- §12.41 (canonical completeness) extends §12.35
  test-vector execution into a property-level guarantee;
  it does not alter which decisions skills emit on
  conforming implementations.
- §12.42 (writer instance disambiguation) extends §12.36
  with instance-level entropy; it does not introduce
  locks or alter agent dispatch.
- §12.43 (iteration uniqueness) extends §12.38 with
  linearity; it does not alter which decisions skills
  emit on linear iteration graphs.
- §12.44 (FeatureSpec semantic stability) extends §12.37
  with semantic guarantees; it does not alter which
  decisions skills emit on schema-conforming, semantically
  unambiguous specs.

Removing §§12.41–12.45 yields identical governance
behavior to v3.3.1 (assuming all artifacts under
inspection were already canonically-complete,
instance-disambiguated, iteration-unique, and
semantically-stable).

Authority order is unchanged:
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

---

## 12.47 Canonical Closure Boundary (v3.3.3, CRITICAL)

§§12.47–12.54 are the **v3.3.3 hardening additions**. They
do NOT redesign any prior rule, NOT modify any existing
invariant, NOT remove any rule, NOT introduce new
abstraction layers, NOT add locks or coordination
primitives, and NOT introduce new Drift Type enum values.
They strengthen six formal-correctness gaps left open by
v3.3.2:

1. canonical completeness (§12.41) is declared but
   unbounded — no closed domain definition,
2. `executionId` (§12.42) is referenced but its uniqueness
   guarantee is not governed,
3. `writerFingerprint` (§12.42) hashes
   `writerInstanceId` but does NOT include `executionId`
   directly in the canonical input,
4. iteration uniqueness (§12.43) is filesystem-coupled
   (filename-based identity is sensitive to casing,
   symlinks, normalization),
5. FeatureSpec semantic stability (§12.44) is not
   schema-anchored — there is no immutable schema hash
   binding the spec to its declared contract,
6. semantic equality (§12.44) is described in prose but
   not formally constrained.

§§12.47–12.54 change NOTHING in §§1–11, in §§12.1–12.46
decision semantics, in `stage-gates.md`, in `pipeline.md`,
or in any agent under `.claude/agents/*`. Gate 1 still
fires only on the literal `APPROVED MACRO PLAN`.

### 12.47.1 Problem (closed)

§12.41 (canonical completeness) declares totality but does
not define a **closed domain boundary**. JSON inputs
containing IEEE-754 special values (NaN, ±Infinity),
unbounded recursion depth, malformed UTF-8, or duplicate
object keys MAY produce undefined `canonical()` behavior.
The completeness obligation is unbounded; without a
domain boundary, "total over the JSON domain" is
ambiguous.

### 12.47.2 Definition

```text
canonicalDomain = JSON subset satisfying:

- finite depth ≤ MAX_DEPTH (configurable, default fixed)
- numeric domain = IEEE-754 finite numbers ONLY
  (NaN, +Infinity, -Infinity FORBIDDEN)
- string domain = valid UTF-8, normalized to NFC
- object keys = unique within object, non-empty, valid UTF-8
- no cyclic structures (implicit in JSON; reaffirmed)
```

`MAX_DEPTH` is a single, fixed, implementation-declared
constant. The contract requires the implementation to
declare its `MAX_DEPTH`; the value itself is not fixed by
this rule but MUST NOT vary across activations of the same
implementation. A reasonable default (e.g. 64) is
encouraged but not mandated.

### 12.47.3 Rule

`canonical()` is REQUIRED to be total **only within
`canonicalDomain`**. Inputs outside `canonicalDomain` are
**rejected at validation time**, not silently
canonicalized.

### 12.47.4 Validation (added at §12.39 step 5.4)

After §12.41 completeness validation (step 5.3), the
validation flow runs:

```text
1. For every JSON input that reaches canonical():
   a. Reject if depth > MAX_DEPTH.
   b. Reject if any numeric leaf is NaN, +Infinity, or
      -Infinity.
   c. Reject if any string leaf is not valid UTF-8 OR is
      not NFC-normalized.
   d. Reject if any object contains a duplicate key, an
      empty key, or a non-UTF-8 key.
2. A rejection at step 1 is reported as Context (CRITICAL).
   HARD FAIL.
3. Inside canonicalDomain, completeness (§12.41) and the
   test vector (§12.35) MUST hold per their respective
   rules.
```

Mapping to existing Drift Types:

| Condition                                          | Drift Type | Severity |
|----------------------------------------------------|------------|----------|
| Input outside `canonicalDomain` accepted silently  | Context    | CRITICAL |
| `MAX_DEPTH` not declared by implementation         | Context    | CRITICAL |
| `MAX_DEPTH` varies across activations              | Context    | CRITICAL |

All → HARD FAIL.

### 12.47.5 Forbidden

- Silent acceptance of inputs outside `canonicalDomain`.
- Variable `MAX_DEPTH` between activations of the same
  implementation.
- Treating NaN / Infinity as canonicalizable values.
- Accepting non-NFC strings without rejection.
- Accepting objects with duplicate keys.

§12.47 EXTENDS §12.41 by promoting completeness from
"total over the JSON domain" to "total over the bounded
`canonicalDomain` and explicitly rejecting outside it."
§12.41's completeness obligation remains in force within
the boundary.

---

## 12.48 Execution Identity Hardening (v3.3.3, CRITICAL)

### 12.48.1 Problem (closed)

§12.42 references `executionId` but does NOT govern its
uniqueness, entropy, or generation discipline. A
conforming implementation could supply a low-entropy
counter, a host-derived constant, or a reused token, all
of which would defeat §12.42's instance-disambiguation
guarantee.

### 12.48.2 Definition

```text
executionId MUST satisfy:

- UUID v4 OR sha256-based deterministic ID
- entropy ≥ 122 bits
- MUST be unique per execution
- MUST NOT be reused across active feature scope
```

The "active feature scope" is the set of `FeatureId`
entries in `context.json` that are not in a terminal
state (per §11 stage FSM).

### 12.48.3 Invariant

```text
For every (FeatureId, persistencePoint) pair in the
active feature scope:

  executionIds(FeatureId) is a multiset of all executionId
  values referenced by writerFingerprint inputs across
  the feature's persisted history.

  ∀ active FeatureId A, B with A ≠ B:
    executionIds(A) ∩ executionIds(B) = ∅
    (no executionId is shared across active features).

  Within a single FeatureId:
    each executionId appears in fingerprint input at most
    once per persistence point; reuse across persistence
    points within the same feature is permitted ONLY when
    runtime, session, and writer instance are unchanged
    (i.e. continuous write).
```

### 12.48.4 Validation (added at §12.39 step 6.4)

After §12.42 `writerInstanceId` check (step 6.3), the
validation flow runs:

```text
1. Read executionId from current run env.
2. Verify entropy ≥ 122 bits (UUID v4 or sha256-based).
3. For each active FeatureId other than the current one:
     read its persisted executionIds set.
     if current executionId ∈ that set → Replay Divergence
     (CRITICAL); HARD FAIL.
4. If executionId entropy < 122 bits → Context (CRITICAL);
   HARD FAIL.
```

Mapping to existing Drift Types:

| Condition                                            | Drift Type        | Severity |
|------------------------------------------------------|-------------------|----------|
| Duplicate executionId across active features         | Replay Divergence | CRITICAL |
| executionId entropy < 122 bits                       | Context           | CRITICAL |
| executionId not UUID v4 or sha256-based              | Context           | CRITICAL |

All → HARD FAIL.

### 12.48.5 Forbidden

- Counter-based, host-derived, or low-entropy
  `executionId`.
- Reuse of `executionId` across two active features.
- Generation of `executionId` from a stable seed shared
  across writers.
- Treating `executionId` as opaque without entropy
  verification.

§12.48 governs the input that §12.42 hashes. §12.42's
fingerprint structure is unchanged; §12.48 ensures the
input itself carries sufficient entropy and uniqueness.

---

## 12.49 Writer Identity Strengthening (v3.3.3, CRITICAL)

### 12.49.1 Problem (closed)

§12.42 defines:

```text
writerInstanceId = sha256(runtimeId + sessionId + executionId)
writerFingerprint = sha256(canonical({
  runtimeId, sessionId, writerInstanceId
}))
```

The outer fingerprint hashes `writerInstanceId` (which
covers `executionId` transitively) but NOT `executionId`
directly. An implementation that recomputes
`writerInstanceId` from a wrong source could pass §12.42
checks if both sides recompute identically, while still
producing semantically incorrect identity.

### 12.49.2 Definition (extends §12.42.2)

```text
writerInstanceId = sha256(runtimeId + sessionId + executionId)

writerFingerprint = sha256(canonical({
  "runtimeId":        "...",
  "sessionId":        "...",
  "executionId":      "...",
  "writerInstanceId": "..."
}))
```

`executionId` is now a **direct** input to the outer
`canonical()`, in addition to being a transitive input via
`writerInstanceId`. The two cover-paths form a
self-consistency check: if either path is corrupted, the
fingerprint diverges.

### 12.49.3 Rule

- `executionId` MUST appear in the canonical input to
  `writerFingerprint`.
- Omission of `executionId` from the input → Context
  (CRITICAL); HARD FAIL.
- The outer hash MUST verify on every persistence point
  using the live four-tuple
  `(runtimeId, sessionId, executionId, writerInstanceId)`.

### 12.49.4 Validation (folds into §12.39 step 6.3 and 6.4)

§12.49 is enforced as part of §12.42 step 6.3 (fingerprint
recompute) and §12.48 step 6.4 (executionId uniqueness).
No new validation step number is added; the recompute
already covers omission detection because a fingerprint
computed without `executionId` in its canonical input
will not match a stored fingerprint computed with it.

Mapping to existing Drift Types:

| Condition                                            | Drift Type        | Severity |
|------------------------------------------------------|-------------------|----------|
| `executionId` omitted from fingerprint input         | Context           | CRITICAL |
| Fingerprint mismatch on recompute (any cause)        | Replay Divergence | CRITICAL |

All → HARD FAIL.

### 12.49.5 Forbidden

- Computing `writerFingerprint` over a three-tuple that
  excludes `executionId`.
- Reading the four-tuple from cached state without
  verification.
- Treating the v3.3.2 three-tuple as forward-compatible —
  v3.3.3 entries MUST use the four-tuple.

§12.49 SUPERSEDES §12.42.2's three-tuple form for v3.3.3
features. v3.3.2 features without `executionId` in
fingerprint input pass first-write semantics: stored = null
treated as first-write under the four-tuple scheme; the
extended fingerprint is set on the next persistence
point.

---

## 12.50 Filesystem-Independent Iteration Uniqueness (v3.3.3, CRITICAL)

### 12.50.1 Problem (closed)

§12.43 enforces "exactly ONE artifact per iteration N" but
identifies artifacts by **filename pattern**. Filename
identity is sensitive to:

- case-folding (Linux ext4 vs macOS APFS vs Windows NTFS),
- Unicode normalization (NFC vs NFD on macOS),
- symlinks pointing into or out of the family directory,
- hard links presenting the same content under two
  filenames.

A tree that looks unique on one filesystem may present a
duplicate or be ambiguous on another.

### 12.50.2 Definition

```text
artifactIdentity = (featureId, planType, iteration)
```

Where:

- `featureId` is the canonical feature identifier (§v2).
- `planType` ∈ {`MacroPlan`, `MicroPlan`, `ExecutionPlan`}.
- `iteration` is a positive integer.

The identity is an **abstract triple**, derived from
parsed front-matter, not from filename. Filenames remain
governed by §v2 naming rules (and §12.32.3 cross-check) but
are NOT authoritative for identity.

### 12.50.3 Rule

- For each `artifactIdentity`, EXACTLY one artifact MUST
  exist in the family directory.
- Filename, path, casing, symlink state, hard-link state,
  and Unicode normalization form of the filename MUST NOT
  affect identity resolution.
- Identity is derived from parsed front-matter:
  `(front-matter.featureId, front-matter.planType,
  front-matter.iteration)`.

### 12.50.4 Validation (added at §12.39 step 10.3)

After §12.43 uniqueness check (step 10.2), the validation
flow runs:

```text
1. For each plan family directory:
   a. Enumerate all regular files (resolve symlinks once;
      reject if any symlink escapes the family directory
      or points outside the project root).
   b. For each file:
      - read front-matter (NOT filename),
      - compute artifactIdentity = (featureId, planType,
        iteration).
   c. Build the multiset
      M = { artifactIdentity(file) : file ∈ family }.
   d. REQUIRE: every element of M has multiplicity 1.
   e. Cross-check: for each file, the filename MUST be
      consistent with the front-matter triple per
      §12.32.3 naming rules. Inconsistency → Context
      (CRITICAL).
2. Directory enumeration MUST normalize entries
   case-insensitively for comparison: two directory entries
   that differ only in case-fold MUST be treated as the
   same entry (and reported as Context (CRITICAL) if both
   are present and resolve to distinct files).
```

Mapping to existing Drift Types:

| Condition                                            | Drift Type | Severity |
|------------------------------------------------------|------------|----------|
| Multiple artifacts with same artifactIdentity        | Binding    | CRITICAL |
| Symlink escapes family directory                     | Context    | CRITICAL |
| Case-fold ambiguity in directory entries             | Context    | CRITICAL |
| Filename ↔ front-matter inconsistency                | Context    | CRITICAL |
| Hard-link pair presenting same content as distinct   | Context    | CRITICAL |

All → HARD FAIL.

### 12.50.5 Forbidden

- Identifying artifacts by filename only.
- Trusting filesystem case-sensitivity to disambiguate
  identity.
- Following symlinks beyond the family directory.
- Resolving identity from path patterns instead of
  parsed front-matter.

§12.50 EXTENDS §12.43 by promoting identity from
filename-based to front-matter-based. §12.43's uniqueness
+ linearity guarantees remain in force; §12.50 makes the
identity resolution filesystem-agnostic.

---

## 12.51 FeatureSpec Schema Binding (v3.3.3, CRITICAL)

### 12.51.1 Problem (closed)

§12.44 (semantic stability) requires a strongly-typed
schema but does NOT cryptographically bind the FeatureSpec
to a specific schema version. Two schema versions could
produce semantically distinct interpretations of identical
JSON, and the binding (§12.37) would not detect the
schema swap.

### 12.51.2 Definition

```text
featureSpecSchemaHash = sha256(canonical(schemaDefinition))
```

Where `schemaDefinition` is the full, canonical
representation of the FeatureSpec schema in force at the
time of MacroPlan iteration 1 emission. The schema
definition is treated as a JSON document (or a canonical
projection of a non-JSON schema language) and hashed under
§12.23 / §12.29 / §12.41 / §12.47 canonical rules.

### 12.51.3 Persistence

The v3.3.3 context schema adds:

```json
{
  "features": {
    "feat-xxxxxxxxxxxx-yyyy": {
      "...": "all v3.3.2 fields preserved",
      "featureSpecSchemaHash": "string — sha256 hex"
    }
  }
}
```

The same field MUST appear in:

- `context.json` per-feature entry,
- MacroPlan iteration 1 front-matter,
- every subsequent MacroPlan, MicroPlan, and
  ExecutionPlan artifact's front-matter.

### 12.51.4 Three-Way Binding

```text
context.featureSpecSchemaHash
  ==
  MacroPlan(iter=1).front-matter.featureSpecSchemaHash
  ==
  sha256(canonical(currentSchemaDefinition))
```

All three values MUST be equal. Any inequality →
FeatureSpec Drift (CRITICAL).

### 12.51.5 Validation (added at §12.39 step 4.2)

After §12.44 semantic stability validation (step 4.1), the
validation flow runs:

```text
1. Recompute current = sha256(canonical(currentSchemaDefinition)).
2. Read storedCtx = features[FeatureId].featureSpecSchemaHash.
3. Read storedIter1 = MacroPlan(iter=1).front-matter.featureSpecSchemaHash.
4. Read storedArtN = front-matter.featureSpecSchemaHash on
   every other artifact in the feature tree.
5. REQUIRE: current == storedCtx == storedIter1 ==
   storedArtN (for every N).
6. Mismatch → FeatureSpec Drift (CRITICAL); HARD FAIL.
```

Mapping to existing Drift Types:

| Condition                                            | Drift Type        | Severity |
|------------------------------------------------------|-------------------|----------|
| `featureSpecSchemaHash` mismatch (any pair)          | FeatureSpec Drift | CRITICAL |
| `featureSpecSchemaHash` missing on v3.3.3 artifact   | Context           | CRITICAL |

All → HARD FAIL.

### 12.51.6 Forbidden

- Updating `schemaDefinition` without producing a new
  feature (HARD RESET via §12.4 path).
- Recomputing and silently rewriting
  `featureSpecSchemaHash` on existing artifacts.
- Treating schema evolution as transparent to the
  feature trace.

§12.51 EXTENDS §12.44 by adding cryptographic schema
anchoring. §12.44's semantic stability guarantee remains
in force; §12.51 ensures the schema itself is
unambiguously identified across the feature trace.

---

## 12.52 Semantic Equality Constraint (v3.3.3, CRITICAL)

### 12.52.1 Problem (closed)

§12.44 prohibits implicit numeric coercion in prose but
does not formally define semantic equality. Without a
formal definition, two implementations could disagree on
whether `1` and `1.0` are semantically equal under the
same schema, producing divergent verdicts on identical
inputs.

### 12.52.2 Definition (extends §12.44.2)

```text
semanticEquality(specA, specB) holds iff:

- specA.featureSpecSchemaHash == specB.featureSpecSchemaHash
  (same schema version, per §12.51),
- types at every semantic position in specA match the
  corresponding types in specB exactly (no implicit
  promotion or demotion),
- no implicit coercion is applied at any position
  (integer/float, string/number, NFD/NFC, case-fold).
```

### 12.52.3 Explicit Rule

```text
1 ≠ 1.0 unless schema explicitly defines equivalence.
"1" ≠ 1 always.
"é" (NFD) ≠ "é" (NFC) at semantic positions where the
  schema does not declare Unicode-normalized equality.
```

Schema may declare specific equivalence relations (e.g.
"this `decimal` field accepts integer literals as exact
values"); equivalence outside such explicit declarations
is FORBIDDEN.

### 12.52.4 Validation (folds into §12.39 step 4.1)

§12.52 is enforced as part of §12.44 step 4.1 (semantic
stability). The check is now formal:

```text
1. For each pair of semantic-bearing positions (p_old, p_new)
   under comparison:
   a. Verify schemaHash(p_old) == schemaHash(p_new) per §12.51.
   b. Verify type(p_old) == type(p_new) under the schema.
   c. Verify no coercion path is applied at p.
2. Any violation → FeatureSpec Drift (CRITICAL); HARD FAIL.
```

Mapping to existing Drift Types:

| Condition                                            | Drift Type        | Severity |
|------------------------------------------------------|-------------------|----------|
| Implicit integer/float equivalence                   | FeatureSpec Drift | CRITICAL |
| Implicit string/number equivalence                   | FeatureSpec Drift | CRITICAL |
| Implicit Unicode-normalization equivalence           | FeatureSpec Drift | CRITICAL |

All → HARD FAIL.

### 12.52.5 Forbidden

- Treating `1` and `1.0` as equivalent under any schema
  that does not explicitly declare equivalence.
- Treating `"1"` and `1` as equivalent.
- Treating NFD and NFC as equivalent at positions whose
  schema does not declare Unicode-normalized equality.

§12.52 EXTENDS §12.44 by formalizing semantic equality.
§12.44's prohibitions remain in force; §12.52 makes them
testable.

---

## 12.53 v3.3.3 Validation Flow Extension (extends §12.45)

§12.45 is extended (not replaced). The v3.3.3 ordered flow
inserts four sub-steps that run alongside their parent
checks. **No reordering of existing steps.**

```text
4.    FeatureSpecHash compare — context AND iter 1 cross-check.
4.1   FeatureSpec semantic stability validation.       (v3.3.2)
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
10.   Cohesion R1–R7 (v3.2 + v3.3).
10.1  Iteration continuity per family (v3.3.1).
10.2  Iteration uniqueness validation (v3.3.2).
10.3  Filesystem-independent identity validation.      [NEW v3.3.3]
```

Any CRITICAL drift at steps 4.2, 5.4, 6.4, or 10.3
→ HARD FAIL; emit `DriftReport`; STOP.

### 12.53.1 Order Rationale

- Step 4.2 (schema hash) runs immediately after semantic
  stability (4.1) so the schema anchor is paired with the
  semantic guarantees it qualifies.
- Step 5.4 (domain boundary) runs immediately after
  completeness (5.3) so the boundary is enforced before
  any unbounded canonical claim is relied upon.
- Step 6.4 (executionId uniqueness) runs immediately
  after writerInstanceId validation (6.3) so the entropy
  + uniqueness of the input is verified next to the
  fingerprint that consumes it.
- Step 10.3 (filesystem-independent identity) runs
  immediately after uniqueness (10.2) so the
  filesystem-coupled identity check is replaced by the
  filesystem-agnostic one as a backstop.

§12.49 is enforced via §12.42 step 6.3 and §12.48 step
6.4 (no separate step number).
§12.52 is enforced via §12.44 step 4.1 (no separate step
number).

---

## 12.54 v3.3.3 Output Files & Non-interference Invariant

### 12.54.1 Output Files

The v3.3.3 hardening adds four governance-documentation
files under `docs/Claude/`:

```text
docs/Claude/
  ExecutionArtifactSystem-v3.3.3-ExecutionLog.md
  ExecutionArtifactSystem-v3.3.3-Diffs.md
  ExecutionArtifactSystem-v3.3.3-GeneratedFiles.md
  ExecutionArtifactSystem-v3.3.3-SafetySummary.md
```

These are documentation artifacts. **No new Drift Type
enum value is introduced.** All v3.3.3 violations map onto
existing values per §§12.47.4, 12.48.4, 12.49.4, 12.50.4,
12.51.5, 12.52.4.

### 12.54.2 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`,
the multiset of skill decisions, gate verdicts, IEG tier
labels, and QGS scores produced with §§12.47–12.53 present
equals the multiset produced with §§12.47–12.53 absent
(assuming §§12.1–12.46 are otherwise present). The v3.3.3
layer is a strict execution-enforcement strengthening; it
never enters the decision pillar.

Concretely:

- §12.47 (canonical closure boundary) bounds the domain
  over which §12.41 completeness must hold; it does not
  alter which decisions skills emit on in-domain inputs.
- §12.48 (execution identity hardening) governs the
  entropy and uniqueness of `executionId`; it does not
  alter agent dispatch.
- §12.49 (writer identity strengthening) extends §12.42's
  fingerprint input; it does not introduce locks.
- §12.50 (filesystem-independent identity) replaces
  filename-based identity with front-matter-based
  identity; it does not alter the artifact set on
  conforming filesystems.
- §12.51 (schema binding) anchors FeatureSpec to its
  schema; it does not alter which decisions skills emit
  on schema-stable traces.
- §12.52 (semantic equality) formalizes §12.44's
  prohibitions; it does not alter which decisions skills
  emit on schema-conforming, type-consistent specs.

Removing §§12.47–12.53 yields identical governance
behavior to v3.3.2 (assuming all artifacts under
inspection were already in `canonicalDomain`,
execution-identity-unique, four-tuple-fingerprinted,
filesystem-independent, schema-anchored, and
semantically-equal under formal definition).

Authority order is unchanged:
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

---

## 12.55 MAX_DEPTH Freeze (v3.3.4, CRITICAL)

§§12.55–12.60 are the **v3.3.4 hardening additions**. They
do NOT redesign any prior rule, NOT modify any existing
invariant, NOT remove any rule, NOT introduce new
abstraction layers, NOT add locks or coordination
primitives, and NOT introduce new Drift Type enum values.
They close the four final formal gaps left by v3.3.3:

1. `MAX_DEPTH` (§12.47) was implementation-declared and
   configurable, which weakens determinism across
   independent implementations,
2. `executionId` uniqueness (§12.48) was bounded to the
   active feature scope, allowing reuse across the
   persisted history window,
3. filesystem-independent identity (§12.50) defined
   normalization but did not formalize a single
   `canonicalPath` resolution rule,
4. FeatureSpec schema binding (§12.51) hashed the schema
   definition but did not anchor an explicit, immutable
   `schemaVersion` identifier.

§§12.55–12.60 change NOTHING in §§1–11, in §§12.1–12.54
decision semantics, in `stage-gates.md`, in `pipeline.md`,
or in any agent under `.claude/agents/*`. Gate 1 still
fires only on the literal `APPROVED MACRO PLAN`.

### 12.55.1 Problem (closed)

§12.47 declared `canonicalDomain` with a depth bound
`MAX_DEPTH` but defined the constant as
"implementation-declared." Two conforming implementations
could declare different `MAX_DEPTH` values and produce
divergent canonical-domain verdicts on identical inputs.
Determinism within an implementation was guaranteed;
determinism across implementations was not.

### 12.55.2 Definition

```text
MAX_DEPTH = 64

— Globally fixed.
— Part of the canonical definition under §§12.23 / §12.29 /
  §12.41 / §12.47, NOT a per-implementation constant.
— Identical across every execution, every implementation,
  and every persisted artifact.
```

### 12.55.3 Rules

- `MAX_DEPTH` MUST be declared in `contracts.md` as the
  constant `64`.
- `MAX_DEPTH` MUST NOT be configurable at runtime.
- `MAX_DEPTH` MUST be identical across every execution
  and every persisted artifact's canonical-domain
  verdict.
- A change to `MAX_DEPTH` is a §12.4 HARD RESET event
  for any feature whose existing canonical-domain
  verdicts depended on the prior value (no automatic
  reset; the feature MUST be re-activated with a fresh
  FeatureSpec).

### 12.55.4 Validation (added at §12.39 step 5.5)

After §12.47 canonical domain boundary validation
(step 5.4), the validation flow runs:

```text
1. Read MAX_DEPTH from contracts.md (the constant 64).
2. For each artifact in the feature tree:
   - if the artifact records a MAX_DEPTH value in its
     front-matter (v3.3.4+), verify it equals 64.
   - if absent (pre-v3.3.4 artifact), pass-through under
     first-write semantics.
3. For the context.json per-feature entry:
   - if `maxDepth` is present, verify it equals 64.
   - if absent, set on next persistence under first-write
     semantics.
4. Mismatch → Context (CRITICAL); HARD FAIL.
5. Absence on a v3.3.4-tagged artifact → Context (CRITICAL).
```

Mapping to existing Drift Types:

| Condition                                            | Drift Type | Severity |
|------------------------------------------------------|------------|----------|
| `MAX_DEPTH` absent on v3.3.4 artifact / context      | Context    | CRITICAL |
| `MAX_DEPTH` mismatch (artifact ↔ context ↔ constant) | Context    | CRITICAL |
| Runtime configurability of `MAX_DEPTH`               | Context    | CRITICAL |

All → HARD FAIL.

### 12.55.5 Forbidden

- Treating `MAX_DEPTH` as configurable at runtime, build
  time, or deploy time.
- Declaring `MAX_DEPTH` outside `contracts.md`.
- Varying `MAX_DEPTH` across implementations of the same
  contract.
- Silently raising `MAX_DEPTH` to accept a deeply-nested
  input.

§12.55 SUPERSEDES §12.47.2's "implementation-declared
constant" with the global constant `64`. §12.47's
canonical-domain semantics remain in force; §12.55 only
fixes the depth bound.

---

## 12.56 executionId Uniqueness Window (v3.3.4, CRITICAL)

### 12.56.1 Problem (closed)

§12.48 enforced `executionId` uniqueness across the
**active feature scope** only. A terminated feature's
`executionId` values could be reused by a new active
feature, producing replay-time ambiguity and weakening
the cryptographic witness for single-writer ordering.

### 12.56.2 Definition (extends §12.48.2)

```text
executionId uniqueness window = active feature scope
                              ∪ persisted history window

Where "persisted history window" is the multiset of every
executionId ever recorded in context.json, including
features in terminal stage states, including features
that have been demoted-on-missing-artifact, including
deprecated entries that have not been pruned.
```

The window is **all-time** for the lifetime of the
context. Pruning of historical entries is not part of
this contract; if a historical entry is pruned, that
operation MUST be recorded as a §12.4 HARD RESET-class
event for the feature concerned, which is forbidden by
§12.13 append-only semantics.

### 12.56.3 Invariant

```text
∀ executionId e produced by any execution under this
context.json:

  e MUST appear in at most one writerFingerprint canonical
  input across the entire persisted history window.
```

Within a single feature's continuous write sequence, the
existing rule from §12.48.3 (reuse permitted only when
runtime, session, and writer instance are unchanged) is
**dropped** — under v3.3.4, every persistence point MUST
use a fresh `executionId` even within a continuous write.
The composite four-tuple
`(runtimeId, sessionId, executionId, writerInstanceId)`
becomes per-persistence-point unique by virtue of
`executionId` rotation.

### 12.56.4 Validation (added at §12.39 step 6.5)

After §12.48 active-scope uniqueness check (step 6.4), the
validation flow runs:

```text
1. Read currentExecutionId from run-time env.
2. Build historicalSet = ⋃ {executionIds(F) : F ∈ all
   features ever recorded in context.json}.
3. If currentExecutionId ∈ historicalSet → Replay
   Divergence (CRITICAL); HARD FAIL.
4. On persistence: append currentExecutionId to the
   feature's executionIds set; refuse the persistence if
   it would produce a duplicate against historicalSet
   (HARD FAIL before write).
```

Mapping to existing Drift Types:

| Condition                                              | Drift Type        | Severity |
|--------------------------------------------------------|-------------------|----------|
| Duplicate `executionId` in persisted history window    | Replay Divergence | CRITICAL |
| `executionId` reused on continuous write               | Replay Divergence | CRITICAL |

All → HARD FAIL.

### 12.56.5 Forbidden

- Reusing `executionId` across the persisted history
  window under any condition.
- Treating terminated features as "outside scope" for
  uniqueness.
- Pruning historical executionId records to recycle
  values.
- Compressing the executionId log without preserving the
  exact multiset for uniqueness checking.

§12.56 SUPERSEDES §12.48.3's continuous-write reuse
exception. §12.48's entropy and active-scope rules remain
in force; §12.56 widens the uniqueness window to the
full persisted history.

---

## 12.57 Path Canonicalization (v3.3.4, CRITICAL)

### 12.57.1 Problem (closed)

§12.50 established filesystem-independent identity by
deriving it from parsed front-matter, not filenames. The
auxiliary cross-checks (filename ↔ front-matter
consistency, case-fold normalization, symlink rejection)
were stated piecewise but did not consolidate into a
single canonical-path resolution rule. Implementations
could disagree on the order of normalization steps.

### 12.57.2 Definition

```text
canonicalPath(path):

1. resolve symlinks → absolute path
   - if any link in the chain escapes the project root
     OR the family directory, REJECT (Context, CRITICAL).
2. normalize Unicode → NFC
   - applied to the absolute path string.
3. normalize casing → case-insensitive comparison key
   - applied as a comparison-time fold; the on-disk
     path's case is preserved in storage.
4. remove redundant segments (./, ../)
   - producing a minimal absolute path.
```

The output of `canonicalPath()` is the **comparison key**
for artifact identity and directory enumeration. Two
artifacts whose `canonicalPath()` outputs are equal MUST
be treated as the same artifact for identity purposes.

### 12.57.3 Rules

- Artifact identity MUST use `canonicalPath` for any
  filesystem-level comparison; filename representation
  is NON-authoritative (reaffirms §12.50.3).
- Directory enumeration MUST apply `canonicalPath` to
  every entry before building the artifact set.
- Two distinct on-disk paths whose `canonicalPath()`
  outputs are equal AND whose front-matter triples
  `(featureId, planType, iteration)` are equal MUST be
  reported as a Binding (CRITICAL) violation.
- Two distinct on-disk paths whose `canonicalPath()`
  outputs are equal but whose front-matter triples
  differ MUST be reported as a Context (CRITICAL)
  violation (path ambiguity over distinct content).

### 12.57.4 Validation (added at §12.39 step 10.4)

After §12.50 filesystem-independent identity validation
(step 10.3), the validation flow runs:

```text
1. For each plan family directory:
   a. Enumerate all on-disk entries (regular files and
      symlinks).
   b. For each entry, compute canonicalPath(entry).
   c. Group entries by canonicalPath output.
   d. For each group with multiplicity > 1:
      - read front-matter triples for all members.
      - if all triples are equal → Binding (CRITICAL).
      - if any triples differ  → Context (CRITICAL).
   e. For each entry whose symlink chain escapes the
      family directory or project root → Context
      (CRITICAL).
```

Mapping to existing Drift Types:

| Condition                                              | Drift Type | Severity |
|--------------------------------------------------------|------------|----------|
| Path ambiguity (same canonicalPath, different triples) | Context    | CRITICAL |
| Duplicate canonical paths (same triples)               | Binding    | CRITICAL |
| Symlink escapes family directory or project root       | Context    | CRITICAL |
| `canonicalPath` step order violated                    | Context    | CRITICAL |

All → HARD FAIL.

### 12.57.5 Forbidden

- Depending on filesystem-native path behavior
  (case-sensitivity, normalization form, symlink
  semantics) for identity decisions.
- Reordering the `canonicalPath` resolution steps.
- Skipping symlink resolution under "trusted-path"
  assumptions.
- Treating the comparison-time case-fold as a write-time
  rename (the on-disk case is preserved; only the
  comparison key is folded).

§12.57 EXTENDS §12.50 by formalizing the resolution
function. §12.50's identity-from-front-matter guarantee
remains in force; §12.57 ensures that the auxiliary
filesystem checks are unambiguous.

---

## 12.58 Schema Version Binding (v3.3.4, CRITICAL)

### 12.58.1 Problem (closed)

§12.51 introduced `featureSpecSchemaHash =
sha256(canonical(schemaDefinition))` and a three-way
binding. The schema **content** is hashed, but no
explicit, human-readable, immutable `schemaVersion`
identifier is recorded. Two semantically-incompatible
schemas could share an accidental hash collision (in
principle) or, more realistically, schema migrations could
leave a tree without a clear version anchor for tooling
and audit.

### 12.58.2 Definition (extends §12.51.2)

```text
schemaDefinition MUST include:

  schemaVersion = explicit, immutable identifier
                  (e.g. "FeatureSpec/v1", "FeatureSpec/v2"),
                  which is part of the canonical input
                  to featureSpecSchemaHash.

featureSpecSchemaVersion = the schemaVersion string
                           extracted from schemaDefinition,
                           recorded explicitly alongside
                           featureSpecSchemaHash.
```

The version identifier is a **human-readable string**
that does NOT replace `featureSpecSchemaHash`; both fields
coexist. The hash is the cryptographic anchor; the
version is the explicit anchor.

### 12.58.3 Persistence

The v3.3.4 context schema adds:

```json
{
  "features": {
    "feat-xxxxxxxxxxxx-yyyy": {
      "...": "all v3.3.3 fields preserved",
      "featureSpecSchemaVersion": "string — explicit version identifier"
    }
  }
}
```

The same field MUST appear in:

- `context.json` per-feature entry,
- MacroPlan iteration 1 front-matter,
- every subsequent MacroPlan, MicroPlan, and
  ExecutionPlan artifact's front-matter.

### 12.58.4 Three-Way Binding

```text
context.featureSpecSchemaVersion
  ==
  MacroPlan(iter=1).front-matter.featureSpecSchemaVersion
  ==
  recomputed(currentSchemaDefinition.schemaVersion)
```

All three values MUST be equal (string equality). Any
inequality → FeatureSpec Drift (CRITICAL).

The version binding is enforced **alongside** the
existing hash binding (§12.51). Both MUST hold:

```text
hash3way   AND   version3way
```

Either failing → FeatureSpec Drift (CRITICAL); HARD FAIL.

### 12.58.5 Validation (added at §12.39 step 4.3)

After §12.51 schema hash validation (step 4.2), the
validation flow runs:

```text
1. Recompute current = currentSchemaDefinition.schemaVersion.
2. Read storedCtx = features[FeatureId].featureSpecSchemaVersion.
3. Read storedIter1 = MacroPlan(iter=1).front-matter.featureSpecSchemaVersion.
4. Read storedArtN = front-matter.featureSpecSchemaVersion on
   every other artifact in the feature tree.
5. REQUIRE: current == storedCtx == storedIter1 ==
   storedArtN (for every N).
6. Mismatch → FeatureSpec Drift (CRITICAL); HARD FAIL.
7. Inference of schemaVersion from any source other than
   schemaDefinition.schemaVersion → Context (CRITICAL).
```

Mapping to existing Drift Types:

| Condition                                              | Drift Type        | Severity |
|--------------------------------------------------------|-------------------|----------|
| `featureSpecSchemaVersion` mismatch (any pair)         | FeatureSpec Drift | CRITICAL |
| `featureSpecSchemaVersion` missing on v3.3.4 artifact  | Context           | CRITICAL |
| Implicit / inferred `schemaVersion`                    | Context           | CRITICAL |

All → HARD FAIL.

### 12.58.6 Forbidden

- Inferring `schemaVersion` from runtime defaults,
  filename patterns, or context heuristics.
- Allowing `schemaVersion` to evolve silently within an
  existing feature trace (§12.4 HARD RESET path applies).
- Treating `featureSpecSchemaVersion` as derivable from
  `featureSpecSchemaHash` alone (the hash is the
  cryptographic anchor; the version is a separate
  explicit anchor).
- Recording two distinct `schemaVersion` values for the
  same `featureSpecSchemaHash` across artifacts.

§12.58 EXTENDS §12.51 by adding an explicit version
anchor alongside the hash. §12.51's three-way hash
binding remains in force; §12.58 adds a parallel
three-way version binding.

---

## 12.59 v3.3.4 Validation Flow Extension (extends §12.53)

§12.53 is extended (not replaced). The v3.3.4 ordered flow
inserts four sub-steps that run alongside their parent
checks. **No reordering of existing steps.**

```text
4.    FeatureSpecHash compare — context AND iter 1 cross-check.
4.1   FeatureSpec semantic stability validation.       (v3.3.2)
4.2   FeatureSpec schema hash validation.              (v3.3.3)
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
10.   Cohesion R1–R7 (v3.2 + v3.3).
10.1  Iteration continuity per family (v3.3.1).
10.2  Iteration uniqueness validation (v3.3.2).
10.3  Filesystem-independent identity validation (v3.3.3).
10.4  Canonical path identity validation.              [NEW v3.3.4]
```

Any CRITICAL drift at steps 4.3, 5.5, 6.5, or 10.4
→ HARD FAIL; emit `DriftReport`; STOP.

### 12.59.1 Order Rationale

- Step 4.3 (schema version) runs immediately after
  schema hash (4.2) so the version anchor is paired
  with the hash anchor.
- Step 5.5 (`MAX_DEPTH` consistency) runs immediately
  after canonical-domain boundary (5.4) so the depth
  invariant is checked next to the domain it
  parameterizes.
- Step 6.5 (history uniqueness) runs immediately after
  active-scope uniqueness (6.4) so the broader window
  extends the same uniqueness gate.
- Step 10.4 (canonical path identity) runs immediately
  after filesystem-independent identity (10.3) so the
  formal resolution rule replaces the piecewise
  cross-checks as a backstop.

---

## 12.60 v3.3.4 Output Files & Non-interference Invariant

### 12.60.1 Output Files

The v3.3.4 hardening adds four governance-documentation
files under `docs/Claude/`:

```text
docs/Claude/
  ExecutionArtifactSystem-v3.3.4-ExecutionLog.md
  ExecutionArtifactSystem-v3.3.4-Diffs.md
  ExecutionArtifactSystem-v3.3.4-GeneratedFiles.md
  ExecutionArtifactSystem-v3.3.4-SafetySummary.md
```

These are documentation artifacts. **No new Drift Type
enum value is introduced.** All v3.3.4 violations map onto
existing values per §§12.55.4, 12.56.4, 12.57.4, 12.58.5.

### 12.60.2 Non-interference Invariant

For any change `C` and any user-instruction sequence `S`,
the multiset of skill decisions, gate verdicts, IEG tier
labels, and QGS scores produced with §§12.55–12.59 present
equals the multiset produced with §§12.55–12.59 absent
(assuming §§12.1–12.54 are otherwise present). The v3.3.4
layer is a strict execution-enforcement strengthening; it
never enters the decision pillar.

Concretely:

- §12.55 (`MAX_DEPTH` freeze) globally fixes the depth
  bound; it does not alter which decisions skills emit
  on inputs within `canonicalDomain`.
- §12.56 (history-window uniqueness) widens the
  uniqueness scope of `executionId`; it does not alter
  agent dispatch.
- §12.57 (path canonicalization) formalizes the
  resolution function used by §12.50; it does not alter
  the artifact set on conforming filesystems.
- §12.58 (schema version binding) adds a parallel
  explicit anchor alongside the existing hash anchor; it
  does not alter which decisions skills emit on
  schema-stable traces.

Removing §§12.55–12.59 yields identical governance
behavior to v3.3.3 (assuming all artifacts under
inspection were already `MAX_DEPTH`-consistent,
history-unique on `executionId`, canonical-path-resolved,
and schema-version-anchored).

Authority order is unchanged:
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.
