# Execution Artifact System v3.3.4 — Generated Files

Manifest of files produced or modified by the v3.3.4
final-closure hardening pass.

---

## 1. Files Created

| Path                                                                | Class                                | Size class |
|---------------------------------------------------------------------|--------------------------------------|------------|
| `docs/Claude/ExecutionArtifactSystem-v3.3.4-ExecutionLog.md`        | Governance documentation             | small      |
| `docs/Claude/ExecutionArtifactSystem-v3.3.4-Diffs.md`               | Governance documentation             | small      |
| `docs/Claude/ExecutionArtifactSystem-v3.3.4-GeneratedFiles.md`      | Governance documentation (this file) | small      |
| `docs/Claude/ExecutionArtifactSystem-v3.3.4-SafetySummary.md`       | Governance documentation             | small      |

All four files are under `docs/Claude/` and are
**read-only governance artifacts**. They are NOT consumed
by any agent, skill, gate, runtime, or memory layer.

## 2. Files Modified

| Path                                                                                  | Class           | Mode        |
|---------------------------------------------------------------------------------------|-----------------|-------------|
| `.claude/orchestration/contracts.md`                                                  | Constitution    | Append-only |
| `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`                | Skill contract  | Append-only |

Modification details are enumerated in
`ExecutionArtifactSystem-v3.3.4-Diffs.md`.

## 3. Files Explicitly NOT Created Or Modified

The v3.3.4 hardening pass did NOT touch:

```text
.claude/orchestration/pipeline.md
.claude/orchestration/stage-gates.md
.claude/orchestration/context.json
.claude/agents/**
.claude/skills/governance/**
.claude/skills/api-contract/**
.claude/skills/persistence/**
.claude/skills/performance/**
.claude/skills/distributed-systems/**
.claude/skills/observability/**
.claude/skills/ai-usability/**
.claude/skills/architecture/**
.claude/skills/evolution/**
.claude/skills/testing/**
.claude/runtime/**
.claude/memory/**
.claude/telemetry/**
src/**
tests/**
docs/architecture/**
docs/Wiki/**
ARCHITECTURE_BACKLOG.md
DEPRECATIONS.md
CLAUDE.md
```

## 4. Production Source Code

**No production source code under `src/` or test code
under `tests/` is created or modified.** v3.3.4 is a
documentation / contract hardening pass.

## 5. Removability

The v3.3.4 layer is fully removable:

1. Delete §§12.55–12.60 from
   `.claude/orchestration/contracts.md`.
2. Delete the `Execution Artifact System v3.3.4` section
   from
   `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`.
3. Optionally delete the four `docs/Claude/` artifacts
   (they have no consumers).

After removal, governance behavior is identical to v3.3.3,
assuming all artifacts under inspection were already
`MAX_DEPTH`-consistent, history-unique on `executionId`,
canonical-path-resolved, and schema-version-anchored.

## 6. Drift Type Enum (unchanged)

The complete Drift Type enum after v3.3.4 is identical to
the enum after v3.3.3 (and v3.3.2, v3.3.1):

```text
Hash | Context | Binding | Replay Divergence | FeatureSpec Drift | …
```

**v3.3.4 introduces no new Drift Type values.** All four
new failure paths map onto pre-existing values per the
mapping tables in §§12.55.4, 12.56.4, 12.57.4, 12.58.5.

## 7. Persistent Schema Additions (additive)

The v3.3.4 hardening introduces persistent schema-level
additions, all additive and backward-compatible under
first-write semantics:

| Field                                          | Location                                    | First-write semantics |
|------------------------------------------------|---------------------------------------------|-----------------------|
| `featureSpecSchemaVersion`                     | `context.json` per-feature                  | Set on first persistence under v3.3.4 |
| `featureSpecSchemaVersion`                     | All artifact front-matter                   | Set on first persistence under v3.3.4 |
| `maxDepth` (optional explicit record)          | `context.json` per-feature, artifact front-matter | Set on first persistence under v3.3.4; verified equal to `64` |

The §v3.3.3 §12.48.3 continuous-write `executionId`
reuse exception is **dropped** going forward; existing
history is not retroactively invalidated, but new
persistence points MUST use a fresh `executionId`.

Pre-v3.3.4 features without these fields pass first-write
semantics on next persistence; they are NOT retroactively
failed.

## 8. Globally Fixed Constants

| Constant     | Value | Authority              |
|--------------|-------|------------------------|
| `MAX_DEPTH`  | `64`  | `contracts.md §12.55.2` |

Any deviation → Context (CRITICAL); HARD FAIL.
