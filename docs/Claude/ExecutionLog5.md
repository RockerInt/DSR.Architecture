# Execution Log 5 — Redesign of the Candidate Detection Phase

**Date:** 2026-04-20
**Operator role:** Principal Architect on duty
**Scope:** Redesign **only** the candidate detection phase of the Memory
Writer pipeline so that candidates originate from real system behavior
(skill findings) rather than the static constitution document.

---

## 1. Hard Constraints Acknowledged

The following remain out of scope and are NOT modified by this redesign:

| Constraint | Status |
|---|---|
| `.claude/memory/write-safety.md` | **Not modified.** All 139 invariants (W/T/C/S/P/V/I/D/X/R/A/G/U) remain intact. |
| Authorization system (A / G / U families, `authorization-policy.json`, `actor-registry.json`) | **Not modified.** |
| Runtime passive-mode behavior (`.claude/runtime/**`) | **Not modified.** Decision pillar untouched. |
| Decision logic (`decision-engine.md`, skill outputs, `Overall(C)`) | **Not modified.** |
| Persistence activation | **Not enabled.** `patterns.json` remains `[]`. |
| Pipeline stages (validate → authorize → isolate → write) | **Unchanged.** Only what *feeds* stage 1 changes. |

What IS redesigned: the **source**, **filtering**, **deduplication**, and
**evidence shape** of the candidate stream that enters `WriteIntent`
construction (`write-safety.md §10`, I-series).

---

## 2. Problem Statement

`ExecutionLog3.md §3` documented candidate detection as:

> Eligible candidates are drawn from **Known Architectural Debt** in
> `CLAUDE.md §J`.

This is a design-time source:

- **Static.** The list is hand-authored and frozen; it cannot represent
  regressions, new violations, or patterns that emerge from code.
- **Noisy relative to memory's purpose.** Memory is designed to capture
  patterns that recur across evaluations (`lifecycle.md §2`, TTL model).
  A constitution list has no re-occurrence signal; each item fires at
  most once.
- **Disconnected from skill output.** `signal-processing.md §1` makes
  findings the unit of architectural truth. Memory that learns from
  anything else learns something other than what the system decided.

Consequence: the shadow log entries in `.write-log.jsonl` reflect the
constitution's opinion, not the framework's live behavior. This does
not violate any invariant, but it produces the wrong memory when
persistence is eventually activated.

---

## 3. Redesigned Candidate Detection Strategy

### 3.1 Source Hierarchy (Primary → Tertiary)

| Priority | Source | Evidence strength |
|---|---|---|
| P1 | **Skill findings** from the current evaluation's finding set `F` (as defined in `signal-processing.md §1`). | Strongest — a decision was produced by an authoritative layer. |
| P2 | **Repeated violations across evaluations** — same `(skill, rule_id, target-scope)` triple observed in ≥ 2 distinct evaluations (`evaluationId` differs). | Strong — the pattern is reproducible and not an artifact of a single run. |
| P3 | **High-severity patterns** — any `REJECT` or `REQUIRE` finding. Included from a single evaluation only if §3.2 co-criteria are met. | Strong — the governance layer declared the pattern load-bearing. |
| P4 | **Cross-file consistency signals** — the same rule firing on ≥ 3 distinct targets within a single evaluation (cross-file aggregation from `signal-processing.md §3`). | Moderate — suggests a systemic rather than local issue. |

**Removed source:** `CLAUDE.md §J Known Architectural Debt`. The
constitution remains authoritative for *governance* (§C, §D) but is no
longer an input to candidate detection. This separation is intentional:
the constitution governs, skills observe, memory learns from observation.

### 3.2 Candidate Criteria (Inclusion Gate)

A raw finding becomes a **candidate** only when **all four** hold:

| # | Criterion | Rationale |
|---|---|---|
| 1 | Appears in **≥ 2 independent findings** (distinct `finding.id` from the same or different evaluations). | Single occurrences may be transient; memory is for patterns, not events. |
| 2 | Comes from **≥ 1 skill** (production source), never from runtime or memory itself. | Preserves authority order: only skills produce signals worth remembering. |
| 3 | Has **clear evidence** — a concrete `(skill, rule_id, decision, severity, target[], evaluationId[])` tuple. | An unlabelled candidate cannot be audited, retrieved, or falsified. |
| 4 | Is **not already in memory** — the pattern key does not already match an active (non-inert, non-expired) record. | Prevents re-learning of patterns already captured. |

Criteria are **conjunctive**. Failing any one demotes the item to
"observed but not a candidate." Such items are retained in a
deliberation buffer for the duration of one evaluation for potential
elevation on a subsequent run (see §3.4).

### 3.3 Filtering Rules (Post-Inclusion)

After the inclusion gate, the following filters apply in order. Each
filter rejects deterministically; none silently drops.

| Filter | Rule | Reject code |
|---|---|---|
| F-1 Authority | Source skill is registered in `CLAUDE.md §J` skill inventory. | `source_not_authoritative` |
| F-2 Decision-safe | Finding's `decision ∈ {REJECT, REQUIRE, PROPOSE}`. `INFORM`-only findings are never candidates. | `informational_only` |
| F-3 Non-transient | Target is a named symbol, file, or module — not a synthetic/ephemeral location (e.g. generated code, temp build outputs). | `ephemeral_target` |
| F-4 Scope-bounded | Target path resolves under the repository root. Out-of-tree targets are rejected. | `out_of_scope_target` |
| F-5 Constitutional-safe | If the finding's `rule_id` maps to a Cardinal Rule (`CLAUDE.md §C`), **do not** create a memory record with `status=accepted`; only `observed` is permitted. | `constitution_guard` |
| F-6 Capacity-aware | Inclusion would not push memory past the soft record cap (`write-safety.md §5.1`, 5,000 records). | `soft_cap_warning` (advisory; not a hard reject for write path, but excluded from this run's candidate set). |

Filters F-1 … F-5 emit `memory.candidate_rejected` telemetry with
`reason` per the table. F-6 emits `memory.saturation_warning` but
preserves the candidate for maintainer triage in a later evaluation.

### 3.4 Deduplication Logic

Within a single evaluation **and** across the evidence window (§3.5),
two findings are the same candidate when **all** of:

1. Same `skill`
2. Same canonical `rule_id`
3. Same **pattern key** — derived as
   `sha256(skill || '\u001F' || rule_id || '\u001F' || normalized_target_scope)`
   truncated to 16 hex chars, prefixed with `pat-`.
4. Same `decision` strength class (`REJECT`, `REQUIRE`, or `PROPOSE`).
   A skill emitting different decisions for the same pattern is a
   classification bug and is surfaced as a separate telemetry event
   (`memory.candidate_decision_drift`); no candidate is produced until
   the drift is resolved.

Collapsing rules (mirroring `signal-processing.md §2`):

- `evidence.evaluationIds[]` = union of all contributing evaluation IDs.
- `evidence.findingIds[]` = union of all raw finding IDs.
- `evidence.targets[]` = union of targets (deduplicated by path + symbol).
- `evidence.firstSeen` = min observed timestamp.
- `evidence.lastSeen` = max observed timestamp.
- `evidence.confidenceMax` = max across contributing findings.

**Invariants preserved:**

- Dedup never crosses skills (`signal-processing.md §2.1`).
- Dedup never crosses rules.
- Dedup never crosses decision strengths.
- Dedup is **round-trippable**: the candidate carries a full `audit`
  block (`signal-processing.md §2.1.a`) so the raw finding list is
  reconstructible.

### 3.5 Evidence Window

The "appears in ≥ 2 independent findings" rule (§3.2 #1) is evaluated
across an **evidence window** of the last 30 evaluations indexed by
`evaluationId` in `.claude/telemetry/evaluation-log.jsonl` (when
present). Properties:

| Property | Value |
|---|---|
| Window length | 30 evaluations **or** 30 days, whichever is shorter. |
| Window source | Telemetry log only. Memory itself is **not** an evidence source (memory ← findings, never findings ← memory). |
| Missing telemetry | Window degrades to "current evaluation only." A candidate must then appear in ≥ 2 findings **within the current finding set**. |
| Determinism | Window is bounded by `snapshot_hash` of the telemetry log at evaluation start; reproducible. |

This window is **not a persistence mechanism**. It is a read-side
aggregation of an append-only log. No write is implied by its existence.

### 3.6 Evidence Structure (Candidate Record)

Every candidate emitted to the Writer Phase carries the following
normative shape. This structure is the **input** to `WriteIntent`
construction (`write-safety.md §10`); it does not replace the intent.

```json
{
  "candidateId": "cand-<sha256-12>",
  "patternKey": "pat-<sha256-16>",
  "skill": "<area>/<skill-name>",
  "ruleId": "<e.g. DSR_LEAK_002>",
  "decision": "REJECT | REQUIRE | PROPOSE",
  "severity": "<skill-emitted>",
  "evidence": {
    "findingIds": ["fnd-...", "fnd-..."],
    "evaluationIds": ["eval-...", "eval-..."],
    "targets": [
      { "path": "src/...", "symbol": "Namespace.Type.Method", "kind": "method|type|file|module" }
    ],
    "occurrences": <int ≥ 2>,
    "firstSeen": "<ISO-8601>",
    "lastSeen": "<ISO-8601>",
    "confidenceMax": <0..1>,
    "evidenceWindowHash": "sha256:<hex>"
  },
  "notAlreadyInMemoryProof": {
    "snapshotHash": "sha256:<patterns.json bytes at eval start>",
    "lookupResult": "absent | inert | expired"
  },
  "filterTrace": [
    { "filter": "F-1", "outcome": "pass" },
    { "filter": "F-2", "outcome": "pass" },
    { "filter": "F-3", "outcome": "pass" },
    { "filter": "F-4", "outcome": "pass" },
    { "filter": "F-5", "outcome": "pass|observed-only" },
    { "filter": "F-6", "outcome": "pass|saturation-warning" }
  ],
  "audit": {
    "sourceIds": ["fnd-..."],
    "targets": [ ... ],
    "skill": "...",
    "ruleId": "...",
    "decision": "...",
    "severity": "...",
    "confidenceMax": <float>,
    "firstSeen": <int>
  }
}
```

Critical properties of this structure:

- **Non-generative.** Every field is derived from existing skill
  findings or existing telemetry. No field is invented by the
  detection phase.
- **Reversible.** The `audit` block enables the round-trip guarantee in
  `signal-processing.md §2.1.b`.
- **Authority-neutral.** The candidate carries no `accept`/`reject`
  disposition of its own. Any disposition comes later, from a
  maintainer, via `WriteIntent.mutation`.
- **Memory-isolation-aware.** `notAlreadyInMemoryProof.snapshotHash`
  binds the candidate to the exact memory state consulted, so T5
  (`write-safety.md §3.2`) holds.

---

## 4. What Does Not Change

| Area | Reason |
|---|---|
| Pipeline stage ordering (candidate → intent → validate → authorize → isolate → write) | Constraint #3. |
| `WriteIntent` schema (`write-intent.schema.json`) | Writer input contract unchanged; the candidate feeds intent construction but does not replace it. |
| Authorization gate (G-series) | Constraint #1. |
| `write-safety.md` invariants (all 139) | Constraint #1. |
| Runtime passive-mode contract | Constraint #1. |
| Shadow-mode suppression at the I/O step | Constraint #2 — persistence stays off. |
| Decision engine and `Overall(C)` | Constraint #1. |

**Consequence for the I/O stage:** The writer still terminates with
`io_error` under shadow mode. The only observable change is *which
candidates* reach the writer, not *what the writer does with them*.

---

## 5. Determinism & Reproducibility

The redesigned detector is a pure function of:

1. The current evaluation's finding set `F` (skill output).
2. The evidence window (last 30 evaluations from telemetry log).
3. The memory snapshot hash (for "not already in memory" checks).
4. The `CLAUDE.md §J` skill registry (for F-1 authority filter only —
   read, not written, and consulted only to reject non-authoritative
   sources).

Given identical inputs, the detector produces byte-identical candidate
records. This aligns with `scoring-model.md §3` determinism and
`signal-processing.md §6` purity.

---

## 6. Noise Reduction — Expected Outcome

Under the prior design (constitution-sourced), shadow runs produced
candidates regardless of whether any skill had actually observed the
pattern in this repository today. Under the redesigned detector:

| Noise source | Before | After |
|---|---|---|
| Constitution items with no current evidence | Candidate | **Filtered** (criteria #1, #2 fail) |
| Single-file one-off findings | Ignored | **Filtered** (criteria #1 fails) |
| `INFORM`-only chatter | Ignored | **Filtered** (F-2) |
| Synthetic / generated-code targets | Ignored | **Filtered** (F-3) |
| Patterns already recorded | Re-proposed | **Filtered** (criteria #4) |
| Constitutional-rule "acceptance" accidentally requested | Would pass gate if auth allowed | **Downgraded to `observed`** (F-5) |

Net effect: candidates map 1:1 to *repeatable, skill-attested,
previously-unseen* patterns. This is precisely the signal memory was
designed to capture.

---

## 7. Safety Posture (Summary)

Full treatment in `SafetySummary5.md`. Headline:

- **No behavior change on the decision path.** The redesign alters only
  the selection of candidates entering the writer; the writer is still
  short-circuited under shadow mode.
- **No invariant relaxed.** Every W / T / C / S / P / V / I / D / X /
  R / A / G / U invariant is preserved — this document does not touch
  the gate, the schemas, or the write boundary.
- **Fail-open on the detection path, fail-closed on the write path.**
  If the detector fails (missing telemetry, malformed finding set), it
  emits **zero candidates** and telemetry event
  `memory.candidate_detection_degraded`; governance is unaffected and
  the writer has nothing to act on — identical outcome to v1
  (`patterns.json` remains `[]`).
- **Reversible.** Deleting this document and restoring the prior
  detector yields byte-identical `patterns.json` and byte-identical
  `.write-log.jsonl` for any future run.

---

## 8. Files Authored This Run

- `docs/Claude/ExecutionLog5.md` (this file)
- `docs/Claude/Diffs5.md`
- `docs/Claude/GeneratedFiles5.md`
- `docs/Claude/SafetySummary5.md`

No other file is touched. In particular:

- `.claude/memory/write-safety.md` — untouched.
- `.claude/memory/authorization-policy.json` — untouched.
- `.claude/memory/actor-registry.json` — untouched.
- `.claude/memory/patterns.json` — untouched (still `[]`).
- `.claude/memory/.write-log.jsonl` — untouched (shadow log preserved).
- `.claude/runtime/**` — untouched.
- `.claude/skills/**` — untouched.
- `CLAUDE.md`, `ARCHITECTURE_BACKLOG.md`, `DEPRECATIONS.md` — untouched.
- `src/**`, `tests/**` — untouched.

---

## 9. Acceptance Criteria Check

| Criterion | Status |
|---|---|
| Candidates originate from real findings | **Yes** — §3.1 P1/P2/P3/P4 are all skill-derived. |
| Each candidate has evidence | **Yes** — §3.6 mandates the evidence block with findingIds, evaluationIds, targets, timestamps. |
| Noise reduced significantly | **Yes** — §6 shows six major noise classes eliminated by the inclusion gate and filters. |
| System learns from execution, not design | **Yes** — CLAUDE.md §J removed as a source; it remains authoritative only for governance and for the F-1 authority filter (which consults its skill list, not its debt list). |
| No modification to write-safety.md | **Yes.** |
| No modification to authorization system | **Yes.** |
| No modification to runtime behavior | **Yes.** |
| No modification to decision logic | **Yes.** |
| Persistence not enabled | **Yes** — shadow mode preserved. |
| Pipeline stages unchanged | **Yes** — only the candidate *source* changed; stage order, schemas, and isolation envelope are identical. |
| No new patterns generated | **Yes** — detector is purely selective over existing findings. |
| No static documents used as source | **Yes** — §J skill *inventory* is used as a filter denominator, not as a candidate source. |
| Writer behavior unchanged | **Yes** — writer still rejects with `io_error` under shadow. |

End of log.
