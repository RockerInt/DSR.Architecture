# Execution Context — Diffs

This file summarizes the orchestration-layer changes introduced to add
resumable execution with an explicit, file-based Execution Context.
Scope is strictly limited to orchestration artifacts; no source,
tests, tools, runtime, memory, telemetry, constitution, or non-
orchestration skills were modified.

---

## 1. `.claude/orchestration/context.json` — **CREATED**

New file. Initial neutral state representing "no execution bound":

```diff
+{
+  "executionId": null,
+  "feature": { "name": null, "hash": null },
+  "stage": "macro",
+  "macroPlan": { "version": 0, "hash": null, "approved": false },
+  "microPlan": { "generated": false, "hash": null },
+  "history": [],
+  "lastUpdated": null
+}
```

Rationale: the orchestrator initializes or resets this document on
activation. A neutral initial form avoids coupling the file's presence
to a specific prior run.

---

## 2. `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md` — **MODIFIED**

Added one new section, **`## Execution Context Handling`**, placed
immediately before `## Stage gates (why they matter)`. No existing
content was removed or reordered.

Inserted content (summary):

```diff
+## Execution Context Handling
+
+This skill is resumable via a file-based Execution Context at
+`.claude/orchestration/context.json`. The context tracks execution
+state only — it is never used for decision making, scoring, or rule
+evaluation.
+
+### Loading & validation
+  1. Read context.json; treat missing/corrupt as fresh execution.
+  2. Compute sha256(canonical_json(FeatureSpec)).
+  3. Match → resume; mismatch → reset (new executionId, cleared fields).
+
+### Stage-driven dispatch (table)
+  macro              → Stage 1, STOP at Gate 1.
+  macro_refinement   → macro-reviewer until APPROVED MACRO PLAN.
+  approved=false     → never generate MicroPlan or code.
+  approved=true      → micro-planner; Gates 2/3.
+  implementation     → resume implementer + tester.
+  governance         → resume auditor → qgs-evaluator.
+  done               → no-op.
+
+### Persistence points (ordered, 5 stages)
+  - After MacroPlan emission: hash, version+=1, stage=macro_refinement.
+  - On Gate 1 PASS: approved=true, stage=micro.
+  - After MicroPlan + Gates 2/3: generated=true, hash, stage=implementation.
+  - After implementer+tester: stage=governance.
+  - After Gate 5 PASS: stage=done.
+
+### Safety rules
+  - No influence on skill decisions, scoring, or gates.
+  - Not merged with .claude/memory/.
+  - Fallback to fresh execution on any failure.
+  - Deterministic apart from lastUpdated/history ts.
+
+IMPORTANT:
+  Context is NEVER used for: decision making, scoring, rule evaluation.
```

No other section in `SKILL.md` was changed. The meta-prompt assembly
block, the existing hard constraints, the non-interference rules, and
the output-file list remain byte-identical.

---

## 3. `.claude/orchestration/contracts.md` — **MODIFIED**

Added a new section, **`## 10. Execution Context`**, appended after the
pre-existing `## 9. Validation Errors` section. No existing contract
schema was altered.

Inserted content (summary):

```diff
+## 10. Execution Context (.claude/orchestration/context.json)
+
+### 10.1 Schema (strict)
+  executionId, feature{name,hash}, stage (enum),
+  macroPlan{version,hash,approved}, microPlan{generated,hash},
+  history (append-only), lastUpdated.
+
+### 10.2 Macro Plan hash rules
+  - sha256 over canonicalized MacroPlan markdown.
+  - identical hash → no version bump, no history entry.
+  - different hash → version+=1, append history, stage=macro_refinement.
+  - approval is HASH-BOUND; post-approval edits reset approved=false.
+
+### 10.3 MicroPlan hash rules
+  - sha256 of canonical form; set generated=true only after Gates 2/3.
+  - re-generation overwrites; history is appended.
+
+### 10.4 Context consistency rules
+  - Feature binding (one context ↔ one feature hash).
+  - Approval binding (approval is only valid for its macroPlan.hash).
+  - Stage monotonicity (forward-only, with macro_refinement and reset exceptions).
+  - History determinism (identical inputs → identical history modulo ts).
+  - Non-authority (no skill/gate/score reads context.json).
+
+### 10.5 Resume conditions (table)
+  macro / macro_refinement / micro / implementation / governance / done
+  resume points and gate re-evaluation rules.
+
+### 10.6 Non-interference invariant
+  Decision multiset with context present == decision multiset without.
```

No other contract section was touched. Schemas for FeatureSpec,
MacroPlan, MicroPlan, Implementer output, Tester output, Auditor
report, QGS report, and gate conditions are unchanged.

---

## 4. Files intentionally left untouched

Verified not modified in this change:

- `.claude/orchestration/pipeline.md`
- `.claude/orchestration/stage-gates.md`
- `.claude/agents/**`
- `.claude/skills/**` (except the orchestration skill)
- `.claude/runtime/**`, `.claude/memory/**`, `.claude/telemetry/**`
- `CLAUDE.md`
- `src/**`, `tests/**`, `tools/Dsr.Ieg/**`, `tools/Dsr.Qgs/**`

---

## 5. Net delta

- **New files:** 1 JSON (`context.json`) + 4 Markdown reports in
  `docs/Claude/`.
- **Modified files:** 2 Markdown files inside `.claude/orchestration/`
  and the orchestration skill (additive sections only).
- **Public API impact:** none.
- **Decision-pipeline impact:** none.
- **Governance impact:** none.
