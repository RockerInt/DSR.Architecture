# Execution Artifact System v3 — Execution Log

Authoritative record of the upgrade that hardens the
`multi-agent-governed-execution` skill from v2 to v3.

v3 adds: atomic context persistence, JSON canonicalization,
step idempotency, FeatureSpec drift detection, a Replay Engine,
a Diff Engine, and a Drift Detection System. **No stage, gate,
agent, IEG tier, QGS score, or skill verdict is changed.**

Authority order (extended, unchanged at the top):
**Constitution > Skills > Runtime > IEG > QGS > Execution Context >
Artifacts > Replay / Drift Reports**.

---

## 1. Stage Trace

| Step | Action                                                                                       | Authority touched | Result |
|------|----------------------------------------------------------------------------------------------|-------------------|--------|
| 1    | Read SKILL.md, contracts.md (v2 + §10–§11), live `context.json`, v2 doc set                  | none (read-only)  | OK     |
| 2    | Verified scope: spec-only change inside orchestration; no `src/`, `tests/`, agents, skills    | none              | OK     |
| 3    | Appended `§12 Execution Artifact System v3` to `.claude/orchestration/contracts.md`           | contracts.md      | OK     |
| 4    | Appended `## Execution Artifact System v3 (hardening + replay/drift)` section to SKILL.md     | SKILL.md          | OK     |
| 5    | Confirmed `pipeline.md` requires no change (stages 1–4 unchanged)                             | none              | OK     |
| 6    | Confirmed `stage-gates.md` requires no change (Gates 1–5 unchanged; phrase still literal)     | none              | OK     |
| 7    | Confirmed no skill under `.claude/skills/{governance,api-contract,...}/*` was touched         | none              | OK     |
| 8    | Confirmed no IEG / QGS / runtime / memory / telemetry path was touched                        | none              | OK     |
| 9    | Confirmed `CLAUDE.md`, `src/`, `tests/`, `tools/Dsr.Ieg`, `tools/Dsr.Qgs` untouched           | none              | OK     |
| 10   | Confirmed live `context.json` NOT mutated (orchestrator migrates lazily on next persistence)  | none              | OK     |
| 11   | Confirmed `ExecutionArtifactSystem-v3-ReplayReport.md` / `-DriftReport.md` NOT pre-created    | none              | OK     |
| 12   | Created the four v3 governance docs under `docs/Claude/`                                      | docs/Claude/      | OK     |

## 2. Files Modified

- `.claude/orchestration/contracts.md` — appended §12 with subsections
  12.1 Atomic Context Persistence, 12.2 JSON Canonicalization,
  12.3 Step Idempotency Guard, 12.4 FeatureSpec Drift Detection,
  12.5 v3 Context Schema, 12.6 Replay Engine, 12.7 Diff Engine,
  12.8 Drift Detection System, 12.9 Replay Safety Rules,
  12.10 v3 Validation Flow, 12.11 v3 Output Files, 12.12 v3 Invariants,
  12.13 v3 Anti-Patterns, 12.14 v3 Non-interference Invariant,
  12.15 Authority Order (extended).
- `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`
  — inserted "Execution Artifact System v3 (hardening + replay/drift)"
  immediately after the v2 `IMPORTANT — the artifact system is NEVER
  used for...` block. Subsections: Atomic Context Persistence,
  JSON Canonicalization, Step Idempotency Guard, FeatureSpec Drift
  Detection, v3 Context Schema Extension, Replay Engine, Diff Engine,
  Drift Detection System, Replay Safety Rules, v3 Validation Flow,
  v3 Output Files, v3 Invariants, v3 Anti-Patterns, v3 Determinism Proof.

## 3. Files Created

- `docs/Claude/ExecutionArtifactSystem-v3-ExecutionLog.md` (this file)
- `docs/Claude/ExecutionArtifactSystem-v3-Diffs.md`
- `docs/Claude/ExecutionArtifactSystem-v3-GeneratedFiles.md`
- `docs/Claude/ExecutionArtifactSystem-v3-SafetySummary.md`

## 4. Files Deliberately NOT Created

- `docs/Claude/ExecutionArtifactSystem-v3-ReplayReport.md`
- `docs/Claude/ExecutionArtifactSystem-v3-DriftReport.md`

These are **runtime outputs** of the §12.6 Replay Engine and
§12.7 Diff Engine. They are written only on the first replay or
drift event and are append-only thereafter (§12.11). Pre-creating
them as empty templates would falsely claim a replay was performed
and would leave the orchestrator in an ambiguous state at first
activation. Their schemas are fully specified in `contracts.md
§12.11` and `SKILL.md → "v3 Output Files"`.

## 5. Files Untouched (verified)

- `CLAUDE.md`
- `.claude/orchestration/pipeline.md`
- `.claude/orchestration/stage-gates.md`
- `.claude/orchestration/context.json` (live state — orchestrator
  migrates lazily on next persistence point per §12.5 backward
  compatibility clause)
- `.claude/agents/*` (all agent definitions)
- `.claude/skills/{governance,api-contract,persistence,performance,distributed-systems,observability,ai-usability,architecture,evolution,testing}/*`
- `.claude/runtime/*`
- `.claude/memory/*`
- `.claude/telemetry/*`
- `tools/Dsr.Ieg/*`, `tools/Dsr.Qgs/*`
- `src/*`, `tests/*`

## 6. Gate Outcomes

This upgrade is a **specification change** to the orchestration
skill and contracts. It does not run the multi-agent pipeline.
Gates 1–5 are not invoked in this turn. The non-bypass invariants
are preserved:

| Gate | Preserved? | Notes                                                                            |
|------|------------|----------------------------------------------------------------------------------|
| 1    | YES        | Approval phrase semantics (`APPROVED MACRO PLAN`) and owner unchanged.           |
| 2    | YES        | MicroPlan completeness predicate unchanged.                                      |
| 3    | YES        | Quality readiness predicate unchanged.                                           |
| 4    | YES        | Auditor verdict semantics unchanged.                                             |
| 5    | YES        | QGS readiness semantics unchanged.                                               |

## 7. v3 Hardening Receipts

| Hardening                       | Mechanism                                                                                                              | Spec ref          |
|---------------------------------|------------------------------------------------------------------------------------------------------------------------|-------------------|
| Atomic context persistence      | tmp-write → flush → fsync → atomic rename; partial writes forbidden; HARD FAIL on any failure                          | §12.1, SKILL §v3 |
| JSON canonicalization           | Lex key order, UTF-8, LF, no trailing WS, single trailing newline, shortest-round-trip numbers                         | §12.2, SKILL §v3 |
| Step idempotency                | Presence of `ExecutionLog-Step-{X}.md` skips re-execution; partial-quad detected as `StepQuadIncomplete` HARD FAIL     | §12.3, SKILL §v3 |
| FeatureSpec drift detection     | `featureSpecHash = sha256(canonical(FeatureSpec))`; mismatch → archive `ExecutionLogs/` with `.drift-{ISO}` suffix     | §12.4, SKILL §v3 |
| Replay Engine                   | Read-only traversal; recompute hashes; mutates only `replay.*` and `lastUpdated`                                       | §12.6, SKILL §v3 |
| Diff Engine                     | Byte-level canonical comparator over MacroPlan/MicroPlan/ExecutionPlan/step quads/bindings                             | §12.7, SKILL §v3 |
| Drift Detection                 | Six drift types with fixed severity and fixed action; CRITICAL types HARD FAIL                                         | §12.8, SKILL §v3 |
| Replay safety                   | Pure validation; never triggers agents; never mutates artifacts; never advances stages                                 | §12.9, SKILL §v3 |

## 8. Determinism Receipts

- `featureSpecHash` is a pure function of canonical FeatureSpec
  bytes; identical input across sessions, machines, and `/clear`
  events yields the identical hash.
- Artifact `hash` semantics from v2 are preserved and tightened
  by §12.2 canonicalization.
- `bindings.*` continue to derive from on-disk artifact hashes;
  v3 adds the Replay Engine's recomputation as a periodic
  read-only audit.
- The Replay Engine writes only to `replay.*` and `lastUpdated`;
  it cannot influence approval, stage transitions, or gate
  predicates.

## 9. Resume Receipts (`/clear` survivability)

After `/clear` the orchestrator can fully reconstruct execution
state from `.claude/orchestration/context.json` plus the on-disk
artifacts under `ExecutionLogs/{FeatureId}/`. v3 strengthens this:

- Atomic writes guarantee that `context.json` is either the
  pre-write or post-write state, never a torn intermediate.
- Step idempotency guarantees that mid-step crashes do not
  produce double side effects on resume.
- FeatureSpec drift detection guarantees that a silently-edited
  spec cannot smuggle stale execution forward.

## 10. Authority Order Receipts

This upgrade introduces no new authority. Replay / Drift Reports
sit at the **bottom** of the authority order:

```text
Constitution > Skills > Runtime > IEG > QGS > Execution Context > Artifacts > Replay / Drift Reports
```

No score, gate, or skill verdict reads from `context.json`,
`ReplayReport`, or `DriftReport`.

## 11. Validation Checklist

- [x] Atomic context persistence specified
- [x] JSON canonicalization specified (and supersedes v2 where stricter)
- [x] Step idempotency guard specified
- [x] FeatureSpec drift detection specified
- [x] v3 context schema specified (extends v2; lazy upgrade rule)
- [x] Replay Engine specified (algorithm + safety rules)
- [x] Diff Engine specified (comparator + output schema)
- [x] Drift Detection matrix specified (6 types, fixed severity, fixed action)
- [x] Replay safety rules specified (pure validation, no side effects)
- [x] v3 validation flow specified (wraps v2 resume algorithm)
- [x] v3 output files specified (runtime-only, append-only, NOT pre-created)
- [x] v3 invariants stated (no overwrite, full reconstructability, no decision contamination)
- [x] v3 anti-patterns stated (no auto-fix, no infer, no merge, no bypass)
- [x] Backward compatible (v2 schema reads normally; lazy upgrade)
- [x] Stage gates unchanged
- [x] Decision pillar unchanged
- [x] Safe under `/clear`
