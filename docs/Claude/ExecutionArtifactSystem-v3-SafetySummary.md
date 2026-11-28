# Execution Artifact System v3 — Safety Summary

This document enumerates every safety invariant the v3 upgrade
was required to preserve, the mechanism that preserves it, and
the verification that proves preservation.

Authority order (preserved):
**Constitution > Skills > Runtime > IEG > QGS > Execution Context >
Artifacts > Replay / Drift Reports**.

---

## 1. Governance Invariants (preserved from v2)

| Invariant                                                         | Mechanism                                                                                       | Verification                                                |
|-------------------------------------------------------------------|-------------------------------------------------------------------------------------------------|-------------------------------------------------------------|
| Decision engine unchanged                                         | No edit to any file under `.claude/skills/*`.                                                   | GeneratedFiles inventory; zero skill files in change set.   |
| Scoring model unchanged                                           | No edit to QGS engine (`tools/Dsr.Qgs/*`) or qgs-evaluator agent.                               | Untouched-file list (§4 of GeneratedFiles).                 |
| Skill behavior unchanged                                          | No edit to any agent definition under `.claude/agents/*`.                                       | Untouched-file list.                                        |
| Stage gates unchanged                                             | `stage-gates.md` not modified.                                                                  | Untouched-file list.                                        |
| Gate 1 literal `APPROVED MACRO PLAN` semantics preserved          | SKILL.md keeps the exact phrase, hard STOP semantics, Gate 1 owner, and the Stage 1 STOP block. | SKILL.md `Hard constraints` section unchanged.              |
| No auto-advancement of stages                                     | Persistence points fire only AFTER the corresponding stage / gate output exists.                | Persistence Points table in SKILL.md (v2, unchanged).       |
| No implicit approval                                              | `approval.macroApproved = true` is set only on a turn whose user instruction contains the phrase. | Approval Lock spec (v2, unchanged).                         |

## 2. v3 Hardening Invariants (new)

| Invariant                                                         | Mechanism                                                                                                              | Spec ref                |
|-------------------------------------------------------------------|------------------------------------------------------------------------------------------------------------------------|-------------------------|
| Atomic context persistence                                        | tmp-write → flush → fsync → atomic rename; partial writes forbidden; HARD FAIL on any failure                          | §12.1; SKILL §v3        |
| JSON canonicalization                                             | Lex key order, UTF-8, LF, no trailing WS, single trailing newline, shortest-round-trip numbers                         | §12.2; SKILL §v3        |
| Step idempotency                                                  | `ExecutionLog-Step-{X}.md` presence skips re-execution; partial-quad → `StepQuadIncomplete` HARD FAIL                  | §12.3; SKILL §v3        |
| FeatureSpec drift detection                                       | `featureSpecHash = sha256(canonical(FeatureSpec))`; mismatch → archive `ExecutionLogs/` with `.drift-{ISO}` suffix     | §12.4; SKILL §v3        |
| Replay Engine purity                                              | Read-only on artifacts; never invokes agents; mutates only `replay.*` and `lastUpdated`                                | §12.6, §12.9; SKILL §v3 |
| Diff Engine determinism                                           | Byte-level canonical comparator; no semantic interpretation                                                            | §12.7; SKILL §v3        |
| Drift detection action matrix                                     | Six drift types with fixed severity and fixed action; CRITICAL types HARD FAIL; no auto-repair                         | §12.8; SKILL §v3        |
| v3 validation flow wraps v2 resume algorithm                      | §12.10 sequences load → §11 invariants → FeatureSpecHash → drift checks → optional replay → §11 dispatch               | §12.10; SKILL §v3       |

## 3. Determinism Invariants

| Invariant                                                         | Mechanism                                                                                  |
|-------------------------------------------------------------------|--------------------------------------------------------------------------------------------|
| `(FeatureSpec + context)` → identical outputs                     | `FeatureId` is a pure function of `FeatureSpec.id`; `featureSpecHash` is a pure function of canonical FeatureSpec bytes; artifacts byte-canonicalized before hashing. |
| All persistence is append-only OR versioned                       | Plan files iteration-versioned; step quads step-indexed; replay/drift reports append-only; `context.json` rewritten as a whole document via §12.1 atomic rename. |
| All persistence is hash-bound                                     | Every artifact carries a front-matter `hash` over its canonical body; bindings carry hashes; recovery and replay validate hash equality. |
| No ambiguity in state resolution                                  | Resume Algorithm has four ordered steps (v2); Recovery table lists every failure mode and its single deterministic action; v3 adds drift-type matrix with one action per type. |
| Replay is deterministic                                           | Replay Engine traverses artifacts in deterministic order (§12.6); recomputes hashes via §12.2 canonicalization; produces identical `ReplayReport` for unchanged inputs. |

## 4. Isolation Invariants

| Invariant                                                         | Mechanism                                                                                  |
|-------------------------------------------------------------------|--------------------------------------------------------------------------------------------|
| Artifacts and context MUST NOT influence decisions                | "Safety Rules" section in SKILL.md (v2); §11.12 (v2); §12.14 (v3) in contracts.md.         |
| Artifacts and context MUST NOT influence scoring                  | Same.                                                                                      |
| Artifacts and context MUST NOT influence IEG tier labeling        | Same; QGS Evaluator and Auditor still consume agent outputs only.                          |
| Artifacts and context MUST NOT influence QGS                      | Same.                                                                                      |
| Replay/Drift reports MUST NOT influence decisions                 | §12.9 explicitly forbids replay from granting approval, advancing stages, or unblocking gates. §12.13 forbids treating replay `OK` as evidence for any decision. |
| Artifacts, context, and replay/drift used ONLY for orchestration  | Stage-driven Dispatch + Resume Algorithm consume them; no skill, no agent, no gate predicate reads them. |

## 5. Authority Order Receipt

This upgrade introduces no new authority. The replay/drift layer
sits at the **bottom** of the authority order:

```text
Constitution > Skills > Runtime > IEG > QGS > Execution Context > Artifacts > Replay / Drift Reports
```

Every higher layer overrides this one on conflict; no conflict
can arise because replay/drift are read-only with respect to
decisions.

## 6. Concurrency Invariants (preserved from v2)

| Invariant                                                         | Mechanism                                                                                  |
|-------------------------------------------------------------------|--------------------------------------------------------------------------------------------|
| At most one feature in `implementation` / `governance`            | `activeFeatureId` field; `ConcurrencyViolation` HARD FAIL on attempted promotion (v2).     |
| Other features may exist in `macro`, `macro_refinement`, `micro`  | Concurrency rule scoped to Stage 3 / 4 only (v2).                                          |
| Promotion is gated, not silent                                    | Promotion happens only as a persistence point AFTER Gates 2 + 3 PASS (v2).                 |

## 7. Resume / Failure Safety

| Failure mode                  | Action                                                                                                  |
|-------------------------------|---------------------------------------------------------------------------------------------------------|
| `context.json` corrupt        | Reset context (artifacts on disk preserved); behave as fresh execution (v2 §11.10).                     |
| Atomic write failure          | HARD FAIL the current turn; tmp file removed best-effort; original `context.json` unchanged (v3 §12.1). |
| Partial step quad on disk     | HARD FAIL with `StepQuadIncomplete`; manual user resolution (v3 §12.3).                                 |
| FeatureSpec drift             | HARD RESET; archive `ExecutionLogs/` with `.drift-{ISO8601}` suffix; fresh feature entry (v3 §12.4).    |
| Hash drift                    | HARD FAIL; `replay.lastReplayStatus = "DRIFT"`; DriftReport written; await user (v3 §12.8).             |
| Binding drift                 | HARD FAIL; same as Hash Drift (v3 §12.8).                                                               |
| Missing artifact              | Apply v2 recovery (demote stage); record in DriftReport (v3 §12.8 + v2 §11.10).                         |
| Context drift                 | HARD FAIL; reset `approval.macroApproved = false`; require Gate 1 re-pass (v3 §12.8).                   |
| Replay divergence             | HARD FAIL; emit `ReplayDivergence`; await user (v3 §12.8).                                              |

In every case the orchestrator NEVER:

- blocks governance from issuing a `REJECT`,
- auto-repairs plans, bindings, or approvals,
- advances past a stage gate as a "recovery" action,
- mutates an existing artifact file,
- merges step quads from different runs,
- bypasses gate predicates as a "drift recovery" action.

## 8. `/clear` Survivability

Every piece of state required to resume execution is on disk:

- `FeatureSpec.id` (provided by the user on activation) → derives
  `FeatureId` and `featureSpecHash`.
- `.claude/orchestration/context.json` → stage, bindings, approval,
  progress, history, `featureSpecHash`, `replay`.
- `ExecutionLogs/{FeatureId}/...` → the exact artifacts on which
  the bindings depend.

After `/clear`, the orchestrator reconstructs in-memory state from
those three sources alone. v3 strengthens this with atomic
persistence (no torn writes) and step idempotency (no double
side effects on resume).

## 9. Backward Compatibility Receipt

- v2 schema (`schema == "execution-artifact-system/v2"`) reads
  normally and lazily upgrades on the next persistence point
  (§12.5). The lazy upgrade computes `featureSpecHash`,
  initializes the `replay` subobject, and bumps `schema` /
  `schemaVersion`.
- Removing the `replay` subobject from `context.json` yields
  identical v2 behavior. The §v3 layer is strictly additive.
- Removing `ExecutionLogs/` and resetting `context.json` to a
  fresh state still yields v1 behavior (§11.11 preserved).
- The same four legacy output files are still written at
  Gate 5 PASS:
  - `docs/Claude/MultiAgent-ExecutionLog.md`
  - `docs/Claude/MultiAgent-Diffs.md`
  - `docs/Claude/MultiAgent-GeneratedFiles.md`
  - `docs/Claude/MultiAgent-SafetySummary.md`

## 10. v3 Anti-Pattern Avoidance

| Anti-pattern                       | Avoidance                                                                                            |
|------------------------------------|------------------------------------------------------------------------------------------------------|
| Auto-fixing drift                  | §12.8 / §12.13: HARD FAIL; user input required; orchestrator never rewrites artifacts to match.      |
| Rewriting an existing artifact     | §11 append-only rule + §12.13 explicit prohibition.                                                  |
| Inferring missing steps            | §12.13: missing step content is never inferred; §12.3 step-quad partial state HARD FAILs.            |
| Bypassing gates as "recovery"      | §12.13 explicit prohibition; recovery table never advances a gate.                                   |
| Merging two features' history      | §12.13 explicit prohibition; `FeatureId` keys all paths and bindings (v2).                           |
| Treating replay as approval        | §12.9 + §12.13: replay cannot grant approval, advance stages, or unblock gates.                      |
| Hidden state                       | §12.12 invariant 2: every required state element is on disk under `.claude/orchestration/` or `ExecutionLogs/`. |

## 11. Determinism Proof Sketch

For any pair of runs `R1`, `R2` with identical
`(FeatureSpec, user-instruction sequence)` and an empty initial
`ExecutionLogs/{FeatureId}/`:

- `FeatureId` and `featureSpecHash` are pure functions of inputs
  → identical across `R1`, `R2`.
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
  without §v3 (§12.14 non-interference invariant).

## 12. What Was Built (one-line summary)

> A deterministic, replayable, drift-detecting execution system
> built atop v2: atomic context writes, canonicalized JSON,
> step-idempotent execution, FeatureSpec drift detection, and a
> read-only Replay / Diff / Drift validation layer that surfaces
> divergence as HARD FAILs without ever entering the decision
> pillar.
