# EF Refactor Plan v6.0 — Antifragile Maturity Layer

> **Evolution of:** [v5.0](./EF-Refactor-Plan5.md) (Operational Runbooks, Observability, SLOs, Chaos Testing)
> **Based on:** [Project Review](./EF-Project-Review.md), [v3.0](./EF-Refactor-Plan3.md), [v4.0](./EF-Refactor-Plan4.md)
> **Focus:** Continuous verification, automated enforcement, developer enablement, self-healing, drift prevention, long-term evolution

---

## Table of Contents

1. [Continuous Verification in Production](#1-continuous-verification-in-production)
2. [Automated Architecture Enforcement](#2-automated-architecture-enforcement)
3. [Developer Playbook](#3-developer-playbook)
4. [Self-Healing Strategies](#4-self-healing-strategies)
5. [Drift Prevention](#5-drift-prevention)
6. [Long-Term Evolution (12–24 Months)](#6-long-term-evolution-1224-months)

---

## 1. Continuous Verification in Production

### 1.1 Query Correctness Validation Jobs

Deploy background `IHostedService` jobs that continuously validate the persistence layer is producing correct results in production.

#### VERIFY-001: Specification Result Correctness Canary

**Purpose:** Detect silent correctness regressions (e.g., criteria silently falling back to client-side evaluation).

```
Schedule: Every 15 minutes
Mechanism:
  1. Execute a set of "golden" specifications against known seed data
  2. Compare results against pre-computed expected result sets (stored in config)
  3. Log divergence as CRITICAL, emit metric: persistence.verification.correctness{result=pass|fail}

Golden Specs:
  - Simple criteria (single Where)
  - Compound criteria (And/Or composition)
  - Spec with Include + OrderBy + Paging
  - Analytics spec with GroupBy + Sum aggregation
  - Spec with Cardinality(Single) — must throw on multiple results

Failure Response:
  - Alert: PagerDuty P2 within 5 minutes
  - Auto-capture: spec fingerprint, expected vs actual count, SQL generated
```

#### VERIFY-002: Aggregation Accuracy Validator

**Purpose:** Detect drift between aggregation results and ground truth.

```
Schedule: Every 30 minutes (staggered from VERIFY-001)
Mechanism:
  1. Run aggregation spec (Sum, Count, Avg, Min, Max) on a bounded partition
  2. Run equivalent raw SQL via DbContext.Database.SqlQueryRaw<T>()
  3. Compare results within tolerance:
     - Count: exact match
     - Sum/Avg: |delta| < 0.001% of expected value
     - Min/Max: exact match
  4. Emit metric: persistence.verification.aggregation{type=sum|count|avg, result=pass|fail}

Failure Response:
  - Alert if 3 consecutive failures on same aggregation type
  - Auto-log: generated SQL from both paths for root cause analysis
```

#### VERIFY-003: Performance Stability Monitor

**Purpose:** Detect query latency degradation before it hits SLO thresholds.

```
Schedule: Continuous (piggybacks on real traffic via OpenTelemetry)
Mechanism:
  1. Maintain rolling 1-hour p95 latency window per specification shape
  2. Compare against 7-day baseline p95 for same shape
  3. Flag anomaly if current > 2x baseline (configurable multiplier)
  4. Emit metric: persistence.verification.latency_drift{spec_shape, severity=warn|critical}

Statistical Strategy:
  - Use Modified Z-Score for outlier detection (robust to non-normal distributions)
  - Minimum 100 samples before baseline is considered stable
  - Seasonal adjustment: weekday/weekend split for workloads with cyclical patterns

Anomaly Detection Tiers:
  Tier 1 (Warning):  current_p95 > baseline_p95 * 1.5
  Tier 2 (Critical): current_p95 > baseline_p95 * 2.0
  Tier 3 (Emergency): current_p95 > SLO budget (from Plan v5 Section 3)
```

#### VERIFY-004: Cache Efficiency Validator

**Purpose:** Ensure compiled query cache is behaving as designed.

```
Schedule: Every 5 minutes
Metrics to Track:
  - Hit ratio (target: >80% after warm-up)
  - Eviction rate (target: <5% of cache size per minute)
  - Cache size vs configured maximum
  - Unique shape count vs total compilations

Alert Conditions:
  - Hit ratio drops below 60% for 15+ minutes → investigate shape explosion
  - Cache full + high eviction rate → possible constant-value leak in cache keys
  - Shape count growing linearly with request count → fingerprinting bug
```

### 1.2 Verification Infrastructure

```csharp
// Registration
services.AddPersistenceVerification(options =>
{
    options.EnableCorrectnessCanary = true;
    options.EnableAggregationValidator = true;
    options.EnableLatencyMonitor = true;
    options.EnableCacheValidator = true;
    options.GoldenSpecsConfigSection = "Persistence:GoldenSpecs";
    options.AnomalyMultiplier = 2.0;
    options.VerificationInterval = TimeSpan.FromMinutes(15);
});
```

**Key Principle:** Verification jobs must be read-only and use `AsNoTracking()`. They must not affect production write paths or lock contention. Jobs should use a dedicated, low-priority connection string if the database supports workload groups.

---

## 2. Automated Architecture Enforcement

### 2.1 Roslyn Analyzers

Ship a companion analyzer package: `Dsr.Architecture.Analyzers`

| Rule ID | Severity | Description | Category |
|---------|----------|-------------|----------|
| DSR001 | Error | Forbid `Type.GetMethod()` / `MethodInfo.Invoke()` in persistence layer | Anti-Reflection |
| DSR002 | Error | All public repository methods must return `Task<>` or `ValueTask<>` | Async-Only |
| DSR003 | Error | Forbid `.GetAwaiter().GetResult()` and `.Result` on Task | Sync-Over-Async |
| DSR004 | Warning | Specification criteria must not capture mutable external state | Expression Safety |
| DSR005 | Error | Forbid `new DbContext()` — must use DI | DI Enforcement |
| DSR006 | Warning | Repository methods should not catch and swallow exceptions silently | Error Handling |
| DSR007 | Error | Forbid `IQueryable<T>` return types from public APIs — must materialize | Query Leaking |
| DSR008 | Warning | Aggregation operations must use static dispatch, not reflection | Aggregation Safety |
| DSR009 | Info | Specification with >3 Includes should consider projection | Performance Hint |
| DSR010 | Error | Forbid `Expression.Invoke()` in specification criteria | EF Translation Safety |

#### Analyzer Implementation Strategy

```
Phase 1 (Sprint 1): DSR001, DSR002, DSR003 — highest-impact, enforce refactor invariants
Phase 2 (Sprint 3): DSR005, DSR007, DSR010 — correctness gates
Phase 3 (Sprint 5): DSR004, DSR006, DSR008, DSR009 — quality and perf hints
```

Each analyzer ships with a code fix provider where applicable (e.g., DSR003 can auto-replace `.Result` with `await`).

### 2.2 Architecture Tests (ArchUnitNET)

```csharp
// Enforce layering
[Fact]
public void Persistence_Layer_Must_Not_Reference_Application_Layer()
{
    Types.InAssembly(PersistenceAssembly)
        .Should().NotDependOnAny(Types.InAssembly(ApplicationAssembly))
        .Check(Architecture);
}

// Enforce async
[Fact]
public void All_Public_Repository_Methods_Must_Be_Async()
{
    MethodMembers.That()
        .AreDeclaredIn(Types.That().ImplementInterface(typeof(IReadRepository<,>)))
        .And().ArePublic()
        .Should().HaveReturnType(typeof(Task<>).MakeGenericType(typeof(object)))
        .OrShould().HaveReturnType(typeof(ValueTask<>).MakeGenericType(typeof(object)))
        .Check(Architecture);
}

// Enforce specification pipeline
[Fact]
public void Specifications_Must_Flow_Through_Evaluator_Pipeline()
{
    Types.InNamespace("*.Persistence.EntityFramework")
        .That().DoNotHaveNameMatching(".*Evaluator.*")
        .Should().NotCallMethodsFrom(typeof(Queryable))
        .Check(Architecture);
}

// Forbid reflection
[Fact]
public void No_Reflection_In_Query_Pipeline()
{
    Types.InNamespace("*.Persistence.EntityFramework")
        .Should().NotDependOnAny(Types.InNamespace("System.Reflection"))
        .Check(Architecture);
}
```

### 2.3 CI/CD Gate Definitions

```yaml
# .github/workflows/architecture-gates.yml
architecture-enforcement:
  runs-on: ubuntu-latest
  steps:
    - name: Roslyn Analyzers
      run: dotnet build --warnaserror
      # All DSR0XX analyzers configured as errors in .editorconfig

    - name: Architecture Tests
      run: dotnet test --filter "Category=Architecture" --fail-on-no-tests

    - name: Specification Contract Tests
      run: dotnet test --filter "Category=SpecContract" --fail-on-no-tests

    - name: Public API Surface Check
      run: |
        dotnet tool run publicapi-analyzer diff --baseline api-baseline.txt
        # Fails if public API changed without explicit approval

    - name: Performance Regression Gate
      run: |
        dotnet test --filter "Category=Benchmark"
        # Compares against stored baseline; fails if p95 regresses >15%

    - name: Code Coverage Gate
      run: |
        dotnet test --collect:"XPlat Code Coverage"
        # Minimum 85% line coverage on persistence layer
        # Minimum 95% on specification evaluation paths
```

### 2.4 .editorconfig Enforcement

```ini
# Persistence layer specific rules
[src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/**/*.cs]
dotnet_diagnostic.DSR001.severity = error
dotnet_diagnostic.DSR002.severity = error
dotnet_diagnostic.DSR003.severity = error
dotnet_diagnostic.DSR010.severity = error

# Test projects — relaxed
[tests/**/*.cs]
dotnet_diagnostic.DSR007.severity = none
```

---

## 3. Developer Playbook

### 3.1 How to Add a New Specification Safely

#### Step-by-Step

```
1. DEFINE the specification in the Domain layer (not persistence)
   └─ Inherit from Specification<TId, TAggregate>
   └─ Set criteria in constructor via fluent API
   └─ Set Cardinality explicitly (List, Single, First, etc.)

2. VALIDATE expression translatability
   └─ Criteria must use only EF-translatable operations
   └─ NO Expression.Invoke(), NO method calls EF can't translate
   └─ NO captured mutable state (closures over changing variables)
   └─ Use ParameterRebinder for composition (And/Or)

3. TEST the specification
   └─ Unit test: verify criteria expression produces correct filtering
   └─ Integration test: verify against real database (Testcontainers)
   └─ Contract test: verify old vs new pipeline produce identical results

4. REGISTER nothing — specifications are resolved automatically via the pipeline

5. VERIFY in staging
   └─ Enable ShadowModeEnabled if migrating from old pipeline
   └─ Check: persistence.shadow.divergence metric = 0
   └─ Check: generated SQL via logging (LogLevel.Debug for EF query translation)
```

#### Do / Don't

| Do | Don't |
|----|-------|
| Use `ParameterRebinder` for And/Or composition | Use `Expression.Invoke()` to combine expressions |
| Set `Cardinality` explicitly on every spec | Rely on default `FirstOrDefault` behavior |
| Use `.AsNoTracking()` for read-only queries | Forget tracking mode — defaults to tracked |
| Test with real database via Testcontainers | Mock `DbContext` or `DbSet<T>` |
| Use projections for large entities | Load full aggregate when you need 2 fields |
| Capture values in spec constructor | Capture mutable references in closures |

#### Common Pitfalls

1. **Client-side evaluation trap:** If EF can't translate your criteria, it silently downloads the entire table and filters in memory. Always check generated SQL.
2. **Cardinality mismatch:** `Cardinality(Single)` will throw if query returns 0 or 2+ results. Use `SingleOrDefault` if zero is valid.
3. **Include depth:** Each `Include` adds a JOIN. More than 3 levels deep is a signal to use a projection instead.
4. **Paging without ordering:** SQL Server does not guarantee order without `ORDER BY`. Always set `OrderBy` when using `Paging`.

### 3.2 How to Extend Aggregations

#### Step-by-Step

```
1. DEFINE the analytics specification in the Domain layer
   └─ Inherit from AnalyticsSpecification<TId, TAggregate>
   └─ Use fluent API: .GroupBy().AddAggregation().Having()

2. CHOOSE aggregation type from supported set:
   └─ Sum, Count, Average, Min, Max
   └─ Each must target a numeric/comparable property

3. VERIFY static dispatch coverage
   └─ The evaluator uses a switch expression over AggregationType
   └─ If adding a new AggregationType enum value, you MUST add the corresponding
      case in the evaluator's aggregation dispatch method
   └─ Roslyn analyzer DSR008 will warn if a new enum value lacks a handler

4. TEST thoroughly
   └─ Integration test: compare aggregation result against raw SQL
   └─ Edge cases: empty result set, NULL values, overflow for Sum
   └─ Having clause: verify it translates to SQL HAVING (not WHERE)
```

#### Do / Don't

| Do | Don't |
|----|-------|
| Use static dispatch (switch expression) for aggregation types | Use reflection to find `SumAsync`, `CountAsync`, etc. |
| Test aggregations against known data sets with exact expected values | Assert only "not null" or "greater than zero" |
| Handle NULL columns explicitly (e.g., `Sum` of nullable decimal) | Assume all columns are non-null |
| Use `.AsNoTracking()` — aggregations never need change tracking | Leave tracking on (wastes memory) |

### 3.3 How to Add a New Repository Operation

```
1. Define the method signature in the appropriate abstraction:
   └─ IReadRepository<TId, TAggregate> for queries
   └─ IWriteRepository<TId, TAggregate> for commands
   └─ MUST return Task<Result<T>> — no sync, no raw exceptions

2. Implement in ReadEFRepository or WriteEFRepository
   └─ Use the evaluator pipeline for all query building
   └─ Never call .ToList(), .First(), etc. directly on IQueryable
   └─ Wrap in Result<T> pattern: Result.Ok(value) or Result.Fail(error)

3. Write tests
   └─ Happy path + failure path (not found, constraint violation, timeout)
   └─ Verify correct SQL generation (use EF logging or interceptor)
   └─ Benchmark if operation touches >1000 rows

4. Update DependencyInjection.cs only if new registration is needed
```

### 3.4 Decision Tree: When to Use What

```
Need to read a single entity by ID?
  └─ repo.GetByIdAsync(id) — no specification needed

Need to query with filtering/sorting/paging?
  └─ Define a Specification<TId, T>, use repo.GetAsync(spec) or repo.ListAsync(spec)

Need aggregated numbers (count, sum, avg)?
  └─ Define an AnalyticsSpecification<TId, T>, use repo.AggregateAsync(spec)

Need a lightweight read (DTO, not full entity)?
  └─ Use repo.ListAsync(spec, projection) with a Select expression

Need to write/update?
  └─ Use WriteEFRepository methods, always within a UnitOfWork scope

Need atomic writes across multiple DbContexts?
  └─ Use MultiContextUnitOfWork with ITransactionalUnitOfWork
```

---

## 4. Self-Healing Strategies

### 4.1 Query Circuit Breaker

Wrap the specification evaluation pipeline in a circuit breaker to prevent cascading failures when the database is degraded.

```
Component: QueryCircuitBreaker (wraps ISpecificationEvaluator)

States:
  CLOSED  → Normal operation. Track consecutive failures.
  OPEN    → All queries fail fast with Result.Fail("Circuit open").
              Timer: 30 seconds before attempting half-open.
  HALF-OPEN → Allow 1 probe query. Success → CLOSED. Failure → OPEN.

Failure Criteria:
  - DbException (connection lost, timeout)
  - TaskCanceledException (query timeout)
  - NOT: InvalidOperationException (spec bug — should propagate)

Thresholds:
  - Open after: 5 consecutive failures within 60 seconds
  - Half-open probe: simplest possible query (SELECT 1 via context.Database.CanConnectAsync())

Metrics:
  persistence.circuit_breaker.state{state=closed|open|half_open}
  persistence.circuit_breaker.rejected_count
  persistence.circuit_breaker.recovery_time_seconds
```

### 4.2 Automatic Fallback: Compiled → Dynamic

When the compiled query cache is unhealthy (thrashing, OOM pressure, compilation errors), automatically degrade to the dynamic query path.

```
Trigger Conditions:
  - Cache hit ratio < 40% for 5+ minutes
  - MemoryCache reports size > 90% of configured maximum
  - Any OutOfMemoryException during compilation

Fallback Behavior:
  - Set internal flag: _useCompiledQueries = false
  - All specs execute via dynamic IQueryable path (still correct, just slower)
  - Emit metric: persistence.fallback.compiled_to_dynamic{reason=...}
  - Log as Warning: "Compiled query cache degraded, falling back to dynamic execution"

Recovery:
  - Every 5 minutes, attempt one compiled query
  - If successful and cache metrics recover → re-enable compiled path
  - Automatic: no operator intervention required
```

### 4.3 Graceful Degradation for Analytics

Analytics queries (GroupBy + Aggregation) are the most complex and fragile path. Define degradation tiers:

```
Tier 0 — Full Analytics
  Normal operation. GroupBy + multiple aggregations in a single query.

Tier 1 — Simplified Analytics
  Trigger: Analytics query times out or throws translation error.
  Action: Decompose compound analytics into individual scalar queries.
  Example: GroupBy + Sum + Count → separate Count query + separate Sum query.
  Trade-off: 2-3x more queries, but each is simpler and more likely to succeed.

Tier 2 — Cached Stale Results
  Trigger: All analytics queries failing for this spec shape.
  Action: Return last successful result from a short-lived cache (TTL: 5 minutes).
  Response includes: Result.Ok(value, stale: true) — caller decides how to handle.

Tier 3 — Analytics Unavailable
  Trigger: No cached result available, all retries exhausted.
  Action: Return Result.Fail("Analytics temporarily unavailable").
  Metric: persistence.analytics.unavailable{spec_shape}
  Alert: P3 if sustained >15 minutes.
```

### 4.4 Connection Pool Self-Healing

```
Monitor:
  - Active connections vs pool maximum
  - Connection wait time (time spent waiting for a free connection)
  - Leaked connections (checked out but idle for >5 minutes)

Auto-Remediation:
  - If wait time > 2 seconds:
    → Log warning with current pool stats and top N longest-held connections
    → Emit metric: persistence.pool.pressure{severity=warning}

  - If wait time > 5 seconds AND utilization > 90%:
    → Enable "read query shedding": reject new read queries with Result.Fail
    → Write queries continue (they're more critical)
    → Metric: persistence.pool.shedding_active

  - If leaked connections detected:
    → Log the call stack that acquired the connection (requires DiagnosticSource)
    → Alert: likely missing `await using` on DbContext or UnitOfWork
```

### 4.5 Transaction Timeout Self-Recovery

```
Scenario: Long-running transaction blocks other operations.

Detection:
  - Transaction duration exceeds 2x the configured CommandTimeout
  - ITransactionalUnitOfWork tracks transaction start time

Auto-Remediation:
  1. Log the offending operation with full stack trace
  2. Emit metric: persistence.transaction.timeout{context}
  3. DO NOT auto-kill the transaction (data corruption risk)
  4. Instead: shed new incoming operations for that context
     └─ Return Result.Fail("Persistence layer degraded, retry later")
  5. Alert on-call: "Transaction exceeded timeout on {ContextName}"
```

---

## 5. Drift Prevention

### 5.1 Architectural Fitness Functions

Automated tests that run in CI and verify the system hasn't drifted from its design.

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public void Codebase_Size_Must_Not_Exceed_Budget()
{
    // Post-refactor target: ~1,800 lines. Allow 20% growth buffer.
    var lineCount = CountLinesInNamespace("Persistence.EntityFramework");
    Assert.InRange(lineCount, 0, 2160); // 1800 * 1.2
}

[Fact]
[Trait("Category", "FitnessFunction")]
public void Reflection_Usage_Must_Be_Zero()
{
    var reflectionCalls = GrepForPattern(
        "*.cs",
        @"(GetMethod|GetProperty|Invoke|MakeGenericMethod|GetType\(\)\.Get)",
        excludeTests: true
    );
    Assert.Empty(reflectionCalls);
}

[Fact]
[Trait("Category", "FitnessFunction")]
public void Public_API_Surface_Must_Not_Grow_Unreviewed()
{
    var currentApi = ExtractPublicApiSurface();
    var baseline = File.ReadAllText("api-baseline.txt");
    Assert.Equal(baseline, currentApi); // Fails if API changed
    // Developer must explicitly update baseline with justification
}

[Fact]
[Trait("Category", "FitnessFunction")]
public void Feature_Flag_Count_Must_Decrease_Over_Time()
{
    var flags = CountFieldsInType(typeof(PersistenceFeatureFlags));
    Assert.InRange(flags, 0, 3); // Target: 3 post-refactor (from 6)
}

[Fact]
[Trait("Category", "FitnessFunction")]
public void Execution_Pipelines_Must_Be_Exactly_One()
{
    var evaluatorImpls = CountImplementations(typeof(ISpecificationEvaluator));
    Assert.Equal(1, evaluatorImpls); // No dual-pipeline regression
}

[Fact]
[Trait("Category", "FitnessFunction")]
public void Sync_Over_Async_Must_Be_Zero()
{
    var violations = GrepForPattern(
        "*.cs",
        @"\.(GetAwaiter\(\)\.GetResult\(\)|\.Result[^s])",
        excludeTests: true
    );
    Assert.Empty(violations);
}
```

### 5.2 Periodic Architecture Audits

```
Cadence: Monthly (automated) + Quarterly (human review)

Monthly Automated Audit:
  - Run all fitness functions
  - Generate dependency graph (dotnet-depends)
  - Compare against baseline dependency graph
  - Report: new dependencies, removed abstractions, namespace violations
  - Output: Architecture Health Report (committed to repo as artifact)

Quarterly Human Audit:
  - Review Architecture Health Reports from last 3 months
  - Review: Has complexity grown? Why? Is it justified?
  - Review: Are all feature flags still needed? Can any be removed?
  - Review: Are SLOs still appropriate? Need adjustment?
  - Output: ADR if any architectural decision changes
  - Attendees: Tech lead + 1 senior dev + (optional) architect
```

### 5.3 Automated Degradation Alerts

```yaml
# Alert: Architectural drift detected
- alert: ArchitecturalDriftDetected
  expr: persistence_fitness_function_failures > 0
  for: 0m  # Immediate — fitness functions should never fail
  labels:
    severity: P2
    team: platform
  annotations:
    summary: "Architectural fitness function failed in CI"
    action: "Check CI logs. A merge introduced architectural drift. Fix before next release."

# Alert: Performance regression trend
- alert: PerformanceRegressionTrend
  expr: |
    rate(persistence_query_duration_seconds_sum[7d])
    / rate(persistence_query_duration_seconds_count[7d])
    > 1.3 * (
      rate(persistence_query_duration_seconds_sum[7d] offset 30d)
      / rate(persistence_query_duration_seconds_count[7d] offset 30d)
    )
  for: 24h
  labels:
    severity: P3
    team: platform
  annotations:
    summary: "Query latency trending 30%+ above 30-day-ago baseline"
    action: "Review recent specification changes. Check for missing indexes or N+1 regressions."

# Alert: Code size growing beyond budget
- alert: CodeSizeBudgetExceeded
  # Triggered by CI fitness function — this is the PagerDuty escalation
  expr: persistence_code_line_count > 2160
  labels:
    severity: P3
    team: platform
  annotations:
    summary: "Persistence layer code exceeds 2,160 line budget"
    action: "Audit recent additions. Likely dead code or feature that should be extracted."
```

### 5.4 Dependency Drift Detection

```
Tool: dotnet-outdated (run weekly in CI)

Rules:
  - EF Core: Pin to major version. Minor upgrades require architecture test green.
  - Dsr.Architecture.Domain.Specifications: Must always reference latest.
    Alert if NuGet version lags source by >1 patch version.
  - New transitive dependencies: Require explicit approval (PR comment from tech lead).

CI Step:
  - name: Dependency Drift Check
    run: |
      dotnet outdated --fail-on-updates --include Dsr.Architecture
      # Fails if internal packages are outdated
```

---

## 6. Long-Term Evolution (12–24 Months)

### 6.1 Evolution Roadmap

```
Month 1–3: STABILIZE
  ├─ Complete v3.0 refactor (pipeline consolidation, async-only, no reflection)
  ├─ Ship Roslyn analyzers (Phase 1: DSR001–DSR003)
  ├─ Deploy continuous verification jobs (VERIFY-001 through VERIFY-004)
  ├─ Establish performance baselines and SLO dashboards
  └─ Deliverable: v2.0.0 NuGet package, clean architecture

Month 4–6: HARDEN
  ├─ Ship circuit breaker and self-healing strategies
  ├─ Ship Roslyn analyzers (Phase 2–3: DSR004–DSR010)
  ├─ Run first quarterly architecture audit
  ├─ Publish Developer Playbook as repo docs
  ├─ Implement all fitness functions in CI
  └─ Deliverable: Antifragile persistence layer, zero on-call noise

Month 7–9: EXTRACT
  ├─ Extract shared abstractions into Dsr.Architecture.Persistence.Core
  │   └─ ISpecificationEvaluator, IQueryCircuitBreaker, ICacheStrategy
  │   └─ Shared by: EF, Dapper, Mongo providers
  ├─ Align Dapper provider with same evaluator contract
  ├─ Align Mongo provider with same specification abstraction
  ├─ Unified DI registration pattern across all providers
  └─ Deliverable: Provider-agnostic persistence contract

Month 10–12: SCALE
  ├─ Read replica routing (IReadReplicaStrategy)
  │   └─ Automatic read/write split for CQRS workloads
  │   └─ Latency-aware replica selection
  ├─ Multi-tenant DbContext management
  │   └─ Per-tenant connection string resolution
  │   └─ Schema-per-tenant and database-per-tenant strategies
  ├─ Query result caching integration with Dsr.Architecture.Infrastructure.Caching
  │   └─ Specification shape → cache key derivation (reuse fingerprinting)
  │   └─ Automatic cache invalidation via EF SaveChanges interceptor
  └─ Deliverable: Enterprise-scale persistence layer

Month 13–18: EVOLVE
  ├─ Event Sourcing integration
  │   └─ Bridge: EF write side → EventStore read side
  │   └─ Leverage Dsr.Architecture.EventSourcing package
  ├─ CQRS materialized view automation
  │   └─ Auto-generate read models from domain events
  │   └─ Specification-driven projection definitions
  ├─ Cross-provider transactions
  │   └─ Saga pattern for operations spanning EF + Mongo + Dapper
  │   └─ Outbox pattern integration (leverage Mongo Outbox already built)
  └─ Deliverable: Polyglot persistence with unified transactional guarantees

Month 19–24: INTELLIGENCE
  ├─ Adaptive query optimization
  │   └─ Runtime analysis of specification execution patterns
  │   └─ Auto-suggest: "This spec should use a projection"
  │   └─ Auto-suggest: "This spec would benefit from a covering index"
  ├─ Specification complexity scoring v2
  │   └─ ML-based: predict query cost from spec shape (trained on production telemetry)
  │   └─ Auto-route: simple specs → Dapper, complex specs → EF
  ├─ Self-tuning cache
  │   └─ Adaptive cache size based on hit ratio and memory pressure
  │   └─ Auto-eviction priority: least-recently-used + highest-recompilation-cost
  └─ Deliverable: Self-optimizing persistence layer
```

### 6.2 Extension to Other Providers

The refactored EF layer establishes patterns that must propagate to sibling providers:

```
Shared Contract (Dsr.Architecture.Persistence.Core):
  ├─ ISpecificationEvaluator<TId, TAggregate>
  ├─ IQueryCircuitBreaker
  ├─ IQueryVerificationJob
  ├─ ICacheIntegration
  ├─ IPersistenceHealthCheck
  └─ IPersistenceMetrics (OpenTelemetry semantic conventions)

Provider Implementations:
  ├─ EntityFramework: IQueryable-based, compiled queries, LINQ translation
  ├─ Dapper:          SQL-based, DapperSpecificationEvaluator (already exists)
  ├─ MongoDB:         IMongoQueryable + Aggregation Pipeline
  └─ (Future) CosmosDB: IQueryable with Cosmos-specific optimizations

Migration Path for Existing Providers:
  1. Dapper: Already has specification evaluator — align interface contract
  2. Mongo:  Already has MongoSpecificationEvaluator — align interface contract
  3. Both:   Add circuit breaker, verification jobs, fitness functions
  4. Both:   Ship provider-specific Roslyn analyzers
```

### 6.3 Scalability Patterns

```
Pattern 1: Read Replica Routing
  └─ Specifications marked AsNoTracking() → route to read replica
  └─ Write operations → route to primary
  └─ Configurable: per-spec override, latency threshold fallback to primary

Pattern 2: Sharded DbContext
  └─ Specification includes shard key → resolve correct DbContext
  └─ Transparent to caller: same IReadRepository API
  └─ Shard-aware aggregation: parallel execution + merge

Pattern 3: Specification-Driven Caching
  └─ Spec fingerprint = cache key (already implemented for compiled queries)
  └─ Extend to result caching: same fingerprint → check L1/L2 cache first
  └─ Invalidation: SaveChanges interceptor knows which entity types changed
     → invalidate all cached specs whose criteria touch that entity type

Pattern 4: Async Streaming
  └─ For large result sets: IAsyncEnumerable<T> via EF Core's AsAsyncEnumerable()
  └─ Specification option: .AsStreaming() — returns IAsyncEnumerable instead of List
  └─ Back-pressure aware: consumer controls pull rate
```

### 6.4 Retirement Criteria for Migration Infrastructure

```
The following components from Plan v3 Epic 5 should be retired:

Component                          Retire When                              Target
─────────────────────────────────────────────────────────────────────────────────────
ShadowSpecificationExecutor        New pipeline validated for 30 days        Month 3
CanarySpecificationExecutor        New pipeline is sole executor             Month 3
CollectionComparer                 Shadow mode removed                       Month 3
AutoCompiledSpecificationExecutor  All traffic on new evaluator 30 days      Month 4
CompiledQueryCache (unbounded)     BoundedCompiledQueryCache stable 60 days  Month 5
PersistenceFeatureFlags (3 of 6)   Corresponding migration complete          Month 4

Post-retirement:
  - Delete code (do not comment out or feature-flag — delete)
  - Update fitness function: line count budget drops to ~1,400
  - Remove related NuGet dependencies if any become unused
  - Update api-baseline.txt
```

---

## Summary Matrix

| Layer | Mechanism | Automation Level | Owner |
|-------|-----------|-----------------|-------|
| Continuous Verification | Background jobs, statistical anomaly detection | Fully automated | Platform team |
| Architecture Enforcement | Roslyn analyzers, ArchUnit tests, CI gates | Fully automated | Build pipeline |
| Developer Enablement | Playbook, decision trees, do/don't guides | Human-driven, docs in repo | All developers |
| Self-Healing | Circuit breaker, fallback, degradation tiers | Fully automated | Runtime |
| Drift Prevention | Fitness functions, monthly/quarterly audits | Semi-automated | Platform team |
| Long-Term Evolution | 24-month roadmap, provider unification | Planned, phased | Architecture team |

---

> **This system should not just work — it should resist degradation over time.**
>
> Every enforcement mechanism is automated. Every verification is continuous.
> Every developer has a playbook. Every failure has a recovery path.
> Every drift has a detector. Every evolution has a plan.
