# Telemetry Metrics (Observability Only)

> **Status:** Observability-only. Metrics measure the governance system
> but **never influence decisions**. No metric threshold causes a skill
> to fail, pass, or change its output.

---

## 1. Measurable KPIs

### 1.1 Decision Outcome Metrics

| Metric                         | Type      | Description                                                      |
|--------------------------------|-----------|------------------------------------------------------------------|
| `governance.decisions.total`   | counter   | Total number of decisions produced.                              |
| `governance.decisions.approve` | counter   | Outcomes resolving to `APPROVE`.                                 |
| `governance.decisions.conditional_approve` | counter | Outcomes resolving to `CONDITIONAL_APPROVE`.           |
| `governance.decisions.reject`  | counter   | Outcomes resolving to `REJECT`.                                  |

### 1.2 Finding Lifecycle Metrics

| Metric                             | Type   | Description                                                   |
|------------------------------------|--------|---------------------------------------------------------------|
| `governance.findings.emitted`      | counter | Total findings emitted (pre-aggregation).                    |
| `governance.findings.aggregated`   | counter | Findings surviving deduplication and grouping.               |
| `governance.propose.acceptance_rate` | gauge | % of `PROPOSE` findings accepted by maintainer (0.0–1.0).    |
| `governance.require.ignored_rate`  | gauge   | % of `REQUIRE` findings whose conditions were not satisfied. |
| `governance.reject.recurrence_rate` | gauge  | % of `REJECT` findings recurring within TTL window.          |

### 1.3 Noise and Quality Metrics

| Metric                         | Type    | Description                                                        |
|--------------------------------|---------|--------------------------------------------------------------------|
| `governance.noise_ratio`       | gauge   | `INFORM`+`PROPOSE` count divided by total findings. Target < 0.4.  |
| `governance.repeated_findings` | counter | Findings matching a pattern already in memory (historical signal). |
| `governance.conflict_count`    | counter | Inter-skill conflicts surfaced per change.                         |

### 1.4 Runtime Health Metrics

| Metric                                   | Type    | Description                                      |
|------------------------------------------|---------|--------------------------------------------------|
| `runtime.aggregation.degraded`           | counter | Aggregation fell back to raw findings.           |
| `runtime.signal_processing.degraded`     | counter | Signal processing fell back.                     |
| `memory.record_invalid`                  | counter | Memory records skipped due to schema violation.  |
| `memory.record_expired`                  | counter | Memory records past TTL at read time.            |

---

## 2. Evaluation Rules

- Metrics are **trend signals**, not thresholds.
- A high `noise_ratio` does not block any change — it triggers a
  `PROPOSE` from `architecture/system-simplifier` on the meta-system.
- A low `propose.acceptance_rate` suggests skills are too noisy; the
  response is skill tuning, not enforcement changes.
- A rising `require.ignored_rate` suggests `REQUIRE` conditions are
  unactionable; the response is better-scoped conditions.

---

## 3. Hard Guarantees

1. **Metrics never enforce.** No metric can cause a `REJECT` or
   override a skill.
2. **Metrics never gate.** No aggregate count blocks evaluation.
3. **Metrics are append-only.** Emission is one-way; the telemetry
   store is not consulted during evaluation.
4. **Metrics are optional.** Removing the telemetry layer changes no
   outcome.

---

## 4. Reporting Cadence

Reporting is advisory. Suggested cadence:

- **Per change** — raw per-evaluation emission.
- **Weekly** — rolled-up trends for `noise_ratio`,
  `propose.acceptance_rate`, `conflict_count`.
- **Quarterly** — historical signal review against
  `ARCHITECTURE_BACKLOG.md`.

No automated cadence is implemented in v1; this document defines intent
for future tooling.
