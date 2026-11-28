# Execution Artifact System v2 — Diffs

Surface-level summary of the textual diffs introduced by this upgrade.
Two files were modified; four were created. No production code, no
test code, no governance skill, no IEG/QGS code was touched.

---

## 1. `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`

**Type:** modify
**Section replaced:** `## Execution Context Handling`
**Replaced by:** `## Execution Artifact System v2 (per-feature, persistent, resumable)`

Logical changes (intent, not raw diff lines):

- Renamed the persistence section from "Execution Context Handling"
  (v1) to "Execution Artifact System v2 (per-feature, persistent,
  resumable)".
- Introduced **deterministic FeatureId** derivation:
  `FeatureId = "feat-" + first12(hex(sha256(FeatureSpec.id)))`.
- Introduced **artifact root** at
  `.claude/skills/orchestration/multi-agent-governed-execution/ExecutionLogs/{FeatureId}/`
  with four subdirectories: `MacroPlans/`, `MicroPlans/`,
  `ExecutionPlans/`, `ImplementationLogs/`.
- Introduced **strict naming**: iteration-versioned plan files and
  step-indexed implementation log quads.
- Introduced **mandatory front-matter** (`featureId`, `iteration`,
  `hash`, `parentHash`) on every artifact.
- Introduced **binding chain** Macro → Micro → Execution → Step Logs
  with parentHash equality required; mismatch is HARD FAIL.
- Replaced single-feature context schema with the **multi-feature v2
  context schema** (`schema`, `activeFeatureId`, `features` map with
  per-feature `artifacts`, `bindings`, `approval`, `progress`, `history`).
- Added **concurrency rule**: at most one feature in
  `implementation` / `governance`.
- Added **resume algorithm** (Resolve → Validate → Recovery → Persist).
- Added **recovery table** (deterministic fallbacks, never silently
  re-approves or auto-advances stages).
- Added **iteration control** (only on explicit user refinement).
- Added **approval lock** (Gate 1 PASS records exact
  `approvedMacroHash`; hash drift resets approval).
- Added **failure handling** matrix.
- Added **stage-driven dispatch** table tied to v2 artifacts (Macro,
  Micro, Execution Plan, step logs).
- Added **persistence points** (ordered).
- Added **determinism guarantees** (byte-identical artifacts and
  bindings for identical inputs).
- Added **backward compatibility** clause: absence of `ExecutionLogs/`
  ⇒ identical v1 behavior; v1 context schema migrates lazily.
- Reaffirmed **safety rules**: artifacts and context never enter the
  decision pillar.

Lines preserved verbatim:

- `# Multi-Agent Governed Execution` heading.
- `Authority order` paragraph.
- `When to activate`, `What this skill can do`, `What this skill must
  NOT do`, `Meta-prompt injection` sections.
- `Stage gates (why they matter)`, `Hard constraints`, `Detection and
  dispatch`, `Non-interference rules`, `Boundaries with existing
  systems`, `Output files` sections.
- The Stage 1 STOP hard constraint (literal `APPROVED MACRO PLAN`).

## 2. `.claude/orchestration/contracts.md`

**Type:** modify
**Section appended:** `## 11. Execution Artifact System v2 (per-feature)`

Subsections added:

- 11.1 Deterministic Feature Identity
- 11.2 Folder Structure
- 11.3 Artifact Naming (strict)
- 11.4 Mandatory Front-Matter
- 11.5 Binding Chain
- 11.6 v2 Context Schema
- 11.7 Concurrency Rule
- 11.8 Iteration Control
- 11.9 Approval Lock
- 11.10 Recovery Rules
- 11.11 Backward Compatibility
- 11.12 Non-interference Invariant

Lines preserved verbatim:

- §1 FeatureSpec, §2 MacroPlan, §3 MicroPlan, §4 Implementer Output,
  §5 Tester Output, §6 Auditor Report, §7 QGS Report,
  §8 Gate Conditions, §9 Validation Errors, §10 Execution Context.

§10 (legacy single-feature) remains in place; §11 supersedes it at
the persistence layer while preserving every gate, schema, and
validation rule of §1 through §9.

## 3. New Files

- `docs/Claude/ExecutionArtifactSystem-v2-ExecutionLog.md` — execution log.
- `docs/Claude/ExecutionArtifactSystem-v2-Diffs.md` — this file.
- `docs/Claude/ExecutionArtifactSystem-v2-GeneratedFiles.md` — full inventory.
- `docs/Claude/ExecutionArtifactSystem-v2-SafetySummary.md` — invariant proofs.

## 4. Files Explicitly Not Modified

| Path                                              | Reason                                                |
|---------------------------------------------------|--------------------------------------------------------|
| `CLAUDE.md`                                       | Constitution; out of scope for this skill.            |
| `.claude/orchestration/pipeline.md`               | Stages 1–4 unchanged.                                 |
| `.claude/orchestration/stage-gates.md`            | Gates 1–5 unchanged.                                  |
| `.claude/orchestration/context.json`              | Live state; orchestrator migrates lazily on next run. |
| `.claude/agents/*`                                | Agent behavior unchanged.                             |
| `.claude/skills/{governance,...}/*`               | Decision skills not touched.                          |
| `.claude/runtime/*`, `.claude/memory/*`,          | Authority layers; passive-mode invariants preserved.  |
| `.claude/telemetry/*`                             |                                                        |
| `tools/Dsr.Ieg/*`, `tools/Dsr.Qgs/*`              | IEG / QGS engines not modified.                       |
| `src/*`, `tests/*`                                | Production framework not modified.                    |

## 5. Net Public Surface Delta

`none` — this is a **specification-only** change inside the
orchestration skill and contracts. It does not add public types,
methods, or wire-protocol surface to the framework.

## 6. Net Decision-Layer Delta

`none` — no skill output, gate predicate, score, or tier label
changes value as a function of this upgrade.
