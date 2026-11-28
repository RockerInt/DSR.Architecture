# Execution Artifact System v3.2 — Safety Summary

Invariant proofs and non-interference receipts for the v3.2
hardening. This document is a safety-evidence artifact: every
claim below is constructed so that a future reviewer can verify
it against `contracts.md §12` and the v3.2 SKILL section
without running the system.

**Authority order (preserved):**
**Constitution > Skills > Runtime > IEG > QGS > Execution
Context > Artifacts > Replay / Drift Reports**.

---

## 1. Invariant Inventory

### 1.1 v3.1 invariants (preserved)

The seven v3.1 invariants from
`ExecutionArtifactSystem-v3.1-SafetySummary.md §1.2` are
unchanged:

1. Front-matter integrity — preserved (full-artifact hash
   §12.17 still authoritative).
2. Algorithm explicitness — preserved (`hashAlgorithm`
   field still mandatory).
3. Crash-safe persistence — preserved (5-step write +
   parent-fsync still mandatory).
4. Temporal correctness — strengthened (FSM now reads stages
   by `sequence`, which is itself strictly monotonic).
5. No collision in practice — preserved (FeatureId 64-bit
   namespace unchanged).
6. Forward-only migration — preserved (no retroactive
   re-validation; v3.2 is forward-only against v3.1).
7. No decision-layer contamination — preserved (proof in §3
   below).

### 1.2 v3.2 invariants (new)

The five v3.2 invariants from the SKILL section:

1. **Canonical determinism** — `canonical(J)` produces a
   single byte-identical UTF-8 sequence across all
   conforming implementations. No runtime-default JSON
   serializer is acceptable.
2. **Logical-clock authority** — `sequence` is the sole
   ordering authority for history; `ts` is informational.
3. **Sequence continuity** — every per-feature `history`
   array is a strict +1 increment sequence from 1 to N.
4. **Graph cohesion** — every `ExecutionLogs/{FeatureId}/`
   tree satisfies R1–R6 simultaneously.
5. **No decision-layer contamination** — none of canonical,
   sequence, or cohesion ever appears in a skill verdict,
   gate predicate, score, or tier label.

---

## 2. Proofs (sketches)

### 2.1 Canonical Determinism (Invariant 1)

**Claim.** For any input value `J`, every conforming
implementation of the §12.23.2 specification produces the
same UTF-8 byte sequence as output.

**Proof sketch.**

- Encoding is fixed (UTF-8, no BOM, LF, single trailing LF).
- Object key order is fixed (UTF-8 byte order). UTF-8 byte
  order is a total order on byte strings; for any two
  distinct keys it produces the same comparison on every
  implementation.
- Whitespace policy is fixed (no insignificant whitespace
  in hash-input form).
- Number serialization is fixed by the shortest IEEE-754
  round-trip rule plus explicit prohibitions on `-0`,
  `NaN`, `±Infinity`, and locale separators.
- String escape policy is fixed by the shortest standard
  escape rule plus NFC normalization.
- Boolean / null / array rules are fixed.

Each rule eliminates a known source of cross-implementation
drift. Conjunction of all rules yields a single canonical
output.

### 2.2 Logical-Clock Authority (Invariant 2)

**Claim.** Under v3.2, every ordering decision in the
persistence and validation pillars reads `sequence`, never
`ts`.

**Proof sketch.**

- §12.24.2 states `sequence` is the primary ordering
  mechanism; `ts` is informational only.
- §12.24.3 replaces §12.19.2's `ts strictly increasing`
  predicate with `sequence` strict +1 increment.
- §12.24.4 specifies replay reads `stage` values in the
  order given by `sequence`, NOT by `ts`.
- §12.26 ordered validation flow places `sequence`
  validation at step 6 BEFORE FSM validation (step 7),
  ensuring FSM never operates on a `ts`-ordered trace.

No code path in v3.2 reads `ts` for ordering. `ts` is
preserved in history entries for human display only.

### 2.3 Sequence Continuity (Invariant 3)

**Claim.** Every per-feature `history` array under v3.2
is a strict +1 increment from 1 to N.

**Proof sketch.**

- §12.24.2 fixes `sequence ≥ 1`, first entry at 1, strict
  +1 per append.
- §12.24.3 enforces `history[i].sequence == history[i-1].sequence + 1`.
- §12.24.4 maps every gap or duplicate to **Replay
  Divergence (CRITICAL)** → HARD FAIL.
- §12.24.6 forbids resetting `sequence` mid-feature; the
  only path that resets is §12.4 HARD RESET, which produces
  a fresh `features[FeatureId]` entry whose history starts
  at `sequence = 1`.

No append path bypasses the counter (idempotent skips,
demotes, drift resets all produce a history entry with the
next `sequence`). Therefore the array is always continuous.

### 2.4 Graph Cohesion (Invariant 4)

**Claim.** Every `ExecutionLogs/{FeatureId}/` tree that
passes validation satisfies R1–R6 simultaneously.

**Proof sketch.**

- §12.25.2 states all six rules (R1–R6) MUST hold
  simultaneously.
- §12.25.3 maps every cohesion violation to CRITICAL → HARD
  FAIL.
- §12.26 step 10 runs cohesion validation on every
  activation; failure short-circuits the flow with a
  `DriftReport`.
- §12.25.5 forbids auto-repair; recovery is always explicit
  user input (new iteration up the chain or fresh
  FeatureSpec activation).

A tree that fails any rule cannot pass step 10; only trees
satisfying R1 ∧ R2 ∧ R3 ∧ R4 ∧ R5 ∧ R6 reach step 11+.

### 2.5 No Decision-Layer Contamination (Invariant 5)

**Claim.** For any change `C` and any user-instruction
sequence `S`, the multiset of skill decisions, gate
verdicts, IEG tier labels, and QGS scores produced with
§12.23–§12.27 present equals the multiset produced with
§12.23–§12.27 absent (assuming §§12.1–12.22 are otherwise
present).

**Proof sketch.**

- Skill decisions are produced exclusively from agent
  outputs per `CLAUDE.md §J Step 5` and the v2 Determinism
  Guarantee. No skill reads `context.json`, `sequence`,
  canonical bytes, or cohesion verdicts.
- Gate predicates are defined in `stage-gates.md`. No gate
  predicate reads any v3.2 field.
- IEG tier labels and QGS scores are produced by their
  respective tools (`tools/Dsr.Ieg`, `tools/Dsr.Qgs`),
  neither of which is touched by v3.2.
- v3.2 layer changes only:
  - which inputs are accepted as canonical (canonical
    function — input-validation gate, not decision input),
  - which traces validate (sequence — persistence-layer
    ordering, not decision input),
  - which trees are well-formed (cohesion —
    persistence-layer structural check, not decision input).

Conclusion: v3.2 layer is read-only with respect to the
decision pillar.

---

## 3. Safety Guarantees

### 3.1 No governance regression

- Stage gates: unchanged (Gate 1 still fires on literal
  `APPROVED MACRO PLAN`).
- Skill veto hierarchy: unchanged (`CLAUDE.md §J`).
- Conflict resolution protocol: unchanged.
- Authority order: unchanged.
- Agents: untouched.

### 3.2 Fully reversible

Removing §12.23–§12.28 from `contracts.md`, the v3.2 section
from `SKILL.md`, the four governance documentation files
under `docs/Claude/`, and the `sequence` field from any live
history entries returns the system to v3.1 behavior.

### 3.3 No silent state corruption

Every v3.2 violation produces:

- a CRITICAL DriftReport entry (existing schema, existing
  Drift Type values),
- an explicit HARD FAIL,
- a halt of the current turn for the affected feature.

No v3.2 path:

- auto-repairs canonical input,
- auto-renumbers `sequence` to close gaps,
- auto-rebinds orphan artifacts,
- auto-fills iteration gaps,
- silently moves an artifact across feature trees,
- weakens HARD FAIL semantics to WARN.

### 3.4 Cross-machine deterministic hashing guaranteed

The §12.23.2 canonical function is pinned to a byte-level
specification. Any conforming implementation produces the
same UTF-8 byte sequence for the same input. Therefore
`sha256(canonical(input))` is identical across OS, runtime,
and language.

### 3.5 Replay cannot fail due to timestamp issues

Replay reads `sequence` for ordering, never `ts`. Equal
timestamps, clock drift, and sub-second precision variance
no longer affect replay validation.

### 3.6 Artifact graph is provably consistent

Cohesion validation (R1–R6) runs on every activation as
step 10 of the v3.2 validation flow. A tree that fails any
rule cannot reach dispatch (step 12). Trees that reach
dispatch are graph-cohesive by construction.

---

## 4. Forbidden Patterns Audit

The v3.2 pass introduces no instance of:

- redefining v3 / v3.1 hash logic — confirmed (§12.23 only
  tightens canonicalization scope; the hash function and
  input-scope of §12.17 are unchanged),
- modifying v3.1 rules other than the two explicitly
  superseded predicates — confirmed,
- introducing timestamps as authority anywhere — confirmed
  (§12.24.5 forbids `ts` reads in any decision path),
- auto-fix paths for cohesion or sequence violations —
  confirmed (§12.25.5, §12.25.6, §12.24.6),
- inference of missing artifacts — confirmed (§12.25.6),
- new Drift Type enum values — confirmed (§12.25.3 maps onto
  existing values),
- decision-layer reads of v3.2 fields — confirmed (§12.28).

---

## 5. Authority Order (preserved)

```text
Constitution
  > Skills
    > Runtime (passive)
      > IEG
        > QGS
          > Execution Context
            > Artifacts
              > Replay / Drift Reports
```

The v3.2 layer sits below Skills, below Runtime, below IEG,
below QGS. It is read-only with respect to every higher
layer. No higher layer reads from the v3.2 layer.

---

## 6. Non-interference Receipt

For any change `C` and any user-instruction sequence `S`:

```text
decisions(v3.1 + v3.2) ≡ decisions(v3.1)
```

(equality of multisets, modulo `ts` field values which are
non-authoritative).

The v3.2 hardening is a strict canonicalization-and-cohesion
strengthening of the persistence and validation pillars. It
never enters the decision pillar. Removing §v3.2 yields
identical governance behavior to §v3.1 (assuming all
artifacts under inspection were already canonical,
sequence-coherent, and graph-cohesive — i.e. the v3.2 rules
were not relied on as a load-bearing structural guarantee).

---

## 7. Success Criteria — Verification Matrix

| Criterion                                              | Verified by                              |
|--------------------------------------------------------|------------------------------------------|
| Cross-machine deterministic hashing guaranteed         | §12.23.2 + §3.4 above                    |
| Replay cannot fail due to timestamp issues             | §12.24 + §3.5 above                      |
| Artifact graph is provably consistent                  | §12.25 + §3.6 above                      |
| No governance regression                               | §1.1 preservation + §3.1 above           |
| Fully reversible                                       | §3.2 above + GeneratedFiles §reversibility |
| No silent state corruption                             | §3.3 above                               |
