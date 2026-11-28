---
name: observability-standards
description: Area — observability. Enforce trace completeness, metric cardinality, and diagnosability standards for all framework I/O operations. Activated on I/O entry points, metrics, log statements, error paths, and circuit breakers.
---

# Observability Standards

## Activation

Run on:
- New or changed I/O entry points (repository methods, cache coordinators, pipeline behaviors)
- New metrics or metric tags
- New log statements
- Error paths, circuit breakers, fallback behaviors, shadow modes

## Claude CAN

- Scan code for missing Activity spans on I/O paths
- Detect unbounded tag values in metrics
- Identify silent fallbacks without logging
- Verify log templates vs interpolation
- Check Activity naming conventions

## Claude CANNOT

- Run OpenTelemetry collectors
- Validate metric backend cardinality limits
- Execute tracing in production

## Detection Method

1. **Trigger:** Diff touches I/O methods, metrics, logs, or error handling
2. **Analysis:** Scan for missing spans, unbounded tags, silent fallbacks, interpolated logs
3. **Judgment:** Apply rules below per category
4. **Action:** REJECT violations, FLAG concerns
5. **Delegation:** None

## Hard Constraints

### Tracing

1. **Every public framework operation crossing I/O boundary emits an OpenTelemetry Activity.** No exceptions.

2. **Activity names follow `dsr.{component}.{operation}`:**
   `dsr.repository.get_by_id`, `dsr.cache.l1_lookup`, `dsr.pipeline.transaction_behavior`.

3. **Spans carry:** aggregate type, specification type, provider name, result status.
   **Spans NEVER carry:** aggregate state, full criteria, user input.

4. **Failed operations record exception via `Activity.RecordException`.**

### Metrics

5. **Tag values from bounded sets only:** provider name, result status, behavior name.
   **NEVER:** user input, aggregate IDs, raw queries, timestamps, request IDs.

6. **Tags >100 values REJECTED.** Tags >20 values require justification. Composite tags — check the product.

7. **Histograms require explicit bucket boundaries.** No defaults.

8. **New meters require justification.** Reuse `CacheMetrics`, `CardinalityTelemetry` first.

9. **Metric names follow `dsr.{component}.{metric}`.**

### Diagnosability

10. **Every fallback emits metric AND Warning log.** Silent fallbacks FORBIDDEN.

11. **Circuit breaker state transitions emit traces:** previous state, new state, reason, affected component.

12. **Shadow mode mismatches emit structured log:** spec type, criteria hash (NOT raw criteria), mismatch summary.

13. **Log levels strict:** Error (action required), Warning (degraded handled), Information (lifecycle), Debug (internal).

14. **Log messages use templates, never interpolation.**

## Veto Behavior

- REJECT I/O methods without Activity spans
- REJECT non-conforming Activity/metric names
- REJECT spans carrying aggregate state or user input
- REJECT failures without `RecordException`
- REJECT unbounded tag values
- REJECT histograms without explicit buckets
- REJECT silent fallbacks
- REJECT string interpolation in log messages
- FLAG inappropriate log levels
- FLAG high-cardinality composite tags
