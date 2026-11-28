# Runtime Orchestration (Advisory)

> **Status:** Advisory layer. This document describes how skill outputs
> are *conceptually* sequenced and aggregated. It is **not an execution
> engine** and does **not** alter the existing skill activation defined
> in `CLAUDE.md` Section J.

---

## 1. Scope

Orchestration here means: a model for reasoning about the order in which
skill outputs are produced, collected, and aggregated into a single
governance decision. It does not:

- Replace `CLAUDE.md` Section J "Execution Model".
- Bypass any skill's independent evaluation.
- Short-circuit or skip any skill.
- Prevent any finding from surfacing.

If this document and `CLAUDE.md` disagree, **`CLAUDE.md` wins**.

---

## 2. Skill Activation Order (Conceptual)

The canonical order mirrors `CLAUDE.md` Section J. It is reproduced here
only for traceability; the constitution remains authoritative.

| Phase | Category             | Role                                         |
|-------|----------------------|----------------------------------------------|
| 1     | `governance/*`       | Cardinal rule enforcement. Veto-capable.     |
| 2     | `architecture/*`     | Simplification, unification proposals.       |
| 3     | `api-contract/*`     | Public surface + deprecation pipeline.       |
| 3     | `persistence/*`      | Cross-provider parity + translation safety.  |
| 3     | `performance/*`      | Hot-path + compiled query stability.         |
| 3     | `distributed-systems/*` | EDA contract + failure-mode validation.   |
| 3     | `observability/*`    | Telemetry + span/metric standards.           |
| 3     | `ai-usability/*`     | API ergonomics for LLM consumers.            |
| 3     | `testing/*`          | Test quality + invariants (K.2–K.6).         |
| 4     | `evolution/*`        | Rollout, deprecation phasing, flag lifecycle. |

Phase 3 skills run **in parallel** and are peers. No phase 3 skill may
short-circuit another.

---

## 3. Signal Aggregation Model

Every skill produces zero or more **findings**. A finding has:

- `skill` — fully-qualified skill name (`governance/dependency-direction-enforcer`)
- `decision` — one of `REJECT | REQUIRE | PROPOSE | INFORM`
- `severity` — `critical | high | medium | low`
- `confidence` — `[0.0, 1.0]`
- `target` — file path + optional symbol/line
- `rationale` — human-readable reason, preferably with section reference
- `suggested_action` — optional remediation hint

Aggregation is a **reduction over findings**, not a voting scheme. The
decision engine (`decision-engine.md`) owns reduction rules.

Aggregation is **non-invasive**: it cannot cause a finding to be dropped,
only grouped or ranked for presentation.

---

## 4. Non-Invasiveness Guarantees

The runtime layer MUST satisfy these invariants:

1. **No behavior change on absence.** If `.claude/runtime/` is deleted,
   the governance system behaves exactly as it did before this layer
   was introduced.
2. **No mutation of skill output.** Skill decisions pass through the
   runtime unchanged; the runtime may annotate (aggregate, rank) but
   not rewrite.
3. **No skill suppression.** Every skill's finding reaches the final
   report. Aggregation groups duplicates but preserves the underlying
   record.
4. **No autonomous action.** The runtime never writes files, never runs
   tools, never communicates outbound.
5. **Backward compatible addition.** Any runtime extension must preserve
   invariants 1–4.

---

## 5. Interaction with Memory and Telemetry

- **Memory** (`.claude/memory/`) provides *historical signal weighting*
  to the scoring model. Memory is never a source of truth and never
  blocks a skill.
- **Telemetry** (`.claude/telemetry/`) observes the pipeline. Telemetry
  is emission-only; it never feeds back into decisions.

See `scoring-model.md` for how memory contributes to advisory rankings.

---

## 6. Passive Runtime Influence Phase

> **Status:** ACTIVE in **passive mode** (read-only influence). This
> phase is additive, deterministic, and non-blocking. It never changes
> decisions, never suppresses findings, and never writes to memory.

### 6.1 Position in the Pipeline

The passive phase runs **after** all skills have completed evaluation
(Section 2, Phases 1–4) and **before** the final report is rendered
to the maintainer. Conceptually:

```
[Skills: Phase 1..4]
        │
        ▼ (complete finding set F)
┌───────────────────────────────────────────┐
│ Passive Runtime Influence Phase           │
│   1. Deduplicate (signal-processing §2)   │
│   2. Aggregate (signal-processing §3)     │
│   3. Score    (scoring-model §1)          │
│   4. Annotate (memory read-only, §7)      │
│   5. Order & structure (signal-proc §8)   │
└───────────────────────────────────────────┘
        │
        ▼
[Final Structured Output]
```

Each step is a **pure function** over its input. The phase is purely a
presentation layer; the raw finding set `F` is retained for audit.

### 6.2 Invariants (Passive Mode)

The passive phase MUST satisfy all of the following:

1. **Decision preservation.** Every decision type (`REJECT | REQUIRE |
   PROPOSE | INFORM`) that a skill emitted is present, unchanged, in
   the final output.
2. **No suppression.** Every unique finding is visible. Deduplication
   collapses identical records but the underlying count is surfaced.
3. **No skill re-invocation.** Skills are not called, re-ranked, or
   re-interpreted. Their text is preserved verbatim.
4. **No memory writes.** Memory (`.claude/memory/`) is opened read-only.
   Annotations never mutate `patterns.json`.
5. **Deterministic.** Given the same finding set `F` and memory snapshot,
   the passive phase produces byte-identical output.
6. **Removable.** If `.claude/runtime/` is deleted, the pipeline falls
   back to the raw per-skill report without loss of information.

### 6.3 Pre/Post Equivalence

For any change `C` and its finding set `F = Skills(C)`:

```
Decisions(PassivePhase(F)) ≡ Decisions(F)
```

The multiset of decisions is invariant under the passive phase. Only
presentation (ordering, grouping, annotation) is affected.

### 6.4 Interaction with Memory (Read-Only, Non-Authoritative)

When `.claude/memory/patterns.json` is present and well-formed, the
passive phase MAY annotate findings with one of:

- `previously_dismissed` — pattern appears in memory with status
  `dismissed`.
- `frequently_observed` — pattern `frequency ≥ 3`.
- `previously_accepted` — pattern status `accepted`.
- `new_pattern` — pattern not present in memory.

**Hard contract on memory:**

1. **Annotations are labels, not verdicts.** An annotation MUST NOT
   be rendered in a position, prefix, or format that could be mistaken
   for a skill decision. Annotations appear next to the score, never
   next to or replacing the `[REJECT]` / `[REQUIRE]` / `[PROPOSE]` /
   `[INFORM]` prefix.
2. **Memory is never authority.** Memory MUST NOT be cited as
   justification for any governance outcome. The phrase "memory says
   this is accepted" is not a valid basis for reducing, removing, or
   softening a finding.
3. **Read-only.** The passive phase holds only a file-open-for-read
   handle to `patterns.json`. It has no write path. Observing a
   pattern does not record it.
4. **Degrades to no-op.** Absent, empty, malformed, or
   schema-violating memory yields zero annotations — equivalent to
   `new_pattern` for every finding. No governance behavior depends
   on memory being present or correct.
5. **Does not survive into decisions.** Annotations are stripped
   before any step that could be interpreted as decision-making.
   The decision engine (`decision-engine.md §6.1`) never reads them.

### 6.5 Failure Mode (Passive Phase)

If any step of the passive phase fails:

1. Emit the raw, ungrouped finding list.
2. Preserve every `REJECT` and `REQUIRE`.
3. Record a telemetry event `runtime.passive_phase_degraded`.
4. Continue — the maintainer always receives a governance report.

---

## 7. Failure Mode

If any aggregation step fails or is ambiguous:

- Fall back to the raw list of per-skill findings.
- Preserve every `REJECT` and `REQUIRE` verbatim.
- Emit a telemetry event `runtime.aggregation_degraded` (see `events.md`).
- Never synthesize, merge, or drop a `REJECT`.

The runtime's failure mode is **quiet degradation to the pre-runtime
behavior**.
