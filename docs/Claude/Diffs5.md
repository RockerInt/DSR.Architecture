# Diffs 5 — Candidate Detection Redesign

**Date:** 2026-04-20

This document captures the **conceptual diff** introduced by the
candidate detection redesign. No source file, schema, runtime file,
constitution file, or memory artifact was modified — the redesign
is a specification delivered through new documentation only.

Each section below shows the pre- and post-state of a concern,
expressed as a unified-diff-style block.

---

## File-level summary

| Path | Change kind |
|---|---|
| `docs/Claude/ExecutionLog5.md` | **NEW** — redesign execution log |
| `docs/Claude/Diffs5.md` | **NEW** — this file |
| `docs/Claude/GeneratedFiles5.md` | **NEW** — file inventory |
| `docs/Claude/SafetySummary5.md` | **NEW** — safety analysis |
| *all other files* | **UNCHANGED** — zero bytes modified |

No executable code was altered. No schema was altered. No JSON
artifact under `.claude/memory/` was altered. `patterns.json`,
`authorization-policy.json`, `actor-registry.json`, and
`.write-log.jsonl` are byte-identical to their pre-run state.

---

## Conceptual diff: candidate source

```diff
@@ .claude/memory/ — Candidate Detection Phase @@
- # Source of candidates
- Eligible candidates are drawn from "Known Architectural Debt"
- in CLAUDE.md §J.
- Selection is static: each debt bullet becomes one candidate
- whose pattern key is the rule_id named in the debt text.
- Every candidate is kind=create regardless of current skill output.
+ # Source of candidates
+ Candidates are drawn from live evaluation artifacts, in priority order:
+   P1  Skill findings from the current evaluation's finding set F.
+   P2  Repeated violations across evaluations (same
+       (skill, rule_id, target-scope) across ≥ 2 evaluationIds).
+   P3  High-severity patterns — any REJECT or REQUIRE finding that
+       also satisfies the inclusion gate.
+   P4  Cross-file consistency signals — same rule firing on ≥ 3
+       distinct targets within one evaluation.
+ CLAUDE.md §J is NO LONGER a candidate source. It remains consulted
+ only as a filter denominator (F-1 authority check) and for its
+ governance role.
```

---

## Conceptual diff: inclusion gate

```diff
@@ Candidate inclusion criteria @@
- (implicit) Any entry in CLAUDE.md §J Known Architectural Debt
-            is automatically a candidate.
+ A raw finding becomes a candidate only when ALL FOUR hold:
+   1. Appears in ≥ 2 independent findings (distinct finding.id).
+   2. Comes from ≥ 1 skill (production source — not runtime,
+      not memory, not a static document).
+   3. Carries clear evidence — concrete tuple of:
+      (skill, rule_id, decision, severity, target[], evaluationId[]).
+   4. Is NOT already in memory — pattern key does not match any
+      active (non-inert, non-expired) record.
+ Criteria are conjunctive. Any failure demotes the item to
+ "observed but not a candidate" for a one-evaluation buffer.
```

---

## Conceptual diff: filters

```diff
@@ Post-inclusion filters @@
- (none — constitution list was accepted as-is)
+ F-1  Authority       — source skill must be registered in
+                         CLAUDE.md §J skill inventory.
+ F-2  Decision-safe   — decision ∈ {REJECT, REQUIRE, PROPOSE};
+                         INFORM-only findings never become candidates.
+ F-3  Non-transient   — target must be a named symbol, file, or
+                         module; synthetic / generated-code targets
+                         are rejected.
+ F-4  Scope-bounded   — target path must resolve under the
+                         repository root.
+ F-5  Constitutional- — if rule_id maps to a Cardinal Rule (§C),
+      safe             the permitted mutation status is "observed"
+                         only; "accepted" is downgraded.
+ F-6  Capacity-aware  — advisory; emits saturation_warning when
+                         inclusion would push memory past the soft
+                         record cap (5,000 records, write-safety §5.1).
+ Every filter rejection emits memory.candidate_rejected with a
+ reason code. No silent drops.
```

---

## Conceptual diff: deduplication

```diff
@@ Dedup logic for candidates @@
- Each CLAUDE.md §J bullet maps 1:1 to a candidate.
- No dedup is necessary because no bullet repeats.
+ Two findings collapse into one candidate iff ALL of:
+   - same skill
+   - same canonical rule_id
+   - same pattern key:
+       sha256(skill || U+001F || rule_id || U+001F ||
+              normalized_target_scope) truncated to 16 hex chars,
+       prefixed "pat-"
+   - same decision strength class (REJECT / REQUIRE / PROPOSE)
+ On collapse, evidence is merged:
+   evaluationIds[] = union
+   findingIds[]    = union
+   targets[]       = union (dedup by path+symbol)
+   firstSeen       = min
+   lastSeen        = max
+   confidenceMax   = max
+ Invariants (mirroring signal-processing.md §2.1):
+   - Dedup never crosses skills.
+   - Dedup never crosses rules.
+   - Dedup never crosses decision strengths.
+   - Dedup is round-trippable: every candidate carries an audit
+     block so the raw finding list is reconstructible.
+ Drift between decision strengths for the same pattern key emits
+ memory.candidate_decision_drift and suppresses candidate
+ production until the drift is resolved.
```

---

## Conceptual diff: evidence window

```diff
@@ Evidence window for "≥ 2 independent findings" @@
- (none — each constitution bullet is self-evidencing)
+ Evaluation window = last 30 evaluations OR 30 days (shorter).
+ Source           = .claude/telemetry/evaluation-log.jsonl
+                    (read-only; append-only log, never mutated
+                    by the detector).
+ Missing telemetry degrades the window to
+   "current evaluation only"
+ and the candidate must then satisfy criterion #1 within that
+ single finding set.
+ Window is bounded by a snapshot_hash of the telemetry log at
+ evaluation start, preserving determinism.
```

---

## Conceptual diff: evidence structure

```diff
@@ Candidate record shape @@
- Candidate ≈ { pattern_key, kind=create, rationale (prose) }
- Evidence = prose rationale citing CLAUDE.md §J.
+ Candidate = {
+   candidateId, patternKey, skill, ruleId, decision, severity,
+   evidence: {
+     findingIds[], evaluationIds[], targets[],
+     occurrences (≥2), firstSeen, lastSeen, confidenceMax,
+     evidenceWindowHash
+   },
+   notAlreadyInMemoryProof: { snapshotHash, lookupResult },
+   filterTrace: [ { filter, outcome } ... ],
+   audit: {
+     sourceIds[], targets[], skill, ruleId, decision, severity,
+     confidenceMax, firstSeen
+   }
+ }
+ Properties:
+   - Non-generative: every field derived from existing findings
+     or telemetry; detector INVENTS nothing.
+   - Reversible: audit block supports the round-trip contract
+     in signal-processing.md §2.1.b.
+   - Authority-neutral: candidate carries no accept/reject
+     disposition of its own.
+   - Memory-isolation-aware: snapshotHash binds the candidate
+     to the exact memory state consulted (T5).
```

---

## Conceptual diff: what is NOT changed

```diff
@@ Pipeline stage ordering @@
  candidate → intent → validate → authorize → isolate → write
  (UNCHANGED)

@@ WriteIntent schema @@
  write-intent.schema.json                   UNCHANGED
  write-log-entry.schema.json                UNCHANGED
  authorization-token.schema.json            UNCHANGED
  authorization-policy.schema.json           UNCHANGED
  actor-registry.schema.json                 UNCHANGED
  snapshot-descriptor.schema.json            UNCHANGED

@@ Authorization model @@
  .claude/memory/authorization-policy.json   UNCHANGED
  .claude/memory/actor-registry.json         UNCHANGED
  Gate (G-series) enforcement                UNCHANGED

@@ Invariants @@
  write-safety.md §1..§16  (139 invariants)  UNCHANGED

@@ Runtime passive mode @@
  .claude/runtime/orchestration.md           UNCHANGED
  .claude/runtime/decision-engine.md         UNCHANGED
  .claude/runtime/signal-processing.md       UNCHANGED
  .claude/runtime/scoring-model.md           UNCHANGED
  .claude/runtime/conflict-resolution.md     UNCHANGED
  .claude/runtime/hooks-intent.md            UNCHANGED

@@ Decision pillar @@
  Overall(C) computation                     UNCHANGED
  Skill outputs                              UNCHANGED
  Final report rendering                     UNCHANGED

@@ Persistence @@
  .claude/memory/patterns.json               UNCHANGED ([])
  Writer Phase activation                    STILL BLOCKED
  Shadow-mode I/O suppression                STILL ACTIVE
```

---

## Behavior-change summary

| Observable | Pre-redesign | Post-redesign | Δ |
|---|---|---|---|
| `patterns.json` bytes | `[]\n` | `[]\n` | **none** |
| `patterns.json` SHA-256 | `37517e5f…85b570` | `37517e5f…85b570` | **none** |
| Authorization gate behavior | PASS for create/maintainer | PASS for create/maintainer | **none** |
| `.write-log.jsonl` bytes | 6 lines (v1+v2 shadow) | 6 lines (v1+v2 shadow) | **none** |
| Skill decisions | Unchanged | Unchanged | **none** |
| `Overall(C)` | Unchanged | Unchanged | **none** |
| Presentation order | Unchanged | Unchanged | **none** |
| Runtime `historical_signal` | `1.0` | `1.0` | **none** |
| Candidate *source* (spec) | CLAUDE.md §J | Live skill findings | **CHANGED (spec only)** |
| Candidate *noise floor* (spec) | Constitution-sized | Evidence-gated | **CHANGED (spec only)** |
| Files added | — | 4 docs | **additive** |
| Files modified | — | — | **none** |

The spec change takes effect when a future execution run adopts
`ExecutionLog5.md §3` as its candidate detection procedure. Until
such a run is performed, the shadow state captured in
`ExecutionLog3.md` / `ExecutionLog4.md` remains exact.

---

## Rollback

To fully revert the redesign:

```sh
rm /Users/jjimenez/Documents/Code/DSR.Architecture/docs/Claude/ExecutionLog5.md
rm /Users/jjimenez/Documents/Code/DSR.Architecture/docs/Claude/Diffs5.md
rm /Users/jjimenez/Documents/Code/DSR.Architecture/docs/Claude/GeneratedFiles5.md
rm /Users/jjimenez/Documents/Code/DSR.Architecture/docs/Claude/SafetySummary5.md
```

After deletion, every observable in the table above is identical to
the pre-redesign state — because none of those observables was ever
touched by this redesign.
