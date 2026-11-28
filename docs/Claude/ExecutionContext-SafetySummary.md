# Execution Context — Safety Summary

This change adds a **resumable execution** capability to the multi-agent
pipeline without introducing any new authority, decision path, or
scoring input. The Execution Context is plumbing for stage transitions;
it is deliberately inert with respect to governance.

Authority order — **unchanged**:
**Constitution (CLAUDE.md §A–D) > Skills (§J, §K) > Runtime (passive) > Orchestrator > Execution Context**.

---

## 1. What the Execution Context is

A single JSON document at `.claude/orchestration/context.json` that
records:

- Which `FeatureSpec` the current execution is bound to (by sha256).
- Which stage the pipeline has reached (`macro`, `macro_refinement`,
  `micro`, `implementation`, `governance`, `done`).
- Which MacroPlan (by sha256) was last emitted and whether it was
  approved via Gate 1.
- Which MicroPlan (by sha256) was last generated.
- An append-only `history` log of transitions.

## 2. What it is NOT

- **Not a memory system.** It is scoped to one `FeatureSpec` and one
  execution. Cross-feature state is forbidden; feature-hash mismatch
  resets the context.
- **Not an approval mechanism.** It *records* that a past turn approved
  a specific MacroPlan hash. It does not *grant* approval. Approval
  always requires the literal phrase `APPROVED MACRO PLAN` in the
  current user instruction.
- **Not an input to governance.** No skill, no QGS dimension, no IEG
  tier logic, and no stage-gate predicate reads from this file.
- **Not connected to `.claude/memory/` or `.claude/telemetry/`.**
  Separate directories, separate lifecycle, no cross-writes.
- **Not a decision producer.** Decisions remain the sole output of
  skills under `.claude/skills/*`.

## 3. Invariants preserved

- **Constitution** (CLAUDE.md §A–D) untouched.
- **Skill decisions** unchanged — the decision multiset produced with
  `context.json` present equals the multiset produced without it.
- **Stage gates** (Gates 1–5) unchanged in predicate, owner, or order.
- **Runtime passive-mode invariant** preserved — no new hooks, no
  writes to memory/telemetry, no merging of findings, no decision
  synthesis.
- **Meta-prompt source of truth** — still assembled from
  `pipeline.md`, `stage-gates.md`, `contracts.md`, and the agent
  definitions. The new section in `SKILL.md` is additive.
- **Determinism** — identical inputs produce byte-identical context
  documents modulo `executionId` (UUID) and ISO timestamps.

## 4. Failure modes and safety posture

| Failure mode                              | Behavior                                                                 |
|-------------------------------------------|--------------------------------------------------------------------------|
| `context.json` missing                    | Treat as fresh execution. Governance proceeds normally.                  |
| `context.json` malformed (JSON error)     | Fall back to fresh execution. A recovery history entry is written once. |
| Schema violation (unknown `stage`, etc.)  | Fall back to fresh execution. Governance is not blocked.                 |
| Feature hash mismatch on load             | Reset context (new executionId, cleared plan/history). No carryover.     |
| MacroPlan edited after approval           | Approval is hash-bound: `approved` resets to `false`. Gate 1 must pass again. |
| Skill REJECT during governance            | Pipeline halts per existing rules. Context records `stage=governance`.   |
| Concurrent writes (should not occur)      | Last writer wins; whole-document rewrite prevents partial corruption.    |

In every failure mode, **governance is never blocked** and **decisions
are never altered**. The worst case is loss of resumability, which
degrades gracefully to a full fresh run.

## 5. Anti-patterns explicitly avoided

- Using context as a memory or learning substrate.
- Inferring approval from persisted state.
- Auto-advancing stages without an agent run.
- Letting the context leak into scoring or tier labeling.
- Merging the context with `.claude/memory/`, `.claude/runtime/`, or
  `.claude/telemetry/`.
- Introducing hooks, cron jobs, or background automation.

## 6. Reversibility

Removing `.claude/orchestration/context.json` and the two additive
sections (orchestration skill `## Execution Context Handling` and
contracts `## 10. Execution Context`) restores the prior, stateless
pipeline. Governance behavior before and after removal is identical.
This change is fully reversible in a single commit.

## 7. Net safety posture

| Dimension                     | Before | After  |
|-------------------------------|--------|--------|
| Skill decisions authority      | Skills | Skills |
| Human Gate 1 (literal phrase) | Required | Required |
| Stage gate count              | 5      | 5      |
| Cross-feature state leakage   | N/A    | Prevented by hash binding |
| Pipeline resumability         | No     | Yes    |
| Hidden behavior               | None   | None   |
| New authority introduced      | —      | **None** |
