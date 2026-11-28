# Execution Artifact System v3.3.1 — Diffs

Compact diff record for the v3.3.1 hardening. Two
specification files were extended; no decision-layer file
was modified.

---

## File 1 — `.claude/orchestration/contracts.md`

**Change type.** Append-only at end of file.

**Sections added.** §12.35 — §12.40.

### §12.35 Canonical Validation Requirement (CRITICAL)

```
+ ## 12.35 Canonical Validation Requirement (v3.3.1, CRITICAL)
+
+   12.35.1 Problem (closed) — declared but not executed
+   12.35.2 Requirement
+     Step 5.2 MUST execute test vector covering:
+       - numeric equivalence (1 vs 1.0 vs 1e0)
+       - key ordering variance ({a,b} vs {b,a})
+       - Unicode normalization (NFD vs NFC)
+   12.35.3 Failure conditions:
+     not executed → Context (CRITICAL)
+     mismatch     → Hash (CRITICAL)
+   12.35.4 Forbidden — advisory treatment, subsetting, caching
```

### §12.36 Writer Fingerprint Invariant (CRITICAL)

```
+ ## 12.36 Writer Fingerprint Invariant (v3.3.1, CRITICAL)
+
+   12.36.1 Problem (closed) — silent interleaving undetectable
+   12.36.2 Definition:
+     writerFingerprint = sha256(canonical({
+       runtimeId: "...",
+       sessionId: "..."
+     }))
+   12.36.3 Persistence:
+     features[FeatureId].writerFingerprint = "string"
+     set on first persistence; constant across sequence
+   12.36.4 Validation (mapped to existing Drift Types):
+     mismatch              → Replay Divergence (CRITICAL)
+     missing on v3.3.1 entry → Context (CRITICAL)
+   12.36.5 Recovery — always explicit user input
+   12.36.6 Forbidden — locks, shared seed, low entropy, silent overwrite
+   EXTENDS §12.30 (5th detection signal)
```

### §12.37 FeatureSpec Binding Invariant (CRITICAL)

```
+ ## 12.37 FeatureSpec Binding Invariant (v3.3.1, CRITICAL)
+
+   12.37.1 Problem (closed) — uniformity ≠ origin correctness
+   12.37.2 Invariant:
+     stored featureSpecHash == hash of FeatureSpec
+                               that authored MacroPlan iter 1
+     FROZEN after iter 1 emission
+   12.37.3 Validation (extends step 4) — three-way cross-check:
+     iter1.featureSpecHash != stored → FeatureSpec Drift (CRITICAL)
+     current != stored               → §12.4 HARD RESET
+     silent recompute-and-rewrite    → Context (CRITICAL)
+   12.37.4 Cryptographic binding (§12.17 covers field)
+   12.37.5 Forbidden patterns
+   SUPERSEDES §12.31 R7 on origin-binding aspect
```

### §12.38 Iteration Continuity Invariant (CRITICAL)

```
+ ## 12.38 Iteration Continuity Invariant (v3.3.1, CRITICAL)
+
+   12.38.1 Problem (closed) — R2 inside cohesion can be skipped
+   12.38.2 Invariant — independent gate:
+     S_family == {1, 2, ..., max(S_family)}
+   12.38.3 Validation procedure (step 10.1):
+     missing iteration in family → Context (CRITICAL)
+     duplicate iteration         → Context (CRITICAL)
+     filename ↔ front-matter mismatch → Context (CRITICAL)
+   12.38.4 Step sequence (separate; §12.19.4 unchanged)
+   12.38.5 Forbidden — auto-renumber, auto-delete duplicates
+   EXTENDS §12.25 R2 (independent backstop gate)
```

### §12.39 v3.3.1 Validation Flow

```
+ ## 12.39 v3.3.1 Validation Flow (extends §12.33)
+
+   Strengthened steps and new steps:
+     4    : context AND iter 1 cross-check (STRENGTHENED)
+     5.2  : canonical-equivalence test vector execution (NEW)
+     6.2  : writerFingerprint validation (NEW)
+     10.1 : iteration continuity per family (NEW)
+   12.39.1 Order rationale
```

### §12.40 v3.3.1 Output Files & Non-interference

```
+ ## 12.40 v3.3.1 Output Files & Non-interference Invariant
+
+   12.40.1 Output files (4 governance docs)
+   12.40.2 Non-interference invariant
+     decisions(§12.35–12.39 present) ≡ decisions(absent)
+   No new Drift Type enum value introduced.
+   Authority order unchanged.
```

---

## File 2 — `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`

**Change type.** Append-only after the v3.3 Non-interference
Invariant block.

**Section added.** `## Execution Artifact System v3.3.1`.

### Section structure

```
+ ## Execution Artifact System v3.3.1 (enforcement: canonical
+   execution + writer fingerprint + spec binding + iteration
+   continuity)
+
+   Canonical Validation Execution (CRITICAL)
+     test vector mandatory; not optional, not advisory
+     covers numeric / key-order / Unicode-NFC
+
+   Writer Fingerprint Invariant (CRITICAL)
+     sha256(canonical({runtimeId, sessionId}))
+     stored per feature; constant across sequence
+     5th detection signal for §v3.3 single-writer
+     no locks
+
+   FeatureSpec Binding (CRITICAL)
+     featureSpecHash frozen at iter 1
+     three-way cross-check: context ↔ iter 1 ↔ recomputed
+     §v3.1 §12.17 covers the field cryptographically
+
+   Iteration Continuity Invariant (CRITICAL)
+     independent step 10.1 gate
+     S_family contiguous from 1 to N
+     filename + front-matter cross-check
+
+   v3.3.1 Validation Flow (extends v3.3)
+     step 4 strengthened, 5.2 NEW, 6.2 NEW, 10.1 NEW
+
+   v3.3.1 Replay Validation Additions
+
+   v3.3.1 Invariants (5)
+     canonical execution / fingerprint stability /
+     spec origin binding / iteration continuity gate /
+     no decision-layer contamination
+
+   v3.3.1 Anti-Patterns (FORBIDDEN)
+
+   v3.3.1 Determinism Proof (sketch)
+
+   v3.3.1 Non-interference Invariant
```

---

## Summary of Supersession / Extension Edges

§v3.3.1 supersedes / extends prior text in three places only:

| Prior rule                                       | v3.3.1 effect                                         |
|--------------------------------------------------|-------------------------------------------------------|
| §12.30 single-writer (4 detection signals)       | §12.36 ADDS 5th signal: writerFingerprint mismatch    |
| §12.31 R7 FeatureSpec consistency                | §12.37 ADDS origin-binding cross-check                |
| §12.25 R2 cohesion iteration contiguity          | §12.38 ADDS independent step 10.1 backstop            |
| §12.33 step 5.1 (declared)                       | §12.39 ADDS step 5.2 (executed)                       |

Every other v3.3 rule is preserved verbatim.

---

## Drift Type Enum (UNCHANGED)

```text
Hash | Binding | Missing Artifact | Context | Replay Divergence
                            | FeatureSpec Drift (§v3 §12.4)
```

v3.3.1 violations all map onto existing values:

| v3.3.1 violation                                      | Drift Type        |
|-------------------------------------------------------|-------------------|
| Step 5.2 not executed                                 | Context           |
| Canonical test vector mismatch                        | Hash              |
| writerFingerprint mismatch                            | Replay Divergence |
| writerFingerprint missing on v3.3.1 entry             | Context           |
| Iter 1 front-matter `featureSpecHash` ≠ context       | FeatureSpec Drift |
| Recomputed current spec hash ≠ stored                 | FeatureSpec Drift |
| Silent recompute-and-rewrite of `featureSpecHash`     | Context           |
| Iteration gap in plan family                          | Context           |
| Duplicate iteration filename                          | Context           |
| Filename ↔ front-matter iteration mismatch            | Context           |

---

## Files NOT Touched

- `.claude/orchestration/pipeline.md`
- `.claude/orchestration/stage-gates.md`
- `.claude/agents/*`
- `.claude/runtime/*`
- `.claude/memory/*`
- `.claude/telemetry/*`
- `tools/Dsr.Ieg`, `tools/Dsr.Qgs`
- `src/`, `tests/`
- `CLAUDE.md`
