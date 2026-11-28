# Execution Artifact System v3.3 — Diffs

Compact diff record for the v3.3 hardening. Two specification
files were extended; no decision-layer file was modified.

---

## File 1 — `.claude/orchestration/contracts.md`

**Change type.** Append-only at end of file.

**Sections added.** §12.29 — §12.34.

### §12.29 Canonical Equivalence Invariant (CRITICAL)

```
+ ## 12.29 Canonical Equivalence Invariant (v3.3, CRITICAL)
+
+   12.29.1 Problem (closed) — byte-determinism vs equivalence gap
+   12.29.2 Invariant
+     J1 ≡ J2 (RFC 8259) ⇒ canonical(J1) == canonical(J2)
+   12.29.3 Implications (mandatory)
+     Numeric: 1 ≡ 1.0 ≡ 1.000 ≡ 1e0 → identical canonical form
+     Object key ordering: insertion-order variance eliminated
+     String normalization: NFD/NFC/mixed → NFC
+   12.29.4 Validation (test vector failure → HashDrift CRITICAL)
+   12.29.5 Forbidden patterns
```

### §12.30 Single-Writer Invariant (CRITICAL)

```
+ ## 12.30 Single-Writer Invariant (v3.3, CRITICAL)
+
+   12.30.1 Problem (closed) — concurrent writer ambiguity
+   12.30.2 Invariant — at most one active writer per FeatureId
+     LOGICAL invariant; no locks, no mutexes, no leases
+   12.30.3 Detection (mapped to existing Drift Types):
+     Duplicate sequence              → Replay Divergence
+     Out-of-order sequence append    → Replay Divergence
+     Conflicting step quad parentHash → Binding
+     Duplicate step file for same X  → Replay Divergence
+   12.30.4 Recovery (always explicit user input)
+   12.30.5 Forbidden patterns
```

### §12.31 R7 — FeatureSpec Consistency (CRITICAL)

```
+ ## 12.31 R7 — FeatureSpec Consistency (v3.3, CRITICAL)
+
+   12.31.1 Problem (closed) — structural cohesion ≠ semantic origin
+   12.31.2 Rule (extends §12.25)
+     R7 = all artifacts share single featureSpecHash
+          matching context featureSpecHash
+     R7.1 — mandatory featureSpecHash front-matter field
+   v3.3 front-matter shape:
+     { featureId, iteration, hashAlgorithm, featureSpecHash,
+       hash, parentHash }
+   12.31.3 Validation (mapped to existing Drift Types):
+     Missing featureSpecHash → Context (CRITICAL)
+     Mixed values in tree    → Context (CRITICAL)
+     Tree ≠ context value    → Context (CRITICAL)
+   12.31.4 Forward-only migration (pre-v3.3 → flagged)
+   12.31.5 Forbidden patterns
+   SUPERSEDES §12.25 R-set count (R1–R6 → R1–R7)
```

### §12.32 Deterministic Traversal Invariant (CRITICAL)

```
+ ## 12.32 Deterministic Traversal Invariant (v3.3, CRITICAL)
+
+   12.32.1 Problem (closed) — filesystem-order dependency
+   12.32.2 Invariant — explicit numeric ordering:
+     MacroPlans / MicroPlans / ExecutionPlans : iteration ASC numeric
+     ImplementationLogs                       : step index ASC numeric
+   12.32.3 Source of truth (filename + front-matter cross-check)
+   12.32.4 Forbidden — glob, readdir, ls, lex order, mtime/ctime/atime
+   12.32.5 Validation procedure
```

### §12.33 v3.3 Validation Flow

```
+ ## 12.33 v3.3 Validation Flow (extends §12.26)
+
+   12-step ordered flow, with insertions:
+     5.1 Canonical equivalence (v3.3) [NEW]
+     6.1 Single-writer invariant (v3.3) [NEW]
+     10. Cohesion R1–R7 (v3.2 + v3.3) [MODIFIED]
+     11. Replay traversal numeric (v3.3) [MODIFIED]
+   12.33.1 Order rationale
```

### §12.34 v3.3 Output Files & Non-interference

```
+ ## 12.34 v3.3 Output Files & Non-interference Invariant
+
+   12.34.1 Output files (4 governance docs)
+   12.34.2 Non-interference invariant
+     decisions(§12.29–12.33 present) ≡ decisions(absent)
+   No new Drift Type enum value introduced.
+   Authority order unchanged.
```

---

## File 2 — `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`

**Change type.** Append-only after `### v3.2 Non-interference
Invariant`.

**Section added.** `## Execution Artifact System v3.3`.

### Section structure

```
+ ## Execution Artifact System v3.3 (canonical equivalence
+   + single-writer + R7 + deterministic traversal)
+
+   Canonical Equivalence Invariant (CRITICAL)
+     RFC 8259 semantic equivalence → canonical byte equality
+     Implications: numeric / key order / string NFC
+     Failure → Hash Drift (CRITICAL)
+
+   Single-Writer Invariant (CRITICAL)
+     At most one writer per FeatureId
+     Logical invariant; no locks
+     Detection signals → existing Drift Types
+     Recovery always explicit user input
+
+   R7 — FeatureSpec Consistency (CRITICAL)
+     Cohesion R1–R7 (extends v3.2 R1–R6)
+     v3.3 front-matter adds featureSpecHash
+     Missing/mixed/mismatch → Context (CRITICAL)
+     Forward-only migration
+
+   Deterministic Traversal Invariant (CRITICAL)
+     Replay traversal: numeric iteration / step ASC
+     Filesystem order FORBIDDEN
+     Source of truth: filename + front-matter cross-check
+
+   v3.3 Validation Flow (extends v3.2)
+     12-step flow; 5.1 canonical-eq, 6.1 single-writer,
+     10 R1–R7, 11 numeric traversal
+
+   v3.3 Replay Validation Additions
+     equivalence test vector / single-writer detection /
+     R7 / numeric traversal
+
+   v3.3 Invariants (5)
+     canonical equivalence / single-writer / R7 /
+     deterministic traversal / no decision-layer contamination
+
+   v3.3 Anti-Patterns (FORBIDDEN)
+     no locks / no hash-algorithm change /
+     no canonicalization redefinition /
+     no new Drift Type values / no timestamp ordering /
+     no auto-repair
+
+   v3.3 Determinism Proof (sketch)
+
+   v3.3 Non-interference Invariant
```

---

## Summary of Supersession Edges

§v3.3 supersedes prior text in two places only:

| Prior rule                                       | v3.3 replacement                                       |
|--------------------------------------------------|--------------------------------------------------------|
| §12.25 R-set: R1–R6                              | §12.31 R-set: R1–R7 (adds R7 — FeatureSpec consistency)|
| v3.2 front-matter shape (no `featureSpecHash`)   | v3.3 front-matter shape (adds `featureSpecHash`)       |

Every other v3.2 rule is preserved verbatim. §v3.3
canonical equivalence (§12.29) is an **invariant over**
§v3.2 §12.23, NOT a redefinition.

---

## Drift Type Enum (UNCHANGED)

```text
Hash | Binding | Missing Artifact | Context | Replay Divergence
                            | FeatureSpec Drift (§v3 §12.4)
```

v3.3 violations all map onto existing values:

| v3.3 violation                              | Drift Type        |
|---------------------------------------------|-------------------|
| Canonical-equivalence test vector failure   | Hash              |
| Duplicate sequence (single-writer signal)   | Replay Divergence |
| Out-of-order sequence append                | Replay Divergence |
| Conflicting step quad parentHash            | Binding           |
| Duplicate step file for same X              | Replay Divergence |
| R7: missing featureSpecHash field           | Context           |
| R7: mixed featureSpecHash in tree           | Context           |
| R7: tree value ≠ context value              | Context           |
| Filename ↔ front-matter iteration mismatch  | Context           |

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
