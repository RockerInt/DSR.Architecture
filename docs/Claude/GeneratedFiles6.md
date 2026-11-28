# Generated Files 6 — Recommendation Layer

**Date:** 2026-04-20
**Change class:** Additive documentation only. Zero modifications
to any existing file.

---

## 1. Manifest

All paths are relative to the repository root.

| # | Path | Purpose | Authority class |
|---|---|---|---|
| 1 | `docs/Claude/GlobalPatternRecommendations.md` | Primary design document: Recommendation Layer specification (model, mapping table, templates, integration, safety guarantees). Matches the `OUTPUT FORMAT` template from the prompt. | Annotation layer (non-authoritative). |
| 2 | `docs/Claude/ExecutionLog6.md` | Chronological log of the design session: context read, decisions and their trade-offs, constraint self-check, validation checklist. | Documentation. |
| 3 | `docs/Claude/Diffs6.md` | Per-file diff summary. Enumerates the five new files and verifies that no existing file was modified. | Documentation. |
| 4 | `docs/Claude/GeneratedFiles6.md` | This manifest. | Documentation. |
| 5 | `docs/Claude/SafetySummary6.md` | Invariant-by-invariant preservation argument. Proves that the Recommendation Layer leaves all 139 `write-safety.md` invariants and all constitutional rules intact. | Documentation. |

---

## 2. Cross-reference

| File | Primary readers | References |
|---|---|---|
| `GlobalPatternRecommendations.md` | Skill maintainer adding a new rule template; renderer implementer; auditor. | `GlobalPatternModel.md`, `GlobalPatternPriority.md`, `CLAUDE.md §Three-Pillar Separation`, `write-safety.md`, `scoring-model.md §1`, `decision-engine.md §6.1`. |
| `ExecutionLog6.md` | Future reviewer of the design session; anyone asking *why was the layer designed this way?*. | `GlobalPatternRecommendations.md`, `SafetySummary5.md` (format). |
| `Diffs6.md` | Release auditor verifying *what changed?*. | `GlobalPatternRecommendations.md`, `ExecutionLog6.md`. |
| `GeneratedFiles6.md` | Release auditor verifying *what was produced?*. | All four sibling files. |
| `SafetySummary6.md` | Governance reviewer proving *is the system still safe?*. | `write-safety.md`, `GlobalPatternModel.md §9`, `GlobalPatternPriority.md §9`. |

---

## 3. Invariants honored by this change set

- No schema under `.claude/memory/` is created or modified.
- No file under `.claude/runtime/`, `.claude/skills/`, or
  `.claude/telemetry/` is created or modified.
- No file under `src/` or `tests/` is created or modified.
- `CLAUDE.md` is not modified.
- `patterns.json` remains `[]`.
- `.write-log.jsonl` remains at 8 lines.
- All 139 `write-safety.md` invariants remain satisfied by
  construction.
- Runtime passive-mode contract (`CLAUDE.md §Runtime Passive Mode`)
  is preserved.
- Three-pillar separation (`CLAUDE.md §Three-Pillar Separation`) is
  preserved — the new material lives entirely in the annotation
  pillar, disjoint from both the decision pillar and the score
  pillar.

---

## 4. Reversibility

Removing this change set requires only:

```
rm docs/Claude/GlobalPatternRecommendations.md
rm docs/Claude/ExecutionLog6.md
rm docs/Claude/Diffs6.md
rm docs/Claude/GeneratedFiles6.md
rm docs/Claude/SafetySummary6.md
```

After which the repository — including every runtime, memory,
telemetry, schema, skill, source, and test file — is byte-identical
to its pre-change state.
