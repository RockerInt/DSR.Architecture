# Execution Artifact System v3.2 — Diffs

Compact diff record for the v3.2 hardening. Two specification
files were extended; no decision-layer file was modified.

---

## File 1 — `.claude/orchestration/contracts.md`

**Change type.** Append-only at end of file.

**Sections added.** §12.23 — §12.28.

### §12.23 Canonical Function — Strict Definition (CRITICAL)

```
+ ## 12.23 Canonical Function — Strict Definition (v3.2, CRITICAL)
+
+   12.23.1 Problem (closed)
+   12.23.2 Strict Canonical Function
+     Encoding (UTF-8, no BOM, LF, single trailing LF)
+     Object keys (UTF-8 byte order, no duplicates)
+       SUPERSEDES §12.2 UTF-16 ordering reference
+     Whitespace (hash-input form vs human-readable form)
+     Numbers (shortest IEEE-754, -0 → 0, no NaN/Inf/locale)
+     Strings (RFC 8259, NFC normalization, no \uXXXX for printable)
+     Booleans / null / arrays
+     Determinism guarantee (byte-identical UTF-8 across all impls)
+   12.23.3 Scope (featureSpecHash, artifactHash, context, body)
+   12.23.4 Forbidden patterns
```

### §12.24 Logical Clock for History Ordering (CRITICAL)

```
+ ## 12.24 Logical Clock for History Ordering (v3.2, CRITICAL)
+
+   12.24.1 Problem (closed) — clock drift, equal ts, FSM corruption
+   12.24.2 Sequence field
+     ≥ 1, strict +1 increment, primary ordering authority
+     ts becomes informational only
+   12.24.3 Validation
+     SUPERSEDES §12.19.2 (ts strictly increasing)
+     New: ∀ i : history[i].sequence == history[i-1].sequence + 1
+   12.24.4 Replay validation (gap → REPLAY DIVERGENCE CRITICAL)
+   12.24.5 Effect on decisions (none — persistence layer only)
+   12.24.6 Forbidden patterns
```

### §12.25 Artifact Cohesion Validation (CRITICAL)

```
+ ## 12.25 Artifact Cohesion Validation (v3.2, CRITICAL)
+
+   12.25.1 Problem (closed) — no graph-level structural validation
+   12.25.2 Cohesion rules R1–R6
+     R1 Uniform FeatureId
+     R2 Contiguous iterations (1..max, no gaps)
+     R3 No orphan artifacts (Micro/Execution/step bound to disk)
+     R4 Step-log binding exactness
+     R5 Directory purity (no mixed featureId in tree)
+     R6 Step quad cohesion (shared parentHash + featureId)
+   12.25.3 Severity mapping (all CRITICAL → HARD FAIL)
+   12.25.4 Replay cohesion check (added as step 5 of replay)
+   12.25.5 Recovery (always explicit user input)
+   12.25.6 Forbidden patterns
```

### §12.26 v3.2 Validation Flow

```
+ ## 12.26 v3.2 Validation Flow (extends §12.19.5)
+
+   12-step ordered flow:
+     1.  Load context.json (READ).
+     2.  v2 invariants.
+     3.  hashAlgorithm consistency (v3.1).
+     4.  FeatureSpecHash compare.
+     5.  drift checks.
+     6.  sequence continuity (v3.2)        [REPLACES ts]
+     7.  stage FSM (by sequence).
+     8.  step sequence completeness.
+     9.  full-artifact hash (v3.1).
+     10. artifact cohesion R1–R6 (v3.2)    [NEW]
+     11. (optional) replay.
+     12. dispatch per §11.
+   12.26.1 Validation order rationale
+   12.26.2 Replay vs activation
```

### §12.27 v3.2 Output Files

```
+ ## 12.27 v3.2 Output Files
+
+   docs/Claude/
+     ExecutionArtifactSystem-v3.2-ExecutionLog.md
+     ExecutionArtifactSystem-v3.2-Diffs.md
+     ExecutionArtifactSystem-v3.2-GeneratedFiles.md
+     ExecutionArtifactSystem-v3.2-SafetySummary.md
+
+   No new Drift Type enum value introduced.
+   Cohesion violations map onto existing
+     Context | Hash | Missing Artifact | Binding | Replay Divergence.
```

### §12.28 v3.2 Non-interference Invariant

```
+ ## 12.28 v3.2 Non-interference Invariant
+
+   For any change C and instruction sequence S:
+     decisions(with §12.23–§12.27) == decisions(without)
+   v3.2 is canonicalization-and-cohesion strengthening only.
+   Authority order unchanged.
```

---

## File 2 — `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`

**Change type.** Append-only after `### v3.1 Non-interference Invariant`.

**Section added.** `## Execution Artifact System v3.2`.

### Section structure

```
+ ## Execution Artifact System v3.2 (deterministic canonicalization
+   + logical clock + artifact cohesion)
+
+   Canonical Function — Strict Definition (CRITICAL)
+     Encoding / Object keys (UTF-8 byte order)
+     Whitespace (hash-input vs human-readable forms)
+     Numbers / Strings (NFC)
+     Determinism guarantee
+     Scope, Forbidden patterns
+
+   Logical Clock for History Ordering (CRITICAL)
+     sequence field — primary ordering authority
+     ts informational only
+     Validation: strict +1 increment
+     Replay validation
+
+   Artifact Cohesion Validation (CRITICAL)
+     R1 Uniform FeatureId
+     R2 Contiguous iterations
+     R3 No orphan artifacts
+     R4 Step-log binding exactness
+     R5 Directory purity
+     R6 Step quad cohesion
+     Severity (all CRITICAL)
+     Recovery (always explicit user input)
+
+   v3.2 Validation Flow (extends v3.1)
+     12-step ordered flow with sequence at step 6 and cohesion at step 10
+
+   v3.2 Replay Validation Additions
+     sequence continuity, FSM by sequence, cohesion R1–R6
+
+   v3.2 Invariants (5)
+     canonical determinism / logical-clock authority / sequence continuity /
+     graph cohesion / no decision-layer contamination
+
+   v3.2 Anti-Patterns (FORBIDDEN)
+
+   v3.2 Determinism Proof (sketch)
+
+   v3.2 Non-interference Invariant
```

---

## Summary of Supersession Edges

§v3.2 supersedes prior text in two places only; in both cases
the prior text remains in the document for continuity but is
no longer the authoritative predicate:

| Prior rule                                      | v3.2 replacement                                  |
|-------------------------------------------------|---------------------------------------------------|
| §12.2 / §v3 — UTF-16 code-unit key ordering     | §12.23.2 — UTF-8 byte-order key ordering          |
| §12.19.2 — history monotonicity by `ts`         | §12.24.3 — history monotonicity by `sequence`     |

Every other v3.1 rule is preserved verbatim.

---

## Files NOT Touched

- `.claude/orchestration/pipeline.md` — unchanged.
- `.claude/orchestration/stage-gates.md` — unchanged.
- `.claude/agents/*` — unchanged.
- `.claude/runtime/*` — unchanged.
- `.claude/memory/*` — unchanged.
- `.claude/telemetry/*` — unchanged.
- `tools/Dsr.Ieg`, `tools/Dsr.Qgs` — unchanged.
- `src/`, `tests/` — unchanged.
- `CLAUDE.md` — unchanged.
