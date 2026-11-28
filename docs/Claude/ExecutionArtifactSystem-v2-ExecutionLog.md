# Execution Artifact System v2 — Execution Log

Authoritative record of the upgrade that evolves the
`multi-agent-governed-execution` skill from a session-based
execution context to a **feature-scoped deterministic execution
state machine with external persistence**.

Authority order (unchanged):
**Constitution > Skills > Runtime > IEG > QGS > Execution Context > Artifacts**.

---

## 1. Stage Trace

| Step | Action                                                                                  | Authority touched | Result |
|------|------------------------------------------------------------------------------------------|-------------------|--------|
| 1    | Read SKILL.md, `pipeline.md`, `stage-gates.md`, `contracts.md`, current `context.json`   | none (read-only)  | OK     |
| 2    | Replaced "Execution Context Handling" in SKILL.md with "Execution Artifact System v2"    | SKILL.md          | OK     |
| 3    | Appended §11 "Execution Artifact System v2 (per-feature)" to `contracts.md`              | contracts.md      | OK     |
| 4    | Confirmed `pipeline.md` requires no change (stages 1–4 unchanged)                        | none              | OK     |
| 5    | Confirmed `stage-gates.md` requires no change (Gates 1–5 unchanged)                      | none              | OK     |
| 6    | Confirmed no skill under `.claude/skills/{governance,api-contract,...}/*` was touched    | none              | OK     |
| 7    | Confirmed no IEG / QGS / runtime / memory / telemetry path was touched                   | none              | OK     |
| 8    | Confirmed `CLAUDE.md`, `src/`, `tests/`, `tools/Dsr.Ieg`, `tools/Dsr.Qgs` untouched      | none              | OK     |
| 9    | Confirmed no empty directories created under `ExecutionLogs/` (lazy materialization)     | none              | OK     |

## 2. Files Modified

- `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md` — replaced the v1 "Execution Context Handling" section with the v2 spec (Feature Identity, Folder Layout, Naming, Front-Matter, Binding Chain, Context Schema, Concurrency, Resume Algorithm, Recovery Rules, Iteration Control, Approval Lock, Failure Handling, Stage-driven Dispatch, Persistence Points, Determinism Guarantees, Backward Compatibility, Safety Rules).
- `.claude/orchestration/contracts.md` — appended §11 "Execution Artifact System v2 (per-feature)" with subsections 11.1 through 11.12 (Identity, Folder Structure, Naming, Front-Matter, Binding Chain, Context Schema, Concurrency, Iteration, Approval Lock, Recovery, Backward Compat, Non-interference Invariant).

## 3. Files Created

- `docs/Claude/ExecutionArtifactSystem-v2-ExecutionLog.md` (this file)
- `docs/Claude/ExecutionArtifactSystem-v2-Diffs.md`
- `docs/Claude/ExecutionArtifactSystem-v2-GeneratedFiles.md`
- `docs/Claude/ExecutionArtifactSystem-v2-SafetySummary.md`

## 4. Files Untouched (verified)

- `CLAUDE.md`
- `.claude/orchestration/pipeline.md`
- `.claude/orchestration/stage-gates.md`
- `.claude/orchestration/context.json` (live state — left alone; orchestrator migrates lazily)
- `.claude/agents/*` (all agent definitions)
- `.claude/skills/{governance,api-contract,persistence,performance,distributed-systems,observability,ai-usability,architecture,evolution,testing}/*`
- `.claude/runtime/*`
- `.claude/memory/*`
- `.claude/telemetry/*`
- `tools/Dsr.Ieg/*`, `tools/Dsr.Qgs/*`
- `src/*`, `tests/*`

## 5. Gate Outcomes

This upgrade is a **specification change** to an orchestration skill;
it does not run the multi-agent pipeline. Therefore Gates 1–5 are
not invoked in this turn. The non-bypass invariants are preserved:

| Gate | Preserved? | Notes                                                                            |
|------|------------|----------------------------------------------------------------------------------|
| 1    | YES        | Approval phrase semantics, owner, and predicate unchanged.                       |
| 2    | YES        | MicroPlan completeness predicate unchanged.                                      |
| 3    | YES        | Quality readiness predicate unchanged.                                           |
| 4    | YES        | Auditor verdict semantics unchanged.                                             |
| 5    | YES        | QGS readiness semantics unchanged.                                               |

## 6. Determinism Receipts

- `FeatureId` derivation is a pure function of `FeatureSpec.id`;
  identical input across sessions, machines, and `/clear` events
  yields the identical FeatureId.
- Artifact `hash` is computed over canonical body bytes (UTF-8, LF,
  no trailing whitespace, single trailing newline). Identical body
  → identical hash.
- `bindings.macroHash`, `bindings.microHash`, `bindings.executionHash`
  are derived directly from on-disk artifact hashes and re-validated
  on every activation.
- `approval.approvedMacroHash` binds approval to a single Macro Plan
  hash; refinement that changes the hash forces Gate 1 to be
  re-evaluated.

## 7. Resume Receipts (`/clear` survivability)

After `/clear` the orchestrator can fully reconstruct execution state
from `.claude/orchestration/context.json` plus the on-disk artifacts
under `ExecutionLogs/{FeatureId}/`. No in-memory state is required.

## 8. Authority Order Receipts

This upgrade introduces no new authority. The artifact and context
layers sit at the **bottom** of the authority order:

```text
Constitution > Skills > Runtime > IEG > QGS > Execution Context > Artifacts
```

No score, gate, or skill verdict reads from `context.json` or the
artifact tree.

## 9. Validation Checklist

- [x] Deterministic FeatureId
- [x] Single active execution enforced (`activeFeatureId` invariant)
- [x] Binding chain validated (parentHash equality)
- [x] Resume logic deterministic (Steps 1–4)
- [x] No artifact mutation (append-only on disk)
- [x] Stage gates unchanged
- [x] Safe under `/clear`
- [x] Backward compatible (absence of `ExecutionLogs/` ⇒ v1 behavior)
