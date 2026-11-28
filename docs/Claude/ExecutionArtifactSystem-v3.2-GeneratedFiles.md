# Execution Artifact System v3.2 — Generated Files

Manifest of files created or modified by the v3.2 hardening
pass. Two specification files were extended (append-only); four
governance documentation files were created.

---

## Modified Files

### `.claude/orchestration/contracts.md`

**Operation.** Append-only at end of file.

**Sections added:**

| Section | Title                                                   |
|---------|---------------------------------------------------------|
| §12.23  | Canonical Function — Strict Definition (v3.2, CRITICAL) |
| §12.24  | Logical Clock for History Ordering (v3.2, CRITICAL)     |
| §12.25  | Artifact Cohesion Validation (v3.2, CRITICAL)           |
| §12.26  | v3.2 Validation Flow (extends §12.19.5)                 |
| §12.27  | v3.2 Output Files                                       |
| §12.28  | v3.2 Non-interference Invariant                         |

**Lines unchanged:** §§1–§12.22 are preserved verbatim. No
existing rule body was rewritten.

**Supersedes (textually preserved, no longer authoritative):**

- §12.2 / §v3 reference to UTF-16 code-unit key ordering →
  superseded by §12.23.2 UTF-8 byte-order key ordering.
- §12.19.2 history monotonicity by `ts` → superseded by
  §12.24.3 history monotonicity by `sequence`.

### `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`

**Operation.** Append-only after `### v3.1 Non-interference
Invariant`.

**Section added:**

`## Execution Artifact System v3.2 (deterministic
canonicalization + logical clock + artifact cohesion)`

Subsections:

- Canonical Function — Strict Definition (CRITICAL)
- Logical Clock for History Ordering (CRITICAL)
- Artifact Cohesion Validation (CRITICAL)
- v3.2 Validation Flow (extends §v3.1)
- v3.2 Replay Validation Additions
- v3.2 Invariants
- v3.2 Anti-Patterns (FORBIDDEN)
- v3.2 Determinism Proof (sketch)
- v3.2 Non-interference Invariant

**Lines unchanged.** All §v2, §v3, and §v3.1 SKILL content is
preserved verbatim.

---

## Created Files

### Governance documentation set (this set)

| Path                                                              | Purpose                                                  |
|-------------------------------------------------------------------|----------------------------------------------------------|
| `docs/Claude/ExecutionArtifactSystem-v3.2-ExecutionLog.md`        | Records what was applied, why, and the scope.           |
| `docs/Claude/ExecutionArtifactSystem-v3.2-Diffs.md`               | Compact diff record of contracts.md and SKILL.md edits. |
| `docs/Claude/ExecutionArtifactSystem-v3.2-GeneratedFiles.md`      | This manifest.                                          |
| `docs/Claude/ExecutionArtifactSystem-v3.2-SafetySummary.md`       | Invariant proofs and non-interference receipts.         |

These are documentation artifacts (consistent with the v2 / v3
/ v3.1 governance-doc set). They are NOT runtime outputs and
are NOT consumed by any agent, skill, or gate predicate.

### Runtime outputs (not pre-created)

The v3 runtime outputs

```
docs/Claude/ExecutionArtifactSystem-v3-ReplayReport.md
docs/Claude/ExecutionArtifactSystem-v3-DriftReport.md
```

remain written-on-first-use per `contracts.md §12.11`. v3.2
does NOT pre-create them and does NOT introduce new runtime
output files. v3.2 cohesion violations are emitted as
additional `DriftReport` blocks under existing Drift Type
values (Context, Binding, Missing Artifact) per §12.25.3.

---

## Files NOT Touched

Per the v3.2 scope constraints:

| Path                                  | Reason                                       |
|---------------------------------------|----------------------------------------------|
| `.claude/orchestration/pipeline.md`   | Pipeline order unchanged.                    |
| `.claude/orchestration/stage-gates.md`| Gate predicates unchanged.                   |
| `.claude/orchestration/context.json`  | Live runtime state; not a spec file.         |
| `.claude/agents/*`                    | Agent behavior unchanged.                    |
| `.claude/runtime/*`                   | Passive layer untouched.                     |
| `.claude/memory/*`                    | Read-only.                                   |
| `.claude/telemetry/*`                 | Read-only.                                   |
| `tools/Dsr.Ieg`                       | IEG referenced; never modified.              |
| `tools/Dsr.Qgs`                       | QGS simulated; never modified.               |
| `src/`                                | Production code untouched.                   |
| `tests/`                              | Test code untouched.                         |
| `CLAUDE.md`                           | Constitution untouched.                      |

---

## Reversibility Manifest

Reverting v3.2 is achieved by removing the appended sections
in both modified files and deleting the four created
documentation files:

```text
# In contracts.md:
remove §12.23, §12.24, §12.25, §12.26, §12.27, §12.28

# In SKILL.md:
remove the entire `## Execution Artifact System v3.2` section

# Delete:
docs/Claude/ExecutionArtifactSystem-v3.2-ExecutionLog.md
docs/Claude/ExecutionArtifactSystem-v3.2-Diffs.md
docs/Claude/ExecutionArtifactSystem-v3.2-GeneratedFiles.md
docs/Claude/ExecutionArtifactSystem-v3.2-SafetySummary.md
```

After reversal, the system reverts to v3.1 behavior (assuming
no `sequence` fields are written to live history entries).

---

## File State Summary

```text
Modified  : .claude/orchestration/contracts.md
Modified  : .claude/skills/orchestration/multi-agent-governed-execution/SKILL.md
Created   : docs/Claude/ExecutionArtifactSystem-v3.2-ExecutionLog.md
Created   : docs/Claude/ExecutionArtifactSystem-v3.2-Diffs.md
Created   : docs/Claude/ExecutionArtifactSystem-v3.2-GeneratedFiles.md
Created   : docs/Claude/ExecutionArtifactSystem-v3.2-SafetySummary.md
Untouched : everything else
```
