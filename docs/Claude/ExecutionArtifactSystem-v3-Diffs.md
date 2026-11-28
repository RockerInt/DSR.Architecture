# Execution Artifact System v3 — Diffs

Surface-level summary of the textual diffs introduced by this
upgrade. Two specification files were modified; four governance
docs were created. **No production code, no test code, no
governance skill, no IEG/QGS code, no agent definition was
touched.** Net public surface delta: `none`. Net decision-layer
delta: `none`.

---

## 1. `.claude/orchestration/contracts.md`

**Type:** modify
**Section appended:** `## 12. Execution Artifact System v3 (deterministic, replayable, drift-detecting)`

Subsections added:

- 12.1 Atomic Context Persistence (CRITICAL)
- 12.2 JSON Canonicalization (CRITICAL)
- 12.3 Step Idempotency Guard (CRITICAL)
- 12.4 FeatureSpec Drift Detection (CRITICAL)
- 12.5 v3 Context Schema (extends §11.6)
- 12.6 Replay Engine
- 12.7 Diff Engine
- 12.8 Drift Detection System (drift type matrix)
- 12.9 Replay Safety Rules
- 12.10 v3 Validation Flow
- 12.11 v3 Output Files (ReplayReport / DriftReport schemas)
- 12.12 v3 Invariants
- 12.13 v3 Anti-Patterns (FORBIDDEN)
- 12.14 v3 Non-interference Invariant
- 12.15 Authority Order (extended)

Logical changes (intent, not raw diff lines):

- §12 SUPERSEDES §11.4 with respect to JSON canonicalization rules
  where stricter; it does NOT change which fields appear in the
  artifact front-matter.
- §12 EXTENDS §11.6 (v2 context schema) with two new fields
  (`featureSpecHash`, `replay`) and bumps `schema` /
  `schemaVersion`. v2 schemas read normally and lazily upgrade on
  the next persistence point.
- §12 EXTENDS §11.10 (recovery rules) by reusing the v2 actions
  for `Missing Artifact` drift and adding HARD-FAIL semantics for
  `Hash`, `Binding`, `Context`, `Replay Divergence`, and
  `FeatureSpec` drift types.
- §12 introduces two new runtime output paths
  (`ExecutionArtifactSystem-v3-ReplayReport.md`,
  `-DriftReport.md`) under `docs/Claude/`. These are append-only
  and produced on demand; they are NOT pre-created.

Lines preserved verbatim:

- §1 FeatureSpec, §2 MacroPlan, §3 MicroPlan, §4 Implementer
  Output, §5 Tester Output, §6 Auditor Report, §7 QGS Report,
  §8 Gate Conditions, §9 Validation Errors, §10 Execution
  Context (v1), §11 Execution Artifact System v2 (all
  subsections 11.1–11.12).

## 2. `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`

**Type:** modify
**Section inserted:** `## Execution Artifact System v3 (hardening + replay/drift)` — placed immediately after the v2 `IMPORTANT — the artifact system is NEVER used for...` block and immediately before `## Stage gates (why they matter)`.

Subsections added:

- Atomic Context Persistence (CRITICAL)
- JSON Canonicalization (CRITICAL)
- Step Idempotency Guard (CRITICAL)
- FeatureSpec Drift Detection (CRITICAL)
- v3 Context Schema Extension
- Replay Engine
- Diff Engine
- Drift Detection System
- Replay Safety Rules
- v3 Validation Flow
- v3 Output Files
- v3 Invariants (MUST hold)
- v3 Anti-Patterns (FORBIDDEN)
- v3 Determinism Proof (sketch)

Lines preserved verbatim:

- `# Multi-Agent Governed Execution` heading.
- Authority order paragraph (extended at the bottom only).
- `When to activate`, `What this skill can do`,
  `What this skill must NOT do`, `Meta-prompt injection` sections.
- The full `Execution Artifact System v2 (per-feature, persistent,
  resumable)` section (Feature Identity, Folder Layout, Naming,
  Front-Matter, Binding Chain, Context Schema, Concurrency,
  Resume Algorithm, Recovery Rules, Iteration Control, Approval
  Lock, Failure Handling, Stage-driven Dispatch, Persistence
  Points, Determinism Guarantees, Backward Compatibility,
  Safety Rules, the trailing IMPORTANT block).
- `Stage gates (why they matter)`, `Hard constraints`,
  `Detection and dispatch`, `Non-interference rules`,
  `Boundaries with existing systems`, `Output files` sections.
- The Stage 1 STOP hard constraint (literal `APPROVED MACRO PLAN`).

## 3. New Files

- `docs/Claude/ExecutionArtifactSystem-v3-ExecutionLog.md` — execution log.
- `docs/Claude/ExecutionArtifactSystem-v3-Diffs.md` — this file.
- `docs/Claude/ExecutionArtifactSystem-v3-GeneratedFiles.md` — full inventory.
- `docs/Claude/ExecutionArtifactSystem-v3-SafetySummary.md` — invariant proofs.

## 4. Files Deliberately NOT Created (runtime outputs only)

- `docs/Claude/ExecutionArtifactSystem-v3-ReplayReport.md`
- `docs/Claude/ExecutionArtifactSystem-v3-DriftReport.md`

These are produced by the §12.6 Replay Engine and §12.7 Diff
Engine on first invocation. Pre-creating them would falsely
claim a replay was performed. Their schemas are fully specified
in `contracts.md §12.11` and `SKILL.md → "v3 Output Files"`.

## 5. Files Explicitly Not Modified

| Path                                              | Reason                                                |
|---------------------------------------------------|-------------------------------------------------------|
| `CLAUDE.md`                                       | Constitution; out of scope for this skill.            |
| `.claude/orchestration/pipeline.md`               | Stages 1–4 unchanged.                                 |
| `.claude/orchestration/stage-gates.md`            | Gates 1–5 unchanged.                                  |
| `.claude/orchestration/context.json`              | Live state; orchestrator migrates lazily on next run. |
| `.claude/agents/*`                                | Agent behavior unchanged.                             |
| `.claude/skills/{governance,api-contract,...}/*`  | Decision skills not touched.                          |
| `.claude/runtime/*`, `.claude/memory/*`,          | Authority layers; passive-mode invariants preserved.  |
| `.claude/telemetry/*`                             |                                                       |
| `tools/Dsr.Ieg/*`, `tools/Dsr.Qgs/*`              | IEG / QGS engines not modified.                       |
| `src/*`, `tests/*`                                | Production framework not modified.                    |

## 6. Net Public Surface Delta

`none` — this is a **specification-only** change inside the
orchestration skill and contracts. It does not add public types,
methods, or wire-protocol surface to the framework.

## 7. Net Decision-Layer Delta

`none` — no skill output, gate predicate, score, or tier label
changes value as a function of this upgrade. Specifically:

- The auditor agent still reads agent outputs only.
- The qgs-evaluator agent still reads agent outputs only.
- All `.claude/skills/*` continue to evaluate against the change
  (`C`), not against `context.json` or replay/drift reports.
- The literal Gate 1 phrase `APPROVED MACRO PLAN` is unchanged.
- Recovery and idempotency rules NEVER advance a stage gate.

## 8. Net Wire-Protocol / API Surface Delta

`none` — the orchestration skill emits the same MacroPlan,
MicroPlan, Auditor Report, QGS Report formats; only the
underlying persistence is hardened.

## 9. Backward Compatibility

- v2 context (`schema == "execution-artifact-system/v2"`) reads
  normally and lazily upgrades on the next persistence point
  (§12.5).
- Removing `ExecutionLogs/` and resetting `context.json` to a
  fresh state still yields v1 behavior (§11.11 preserved).
- Removing the `replay` subobject from `context.json` yields
  identical v2 behavior. The §v3 layer is strictly additive.
