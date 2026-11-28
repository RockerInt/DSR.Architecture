# Telemetry Events (Observability Only)

> **Status:** Observability-only event catalog. Events describe what
> happened during evaluation. They **never** feed back into decisions.

---

## 1. Event Model

Every event has:

| Field       | Type     | Description                                                       |
|-------------|----------|-------------------------------------------------------------------|
| `name`      | string   | Dotted event name (see catalog below).                            |
| `timestamp` | ISO 8601 | When the event occurred.                                          |
| `change_id` | string   | Opaque identifier for the evaluation (e.g. commit SHA, PR number).|
| `skill`     | string?  | Emitting skill, when applicable.                                  |
| `target`    | string?  | File path + optional symbol.                                      |
| `payload`   | object?  | Free-form event-specific data.                                    |

---

## 2. Event Catalog

### 2.1 Skill Lifecycle

| Event                     | When Emitted                                                |
|---------------------------|-------------------------------------------------------------|
| `skill.triggered`         | A skill begins evaluating a change.                         |
| `skill.completed`         | A skill finishes evaluating.                                |
| `skill.failed`            | A skill errored out (evaluation degraded to no-op).         |
| `skill.skipped`           | A skill opted out (e.g., target not in its scope).          |

### 2.2 Finding Lifecycle

| Event                | When Emitted                                                    |
|----------------------|-----------------------------------------------------------------|
| `finding.emitted`    | A skill produces a finding.                                     |
| `finding.aggregated` | Signal processor groups one or more findings into a cluster.    |
| `finding.suppressed` | A finding was grouped under a higher-severity parent (never dropped). |

### 2.3 Decision Lifecycle

| Event                 | When Emitted                                                    |
|-----------------------|-----------------------------------------------------------------|
| `decision.made`       | Aggregated outcome resolved (`APPROVE`, `REJECT`, etc.).        |
| `decision.conflict`   | Two or more skills disagreed on the same target.                |
| `decision.conditional`| Outcome produced with one or more `REQUIRE` conditions.         |

### 2.4 Memory Lifecycle

| Event                 | When Emitted                                                    |
|-----------------------|-----------------------------------------------------------------|
| `memory.updated`      | A record in `patterns.json` was written (by a human or tool).   |
| `memory.read`         | A record was consulted during evaluation.                       |
| `memory.record_invalid`| A record failed schema validation and was skipped.             |
| `memory.record_expired`| A record past TTL was ignored.                                 |

### 2.5 Runtime Health

| Event                            | When Emitted                                        |
|----------------------------------|-----------------------------------------------------|
| `runtime.aggregation_degraded`   | Aggregation fell back to raw findings.              |
| `signal.processed`               | Signal processor produced an output (success path). |
| `signal.processing_degraded`     | Signal processing errored out.                      |

---

## 3. Hard Guarantees

1. **Events do not block.** Emission failure never prevents evaluation
   from completing.
2. **Events do not enforce.** No event causes a skill decision to
   change.
3. **Events are append-only.** No consumer rewrites past events.
4. **Events are optional.** Removing the telemetry layer produces
   identical decisions.

---

## 4. Transport

Transport is intentionally **undefined in v1**. When a consumer
materializes (e.g., a local JSONL log, OTLP exporter, or session hook),
it will write to `evaluation-log.md`-described structure. Until then,
events are conceptual.

---

## 5. PII and Sensitivity

Events may include file paths and symbol names. They must **not**
include:

- Source code fragments.
- Secrets, tokens, or connection strings.
- Personal data from commit authors beyond what `git` already exposes.

Transport implementations are responsible for redaction at the emitter.
