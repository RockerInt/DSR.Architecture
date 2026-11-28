# Diffs 6 — Recommendation Layer

**Date:** 2026-04-20
**Summary:** Five new documentation files. **Zero modifications to
any existing file.** No schema changes, no runtime changes, no
memory writes, no source-tree changes.

---

## 1. Modification matrix

| Category | Files touched | Status |
|---|---|---|
| Constitution (`CLAUDE.md`) | 0 | ✅ unchanged |
| Skill definitions (`.claude/skills/**`) | 0 | ✅ unchanged |
| Runtime files (`.claude/runtime/**`) | 0 | ✅ unchanged |
| Memory artifacts (`.claude/memory/**`) | 0 | ✅ unchanged |
| Memory schemas (`.claude/memory/*.schema.json`) | 0 | ✅ unchanged |
| Telemetry files (`.claude/telemetry/**`) | 0 | ✅ unchanged |
| Source tree (`src/**`) | 0 | ✅ unchanged |
| Test tree (`tests/**`) | 0 | ✅ unchanged |
| Documentation (`docs/Claude/**`) | +5 new files | ➕ additive |

---

## 2. New files (per-file diff)

### 2.1 `docs/Claude/GlobalPatternRecommendations.md` (new)

```diff
+++ docs/Claude/GlobalPatternRecommendations.md    @@ new file @@
+ # Recommendation Layer Design
+ 
+ Primary design artifact. Specifies:
+   - recommend(globalPattern) -> RecommendedAction[]   (pure, deterministic)
+   - RecommendedAction shape (actionType, target, description,
+     expectedOutcome, ruleSource, confidence)
+   - Static mapping table keyed on (ruleId, semanticCategory)
+   - Template catalogue with closed placeholder set
+     ({normalizedScope}, {ruleId}, {semanticCategory})
+   - Integration point: last render step, after priority ranking
+   - Safety guarantees: decisions unchanged, scoring unchanged,
+     no writes, removable without impact
+ 
+ Total: ~360 lines of design.
+ Contract class: annotation-pillar only.
+ Persistence: none.
```

### 2.2 `docs/Claude/ExecutionLog6.md` (new)

```diff
+++ docs/Claude/ExecutionLog6.md    @@ new file @@
+ # Execution Log 6 — Recommendation Layer
+ 
+ Chronological record of the design session:
+   - §1 objective
+   - §2 context read (files consulted, read-only)
+   - §3 design decisions and their trade-offs
+   - §4 constraint-by-constraint self-check
+   - §5 validation checklist (from prompt)
+   - §6 artifacts produced
+   - §7 open questions and their resolutions
+   - §8 outcome
+ 
+ No code written. No runtime behavior altered.
```

### 2.3 `docs/Claude/Diffs6.md` (new, this file)

```diff
+++ docs/Claude/Diffs6.md    @@ new file @@
+ # Diffs 6 — Recommendation Layer
+ 
+ Per-file diff summary. Confirms that this change set only adds
+ five documentation files and modifies zero existing files in the
+ entire repository.
```

### 2.4 `docs/Claude/GeneratedFiles6.md` (new)

```diff
+++ docs/Claude/GeneratedFiles6.md    @@ new file @@
+ # Generated Files 6 — Recommendation Layer
+ 
+ Manifest of the five documentation files produced by this change
+ set, with paths, sizes, and purposes.
```

### 2.5 `docs/Claude/SafetySummary6.md` (new)

```diff
+++ docs/Claude/SafetySummary6.md    @@ new file @@
+ # Safety Summary 6 — Recommendation Layer
+ 
+ Invariant-by-invariant preservation argument:
+   - Writer boundary (W-series)              — preserved
+   - Temporal consistency (T-series)         — preserved
+   - Conflict resolution (C-series)          — preserved
+   - Snapshot/isolation (S-series, X-series) — preserved
+   - Schema validation (V-series, I-series)  — preserved
+   - Authorization (A/G/U-series)            — preserved
+   - Three-pillar separation                 — preserved
+   - Decision-engine non-consumption         — preserved
+   - priorityScore / FinalScore disjointness — preserved
+ 
+ Conclusion: the recommendation layer is annotation-only,
+ deterministic, and fully removable without governance impact.
```

---

## 3. Files NOT touched (explicit, for audit)

The following governance-critical files were **read** during design
but **not modified**. Read-only consultation is permitted by the
advisory-layer contract (`CLAUDE.md §Runtime Passive Mode`).

| Path | Read? | Modified? |
|---|:---:|:---:|
| `CLAUDE.md` | ✔ | ✘ |
| `.claude/runtime/signal-processing.md` | ✔ | ✘ |
| `.claude/runtime/decision-engine.md` | ✔ | ✘ |
| `.claude/runtime/orchestration.md` | — | ✘ |
| `.claude/runtime/scoring-model.md` | — | ✘ |
| `.claude/runtime/conflict-resolution.md` | — | ✘ |
| `.claude/runtime/hooks-intent.md` | — | ✘ |
| `.claude/memory/patterns.json` | — | ✘ |
| `.claude/memory/.write-log.jsonl` | — | ✘ |
| `.claude/memory/schema.json` | — | ✘ |
| `.claude/memory/write-intent.schema.json` | — | ✘ |
| `.claude/memory/write-log-entry.schema.json` | — | ✘ |
| `.claude/memory/snapshot-descriptor.schema.json` | — | ✘ |
| `.claude/memory/authorization-policy.schema.json` | — | ✘ |
| `.claude/memory/authorization-token.schema.json` | — | ✘ |
| `.claude/memory/actor-registry.schema.json` | — | ✘ |
| `.claude/memory/authorization-policy.json` | — | ✘ |
| `.claude/memory/actor-registry.json` | — | ✘ |
| `.claude/memory/write-safety.md` | — | ✘ |
| `.claude/memory/lifecycle.md` | — | ✘ |
| `.claude/telemetry/events.md` | — | ✘ |
| `.claude/telemetry/evaluation-log.md` | — | ✘ |
| `.claude/telemetry/metrics.md` | — | ✘ |
| `.claude/skills/**` | — | ✘ |
| `src/**` | — | ✘ |
| `tests/**` | — | ✘ |
| `docs/Claude/GlobalPatternModel.md` | ✔ | ✘ |
| `docs/Claude/GlobalPatternPriority.md` | ✔ | ✘ |
| `docs/Claude/SafetySummary5.md` | ✔ (format reference) | ✘ |

---

## 4. Byte-level guarantees

- `.claude/memory/patterns.json` — still `[]`.
- `.claude/memory/.write-log.jsonl` — still 8 lines.
- Every `*.schema.json` under `.claude/memory/` — unchanged bytes.
- Every file under `.claude/runtime/`, `.claude/skills/`,
  `.claude/telemetry/` — unchanged bytes.
- Constitution and source tree — unchanged bytes.

The recommendation layer is purely a **documentation addition**.
