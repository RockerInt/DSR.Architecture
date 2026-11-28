# Execution Artifact System v2 — Safety Summary

This document enumerates every safety invariant the v2 upgrade was
required to preserve, the mechanism that preserves it, and the
verification that proves preservation.

Authority order (preserved):
**Constitution > Skills > Runtime > IEG > QGS > Execution Context > Artifacts**.

---

## 1. Governance Invariants

| Invariant                                                         | Mechanism                                                                                       | Verification                                              |
|-------------------------------------------------------------------|-------------------------------------------------------------------------------------------------|-----------------------------------------------------------|
| Decision engine unchanged                                         | No edit to any file under `.claude/skills/*`.                                                   | File set in GeneratedFiles inventory; zero skill files.   |
| Scoring model unchanged                                           | No edit to QGS engine (`tools/Dsr.Qgs/*`) or qgs-evaluator agent.                               | Untouched-file list.                                      |
| Skill behavior unchanged                                          | No edit to any agent definition under `.claude/agents/*`.                                       | Untouched-file list.                                      |
| Stage gates unchanged                                             | `stage-gates.md` not modified.                                                                  | Untouched-file list.                                      |
| Gate 1 literal `APPROVED MACRO PLAN` semantics preserved          | SKILL.md keeps the exact phrase, hard STOP semantics, and Gate 1 owner.                         | SKILL.md `Hard constraints` and `Stage gates` sections.    |
| No auto-advancement of stages                                     | Persistence points only fire AFTER the corresponding stage / gate produces its output.          | Persistence Points table in SKILL.md.                     |
| No implicit approval                                              | `approval.macroApproved = true` is set only on a turn whose user instruction contains the phrase. | Approval Lock spec.                                       |

## 2. Determinism Invariants

| Invariant                                                         | Mechanism                                                                                  |
|-------------------------------------------------------------------|--------------------------------------------------------------------------------------------|
| `(FeatureSpec + context)` → identical outputs                     | FeatureId is a pure function of `FeatureSpec.id`; artifacts are byte-canonicalized before hashing; bindings are derived from artifact hashes only. |
| All persistence is append-only OR versioned                       | Plan files are never overwritten — refinement creates `Iteration-{N+1}`; step logs are append-only; `context.json` is rewritten as a whole document per update (no partial writes). |
| All persistence is hash-bound                                     | Every artifact carries a front-matter `hash` over its canonical body; bindings carry hashes; recovery validates hash equality. |
| No ambiguity in state resolution                                  | The Resume Algorithm has four ordered steps; the Recovery table lists every failure mode and its single deterministic action. |

## 3. Isolation Invariants

| Invariant                                                         | Mechanism                                                                                  |
|-------------------------------------------------------------------|--------------------------------------------------------------------------------------------|
| Artifacts and context MUST NOT influence decisions                | "Safety Rules" section in SKILL.md; §11.12 in contracts.md.                                |
| Artifacts and context MUST NOT influence scoring                  | Same.                                                                                      |
| Artifacts and context MUST NOT influence IEG tier labeling        | Same; QGS Evaluator and Auditor still consume agent outputs only.                          |
| Artifacts and context MUST NOT influence QGS                      | Same.                                                                                      |
| Artifacts and context are used ONLY for orchestration recovery    | Stage-driven Dispatch + Resume Algorithm consume them; no skill or agent reads them.       |

## 4. Authority Order Receipt

This upgrade introduces no new authority. The artifact and context
layers sit at the **bottom** of the authority order:

```text
Constitution > Skills > Runtime > IEG > QGS > Execution Context > Artifacts
```

Every higher layer would override these layers if a conflict arose;
none arises because these layers are read-only with respect to
decisions.

## 5. Concurrency Invariants

| Invariant                                                         | Mechanism                                                                                  |
|-------------------------------------------------------------------|--------------------------------------------------------------------------------------------|
| At most one feature in `implementation` / `governance`            | `activeFeatureId` field; `ConcurrencyViolation` HARD FAIL on attempted promotion.          |
| Other features may exist in `macro`, `macro_refinement`, `micro`  | Concurrency rule is scoped to Stage 3 / 4 only.                                            |
| Promotion is gated, not silent                                    | Promotion happens only as a persistence point AFTER Gates 2 + 3 PASS.                      |

## 6. Resume Safety

| Failure mode                  | Action                                                                                                  |
|-------------------------------|---------------------------------------------------------------------------------------------------------|
| `context.json` corrupt        | Reset context (artifacts on disk preserved); behave as fresh execution.                                 |
| Artifact file missing         | Demote per Recovery table (executionPlan→micro, microPlan→macro_refinement, macroPlan→macro).           |
| Front-matter hash mismatch    | Reset `approval.macroApproved = false`; refuse advancement past Gate 1.                                 |
| Binding chain broken          | HARD FAIL with `BindingViolation`; await user input; no auto-repair.                                    |
| Concurrency violation         | HARD FAIL with `ConcurrencyViolation`; reject promotion.                                                |
| Disk write failure            | Halt the current turn; do not silently lose state; do not advance gates.                                |

In every case the orchestrator NEVER:

- blocks governance from issuing a `REJECT`,
- auto-repairs plans, bindings, or approvals,
- advances past a stage gate as a "recovery" action,
- mutates an existing artifact file.

## 7. `/clear` Survivability

Every piece of state required to resume execution is on disk:

- `FeatureSpec.id` (provided by the user on activation) → derives FeatureId.
- `.claude/orchestration/context.json` → stage, bindings, approval, progress, history.
- `ExecutionLogs/{FeatureId}/...` → the exact artifacts on which the bindings depend.

After `/clear`, the orchestrator reconstructs in-memory state from
those three sources alone. No volatile session state is required.

## 8. Backward Compatibility Receipt

Removing `ExecutionLogs/` and resetting `context.json` to a fresh state
yields **identical** governance behavior to the pre-v2 system:

- The same stages run in the same order.
- The same gates fire with the same predicates and owners.
- The same agents are dispatched.
- The same four legacy output files are written at Gate 5 PASS:
  - `docs/Claude/MultiAgent-ExecutionLog.md`
  - `docs/Claude/MultiAgent-Diffs.md`
  - `docs/Claude/MultiAgent-GeneratedFiles.md`
  - `docs/Claude/MultiAgent-SafetySummary.md`

## 9. Anti-Pattern Avoidance

| Anti-pattern                       | Avoidance                                                                                            |
|------------------------------------|------------------------------------------------------------------------------------------------------|
| Overwriting files                  | Plans are iteration-versioned; step logs are step-indexed and append-only.                           |
| Inferring missing state            | Recovery table is exhaustive and deterministic; no inference paths exist.                            |
| Auto-advancing stages              | Persistence points fire only after the corresponding agent / gate output exists.                     |
| Bypassing approval                 | `approval.macroApproved` flips only on a turn containing the literal phrase, bound to a single hash. |
| Mixing feature contexts            | All paths and bindings are keyed by `FeatureId`; the multi-feature schema isolates per-feature state. |
| Hidden state                       | All state is on disk; in-memory state is reconstructible from disk.                                  |

## 10. What Was Built (one-line summary)

> A deterministic, per-feature, persistent, resumable execution state
> machine that survives `/clear`, never overwrites prior artifacts,
> never auto-advances stages, and never enters the decision pillar.
