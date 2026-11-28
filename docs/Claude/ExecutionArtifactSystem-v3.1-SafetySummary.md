# Execution Artifact System v3.1 — Safety Summary

Invariant proofs and non-interference receipts for the v3.1
hardening. This document is a safety-evidence artifact: every
claim below is constructed so that a future reviewer can verify
it against `contracts.md §12` and the v3.1 SKILL section without
running the system.

Authority order (preserved):
**Constitution > Skills > Runtime > IEG > QGS > Execution Context >
Artifacts > Replay / Drift Reports**.

---

## 1. Invariant Inventory

### 1.1 v3 invariants (preserved)

The five v3 invariants from `contracts.md §12.12` are unchanged:

1. **No overwrite, ever** — preserved; v3.1 adds no in-place
   write paths.
2. **No hidden state** — preserved; v3.1 fields
   (`hashAlgorithm`, FeatureId suffix) are on disk.
3. **Full reconstructability from disk** — strengthened (front-
   matter integrity now covered by hash).
4. **Replay produces identical state** — strengthened (FSM,
   monotonicity, step completeness validated in addition to
   structural and hash integrity).
5. **No decision-layer contamination** — preserved (proof in §3
   below).

### 1.2 v3.1 invariants (new)

The seven v3.1 invariants from the SKILL section:

1. **Front-matter integrity** — every byte of front-matter
   except the `hash` field is covered by the artifact hash.
2. **Algorithm explicitness** — every artifact and every
   v3.1 context entry declares its hash algorithm; no implicit
   defaulting.
3. **Crash-safe persistence** — no `context.json` write is
   considered durable until the parent-directory `fsync`
   returns successfully.
4. **Temporal correctness** — replay can prove that the recorded
   stage sequence is FSM-legal and the history is monotonic.
5. **No collision in practice** — FeatureIds carry 64 bits of
   determinism over `(FeatureSpec.id, FeatureSpec content)`.
6. **Forward-only migration** — legacy artifacts are NEVER
   silently re-validated under new rules; they are flagged and
   require explicit user recovery.
7. **No decision-layer contamination** — preserved (proof in §3
   below).

---

## 2. Per-Fix Safety Argument

### 2.1 Full Artifact Hashing

**Claim.** No tampering of `featureId`, `iteration`, `parentHash`,
or `hashAlgorithm` in front-matter survives a v3.1 replay.

**Argument.** Replay recomputes
`expected = sha256(canonical(frontMatter \ {"hash"}) + "\n---\n" + canonical(body))`
and compares with the stored `hash`. The hash input includes
every front-matter byte except `hash` itself. Any single-byte
mutation of the included fields changes `expected`; mismatch
emits `HashDrift` (CRITICAL) and HARD FAILs. The pre-image of
`hash` requires either knowledge of every front-matter byte
including `hashAlgorithm`, or a SHA-256 collision.

**Limit.** The argument relies on SHA-256 second-preimage
resistance. SHA-256 is the only legal value of `hashAlgorithm`
under v3.1; no algorithm-downgrade attack is admitted (§2.4).

### 2.2 Atomic Write Completeness

**Claim.** No crash sequence between two persistence points can
leave `context.json` in a state where the orchestrator's
in-memory belief that the new content is durable diverges from
on-disk reality.

**Argument.** The five-step sequence is:

```text
1. write   tmp                  (durable: no — kernel buffer)
2. flush   tmp                  (durable: no — page cache)
3. fsync   tmp                  (durable: yes — file content)
4. rename  tmp → context.json   (durable: dirent change exists, but
                                 may still be in directory page cache)
5. fsync   parent_directory     (durable: yes — dirent change persisted)
```

After step 5 returns, the rename is durable on the parent
directory's on-disk metadata. A crash anywhere during steps 1–5
leaves at most a stale `.tmp` file (cleaned on next activation,
best-effort) and `context.json` at its previous content. The
orchestrator HARD FAILs the current turn on any step's failure
and never proceeds with downstream execution that depends on
the new state.

**Limit.** The argument assumes the underlying filesystem honors
`fsync` semantics. On filesystems that lie about `fsync`
(legacy ext4 with `data=writeback` and similar), the guarantee
weakens. v3.1 documents the correct sequence; deployment-level
filesystem hardening is out of scope.

### 2.3 Timeline Consistency

**Claim.** No corruption of `history` ordering, no illegal stage
transition, and no gap or duplicate in step files survives v3.1
replay.

**Argument.** Replay performs three deterministic checks:

- **Monotonicity:** for every adjacent pair `(history[i-1],
  history[i])`, asserts `history[i].ts > history[i-1].ts` over
  full ISO-8601 precision. Equal timestamps are illegal; any
  non-strictly-increasing sequence is `Context Drift (CRITICAL)`.
- **FSM:** filters `history` on stage-changing events,
  reconstructs the stage sequence, validates every adjacent
  pair against the FSM. The legal-edge set is fixed (six edges
  + explicit reset / demote edges with structural markers); any
  other edge is `Context Drift (CRITICAL)`.
- **Step sequence:** for `lastCompletedStep == L > 0`, asserts
  exactly one `ExecutionLog-Step-{X}.md` exists for every
  `X ∈ [1..L]`. Gap or duplicate is `Replay Divergence
  (CRITICAL)`.

Each check is a pure function of disk state; same state → same
outcome.

**Limit.** The FSM is **forward-progressive**. A failed governance
that requires rework cannot rewind in-place; it must produce a
new iteration up the chain (Macro / Micro / Execution Plan
re-emission), consistent with v2 §11.10 demote semantics. This
is a deliberate design choice, not a v3.1 limitation.

### 2.4 Hash Versioning

**Claim.** No silent algorithm change can occur. A pre-v3.1
artifact (body-only hash, no `hashAlgorithm`) is detectable and
flagged at activation.

**Argument.** Replay validates that every artifact carries
`hashAlgorithm == "sha256-v1"` and that this value equals the
context-level `hashAlgorithm`. A missing or differing field is
`Context Drift (CRITICAL)`. The Replay Engine has no fallback
path: it cannot recompute under body-only input, and it cannot
silently coerce a missing field to `sha256-v1`. Pre-v3.1 artifacts
are reported as `LegacyHashAlgorithm` entries with severity
CRITICAL; the user must explicitly recover (re-emit affected
iterations as v3.1 or trigger archive-and-rebuild).

**Limit.** The argument depends on the field being **mandatory**
in v3.1 emissions. Future hash-algorithm transitions (e.g.
`sha256-v2`, `sha3-v1`) require an explicit migration plan and
new replay code; v3.1 does not pre-build that path.

### 2.5 FeatureId Hardening

**Claim.** Two distinct FeatureSpecs cannot produce the same
v3.1 `FeatureId` with probability higher than 2⁻⁶⁴ under
SHA-256 collision resistance, and a FeatureSpec mutation always
either changes the suffix (different content) or is a no-op
(byte-identical canonical bytes).

**Argument.**
`FeatureId = "feat-" + first12(hex(sha256(id))) + "-" + first4(hex(sha256(canonical(spec))))`.
The 12-char prefix is 48 bits; the 4-char suffix is 16 bits;
combined 64 bits over `(id, canonical(spec))`. Forward-only
migration: pre-v3.1 features keep their legacy 12-char path;
no rename, no retroactive suffix. Mixing legacy and v3.1 forms
inside the same `{FeatureId}` tree is forbidden — a tree is
either entirely legacy or entirely v3.1, enforced by the
uniform-`hashAlgorithm` rule.

**Limit.** 64 bits is collision-resistant in practice (2³² entries
needed for a birthday collision; under realistic feature counts,
collision probability is negligible). The argument does NOT
guarantee global uniqueness; for that, an even longer suffix or
a salt would be required, which the user prompt explicitly does
not request.

---

## 3. Non-interference Proof

**Claim.** For any change `C` and any user-instruction sequence
`S`:

```text
SkillDecisions(C, S, with §v3.1)   = SkillDecisions(C, S, without §v3.1)
GateVerdicts  (C, S, with §v3.1)   = GateVerdicts  (C, S, without §v3.1)
IegTiers      (C, S, with §v3.1)   = IegTiers      (C, S, without §v3.1)
QgsScores     (C, S, with §v3.1)   = QgsScores     (C, S, without §v3.1)
```

(Equality of multisets, modulo `ts` values in transient
history records.)

**Proof sketch.**

1. **Skills.** Every skill under
   `.claude/skills/{governance, api-contract, persistence,
   performance, distributed-systems, observability,
   ai-usability, architecture, evolution, testing}/*` reads
   only agent outputs (architect / macro-planner /
   micro-planner / implementer / tester / auditor /
   qgs-evaluator). v3.1 does NOT modify any agent. Therefore
   skill inputs are unchanged → skill outputs are unchanged.
2. **Gates.** Stage gates are predicates over agent outputs and
   the literal `APPROVED MACRO PLAN` phrase. v3.1 does NOT
   touch `stage-gates.md` or any agent. Predicates are
   unchanged → verdicts are unchanged.
3. **IEG.** IEG tier labels are produced by the micro-planner
   per `contracts.md §3` and validated by Gate 3. v3.1 does
   NOT modify the micro-planner or Gate 3. Tier labels are
   unchanged.
4. **QGS.** QGS scores are produced by the qgs-evaluator agent
   per `contracts.md §7` and consumed by Gate 5. v3.1 does
   NOT modify the qgs-evaluator or Gate 5. Scores are
   unchanged.
5. **Replay / drift outputs.** v3.1 may surface NEW critical
   drift entries (`LegacyHashAlgorithm`, FSM-illegal stage,
   non-monotonic history, gap/duplicate step). These entries
   appear in the DriftReport (an artifact, not a decision).
   They HARD FAIL the orchestrator's turn but do NOT alter the
   set of skill decisions: the orchestrator simply HALTs before
   the next dispatch. The skill decisions for any
   already-dispatched stage remain unchanged.

The v3.1 hardening is therefore a strict persistence-and-
validation strengthening, not a decision-layer modification.

---

## 4. HARD FAIL Discipline

v3.1 preserves and tightens the v3 HARD FAIL rule. Every
critical drift class halts the current turn for the affected
feature and emits a structured DriftReport. There is no
auto-repair, no inference, no merging, no bypass.

| Drift class                  | v3.1 severity | Recovery action                                             |
|------------------------------|---------------|-------------------------------------------------------------|
| Hash Drift (full-artifact)   | CRITICAL      | Re-emit affected iteration; new hash; new binding.          |
| Binding Drift                | CRITICAL      | Re-emit affected iteration; refresh binding.                |
| Missing Artifact             | MEDIUM        | §v2 demote-on-missing-artifact recovery.                    |
| Context Drift                | CRITICAL      | Reset `approval.macroApproved`; user re-approves.           |
| Replay Divergence            | CRITICAL      | User-driven archive-and-rebuild or new iteration.           |
| FeatureSpec Drift            | CRITICAL      | §v3 HARD RESET (archive `ExecutionLogs/`).                  |
| LegacyHashAlgorithm (v3.1)   | CRITICAL      | User-driven archive-and-rebuild OR re-emit as v3.1.         |
| FSM-illegal stage edge       | CRITICAL      | User-driven manual remediation; explicit reset only.        |
| Non-monotonic history        | CRITICAL      | User-driven archive-and-rebuild.                            |
| Step gap or duplicate        | CRITICAL      | User-driven archive-and-rebuild.                            |

No drift class is auto-recoverable. The orchestrator is
intentionally brittle on integrity violations.

---

## 5. Determinism Receipts

For any two runs `R1`, `R2` over identical
`(FeatureSpec, user-instruction sequence)` and identical empty
initial `ExecutionLogs/{FeatureId}/`:

| Output                                       | R1 ≡ R2? | Reason                                                                              |
|----------------------------------------------|:--------:|-------------------------------------------------------------------------------------|
| `FeatureId` (legacy or v3.1)                 |    ✓     | Pure function of `(FeatureSpec.id, canonical(FeatureSpec))` over fixed hashing.     |
| Front-matter bytes                           |    ✓     | Canonical JSON over fixed key set including `hashAlgorithm`.                        |
| `artifactHash`                               |    ✓     | Pure function of `canonical(frontMatter \ "hash") + "\n---\n" + canonical(body)`.  |
| `featureSpecHash`                            |    ✓     | Pure function of `canonical(FeatureSpec)`.                                          |
| Binding chain (`bindings.*`)                 |    ✓     | Reflects on-disk artifact hashes; identical artifacts → identical bindings.         |
| `progress.lastCompletedStep`                 |    ✓     | Step idempotency makes resume operations no-ops on already-completed steps.         |
| `history` array (modulo `ts`)                |    ✓     | Same events in same order; `ts` is the only varying field.                          |
| Skill decision multiset                      |    ✓     | Decisions read agent outputs only; agents are deterministic per `pipeline.md`.      |
| Gate verdict sequence                        |    ✓     | Predicates over deterministic agent outputs and the literal approval phrase.        |
| Replay outcome (OK / DRIFT)                  |    ✓     | Replay over identical artifacts → identical recomputed hashes → same outcome.       |

---

## 6. Removability Receipt

The v3.1 layer is fully removable. To revert from v3.1 to v3:

1. Delete `§12.16` … `§12.22` from `.claude/orchestration/contracts.md`.
2. Delete the `## Execution Artifact System v3.1 (final hardening)`
   section from
   `.claude/skills/orchestration/multi-agent-governed-execution/SKILL.md`.
3. Delete the four `docs/Claude/ExecutionArtifactSystem-v3.1-*.md`
   files.
4. (Optional) Roll back `context.json` `schema` /
   `schemaVersion` / `hashAlgorithm` to v3 form.

After removal, the orchestrator's behavior — for any
`(FeatureSpec, user-instruction sequence)` — is identical to a
pure-v3 orchestrator. The decision multiset, gate verdicts, IEG
tier labels, and QGS scores are unchanged.

This receipt is constitutional, not aspirational: §12.22 and
the v3.1 SKILL non-interference invariant codify it as a normative
property that future changes cannot weaken without explicit
governance review.

---

## 7. Constitution Conformance Receipt

| Constitution rule                                           | v3.1 status |
|-------------------------------------------------------------|:-----------:|
| §A — Identity (Principal Architect)                         |    ✓        |
| §B — Decision tier T1 (internal refactor, no public delta)  |    ✓        |
| §C.1 — Dependencies flow inward                             | n/a (no `src/`) |
| §C.2 — Provider concepts in providers                       | n/a (no `src/`) |
| §C.3 — Public surface as wire protocol                      |    ✓ (no public delta) |
| §C.4 — Cross-provider parity                                | n/a         |
| §C.5 — Deprecations as pipelines                            |    ✓ (no deprecations introduced) |
| §D — Priority order (correctness > compat > consistency …)  |    ✓        |
| §D.1 — Tiered enforcement                                   |    ✓        |
| §E — Architectural laws                                     |    ✓        |
| §F — Forbidden patterns                                     |    ✓        |
| §G — Coding standards                                       | n/a (docs only) |
| §H — Removal bias / continuous improvement                  |    ✓        |
| §I — Uncertainty protocol                                   |    ✓        |
| §J — Skill conflict resolution                              |    ✓        |
| §K — Testing subsystem                                      | n/a (no tests touched) |
| Runtime Passive Mode                                        |    ✓ (untouched) |

---

## 8. Conclusion

The v3.1 hardening pass:

- closes five concrete persistence-layer failure modes
  (front-matter integrity, parent-directory durability, history
  reorder, illegal stage edge, missing/duplicate step) plus two
  safety mechanisms (algorithm explicitness, FeatureId collision
  resistance);
- preserves every v3 invariant (§12.12) and every prior
  decision-layer guarantee;
- introduces no new authority, no new agent, no new gate, no
  new score, no new tier label;
- is fully removable.

This is not an upgrade. This is closing the last 1% of failure
modes that break real systems.
