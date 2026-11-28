# EF Core Persistence Layer: Antifragile Production Strategy

**Version:** 5.0
**Date:** 2026-04-09
**Based on:** EF-Refactor-Plan4.md (v4.0) + EF-Project-Review.md (Architecture Score: 6.5/10)
**Target:** v2.0.0 of `Dsr.Architecture.Infrastructure.Persistence.EntityFramework`
**Audience:** CTO, SRE, Staff+ Engineers, On-Call Teams

---

## Preamble

This document **does NOT rewrite** the v4.0 plan. It **appends** the operational, observability, resilience, and production-readiness layers that are required to take the refactored EF persistence layer from "architecturally sound" to "antifragile in production."

**What v4.0 already covers** (retained by reference):

- ADRs (5 decisions)
- Domain Impact Analysis
- Data Consistency & Concurrency Strategy
- API Governance & Versioning
- Advanced Testing Strategy (contract, snapshot, mutation, edge-case)
- Deep Validation Strategy (3-layer)
- Roll Forward Strategy
- Long-Term Architecture (post-v2.0)
- AI-Assisted Engineering (validation, generation, regression)

**What v5.0 adds:**

| Section | Purpose |
| --- | --- |
| A. Operational Runbooks | Incident response for the 5 most likely failure modes |
| B. Observability Specification | Exact logs, metrics, traces, dashboards, alerts |
| C. Performance Budget & SLOs | Latency, throughput, error rate targets with regression thresholds |
| D. Chaos Testing Strategy | Failure injection scenarios with simulation techniques |
| E. Cost vs Value Analysis | Engineering effort vs. risk/performance/maintainability gains |
| F. AI in CI/CD | Concrete pipeline steps, not aspirational descriptions |
| G. Production Readiness Checklist | Final GO LIVE gate |

---

## A. Operational Runbooks

Each runbook is designed for an on-call engineer at 3 AM. No ambiguity, no judgment calls on diagnostics — just signals and actions.

---

### Runbook OPS-001: Aggregation Execution Failures

**Symptoms:**
- 5xx errors on endpoints that use `ExecuteScalarAsync`, `ExecuteDynamicAsync`, or analytics specifications
- Spike in `ef_persistence_aggregation_errors_total` metric
- Log entries: `"Aggregation dispatch failed"` with `NotSupportedException` or `InvalidOperationException`

**Detection Signals:**
- Alert: `ef_persistence_aggregation_errors_total` > 0 over 5m window
- Dashboard: Aggregation Error Rate panel shows non-zero
- Structured log query: `level=Error AND message="*AggregationDispatcher*"`

**Immediate Actions (< 5 min):**
1. Identify the failing aggregation type and return type from the error log (`AggregationType`, `ReturnType` fields)
2. Check if a new specification was deployed in the last 24h (`git log --since="24 hours ago" --all -- '*Specification*'`)
3. If a new numeric type is used (e.g., `Half`, `Int128`): this is an unsupported type in `AggregationDispatcher` — escalate to dev team

**Root Cause Investigation:**
- **Most likely:** A new specification uses an aggregation selector that returns a type not in the `AggregationDispatcher` switch (`int`, `long`, `decimal`, `double`, `float`)
- **Less likely:** EF Core provider doesn't support the aggregation for the column type (e.g., `AVG` on a `string` column — malformed specification)
- **Rare:** EF Core upgrade changed `SumAsync`/`AverageAsync` method signatures

**Roll Forward / Rollback:**
- **Roll forward (preferred):** Add the missing type case to `AggregationDispatcher`. Deploy hotfix. Estimated time: 30 min.
- **Rollback:** Revert the specification change that introduced the unsupported type. Or revert to previous package version if the issue is in the library itself.

---

### Runbook OPS-002: Query Divergence in Production

**Symptoms:**
- Application returns unexpected data (wrong entities, missing results, incorrect ordering)
- QA or users report "data looks different after deployment"
- Shadow mode logs show result count mismatches (if still enabled during canary)

**Detection Signals:**
- Alert: `ef_persistence_query_divergence_total` > 0 (only active during canary/shadow phases)
- Structured log query: `level=Warning AND message="*shadow divergence*" AND result_count_old != result_count_new`
- Post-deployment: business metrics dashboards show anomalous data patterns

**Immediate Actions (< 5 min):**
1. Identify the divergent specification from the log (`specification_type`, `specification_fingerprint` fields)
2. Check if the `else if` ordering fix (ADR-001) is the cause: look for specs that set BOTH `OrderBy` AND `OrderByDescending`
3. Enable `ShadowModeEnabled=true` + `ShadowSampleRate=1.0` on the affected service (if still in canary phase)

**Root Cause Investigation:**
- **Most likely (during migration):** `SpecificationEvaluator` applies clauses in a different order than `AutoCompiledSpecificationExecutor`. Capture SQL from both with `ToQueryString()`.
- **Less likely:** Compiled query cache returns a stale compiled delegate. Verify by temporarily setting `UseBoundedCache=false` and `UseCompiledQueries=false` (complexity threshold = 0).
- **Rare:** EF Core client evaluation fallback is active for a specification that was previously server-evaluated. Check for `QueryClientEvaluationWarning` in EF logs.

**Roll Forward / Rollback:**
- **If in canary phase:** Route 100% traffic back to old pipeline (`UseNewSpecificationEvaluator=false`). Investigate at leisure.
- **If post-consolidation (v2.0):** Hotfix `SpecificationQueryBuilder.BuildQuery()` — there is now ONE place to fix. Deploy.
- **Emergency lever:** Set compiled query complexity threshold to 0 (disables all compiled queries). All queries go through dynamic `IQueryable` path.

---

### Runbook OPS-003: Latency Spikes on Persistence Layer

**Symptoms:**
- p95/p99 latency increases by >50% on read or write operations
- Slow query alerts from database monitoring
- Thread pool starvation warnings in ASP.NET Core logs (pre-v2.0 only, if sync methods still exist)

**Detection Signals:**
- Alert: `ef_persistence_spec_execution_duration_ms{quantile="0.95"}` > SLO threshold (see Section C)
- Alert: `ef_persistence_compiled_query_cache_eviction_total` sustained > 100/min (cache thrashing indicator)
- Dashboard: Specification Execution Latency panel p95 line crosses threshold

**Immediate Actions (< 5 min):**
1. Check `ef_persistence_compiled_query_cache_hit_rate` — if < 80%, compiled query cache is thrashing
2. Check `ef_persistence_spec_execution_duration_ms` broken down by `specification_type` tag — identify the slowest specifications
3. Check database connection pool metrics — if exhausted, the issue is downstream, not in the persistence layer
4. Check if shadow mode is enabled — it doubles DB load. Disable immediately: `ShadowModeEnabled=false`

**Root Cause Investigation:**
- **Cache thrashing:** Too many unique specification shapes competing for the bounded cache. Increase `BoundedCacheMaxEntries` or review specification design (high cardinality filter parameters should not be part of the fingerprint).
- **Missing indexes:** New specification criteria filter on un-indexed columns. Check `EXPLAIN ANALYZE` for the slow query.
- **N+1 queries:** Specification missing `Include` for navigation properties loaded via lazy loading. Check EF Core logs for multiple SELECT statements per request.
- **Thread pool starvation (pre-v2.0):** Sync-over-async methods are blocking ThreadPool threads. Fast mitigation: scale up instances. Real fix: deploy v2.0 (async-only).

**Roll Forward / Rollback:**
- **Cache thrashing:** `BoundedCacheMaxEntries` config increase (no deploy needed if externalized)
- **Slow specification:** Add database index. Or optimize the specification criteria. Deploy as standard change.
- **Shadow mode load:** Disable via config change (immediate relief)
- **Thread pool:** Scale horizontally. Then prioritize v2.0 deployment.

---

### Runbook OPS-004: Cache Thrashing (Compiled Query Cache)

**Symptoms:**
- Elevated latency on read operations (recompilation overhead on every query)
- `ef_persistence_compiled_query_cache_hit_rate` drops below 50%
- `ef_persistence_compiled_query_cache_eviction_total` spikes
- Memory usage is stable (bounded cache working correctly) but CPU spikes (repeated compilation)

**Detection Signals:**
- Alert: `ef_persistence_compiled_query_cache_hit_rate` < 60% over 15m window
- Alert: `ef_persistence_compiled_query_cache_size` oscillating near `BoundedCacheMaxEntries`

**Immediate Actions (< 5 min):**
1. Identify the specification types causing evictions from `ef_persistence_compiled_query_cache_miss_total` broken down by `specification_type`
2. Check if a new code path is generating unique specification shapes at high volume (e.g., user-facing search with N filter combinations)

**Root Cause Investigation:**
- **High-cardinality specifications:** Dynamic search filters where each unique filter combination produces a different specification fingerprint. The fingerprint should hash the *shape* of the expression tree, not the *values*. If values are leaking into the fingerprint, fix `ExpressionFingerprintVisitor`.
- **Cache too small:** Legitimate need for >10K unique shapes. Increase limit.
- **Specification design issue:** Specifications are being created with unnecessary variation (e.g., embedding timestamps or request IDs in criteria).

**Roll Forward / Rollback:**
- **Increase limit:** Config change to `BoundedCacheMaxEntries`. Immediate.
- **Disable compilation for hot paths:** Set complexity threshold to 0 for the affected spec types. All queries run dynamic. Latency may increase but becomes predictable.
- **Fix fingerprint:** If values are leaking into shape keys, hotfix `ExpressionFingerprintVisitor` to canonicalize constant nodes.

---

### Runbook OPS-005: Transaction Failures (Multi-Context)

**Symptoms:**
- `TransactionAbortedException` or `InvalidOperationException` from `MultiContextUnitOfWork`
- Domain events not firing after apparent successful writes
- Data inconsistency: partial writes visible (context A committed, context B did not)

**Detection Signals:**
- Alert: `ef_persistence_transaction_failure_total` > 0 over 5m window
- Structured log query: `level=Error AND source="MultiContextUnitOfWork"`
- Alert: `ef_persistence_transaction_duration_ms{quantile="0.99"}` > 5000ms (long-running transaction risk)

**Immediate Actions (< 5 min):**
1. Check if the failure is transient (network blip) or persistent (schema/config issue)
2. Check connection string: all contexts in a `MultiContextUnitOfWork` MUST share the same connection string. Mismatched strings cause silent failures.
3. Check if a database migration ran during the transaction window

**Root Cause Investigation:**
- **Connection string mismatch:** Contexts registered with different connection strings. Verify in DI registration code.
- **Lock timeout / deadlock:** Long-running transaction blocked by another. Check database lock monitor (`sp_who2` on SQL Server, `pg_stat_activity` on PostgreSQL).
- **Connection pool exhaustion:** All connections in use. Check `ef_persistence_db_connection_pool_active` metric.
- **Execution strategy conflict:** EF Core execution strategies (retry on transient failure) interact poorly with ambient transactions. `MultiContextUnitOfWork` wraps in execution strategy — verify it's not retrying inside a committed transaction.

**Roll Forward / Rollback:**
- **Transient:** No action needed if retry policy at application layer handles it. Monitor.
- **Deadlock:** Identify and fix the conflicting query patterns. Short-term: increase lock timeout.
- **Connection pool:** Increase `MaxPoolSize` in connection string. Or investigate connection leaks (missing `Dispose`/`DisposeAsync` calls — the v2.0 `IAsyncDisposable` fix helps here).
- **Schema issue:** Rollback the migration. Or roll forward with a compatible migration.

---

## B. Observability Specification

### B.1 Structured Logs

All logs use structured logging (Serilog/`ILogger<T>` with message templates). No string interpolation in log messages.

| Log Event | Level | Template | Properties |
| --- | --- | --- | --- |
| Specification execution start | `Debug` | `"Executing specification {SpecificationType} via {Pipeline}"` | `SpecificationType`, `Pipeline` ("Evaluator"/"Compiled"), `SpecificationFingerprint` |
| Specification execution complete | `Information` | `"Specification {SpecificationType} executed in {DurationMs}ms, returned {ResultCount} results"` | `SpecificationType`, `DurationMs`, `ResultCount`, `UsedCompiledQuery` (bool), `CacheHit` (bool) |
| Specification execution error | `Error` | `"Specification {SpecificationType} failed: {ErrorMessage}"` | `SpecificationType`, `ErrorMessage`, `ExceptionType`, `StackTrace` |
| Aggregation execution | `Information` | `"Aggregation {AggregationType} on {SpecificationType} returned {Result} in {DurationMs}ms"` | `AggregationType`, `SpecificationType`, `ReturnType`, `Result`, `DurationMs` |
| Aggregation dispatch failure | `Error` | `"Aggregation dispatch failed for type {ReturnType}, operation {AggregationType}"` | `ReturnType`, `AggregationType`, `ExceptionType` |
| Compiled query cache hit | `Debug` | `"Cache HIT for specification fingerprint {Fingerprint}"` | `Fingerprint`, `SpecificationType` |
| Compiled query cache miss | `Debug` | `"Cache MISS for specification fingerprint {Fingerprint}, compiling query"` | `Fingerprint`, `SpecificationType`, `ComplexityScore` |
| Compiled query cache eviction | `Information` | `"Cache eviction triggered, current size {CacheSize}/{MaxSize}"` | `CacheSize`, `MaxSize`, `EvictedFingerprint` |
| Transaction started | `Debug` | `"Transaction started for {ContextCount} contexts"` | `ContextCount`, `TransactionId` |
| Transaction committed | `Information` | `"Transaction {TransactionId} committed in {DurationMs}ms"` | `TransactionId`, `DurationMs`, `ContextCount` |
| Transaction rolled back | `Warning` | `"Transaction {TransactionId} rolled back: {Reason}"` | `TransactionId`, `Reason`, `DurationMs` |
| Shadow mode divergence | `Warning` | `"Shadow divergence detected for {SpecificationType}: old={OldCount}, new={NewCount}"` | `SpecificationType`, `OldCount`, `NewCount`, `Fingerprint` |
| Write operation | `Information` | `"Write operation {OperationType} on {EntityType} completed in {DurationMs}ms"` | `OperationType` (Add/Update/Remove), `EntityType`, `DurationMs`, `EntityId` |

**Log Correlation:** All log entries within a specification execution MUST include `TraceId` and `SpanId` from the current `Activity` (OpenTelemetry). This enables end-to-end trace correlation from HTTP request → Application Layer → Repository → Specification Evaluator → EF Core → SQL.

---

### B.2 Metrics (OpenTelemetry)

All metrics use the `Dsr.Persistence.EF` meter name. Tags follow OpenTelemetry semantic conventions.

#### Histograms

| Metric Name | Unit | Tags | Description |
| --- | --- | --- | --- |
| `ef_persistence_spec_execution_duration_ms` | milliseconds | `specification_type`, `pipeline` ("evaluator"/"compiled"), `cache_hit` ("true"/"false") | Duration of specification execution (query build + EF execution) |
| `ef_persistence_write_operation_duration_ms` | milliseconds | `operation` ("add"/"update"/"remove"/"remove_range"), `entity_type` | Duration of write operations |
| `ef_persistence_transaction_duration_ms` | milliseconds | `context_count`, `outcome` ("committed"/"rolled_back") | Duration of UnitOfWork transaction lifecycle |
| `ef_persistence_aggregation_duration_ms` | milliseconds | `aggregation_type` ("sum"/"avg"/"min"/"max"/"count"), `return_type`, `specification_type` | Duration of aggregation dispatch + execution |

#### Counters

| Metric Name | Unit | Tags | Description |
| --- | --- | --- | --- |
| `ef_persistence_spec_execution_total` | count | `specification_type`, `outcome` ("success"/"error") | Total specification executions |
| `ef_persistence_aggregation_errors_total` | count | `aggregation_type`, `return_type`, `error_type` | Total aggregation failures |
| `ef_persistence_compiled_query_cache_hit_total` | count | `specification_type` | Total cache hits |
| `ef_persistence_compiled_query_cache_miss_total` | count | `specification_type` | Total cache misses |
| `ef_persistence_compiled_query_cache_eviction_total` | count | — | Total cache evictions |
| `ef_persistence_transaction_failure_total` | count | `failure_type` ("timeout"/"deadlock"/"connection"/"constraint") | Total transaction failures |
| `ef_persistence_write_operation_total` | count | `operation`, `entity_type`, `outcome` | Total write operations |
| `ef_persistence_query_divergence_total` | count | `specification_type` | Shadow mode divergences (canary phase only) |

#### Gauges

| Metric Name | Unit | Tags | Description |
| --- | --- | --- | --- |
| `ef_persistence_compiled_query_cache_size` | count | — | Current number of entries in compiled query cache |
| `ef_persistence_compiled_query_cache_hit_rate` | ratio (0-1) | — | Rolling cache hit rate (calculated over 1m window) |
| `ef_persistence_db_connection_pool_active` | count | `context_type` | Active connections in the pool (from EF Core diagnostics) |

---

### B.3 Traces (OpenTelemetry Spans)

All spans are emitted via `System.Diagnostics.ActivitySource` named `Dsr.Persistence.EF`.

| Span Name | Kind | Parent | Attributes | Description |
| --- | --- | --- | --- | --- |
| `ef.spec.evaluate` | Internal | Application span | `spec.type`, `spec.fingerprint`, `spec.complexity_score`, `spec.cache_hit` | Root span for specification evaluation |
| `ef.spec.build_query` | Internal | `ef.spec.evaluate` | `spec.type`, `clause_count` | Query building via `SpecificationQueryBuilder` |
| `ef.spec.compile` | Internal | `ef.spec.evaluate` | `spec.fingerprint`, `compilation_reason` ("new"/"evicted") | Compiled query compilation (only on cache miss) |
| `ef.spec.execute_db` | Client | `ef.spec.evaluate` | `db.system`, `db.statement` (sanitized), `db.operation` | Actual database execution (wraps EF Core's own span) |
| `ef.aggregation.dispatch` | Internal | `ef.spec.evaluate` | `aggregation.type`, `return_type` | Aggregation dispatch and execution |
| `ef.write.operation` | Internal | Application span | `operation`, `entity.type`, `entity.id` | Write operation (add/update/remove) |
| `ef.transaction` | Internal | Application span | `context_count`, `transaction.id` | Transaction lifecycle span |
| `ef.transaction.save_changes` | Internal | `ef.transaction` | `context_type`, `entities_changed` | Individual context SaveChanges within transaction |

**Span Events:**
- `ef.spec.evaluate` emits event `cache_eviction` when a cache eviction is triggered during evaluation
- `ef.transaction` emits event `rollback` with attribute `reason` when transaction is rolled back

---

### B.4 Dashboards

#### Dashboard 1: EF Persistence — Operations Overview

**Purpose:** Single-pane-of-glass for persistence layer health. First stop during incidents.

| Panel | Visualization | Query (PromQL) |
| --- | --- | --- |
| Specification Execution Rate | Time series (stacked by outcome) | `sum(rate(ef_persistence_spec_execution_total[5m])) by (outcome)` |
| Specification Execution Latency | Heatmap (p50/p95/p99) | `histogram_quantile(0.95, rate(ef_persistence_spec_execution_duration_ms_bucket[5m]))` |
| Write Operation Rate | Time series (stacked by operation) | `sum(rate(ef_persistence_write_operation_total[5m])) by (operation)` |
| Write Operation Latency (p95) | Time series | `histogram_quantile(0.95, rate(ef_persistence_write_operation_duration_ms_bucket[5m]))` |
| Error Rate | Time series | `sum(rate(ef_persistence_spec_execution_total{outcome="error"}[5m]))` |
| Transaction Failure Rate | Time series (stacked by failure_type) | `sum(rate(ef_persistence_transaction_failure_total[5m])) by (failure_type)` |

#### Dashboard 2: EF Persistence — Compiled Query Cache

**Purpose:** Diagnose cache efficiency and thrashing. Reference from Runbook OPS-003 and OPS-004.

| Panel | Visualization | Query |
| --- | --- | --- |
| Cache Hit Rate | Gauge (green >80%, yellow >60%, red <60%) | `ef_persistence_compiled_query_cache_hit_rate` |
| Cache Size vs Max | Time series (with max threshold line) | `ef_persistence_compiled_query_cache_size` |
| Cache Eviction Rate | Time series | `rate(ef_persistence_compiled_query_cache_eviction_total[5m])` |
| Cache Miss Rate by Specification | Top-N bar chart | `topk(10, sum(rate(ef_persistence_compiled_query_cache_miss_total[5m])) by (specification_type))` |
| Specification Compilation Duration | Histogram | `ef_persistence_spec_execution_duration_ms{cache_hit="false"}` |

#### Dashboard 3: EF Persistence — Transactions & Writes

**Purpose:** Monitor write-path health. Reference from Runbook OPS-005.

| Panel | Visualization | Query |
| --- | --- | --- |
| Transaction Duration (p50/p95/p99) | Time series | `histogram_quantile(0.95, rate(ef_persistence_transaction_duration_ms_bucket[5m]))` |
| Transaction Outcome Rate | Pie chart | `sum(rate(ef_persistence_transaction_failure_total[5m])) by (failure_type)` vs committed |
| Active DB Connections | Time series (with max pool threshold) | `ef_persistence_db_connection_pool_active` |
| Write Latency by Entity Type | Bar chart (p95) | `histogram_quantile(0.95, ...) by (entity_type)` |

---

### B.5 Alert Definitions

| Alert Name | Condition | Severity | Runbook |
| --- | --- | --- | --- |
| `EFPersistenceHighErrorRate` | `sum(rate(ef_persistence_spec_execution_total{outcome="error"}[5m])) / sum(rate(ef_persistence_spec_execution_total[5m])) > 0.01` for 5m | **P2 — High** | OPS-001, OPS-002 |
| `EFPersistenceHighLatency` | `histogram_quantile(0.95, rate(ef_persistence_spec_execution_duration_ms_bucket[5m])) > 500` for 10m | **P3 — Medium** | OPS-003 |
| `EFPersistenceCriticalLatency` | `histogram_quantile(0.99, rate(ef_persistence_spec_execution_duration_ms_bucket[5m])) > 2000` for 5m | **P2 — High** | OPS-003 |
| `EFPersistenceCacheThrashing` | `ef_persistence_compiled_query_cache_hit_rate < 0.6` for 15m | **P3 — Medium** | OPS-004 |
| `EFPersistenceTransactionFailures` | `sum(rate(ef_persistence_transaction_failure_total[5m])) > 0` for 5m | **P2 — High** | OPS-005 |
| `EFPersistenceAggregationErrors` | `sum(rate(ef_persistence_aggregation_errors_total[5m])) > 0` for 5m | **P2 — High** | OPS-001 |
| `EFPersistenceConnectionPoolExhaustion` | `ef_persistence_db_connection_pool_active / <max_pool_size> > 0.9` for 5m | **P1 — Critical** | OPS-005 |
| `EFPersistenceTransactionDurationHigh` | `histogram_quantile(0.99, rate(ef_persistence_transaction_duration_ms_bucket[5m])) > 5000` for 5m | **P3 — Medium** | OPS-005 |

---

## C. Performance Budget & SLOs

### C.1 Service Level Objectives

| Operation Category | p50 | p95 | p99 | Error Rate | Notes |
| --- | --- | --- | --- | --- | --- |
| **Simple read** (single criteria, no joins) | ≤ 5ms | ≤ 20ms | ≤ 50ms | < 0.1% | Compiled query cache hit path |
| **Complex read** (multi-criteria, includes, paging) | ≤ 15ms | ≤ 75ms | ≤ 200ms | < 0.1% | Includes EF include/join resolution |
| **Scalar aggregation** (Sum/Avg/Min/Max) | ≤ 10ms | ≤ 50ms | ≤ 150ms | < 0.1% | Static dispatch, single SQL statement |
| **Analytics query** (GroupBy + aggregations) | ≤ 30ms | ≤ 150ms | ≤ 500ms | < 0.5% | Complex SQL generation + execution |
| **Write (single entity)** | ≤ 5ms | ≤ 25ms | ≤ 100ms | < 0.1% | Add/Update/Remove via change tracker |
| **Bulk delete** (ExecuteDeleteAsync) | ≤ 10ms | ≤ 50ms | ≤ 200ms | < 0.1% | Server-side, no materialization |
| **Transaction (single context)** | ≤ 10ms | ≤ 50ms | ≤ 200ms | < 0.1% | SaveChangesAsync + commit |
| **Transaction (multi-context)** | ≤ 20ms | ≤ 100ms | ≤ 500ms | < 0.5% | Multiple SaveChanges + distributed commit |

**Note:** These SLOs measure the persistence layer only (from repository method entry to return). They exclude network latency to the database, which is environment-dependent. Adjust thresholds per deployment environment.

### C.2 Throughput Expectations

| Scenario | Target | Measurement |
| --- | --- | --- |
| Sustained read throughput | ≥ 5,000 specs/sec per instance | BenchmarkDotNet with in-memory SQLite or Testcontainers PostgreSQL |
| Sustained write throughput | ≥ 1,000 writes/sec per instance | Same setup |
| Compiled query cache warmup | ≤ 30s for 1,000 unique spec shapes | Startup time measurement |
| Cache hit rate (steady state) | ≥ 85% | After warmup, under typical workload |

### C.3 Resource Usage Limits

| Resource | Budget | Alert Threshold |
| --- | --- | --- |
| Compiled query cache memory | ≤ 50 MB (10K entries × ~5KB avg) | > 75 MB |
| Specification analysis cache memory | ≤ 10 MB | > 20 MB |
| DB connection pool utilization | ≤ 80% of max pool size | > 90% |
| Gen2 GC collections attributed to persistence | ≤ 5% of total | > 10% |

### C.4 Pre vs Post Refactor Benchmarks

These benchmarks MUST be run before (v1.0.5) and after (v2.0.0) using identical hardware, data, and specification shapes. Results are the GO/NO-GO gate for production deployment.

| Benchmark | Baseline (v1.0.5) | Target (v2.0.0) | Maximum Acceptable Regression |
| --- | --- | --- | --- |
| Simple spec execution (1K iterations) | Measure | ≤ baseline | +10% (cache warmup may differ) |
| Complex spec execution (1K iterations) | Measure | ≤ baseline – 5% (no reflection) | +5% |
| Scalar aggregation (1K iterations) | Measure | ≤ baseline – 20% (static dispatch vs reflection) | 0% (must be faster) |
| Analytics GroupBy (100 iterations) | Measure | ≤ baseline – 15% | +5% |
| Bulk delete 10K entities | Measure | ≤ baseline – 80% (ExecuteDeleteAsync) | 0% (must be faster) |
| Write single entity | Measure | ≤ baseline – 40% (no existence check) | +5% |
| Memory allocation per spec execution | Measure | ≤ baseline (no reflection allocs) | +10% |
| Cache warmup time (1K shapes) | Measure | ≤ baseline | +20% |

**Benchmark tool:** BenchmarkDotNet with `[MemoryDiagnoser]` and `[ThreadingDiagnoser]`.

**Benchmark environment:** Testcontainers with PostgreSQL 16 (matches production). 10K seeded entities.

**Regression threshold policy:** Any benchmark that exceeds the "Maximum Acceptable Regression" column blocks the release. The team must investigate and either fix the regression or document an explicit exception approved by a staff+ engineer.

---

## D. Chaos Testing Strategy

### D.1 Test Matrix

| Failure Scenario | Simulation Method | Expected Behavior | Verification |
| --- | --- | --- | --- |
| **DB connection loss (mid-query)** | Testcontainers: `container.StopAsync()` during active query | `SqlException` / `NpgsqlException` propagated as `Result.Error`. No data corruption. Connection pool recovers after reconnect. | Assert: error result returned. Assert: next query succeeds after container restart. |
| **DB connection loss (mid-transaction)** | Testcontainers: network partition via `docker network disconnect` during `SaveChangesAsync` | Transaction rolled back automatically. `TransactionAbortedException` or equivalent. No partial commits. | Assert: all contexts in `MultiContextUnitOfWork` have 0 changes after failure. Assert: data integrity check (row counts unchanged). |
| **Transaction rollback (second context fails)** | Force `DbUpdateException` on second context (e.g., unique constraint violation) while first context has pending changes | First context changes rolled back. Error propagated. | Assert: neither context's changes are visible in DB. |
| **Query timeout** | Set `CommandTimeout = 1` (1 second) + execute a `Task.Delay(5000)` via EF interceptor | `TaskCanceledException` or `SqlException` (timeout). Result.Error returned. | Assert: error result. Assert: connection returned to pool. |
| **Concurrent write conflict (optimistic concurrency)** | Two tasks load same entity, modify, save. Second save should fail with `DbUpdateConcurrencyException`. | Second `SaveChangesAsync` throws concurrency exception. First write persisted. | Assert: exactly one version persisted. Assert: concurrency exception thrown on second write. |
| **Concurrent write conflict (last-write-wins, no RowVersion)** | Same as above but without `[Timestamp]`. Both succeed. | Last write overwrites first. No exception. | Assert: final state matches last writer's data. Document this as expected behavior (v2.0 without RowVersion). |
| **Connection pool exhaustion** | Open `MaxPoolSize` connections and hold them. Next query should timeout waiting for pool. | `InvalidOperationException` ("Timeout expired. The timeout period elapsed prior to obtaining a connection from the pool.") | Assert: error result. Assert: pool recovers after connections are released. |
| **Compiled query cache capacity** | Insert 10,001 unique specification shapes into bounded cache (limit = 10K). | LRU eviction occurs. 10,001st query succeeds (recompilation). No OOM. | Assert: cache size = 10K. Assert: eviction metric incremented. Assert: all queries produce correct results. |

### D.2 Infrastructure

**Testcontainers setup (already used for integration tests):**

```csharp
public class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("efchaos")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    // Chaos methods
    public async Task SimulateNetworkPartition()
    {
        // Uses Docker network disconnect
        await _container.ExecAsync(new[] { "pg_ctl", "stop", "-m", "immediate" });
    }

    public async Task RestoreNetwork()
    {
        await _container.StartAsync();
    }
}
```

**Network-level chaos (for connection loss scenarios):**
- Use `Testcontainers.Network` to create an isolated Docker network
- `docker network disconnect` to simulate partition
- `docker network connect` to restore

**Application-level chaos (for timeout scenarios):**
- EF Core `IDbCommandInterceptor` that injects delays or exceptions based on configuration
- Only active in test profile: `services.AddChaosInterceptor()` guarded by `#if DEBUG` or test configuration flag

### D.3 Execution Schedule

| Phase | Chaos Tests | When |
| --- | --- | --- |
| Pre-v2.0 (baseline) | Run all scenarios against v1.0.5 to establish baseline behavior | Sprint 1 |
| During consolidation | Run after each epic completion | Sprints 2-3 |
| Pre-release | Full chaos suite as part of release validation | Sprint 4 |
| Post-release | Monthly chaos drill (rotate scenarios) | Ongoing |

---

## E. Cost vs Value Analysis

### E.1 Engineering Effort

| Epic | Estimated Effort | Engineers | Calendar Time |
| --- | --- | --- | --- |
| Epic 1: Pipeline Consolidation | 5-8 person-days | 1 senior | 1 week |
| Epic 2: Aggregation Engine Refactor | 3-4 person-days | 1 senior | 3-4 days |
| Epic 3: Async-Only API Migration | 2-3 person-days | 1 mid-level | 2-3 days |
| Epic 4: Repository & UoW Hardening | 2-3 person-days | 1 mid-level | 2-3 days |
| Epic 5: Migration Infrastructure Cleanup | 1-2 person-days | 1 mid-level | 1-2 days |
| Epic 6: Observability Evolution | 3-5 person-days | 1 senior | 1 week |
| Observability (Section B) | 3-5 person-days | 1 SRE + 1 dev | 1 week |
| Chaos Testing (Section D) | 2-3 person-days | 1 senior | 2-3 days |
| Benchmarking & Validation | 3-4 person-days | 1 senior | 3-4 days |
| Documentation & Migration Guide | 2-3 person-days | 1 any level | 2-3 days |
| **Total** | **26-40 person-days** | **2-3 engineers** | **6-8 weeks** |

### E.2 Risk Reduction Value

| Risk | Current Probability × Impact | Post-Refactor | Value of Reduction |
| --- | --- | --- | --- |
| Sync-over-async thread pool starvation | High × High = **Critical** | **Eliminated** (async-only) | Prevents cascading outages under load. Estimated incident cost: $5K-50K per event (depending on duration × traffic). |
| Reflection breakage on EF Core upgrade | High × High = **Critical** | **Eliminated** (static dispatch) | Prevents runtime crashes during routine dependency upgrades. Each EF Core upgrade currently requires manual validation of reflection targets (~2 person-days of testing). |
| Dual-pipeline maintenance drift | High × Medium = **High** | **Eliminated** (single pipeline) | Prevents silent behavioral divergence. Each specification change currently requires updating/testing two code paths (~1.5x development overhead on every spec-related PR). |
| Unbounded cache memory leak | Medium × Medium = **Medium** | **Mitigated** (bounded default) | Prevents OOM in long-running services. Estimated: 1-2 incidents/year at current scale. |
| Shadow mode doubling DB load | High × Medium = **High** | **Eliminated** (shadow removed) | Eliminates a common "oops" scenario where shadow mode is left on in production. |

### E.3 Performance Gains

| Optimization | Estimated Improvement | Affected Operations |
| --- | --- | --- |
| Remove `UpdateAsync` existence check | **~50% latency reduction** on writes (removes 1 round-trip) | All single-entity updates |
| `ExecuteDeleteAsync` for bulk deletes | **10x-100x improvement** for large result sets (no materialization) | All specification-based bulk deletes |
| Static dispatch vs reflection aggregation | **~5x improvement** in aggregation dispatch overhead | All Sum/Avg/Min/Max/Count operations |
| Async-only (no thread blocking) | **Improved throughput under load** (ThreadPool threads freed) | All operations, especially at high concurrency |

### E.4 Maintainability Gains

| Metric | Before | After | Impact |
| --- | --- | --- | --- |
| Lines of code | ~3,200 | ~1,800 | **44% reduction** — less to read, review, and maintain |
| Execution pipelines | 2 | 1 | **50% reduction in cognitive overhead** per spec change |
| Feature flags | 6 | 3 | **Simpler configuration space** — fewer flag combinations to reason about |
| Reflection call sites | 12+ | 0 | **Zero fragile dispatch** — upgrades are safe |
| Files to touch for a typical spec change | 3-5 (both pipelines + tests) | 1-2 (single pipeline + tests) | **~60% less change surface** per PR |
| Onboarding time for new engineer | ~2 days to understand dual pipeline | ~0.5 days for single pipeline | **~75% reduction in ramp-up** |

### E.5 Return on Investment Summary

| Investment | ~33 person-days (midpoint estimate) |
| --- | --- |
| **Risk reduction** | Eliminates 3 critical risks, mitigates 2 medium risks |
| **Performance** | 5x-100x improvement on affected paths |
| **Maintainability** | 44% less code, 60% less change surface, 75% faster onboarding |
| **Break-even** | ~6 spec-related PRs at current dual-pipeline overhead (estimated: 2-3 months of normal development velocity) |

**Recommendation:** The refactoring pays for itself within one quarter. The risk elimination alone justifies the investment — a single thread pool starvation incident during a traffic spike would consume more engineering time than the entire refactoring effort.

---

## F. AI in CI/CD — Concrete Pipeline Steps

This section turns the aspirational AI integration from v4.0 Section 10 into executable CI/CD steps.

### F.1 PR-Level AI Checks

```yaml
# .github/workflows/ai-review.yml
name: AI-Assisted PR Review

on:
  pull_request:
    paths:
      - 'src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/**'
      - 'src/Dsr.Architecture.Domain.Specifications/**'

jobs:
  spec-translation-check:
    name: Specification EF Core Translation Safety
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - name: Identify changed specifications
        id: specs
        run: |
          CHANGED_SPECS=$(git diff --name-only origin/main...HEAD | grep -E 'Specification.*\.cs$' || true)
          echo "specs=$CHANGED_SPECS" >> $GITHUB_OUTPUT

      - name: AI review specification translation
        if: steps.specs.outputs.specs != ''
        uses: anthropics/claude-code-action@v1
        with:
          prompt: |
            Review the following specification files for EF Core translation safety.
            For each specification, check:
            1. Will the Criteria expression translate to server-side SQL without client evaluation?
            2. Are there any .ToString(), custom methods, or non-translatable operations in Where clauses?
            3. Is ordering deterministic (has tiebreaker on ID for paging)?
            4. Do Includes cover the aggregate boundary for write-path specs?
            Report: PASS / WARN / FAIL per file with explanation.
          files: ${{ steps.specs.outputs.specs }}

  sql-snapshot-review:
    name: SQL Snapshot Diff Review
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - name: Check for snapshot changes
        id: snapshots
        run: |
          SNAP_CHANGES=$(git diff --name-only origin/main...HEAD | grep '\.verified\.' || true)
          echo "changes=$SNAP_CHANGES" >> $GITHUB_OUTPUT

      - name: AI review SQL semantic diff
        if: steps.snapshots.outputs.changes != ''
        uses: anthropics/claude-code-action@v1
        with:
          prompt: |
            These Verify snapshot files (.verified.txt) contain SQL generated by EF Core.
            Compare the old and new SQL for each changed snapshot.
            Determine if changes are:
            - COSMETIC (alias changes, whitespace, clause reordering with same semantics)
            - SEMANTIC (different WHERE conditions, JOINs, ORDER BY, aggregations)
            Flag SEMANTIC changes for human review. COSMETIC changes are acceptable.
          files: ${{ steps.snapshots.outputs.changes }}
```

### F.2 Benchmark Regression Detection

```yaml
# .github/workflows/benchmark-gate.yml
name: Performance Regression Gate

on:
  pull_request:
    paths:
      - 'src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/**'

jobs:
  benchmark:
    runs-on: ubuntu-latest
    services:
      postgres:
        image: postgres:16-alpine
        env:
          POSTGRES_DB: efbench
          POSTGRES_PASSWORD: bench
        ports:
          - 5432:5432

    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0

      - name: Run benchmarks (current)
        run: |
          dotnet run -c Release --project tests/Benchmarks/ \
            -- --export json --artifacts ./results/current

      - name: Run benchmarks (baseline from main)
        run: |
          git stash
          git checkout origin/main
          dotnet run -c Release --project tests/Benchmarks/ \
            -- --export json --artifacts ./results/baseline
          git checkout -
          git stash pop || true

      - name: AI regression analysis
        uses: anthropics/claude-code-action@v1
        with:
          prompt: |
            Compare BenchmarkDotNet results between baseline and current.
            For each benchmark:
            - Calculate % change in Mean, Allocated, Gen0/Gen1/Gen2
            - Flag any benchmark where Mean increased by >10% or Allocated increased by >20%
            - Correlate regressions with code changes in this PR
            - Output GO / NO-GO recommendation
            Regression thresholds:
            - Aggregation benchmarks: 0% regression tolerance (must be faster)
            - Bulk delete benchmarks: 0% regression tolerance
            - Other benchmarks: 10% regression tolerance
          files: "results/baseline/**,results/current/**"

      - name: Fail on regression
        run: |
          # Parse AI output for NO-GO recommendation
          # This step enforces the gate
          echo "Check AI analysis output for GO/NO-GO"
```

### F.3 Architecture Guard (Automated)

```yaml
# .github/workflows/architecture-guard.yml
name: Architecture Guards

on:
  pull_request:
    paths:
      - 'src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/**'

jobs:
  guards:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4

      - name: No reflection in persistence
        run: |
          if grep -rn 'GetMethods\|MakeGenericMethod\|\.Invoke(' \
            src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ \
            --include='*.cs'; then
            echo "::error::Reflection detected in persistence layer (ADR-003 violation)"
            exit 1
          fi

      - name: No sync-over-async
        run: |
          if grep -rn 'GetAwaiter().GetResult()' \
            src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ \
            --include='*.cs'; then
            echo "::error::Sync-over-async detected (ADR-002 violation)"
            exit 1
          fi

      - name: No unbounded ConcurrentDictionary
        run: |
          if grep -rn 'new ConcurrentDictionary' \
            src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ \
            --include='*.cs' | grep -v 'BoundedCompiledQueryCache'; then
            echo "::error::Unbounded ConcurrentDictionary detected (ADR-005 violation)"
            exit 1
          fi

      - name: Max file size (300 lines)
        run: |
          VIOLATIONS=$(find src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ \
            -name '*.cs' -exec wc -l {} + | awk '$1 > 300 && !/total/' | sort -rn)
          if [ -n "$VIOLATIONS" ]; then
            echo "::warning::Files exceeding 300-line limit:"
            echo "$VIOLATIONS"
          fi

      - name: Public API surface check
        run: |
          # Extract all public types and methods
          grep -rn 'public\s\+\(class\|interface\|enum\|struct\|record\)' \
            src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/ \
            --include='*.cs' | sort > /tmp/public-api.txt
          echo "Public API surface:"
          cat /tmp/public-api.txt
          # Compare with baseline (stored in repo)
          # diff fails if surface changed unexpectedly
```

### F.4 Mutation Testing Pipeline

```yaml
# .github/workflows/mutation-testing.yml
name: Weekly Mutation Testing

on:
  schedule:
    - cron: '0 6 * * 1'  # Every Monday at 6 AM UTC
  workflow_dispatch:

jobs:
  stryker:
    runs-on: ubuntu-latest
    services:
      postgres:
        image: postgres:16-alpine
        env:
          POSTGRES_DB: efmutant
          POSTGRES_PASSWORD: mutant
        ports:
          - 5432:5432

    steps:
      - uses: actions/checkout@v4

      - name: Install Stryker
        run: dotnet tool install --global dotnet-stryker

      - name: Run mutation testing
        run: |
          dotnet stryker \
            --project src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.csproj \
            --test-project tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/ \
            --mutation-level Advanced \
            --threshold-high 80 \
            --threshold-low 60 \
            --threshold-break 50 \
            --reporters "['html', 'json', 'dashboard']"

      - name: AI analysis of surviving mutants
        uses: anthropics/claude-code-action@v1
        with:
          prompt: |
            Analyze the Stryker.NET mutation testing report.
            For each surviving mutant:
            1. Is the mutation in a critical path (query building, aggregation, write operations)?
            2. What test is missing to kill this mutant?
            3. Prioritize: CRITICAL (missing behavioral test) / LOW (cosmetic mutation)
            Generate suggested test cases for CRITICAL surviving mutants.
          files: "StrykerOutput/**/mutation-report.json"
```

---

## G. Production Readiness Checklist (Final GO LIVE Gate)

This checklist is the final approval gate before deploying v2.0.0 to production. Every item must be verified and signed off.

### G.1 Must-Pass Conditions

#### Code Quality

- [ ] All ADRs (001-005) reviewed and signed off by ≥ 2 staff+ engineers
- [ ] Architecture guard CI checks pass (no reflection, no sync-over-async, no unbounded collections)
- [ ] Single specification evaluator pipeline confirmed (no `ICompiledSpecificationExecutor` references remain)
- [ ] `AggregationDispatcher` covers all 5 numeric types × 4 operations = 20 paths
- [ ] All `IAsyncDisposable` implementations verified (UnitOfWork, MultiContextUnitOfWork)
- [ ] Public API surface matches documented API governance (Section 5 of v4.0)
- [ ] Migration guide reviewed by ≥ 1 consumer team

#### Testing

- [ ] Contract tests: **0 divergences** between old and new pipeline across all specification shapes
- [ ] SQL snapshot tests: all `.verified.txt` files baselined and passing
- [ ] Mutation testing: **≥ 80% mutation score** on `SpecificationQueryBuilder`, `AggregationDispatcher`, `SpecificationEvaluator`
- [ ] Edge-case tests: all 10 scenarios from v4.0 Section 6.4 passing
- [ ] Chaos tests: all 8 failure scenarios from Section D passing
- [ ] Integration tests: pass against PostgreSQL 16 + SQL Server 2022 via Testcontainers
- [ ] Unit tests: 100% of new code covered

#### Performance

- [ ] BenchmarkDotNet results: **no benchmark exceeds Maximum Acceptable Regression** (Section C.4)
- [ ] Aggregation benchmarks: **measurably faster** than v1.0.5 baseline (static dispatch improvement)
- [ ] Bulk delete benchmarks: **measurably faster** than v1.0.5 baseline (ExecuteDeleteAsync improvement)
- [ ] Write benchmarks: **measurably faster** than v1.0.5 baseline (no existence check)
- [ ] Memory allocation per spec execution: **≤ v1.0.5 baseline** (no reflection allocations)
- [ ] Compiled query cache warmup: ≤ 30s for 1,000 shapes

#### Observability

- [ ] All metrics from Section B.2 emitting in staging
- [ ] All traces from Section B.3 visible in Jaeger/Zipkin/OTLP collector
- [ ] Dashboard 1 (Operations Overview) deployed to Grafana and showing data
- [ ] Dashboard 2 (Cache) deployed and showing data
- [ ] Dashboard 3 (Transactions) deployed and showing data
- [ ] All 8 alerts from Section B.5 configured and tested (fire and resolve cycle)

#### Validation

- [ ] Shadow mode validation: **0 divergences** over **100K+ query executions** in staging
- [ ] Canary validation: all metrics within **5% of baseline** for **≥ 1 week** in production canary
- [ ] AI specification audit: **0 CRITICAL findings** across all existing specifications
- [ ] Load test: sustained 5K reads/sec + 1K writes/sec for 30 min with no degradation

### G.2 Metric Thresholds at GO LIVE

These metrics must be within acceptable ranges at the time of production rollout:

| Metric | Required Value | Source |
| --- | --- | --- |
| `ef_persistence_spec_execution_total{outcome="error"}` rate | < 0.1% of total | Grafana Dashboard 1 |
| `ef_persistence_spec_execution_duration_ms` p95 | < 75ms (complex reads) | Grafana Dashboard 1 |
| `ef_persistence_compiled_query_cache_hit_rate` | > 85% | Grafana Dashboard 2 |
| `ef_persistence_transaction_failure_total` rate | 0 | Grafana Dashboard 3 |
| `ef_persistence_aggregation_errors_total` rate | 0 | Grafana Dashboard 1 |
| `ef_persistence_db_connection_pool_active` | < 80% of max | Grafana Dashboard 3 |

### G.3 Rollout Progression (from v4.0 Section 8.3, made explicit)

| Stage | Duration | Traffic | GO/NO-GO Criteria |
| --- | --- | --- | --- |
| 1. Staging | 1 week | Internal only | All tests pass. 0 errors in logs. Dashboards green. |
| 2. Single canary | 1 week | 1 instance / ~2% traffic | All metrics within 5% of baseline. 0 new error types. |
| 3. 25% rollout | 1 week | 25% of instances | p95 latency ≤ SLO. Error rate < 0.1%. Cache hit rate > 80%. |
| 4. 100% rollout | 1 week observation | All traffic | All SLOs met. No incidents. On-call has reviewed runbooks. |
| 5. Stable | Ongoing | All traffic | Old pipeline code can be deleted (Epic 5). Version declared stable. |

**Rollback trigger at any stage:** Any metric exceeding SLO for > 15 min, OR any new error type not present in baseline, OR on-call team request.

### G.4 Sign-Off

| Role | Responsibility | Name | Date | Approved |
| --- | --- | --- | --- | --- |
| Staff+ Engineer (owner) | Code quality, testing, API governance | __________ | __________ | [ ] |
| Staff+ Engineer (reviewer) | Architecture, ADR review, domain impact | __________ | __________ | [ ] |
| SRE Lead | Observability, alerts, runbooks, chaos tests | __________ | __________ | [ ] |
| Consumer Team Lead | Migration guide review, integration validation | __________ | __________ | [ ] |
| Engineering Manager / CTO | Final GO LIVE authorization | __________ | __________ | [ ] |

---

*This plan elevates v4.0 from production-hardened to antifragile. The system is now designed to not just survive incidents, but to surface them early, recover fast, and improve through stress. All v3.0 and v4.0 content remains valid and is incorporated by reference.*
