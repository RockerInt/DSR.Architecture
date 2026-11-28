# Governance Runtime Layer — File Diffs

**Convention:** `[A]` = added, `[M]` = modified, `[-]` = unchanged
(listed for context only). All paths are relative to the repository
root.

---

## Summary Table

| Status | Path                                           | Lines (approx) |
|--------|------------------------------------------------|----------------|
| `[A]`  | `.claude/runtime/orchestration.md`             | ~95            |
| `[A]`  | `.claude/runtime/decision-engine.md`           | ~115           |
| `[A]`  | `.claude/runtime/scoring-model.md`             | ~120           |
| `[A]`  | `.claude/runtime/signal-processing.md`         | ~105           |
| `[A]`  | `.claude/runtime/conflict-resolution.md`       | ~115           |
| `[A]`  | `.claude/runtime/hooks-intent.md`              | ~60            |
| `[A]`  | `.claude/memory/schema.json`                   | ~85            |
| `[A]`  | `.claude/memory/patterns.json`                 | 1              |
| `[A]`  | `.claude/memory/lifecycle.md`                  | ~105           |
| `[A]`  | `.claude/telemetry/metrics.md`                 | ~85            |
| `[A]`  | `.claude/telemetry/events.md`                  | ~105           |
| `[A]`  | `.claude/telemetry/evaluation-log.md`          | ~95            |
| `[M]`  | `CLAUDE.md`                                    | +22            |
| `[A]`  | `docs/Claude/ExecutionLog.md`                  | ~175           |
| `[A]`  | `docs/Claude/Diffs.md`                         | (this file)    |
| `[A]`  | `docs/Claude/GeneratedFiles.md`                | ~50            |
| `[A]`  | `docs/Claude/SafetySummary.md`                 | ~130           |
| `[-]`  | `.claude/settings.json`                        | unchanged      |
| `[-]`  | `.claude/settings.local.json`                  | unchanged      |
| `[-]`  | `.claude/skills/**`                            | unchanged      |

---

## Per-File Diffs

### `[M] CLAUDE.md`

**Before (tail):**

```markdown
| D.1        | Testcontainers mandate     | `governance/test-contract-enforcer` |
| D.1        | Conformance parity         | `governance/test-contract-enforcer` |
```

**After (tail):**

```markdown
| D.1        | Testcontainers mandate     | `governance/test-contract-enforcer` |
| D.1        | Conformance parity         | `governance/test-contract-enforcer` |

---

## AI Governance Runtime (Advisory Layer)

This system includes an optional advisory layer under `.claude/`:

- `runtime/` → orchestration & decision modeling
- `memory/` → historical signal (non-authoritative)
- `telemetry/` → observability

These layers are:

- **non-blocking** — they never produce a `REJECT` of their own; only
  skills produce decisions.
- **advisory** — they rank, aggregate, and annotate; they do not
  override any skill output or any rule in Sections A–K above.
- **backward compatible** — removing `.claude/runtime/`,
  `.claude/memory/`, and `.claude/telemetry/` yields identical
  governance behavior. Absence is the default; presence is additive.

Authority order is unchanged: **Constitution (A–D) > Skills (J, K) >
Runtime layer**. When this section and any earlier section conflict,
earlier sections win.
```

**Change kind:** Append-only. No existing lines removed or reworded.
Sections A–K are untouched.

---

### `[A] .claude/runtime/orchestration.md`

New file. Defines non-invasive skill activation order, signal
aggregation model, and hard non-invasiveness guarantees. Mirrors
`CLAUDE.md` §J for traceability; does not override it.

### `[A] .claude/runtime/decision-engine.md`

New file. Defines the decision lattice
`REJECT > REQUIRE > PROPOSE > INFORM`, aggregation reduction rules,
and the explicit prohibition on overriding skill outputs.

### `[A] .claude/runtime/scoring-model.md`

New file. Defines the advisory `FinalScore` formula
`(confidence × severity) × frequency_weight × historical_signal`,
with explicit statement that scoring influences **presentation only**.

### `[A] .claude/runtime/signal-processing.md`

New file. Defines dedup scope, cross-file aggregation, and the hard
boundary that `REJECT`/`REQUIRE` are **never** dropped.

### `[A] .claude/runtime/conflict-resolution.md`

New file. Worked examples of `governance/*` absolute veto,
`evolution/*` never overriding enforcement, and the ambiguity protocol.

### `[A] .claude/runtime/hooks-intent.md`

New file. Documents the intended shape of `SessionEnd` and
`PostToolUse` hooks **without** modifying `settings.json`. Marked as
non-executable throughout.

### `[A] .claude/memory/schema.json`

New file. JSON Schema for memory pattern records. Includes TTL,
invalidation triggers (target framework, skill versions), and an
append-only `decisions[]` log.

### `[A] .claude/memory/patterns.json`

New file. Initialized as `[]`.

### `[A] .claude/memory/lifecycle.md`

New file. TTL 30–90 days, invalidation triggers, write-path gated to
maintainer, read-path is advisory only, five hard non-override
guarantees.

### `[A] .claude/telemetry/metrics.md`

New file. KPIs grouped as Decision Outcome, Finding Lifecycle, Noise &
Quality, Runtime Health. All advisory.

### `[A] .claude/telemetry/events.md`

New file. Event catalog across skill/finding/decision/memory/runtime
lifecycles. PII and sensitivity rules included.

### `[A] .claude/telemetry/evaluation-log.md`

New file. Record shape + storage expectations for a **future** logger.
No implementation in v1.

### `[A] docs/Claude/ExecutionLog.md`

New file. Chronological execution log with tier classification,
validation checklist, and rollback plan.

### `[A] docs/Claude/GeneratedFiles.md`

New file. Complete inventory of files produced.

### `[A] docs/Claude/SafetySummary.md`

New file. Argues why the system remains safe and backward compatible.

---

## Intentionally Unchanged

### `[-] .claude/settings.json`

**Decision:** do not touch. Rationale: env vars are load-bearing; JSON
has no comment syntax; empty hook placeholders risk future
misinterpretation. Documented in `.claude/runtime/hooks-intent.md`
instead. Complies with the task's "ONLY IF SAFE" conditional.

### `[-] .claude/skills/**`

No skill file modified, renamed, moved, or deleted. Verified by
inspecting directory listings; no writes performed under
`.claude/skills/`.
