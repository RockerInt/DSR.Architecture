# Execution Artifact System v2 — Generated Files

Complete inventory of files produced or modified by this upgrade.

---

## 1. Modified

| Path                                                                                              | Kind        | Public surface delta |
|---------------------------------------------------------------------------------------------------|-------------|----------------------|
| `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`                            | spec        | none                 |
| `.claude/orchestration/contracts.md`                                                              | spec        | none                 |

## 2. Created

| Path                                                                  | Kind | Public surface delta |
|-----------------------------------------------------------------------|------|----------------------|
| `docs/Claude/ExecutionArtifactSystem-v2-ExecutionLog.md`               | doc  | none                 |
| `docs/Claude/ExecutionArtifactSystem-v2-Diffs.md`                      | doc  | none                 |
| `docs/Claude/ExecutionArtifactSystem-v2-GeneratedFiles.md`             | doc  | none                 |
| `docs/Claude/ExecutionArtifactSystem-v2-SafetySummary.md`              | doc  | none                 |

## 3. Materialized at Runtime (not by this upgrade)

These paths are **defined by the spec** but are created lazily by the
orchestrator on the first artifact emission of a given feature. This
upgrade does NOT pre-create them — empty directories would be noise.

```text
.claude/skills/orchestration/multi-agent-governed-execution/ExecutionLogs/
  └── {FeatureId}/                              # created on first run
      ├── MacroPlans/                           # created on first MacroPlan
      │   └── {FeatureId}-MacroPlan-Iteration-1.md
      ├── MicroPlans/                           # created on first MicroPlan
      │   └── {FeatureId}-MicroPlan-Iteration-1.md
      ├── ExecutionPlans/                       # created on first ExecutionPlan
      │   └── {FeatureId}-ExecutionPlan-Iteration-1.md
      └── ImplementationLogs/                   # created on first step completion
          ├── ExecutionLog-Step-1.md
          ├── Diffs-Step-1.md
          ├── GeneratedFiles-Step-1.md
          └── SafetySummary-Step-1.md
```

## 4. Migrated Lazily

| Path                                          | Migration                                                                 |
|-----------------------------------------------|---------------------------------------------------------------------------|
| `.claude/orchestration/context.json`          | Existing v1 content is read in-memory; rewritten in v2 schema on the next persistence point. No upfront migration is performed by this upgrade. |

## 5. Categorized Counts

- Modified specs: **2**
- Created docs: **4**
- Created code: **0**
- Created tests: **0**
- Modified production code: **0**
- Modified tests: **0**
- Modified governance skills: **0**
- Modified runtime / memory / telemetry: **0**
- Modified IEG / QGS engines: **0**

## 6. Provenance

Each modified or created file is the result of a single deterministic
edit informed by:

- the user-provided design prompt (verbatim),
- `.claude/orchestration/pipeline.md` (read-only),
- `.claude/orchestration/stage-gates.md` (read-only),
- `.claude/orchestration/contracts.md` (read; modified by appending §11),
- the existing SKILL.md (read; modified by replacing the persistence section).

No agent produced these files; they are the output of a direct
specification edit.
