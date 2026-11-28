# EF Persistence Query Engine — V14.4.1 Integration & Validation Strategy

**Date:** 2026-04-11
**Status:** PROPOSED — Execution plan for V14.4
**Scope:** Construction-phase integration of the V14.4 query execution engine
**Audit Type:** BUILD PHASE — Internal validation, not production rollout

---

## Executive Summary

V14.4 defines the final production architecture for the DSR.Architecture query execution engine: QueryPlan abstraction, QueryExecutionEngine, descriptor-based aggregation, shape-based caching, validation mode, AI spec constraints, and fitness functions.

This document defines **how to integrate V14.4 into the framework codebase**, validate correctness without production traffic, and prepare for fast iteration into V14.4.1 patches and V14.5.

### Current State Assessment

| Component | V14.4 Design | Current Implementation |
|-----------|-------------|----------------------|
| QueryPlan types | Fully designed (enums, shapes, keys, plan class) | **Not implemented** |
| QueryPlanBuilder | 10 progressive compilation rules | **Not implemented** |
| QueryExecutionEngine | Sole owner of compilation + execution | **Not implemented** — compilation scattered across AutoCompiledSpecificationExecutor, SpecificationEvaluator |
| IAggregationDescriptor | Declarative aggregation | **Not implemented** — specs still self-execute via `IAggregationSpecification.ExecuteAsync` |
| ExpressionFingerprintVisitor | Structural-only hashing (value-blind) | **Exists but flawed** — hashes constant values, not just types |
| ValidationMode | Configurable sampling, AI constraints | **Not implemented** — shadow/canary executors serve partial purpose |
| SpecCapabilities | Attribute-based constraint system | **Not implemented** |
| Feature flags | Max 4 (FF-049) | **5 flags** — exceeds budget |
| Fitness functions | 13 defined (FF-020 through FF-051) | **4 implemented**, 9 pending |

---

## 1. Integration Strategy (Build Phase)

### 1.1 Coexistence Architecture

V14.4 is integrated as a **parallel pipeline** that coexists with the legacy evaluator. The two paths share the same `ISpecificationEvaluator` interface and the same DI entry point.

```
┌──────────────────────────────────────────────────────────┐
│                  ISpecificationEvaluator                  │
│                    (interface — unchanged)                │
└────────────────┬─────────────────────┬───────────────────┘
                 │                     │
         ┌───────▼───────┐     ┌───────▼────────┐
         │  LEGACY PATH  │     │  V14.4 PATH    │
         │  (current)    │     │  (new)          │
         │               │     │                 │
         │ Evaluator     │     │ Evaluator       │
         │   ↓           │     │   ↓             │
         │ Compiled-     │     │ QueryPlanBuilder │
         │ QueryCache    │     │   ↓             │
         │   ↓           │     │ QueryPlan       │
         │ AutoCompiled- │     │   ↓             │
         │ SpecExecutor  │     │ QueryExecution- │
         │               │     │ Engine          │
         └───────────────┘     └────────────────┘
```

### 1.2 Integration Order

Integration follows V14.4 §10 phasing strictly, with each phase producing compilable, testable code:

| Phase | Scope | Behavioral Change | Risk |
|-------|-------|-------------------|------|
| **Phase 0: Foundation Types** | Enums, value types, interfaces in Domain.Specifications | None — types exist but are unused | Zero |
| **Phase 1: QueryPlanBuilder** | Shape extraction, plan building, plan cache | None — plans are built but not consumed | Zero |
| **Phase 2: QueryExecutionEngine** | Engine implementation, evaluator rewiring (flag-gated) | **Yes, when flag enabled** — engine takes over execution | Medium |
| **Phase 3: ValidationMode** | Sampling, strategies, AI constraint validation | None when disabled — opt-in only | Low |
| **Phase 4: Cleanup** | Delete shadow/canary/legacy executors, reduce flags | Removes dead code paths | Low |

### 1.3 File Organization

New files follow the V14.4 type inventory (Appendix A):

```
src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/
├── QueryPlan/
│   ├── Enums.cs                        (QueryKind, ExecutionStrategy, MaterializationStrategy)
│   ├── QueryShape.cs                   (readonly record struct)
│   ├── QueryShapeKey.cs                (readonly record struct)
│   ├── AggregationPlan.cs              (readonly record struct)
│   ├── GroupingPlan.cs                  (readonly record struct)
│   ├── QueryPlan.cs                    (sealed class)
│   ├── QueryPlanBuilder.cs             (stateless, singleton)
│   ├── QueryShapeExtractor.cs          (static utility)
│   └── ExpressionFingerprintVisitor.cs (replaces ExpressionStructuralHasher)
├── QueryExecutionEngine.cs             (singleton — compilation + caching + execution)
├── Validation/
│   ├── ValidationMode.cs               (singleton, zero overhead when disabled)
│   ├── ValidationSamplingConfig.cs
│   ├── IValidationStrategy.cs
│   ├── AiSpecValidationStrategy.cs
│   ├── MigrationValidationStrategy.cs
│   └── PerformanceProfilingStrategy.cs

src/Dsr.Architecture.Domain.Specifications/
├── IAggregationDescriptor.cs           (new declarative interface)
├── SpecCapabilitiesAttribute.cs        (constraint declaration)
├── IAiGenerated.cs                     (marker interface)
└── SpecConstraintViolationException.cs (fail-fast exception)
```

### 1.4 Developer Switching Between Paths

During development, switching between legacy and V14.4 paths is controlled at the DI level:

```csharp
// In DependencyInjection.cs — AddCompiledQueriesPersistence()
if (flags.UseQueryExecutionEngine)
{
    // V14.4 path: evaluator → plan builder → engine
    services.AddSingleton<QueryPlanBuilder>();
    services.AddSingleton<QueryExecutionEngine>();
    services.AddScoped<ISpecificationEvaluator, SpecificationEvaluator>(sp =>
        new SpecificationEvaluator(
            sp.GetRequiredService<QueryPlanBuilder>(),
            sp.GetRequiredService<QueryExecutionEngine>(),
            sp.GetService<ValidationMode>(),
            sp.GetRequiredService<ILogger<SpecificationEvaluator>>()));
}
else
{
    // Legacy path: existing evaluator with compiled query cache
    // (unchanged from current registration)
}
```

The switch is a **single boolean in configuration** — no code changes needed to toggle.

---

## 2. Simplified Feature Flag Model

### 2.1 Design Principle

This is a construction-phase framework. Feature flags serve **one purpose**: allowing the developer to compare old vs new behavior locally. There is no production rollout, no percentage-based ramp, no remote flag service.

### 2.2 Flag Reduction Plan

Current flags (5) must reduce to 4 maximum (FF-049):

| Current Flag | V14.4.1 Action | Rationale |
|--------------|----------------|-----------|
| `UseBoundedCache` | **Remove** — V14.4 engine uses its own bounded cache with clock eviction | Legacy cache infrastructure is replaced |
| `EnableCanonicalCacheKeys` | **Retain** — becomes default in V15 | Still needed for fingerprint correctness transition |
| `UseNewSpecificationEvaluator` | **Rename** → `UseQueryExecutionEngine` | Clarity — this now means "use V14.4 pipeline" |
| `EnforceSpecCardinality` | **Retain** | Cardinality is a behavioral choice |
| `ShadowModeEnabled` | **Remove** — replaced by ValidationMode | Shadow/canary infrastructure deleted in Phase 4 |

**Final flag set (4):**

```csharp
internal sealed class PersistenceFeatureFlags
{
    public bool UseQueryExecutionEngine { get; init; }    // V14.4 pipeline on/off
    public bool EnableCanonicalCacheKeys { get; init; }   // structural fingerprinting
    public bool EnforceSpecCardinality { get; init; }     // First vs Single enforcement
    public bool EnableValidationMode { get; init; }       // post-execution validation
}
```

### 2.3 Configuration Source

Flags are read from `IConfiguration` at startup and injected as a singleton. No hot-reload. Developer changes the flag, restarts the app. This is intentional — flags affect DI registrations and component wiring.

```json
// appsettings.Development.json
{
  "Persistence": {
    "UseQueryExecutionEngine": true,
    "EnableCanonicalCacheKeys": true,
    "EnforceSpecCardinality": true,
    "EnableValidationMode": true
  }
}
```

---

## 3. Dual Execution Mode (For Validation)

### 3.1 Strategy: MigrationValidationStrategy

Instead of the current shadow/canary executors (which run both pipelines in parallel with background channels), V14.4.1 uses a simpler approach: **ValidationMode with MigrationValidationStrategy**.

The V14.4 evaluator runs the **new engine path** as primary. On sampled requests, the `MigrationValidationStrategy` re-executes the query through the **legacy path** and compares results.

```
Request arrives
  → V14.4 evaluator → QueryPlanBuilder → QueryExecutionEngine → result
  → ValidationMode.ValidateIfActive(plan, result, ct)
      → ShouldSample(plan)?
          → YES: MigrationValidationStrategy.Validate(plan, result, ct)
              → Re-execute via legacy evaluator
              → Compare results
              → Log mismatches / throw on critical divergence
          → NO: return immediately (zero overhead)
```

### 3.2 When Both Are Executed

Both pipelines execute **only when all three conditions are met**:

1. `UseQueryExecutionEngine = true` (V14.4 pipeline is active)
2. `EnableValidationMode = true` (validation is enabled)
3. The request passes sampling (configured via `ValidationSamplingConfig`)

**Default sampling during development:** 100% (`GlobalSampleRate = 1.0`). Every query is validated. This is acceptable because there is no production traffic — the only load is developer testing and integration tests.

### 3.3 Mismatch Detection

```csharp
internal sealed class MigrationValidationStrategy : IValidationStrategy
{
    private readonly ISpecificationEvaluator _legacyEvaluator; // keyed "dsr.persistence.legacy"
    private readonly ILogger _logger;
    private readonly bool _failOnMismatch; // true during development, false in staging

    public void Validate<T>(QueryPlan plan, T newResult, CancellationToken ct)
    {
        T legacyResult = ExecuteLegacy<T>(plan, ct);

        if (!ResultsMatch(newResult, legacyResult))
        {
            var mismatch = new MismatchReport
            {
                SpecType = plan.CacheKey.SpecificationType.Name,
                QueryKind = plan.Kind,
                Strategy = plan.Strategy,
                NewResultHash = ComputeHash(newResult),
                LegacyResultHash = ComputeHash(legacyResult),
                Timestamp = DateTimeOffset.UtcNow
            };

            _logger.LogError("MIGRATION MISMATCH: {Report}", mismatch);

            if (_failOnMismatch)
                throw new MigrationMismatchException(mismatch);
        }
    }
}
```

### 3.4 Failure Reporting

| Mode | Behavior | When to Use |
|------|----------|-------------|
| **Fail-fast** (`failOnMismatch: true`) | Throws `MigrationMismatchException` on first divergence | During unit/integration tests and active development |
| **Log-only** (`failOnMismatch: false`) | Logs `LogError` with full mismatch report, continues | During stress tests or extended validation runs |

**Default during construction phase:** Fail-fast. Every mismatch is a bug that must be fixed before proceeding.

### 3.5 Result Comparison

Result comparison is type-specific and deterministic:

- **Scalar results** (`int`, `decimal`, `double`, etc.): Direct equality
- **Single entity results**: Entity ID comparison (entities implement `IEntity<TId>`)
- **List results**: Count + ordered ID comparison (order matters — spec defines ordering)
- **Grouped results**: Key set comparison + per-key value comparison

**No reflection-based deep comparison.** The comparison logic uses generic constraints and pattern matching on known result shapes.

---

## 4. Internal Validation Strategy

### 4.1 Test Taxonomy

| Test Type | Scope | Count Target | Framework |
|-----------|-------|-------------|-----------|
| **Unit — Foundation types** | QueryShape, QueryShapeKey equality/hashing, AggregationPlan | ~15 tests | xUnit |
| **Unit — ExpressionFingerprintVisitor** | Structural hashing: same shape → same hash, different shape → different hash, value-blind | ~12 tests | xUnit |
| **Unit — QueryPlanBuilder** | 10 progressive compilation rules, plan caching, constraint validation | ~20 tests | xUnit |
| **Unit — QueryExecutionEngine** | Aggregation dispatch (all 6 types), delegate caching, cardinality enforcement | ~18 tests | xUnit |
| **Unit — ValidationMode** | Sampling rates, rate limiting, strategy dispatch, zero-overhead when disabled | ~10 tests | xUnit |
| **Integration — EF execution** | Full pipeline: spec → plan → engine → EF → result (in-memory SQLite) | ~15 tests | xUnit + EF InMemory/SQLite |
| **Integration — Dual execution** | V14.4 vs legacy result comparison for all query kinds | ~10 tests | xUnit + SQLite |
| **Stress — Concurrency** | Plan cache + delegate cache under concurrent access (100 threads) | ~5 tests | xUnit + Task.WhenAll |
| **Fitness functions** | All 13 FF tests (FF-020 through FF-051) | 13 tests | xUnit |

**Total target:** ~118 tests

### 4.2 Correctness Validation

Every query kind must produce identical results through both pipelines:

```
For each query kind in [List, Single, Projected, Scalar, Grouped]:
  For each execution strategy in [Compiled, CompiledIfSafe, Dynamic]:
    For each tracking mode in [Tracking, NoTracking]:
      Assert: V14.4 result == Legacy result
```

This is a **combinatorial validation matrix** — not every combination needs a dedicated test, but the matrix guides test coverage.

### 4.3 Determinism Validation

Determinism is critical for AI-generated specs and cache correctness:

| Property | Validation Method |
|----------|------------------|
| Same spec instance → same QueryPlan | Build plan 1000x, assert all identical |
| Same spec shape, different values → same QueryShapeKey | Create specs with different parameter values, assert key equality |
| Same QueryShapeKey → same compiled delegate | Execute twice, assert cache hit on second call |
| ExpressionFingerprint is value-blind | `x => x.Price > 100` and `x => x.Price > 200` produce same fingerprint |
| Plan cache is thread-safe | 100 concurrent `BuildFor*` calls, assert no exceptions and consistent results |
| Delegate cache is thread-safe | 100 concurrent `Execute*Async` calls, assert no corrupted state |

### 4.4 Cache Behavior Validation

| Test | What It Validates |
|------|------------------|
| First call → cache miss, second call → cache hit | Basic cache behavior |
| Different spec types → different cache entries | Cross-spec isolation |
| Same spec type, different shapes → different cache entries | Shape discrimination |
| Same spec type, same shape, different values → same cache entry | Value-blindness (critical) |
| Cache at capacity → eviction occurs → no crash | Bounded cache correctness |
| Evicted entry → re-compilation on next call | Cache recovery |
| `GetStats()` reflects actual hit/miss/eviction counts | Observability accuracy |

---

## 5. Metrics (Dev-Level)

### 5.1 Design Principle

Metrics serve the **developer during construction**, not an SRE team monitoring production. They must be:

- Cheap to collect (Interlocked counters, not distributed tracing)
- Easy to read (log output, not dashboards)
- Useful for detecting regressions (not for alerting)

### 5.2 Core Metrics

| Metric | Type | Source | Purpose |
|--------|------|--------|---------|
| `dsr.query.plan.cache.hits` | Counter | QueryPlanBuilder | Plan cache effectiveness |
| `dsr.query.plan.cache.misses` | Counter | QueryPlanBuilder | Plan cache warm-up tracking |
| `dsr.query.compiled.cache.hits` | Counter | QueryExecutionEngine | Compiled delegate reuse |
| `dsr.query.compiled.cache.misses` | Counter | QueryExecutionEngine | First-execution tracking |
| `dsr.query.compiled.cache.evictions` | Counter | QueryExecutionEngine | Cache pressure signal |
| `dsr.query.strategy.compiled` | Counter | QueryExecutionEngine | Strategy distribution |
| `dsr.query.strategy.compiled_if_safe` | Counter | QueryExecutionEngine | Strategy distribution |
| `dsr.query.strategy.dynamic` | Counter | QueryExecutionEngine | Strategy distribution |
| `dsr.query.execution.duration_ms` | Histogram | QueryExecutionEngine | Basic performance tracking |
| `dsr.query.validation.mismatches` | Counter | MigrationValidationStrategy | Migration correctness |

### 5.3 Strategy Ratio Tracking

The compiled vs dynamic ratio is a key health signal:

```csharp
// Inside QueryExecutionEngine — exposed via GetStats()
public record EngineStats(
    long PlanCacheHits,
    long PlanCacheMisses,
    long CompiledCacheHits,
    long CompiledCacheMisses,
    long CompiledExecutions,
    long CompiledIfSafeExecutions,
    long DynamicExecutions,
    long Evictions,
    int PlanCacheEntries,
    int CompiledCacheEntries)
{
    public double CompiledRatio => CompiledExecutions + CompiledIfSafeExecutions == 0
        ? 0.0
        : (double)(CompiledExecutions + CompiledIfSafeExecutions)
          / (CompiledExecutions + CompiledIfSafeExecutions + DynamicExecutions);

    public double CacheHitRatio => CompiledCacheHits + CompiledCacheMisses == 0
        ? 0.0
        : (double)CompiledCacheHits / (CompiledCacheHits + CompiledCacheMisses);
}
```

### 5.4 Logging Format

All metrics are logged at `Information` level at startup and on-demand via `GetStats()`:

```
[INF] QueryEngine stats: compiled=847 compiledIfSafe=23 dynamic=130 ratio=0.87
      planCache=42/2048 compiledCache=38/1024 hitRatio=0.94 evictions=0
```

No OpenTelemetry exporters required during development. Metrics use `System.Diagnostics.Metrics` counters that can be wired to exporters later without code changes.

---

## 6. Debug & Diagnostic Tools

### 6.1 QueryPlan Inspection

Every `QueryPlan` includes a `StrategyReason` string that explains why the selected strategy was chosen. This is always populated — no flag needed.

```csharp
var plan = _planBuilder.BuildForList(spec);
// plan.StrategyReason = "Rule 10: Default — no exclusion rules matched → Compiled"
// plan.Kind = QueryKind.List
// plan.Strategy = ExecutionStrategy.Compiled
// plan.Shape = { HasCriteria: true, ExpressionIncludeCount: 2, ... }
// plan.CacheKey = { AggregateType: Order, SpecificationType: OrdersByRegionSpec, ... }
```

### 6.2 Structured Logging for Strategy Decisions

The `QueryPlanBuilder` logs at `Debug` level every plan build:

```csharp
_logger.LogDebug(
    "Plan built for {SpecType}: Kind={Kind} Strategy={Strategy} Reason={Reason} " +
    "Shape=[Criteria={HasCriteria} Includes={IncludeCount} OrderBy={HasOrderBy} " +
    "Paging={HasPaging} GroupBy={HasGroupBy} Aggregation={HasAgg}] " +
    "Fingerprint={Fingerprint} FromCache={FromCache}",
    spec.GetType().Name, plan.Kind, plan.Strategy, plan.StrategyReason,
    plan.Shape.HasCriteria, plan.Shape.ExpressionIncludeCount,
    plan.Shape.HasOrderBy, plan.Shape.HasPagination,
    plan.Shape.HasGroupBy, plan.Shape.HasAggregation,
    plan.Shape.ExpressionFingerprint, plan.Diagnostics?.FromPlanCache ?? false);
```

### 6.3 Compilation Tracing

The `QueryExecutionEngine` logs at `Debug` level every compilation event:

```
[DBG] Compiled query for OrdersByRegionSpec (List/Compiled): cache MISS → compiling delegate
[DBG] Compiled query for OrdersByRegionSpec (List/Compiled): cache HIT → reusing delegate
[DBG] CompiledIfSafe for TopOrdersGroupedSpec (Grouped/CompiledIfSafe): runtime check PASSED → compiled
[DBG] CompiledIfSafe for ComplexJoinSpec (Projected/CompiledIfSafe): runtime check FAILED → falling back to Dynamic
```

### 6.4 QueryPlan Diagnostics (Opt-In)

When `ValidationMode` is enabled, `QueryPlanDiagnostics` is populated:

```csharp
plan.Diagnostics = new QueryPlanDiagnostics
{
    PlanBuiltTimestampTicks = Stopwatch.GetTimestamp(),
    FromPlanCache = wasCached,
    PlanBuildDuration = elapsed  // only measured when diagnostics enabled
};
```

This avoids the cost of `Stopwatch` in the normal path.

### 6.5 Developer Console Commands

For integration test debugging, expose a diagnostic method on the engine:

```csharp
public string DumpCacheState()
{
    var sb = new StringBuilder();
    sb.AppendLine($"Plan Cache: {_planCache.Count} entries");
    foreach (var (key, plan) in _planCache)
    {
        sb.AppendLine($"  {key.SpecificationType.Name}/{key.Kind}: {plan.Strategy} ({plan.StrategyReason})");
    }
    sb.AppendLine($"Compiled Cache: {_compiledQueries.Count} entries");
    sb.AppendLine($"Aggregation Cache: {_aggregationCache.Count} entries");
    return sb.ToString();
}
```

---

## 7. V14.4.1 Preparation — Gap Detection

### 7.1 Spec/Engine Coupling Detection

**Goal:** Identify specs that still execute EF operations instead of declaring intent.

**Detection method:** Fitness function FF-050 (aggregation engine ownership) — scans all files in `Domain.Specifications` for EF terminal operations (`SumAsync`, `CountAsync`, etc.) in non-`[Obsolete]` code.

**Actionable signals:**

| Signal | Detection | Remediation |
|--------|-----------|-------------|
| Spec calls `SumAsync` directly | FF-050 finds terminal op in spec file | Migrate to `SumSpecification<TId,TAgg,TValue>` base class |
| Spec references `DbContext` | FF-041 finds `DbContext` in spec file | Extract DB access to engine; spec declares criteria only |
| Spec imports `Microsoft.EntityFrameworkCore` | FF-041 finds namespace import | Remove import; use domain-level expression types only |
| Custom `IAggregationSpecification` without `IAggregationDescriptor` | Engine logs warning at `LogWarning` level | Implement `IAggregationDescriptor` on the spec |

**Automated check:** CI runs all fitness functions on every commit. Any violation blocks merge.

### 7.2 Aggregation Inconsistencies

**Goal:** Detect mismatches between declared aggregation type and actual behavior.

**Detection method:** `MigrationValidationStrategy` comparison with 100% sampling during integration tests.

**Known risk areas:**

| Area | Risk | Detection |
|------|------|-----------|
| `Avg` returning wrong type | `AggregationType.Avg` on `int` selector should return `double`, not `int` | Type assertion in unit test |
| `Count` with criteria vs without | Filtered count vs total count — plan must distinguish | QueryShapeKey includes criteria fingerprint |
| `Any` short-circuit | `AnyAsync` should stop at first match — compiled vs dynamic may differ in behavior | Result comparison in dual execution |
| Nullable selector types | `Sum(x => x.NullablePrice)` — nullable math semantics | Explicit test for nullable aggregation selectors |

### 7.3 Cache Inefficiencies

**Goal:** Detect cache key designs that cause pollution or excessive misses.

**Detection method:** `EngineStats` analysis after integration test suite run.

**Actionable signals:**

| Signal | Threshold | Indicates |
|--------|-----------|-----------|
| `CacheHitRatio < 0.5` after warmup | 50% | Cache keys are too specific (possible value leakage in fingerprint) |
| `PlanCacheEntries > 500` | 500 for a test suite with ~50 spec types | Plan cache is not collapsing equivalent shapes |
| `Evictions > 0` during test suite | Any eviction | Cache capacity too small for the spec diversity, or shapes not collapsing |
| `CompiledRatio < 0.6` | 60% | Too many specs falling to Dynamic — review compilation rules |

---

## 8. V14.5 Preparation — Signal Exposure

### 8.1 Aggregation Optimization Signals

V14.5 will optimize aggregation compilation. V14.4.1 must expose signals to guide that work:

| Signal | How V14.4.1 Exposes It | What V14.5 Does With It |
|--------|----------------------|------------------------|
| Aggregation type distribution | Counter per `AggregationType` (`dsr.query.aggregation.{type}`) | Prioritize compilation for most-used aggregation types |
| Aggregation compilation success rate | Counter: `compiled_aggregation` vs `dynamic_aggregation` | Identify which aggregation patterns resist compilation |
| Selector complexity | Log selector expression depth in `AggregationPlan` diagnostics | Simplify compilation rules for complex selectors |
| Nullable aggregation frequency | Counter for nullable vs non-nullable selectors | Optimize nullable path if frequent enough to warrant |

### 8.2 Grouping Compilation Improvement Signals

| Signal | How V14.4.1 Exposes It | What V14.5 Does With It |
|--------|----------------------|------------------------|
| `GroupingPlan.IsCompilable` distribution | Log ratio of compilable vs non-compilable grouped queries | Target compilation for common grouped patterns |
| GroupBy key type distribution | Counter per key type (string, int, enum, composite) | Optimize compiled delegates for dominant key types |
| Grouped query result set sizes | Histogram of `IReadOnlyList<TResult>.Count` | Decide on materialization strategy (buffered vs streaming) |
| `CompiledIfSafe` fallback-to-Dynamic rate for grouped queries | Counter: grouped queries that attempted compilation but fell back | Identify EF compilation limitations for grouped queries |

### 8.3 Hot Path Optimization Signals

| Signal | How V14.4.1 Exposes It | What V14.5 Does With It |
|--------|----------------------|------------------------|
| Top 10 spec types by execution count | Sorted counter per `SpecificationType` | Pre-compile top specs at startup via `CompiledQueryWarmupService` |
| Execution time per strategy | Histogram per `ExecutionStrategy` | Quantify compilation benefit — justify complexity |
| Plan build duration vs execution duration | Ratio in `QueryPlanDiagnostics` | If plan build > 10% of execution, optimize plan builder |
| Cache entry age distribution | Track creation timestamp per compiled delegate | Identify cold entries for eviction tuning |

### 8.4 Signal Collection Implementation

All signals use `System.Diagnostics.Metrics` counters/histograms — zero allocation, ready for OpenTelemetry export in production but no exporter required during construction.

```csharp
// Inside QueryExecutionEngine
private static readonly Meter s_meter = new("Dsr.Architecture.Persistence.QueryEngine", "1.0.0");
private static readonly Counter<long> s_compiledCount = s_meter.CreateCounter<long>("dsr.query.strategy.compiled");
private static readonly Counter<long> s_dynamicCount = s_meter.CreateCounter<long>("dsr.query.strategy.dynamic");
private static readonly Counter<long> s_compiledIfSafeCount = s_meter.CreateCounter<long>("dsr.query.strategy.compiled_if_safe");
private static readonly Histogram<double> s_executionDuration = s_meter.CreateHistogram<double>("dsr.query.execution.duration_ms");
```

---

## 9. Iteration Loop (Development Phase)

### 9.1 Fast Feedback Loop

```
┌─────────┐     ┌──────┐     ┌──────────┐     ┌────────┐
│ Implement│────▶│ Test │────▶│ Validate │────▶│ Adjust │
│ (Phase N)│     │      │     │ (Dual    │     │        │
│          │     │      │     │  Exec)   │     │        │
└─────────┘     └──────┘     └──────────┘     └────────┘
     ▲                                              │
     └──────────────────────────────────────────────┘
```

**Per-phase cycle:**

1. **Implement** — Build the phase's components following V14.4 spec exactly
2. **Test** — Run unit tests for the new components (must pass before proceeding)
3. **Validate** — Run integration tests with dual execution (V14.4 vs legacy comparison)
4. **Adjust** — Fix mismatches, update compilation rules, refine cache keys

**Cycle time target:** Each phase completes in 1-2 development sessions. No phase should span more than 3 sessions.

### 9.2 Phase Gate Criteria

Each phase must pass its gate before the next phase begins:

| Phase | Gate Criteria |
|-------|--------------|
| **Phase 0** | All foundation type unit tests pass. `QueryShapeKey` equality is correct. `ExpressionFingerprintVisitor` is value-blind. Fitness functions FF-044, FF-045, FF-047, FF-051 pass. |
| **Phase 1** | All 10 compilation rules produce correct strategies. Plan cache reuses plans for same-shape specs. Fitness function FF-042 passes. |
| **Phase 2** | All query kinds (List, Single, Projected, Scalar, Grouped) produce identical results to legacy path with 100% validation sampling. Fitness functions FF-040, FF-050 pass. Cache hit ratio > 0.8 for repeated specs. |
| **Phase 3** | ValidationMode has zero overhead when disabled (benchmark). Sampling rates are respected. AI constraint validation catches invalid specs. |
| **Phase 4** | All 13 fitness functions pass. Feature flag count = 4. Net line count reduced. No references to deleted types. |

### 9.3 Stability Criteria for "V14.4 is Stable"

V14.4 is declared stable when **all of the following** are true:

1. All 13 fitness functions pass (FF-020 through FF-051)
2. All ~118 tests pass (unit + integration + stress + fitness)
3. Dual execution mode shows zero mismatches across the full integration test suite
4. Cache hit ratio > 0.8 for the integration test suite after warmup
5. Compiled ratio > 0.6 (majority of queries are compiled, not dynamic)
6. Feature flag count = 4 (FF-049 satisfied)
7. No `Convert.ChangeType` in non-obsolete code (FF-046)
8. No reflection in non-obsolete pipeline code (FF-020)
9. No `dynamic` keyword in pipeline (FF-045)
10. No `Task<object>` in pipeline (FF-047)

### 9.4 Criteria for Moving to V14.5

V14.5 work begins when:

1. V14.4 is declared stable (all criteria above met)
2. Signal data is collected from at least one full integration test suite run with metrics enabled
3. At least one spec type has been tested with `[SpecCapabilities]` attribute and `IAiGenerated` marker
4. The `MigrationValidationStrategy` has been run successfully with zero mismatches
5. A decision is made on which V14.5 optimizations to prioritize based on signal data (§8)

---

## 10. Fitness Function Extensions

### 10.1 Development-Phase Fitness Functions

In addition to the 13 fitness functions defined in V14.4 §9, V14.4.1 adds development-specific checks:

#### FF-060: QueryPlan Is Always Used (Post-Phase 2)

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public void FF_060_Every_Engine_Execute_Method_Receives_QueryPlan()
{
    var engineContent = File.ReadAllText(
        Path.Combine(EfProjectPath, "QueryExecutionEngine.cs"));

    // Every public Execute*Async method must have a QueryPlan parameter
    var publicMethods = Regex.Matches(engineContent,
        @"public\s+(?:async\s+)?Task<.*?>\s+(Execute\w+Async)\s*\(([^)]+)\)");

    foreach (Match method in publicMethods)
    {
        var parameters = method.Groups[2].Value;
        Assert.Contains("QueryPlan", parameters,
            $"FF-060 VIOLATION: {method.Groups[1].Value} does not receive a QueryPlan parameter.");
    }
}
```

#### FF-061: No Hidden Fallback Paths (Post-Phase 2)

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public void FF_061_No_Direct_EF_Execution_In_Evaluator()
{
    var evaluatorContent = File.ReadAllText(
        Path.Combine(EfProjectPath, "Evaluators/SpecificationEvaluator.cs"));

    var forbiddenCalls = new[] {
        "ToListAsync", "FirstAsync", "FirstOrDefaultAsync",
        "SingleAsync", "SingleOrDefaultAsync",
        "CountAsync", "SumAsync", "AverageAsync", "MaxAsync", "MinAsync", "AnyAsync"
    };

    foreach (var call in forbiddenCalls)
    {
        Assert.DoesNotContain(call, evaluatorContent,
            $"FF-061 VIOLATION: SpecificationEvaluator directly calls {call}. " +
            "All execution must go through QueryExecutionEngine.");
    }
}
```

**Note:** FF-061 is only enforced once `UseQueryExecutionEngine` is the default path. During Phase 2 development, the legacy path in the evaluator still contains these calls.

#### FF-062: Specs Remain Pure (Continuous)

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public void FF_062_No_Async_Methods_In_Specification_Base_Classes()
{
    var specProjectPath = Path.Combine(SolutionRoot,
        "src/Dsr.Architecture.Domain.Specifications");
    var allCsFiles = Directory.GetFiles(specProjectPath, "*.cs", SearchOption.AllDirectories);

    foreach (var file in allCsFiles)
    {
        var content = File.ReadAllText(file);
        var fileName = Path.GetFileName(file);

        // Skip [Obsolete] backward-compat methods
        if (content.Contains("[Obsolete")) continue;

        // No async methods in non-obsolete spec code
        Assert.DoesNotContain("async Task", content,
            $"FF-062 VIOLATION: {fileName} contains async methods. " +
            "Specifications must be pure intent declarations with no async execution.");
    }
}
```

### 10.2 Fitness Function Activation Schedule

| Phase | Active Fitness Functions |
|-------|------------------------|
| Phase 0 | FF-044, FF-045, FF-047, FF-051, FF-062 |
| Phase 1 | + FF-042 |
| Phase 2 | + FF-040, FF-050, FF-060, FF-061 |
| Phase 3 | + FF-048 |
| Phase 4 | + FF-020, FF-041, FF-043, FF-046, FF-049 (all 16 active) |

### 10.3 CI Integration

All fitness functions run as part of the test suite. They are categorized under `[Trait("Category", "FitnessFunction")]` and can be run independently:

```bash
dotnet test --filter "Category=FitnessFunction"
```

A failing fitness function blocks the phase gate. No exceptions — fitness functions are architectural invariants.

---

## Appendix A: Risk Assessment

| Risk | Probability | Impact | Mitigation |
|------|------------|--------|------------|
| ExpressionFingerprintVisitor misses edge case → false cache hit | Low | Critical (wrong query results) | FF-051 + comprehensive expression pair tests + MigrationValidationStrategy |
| QueryPlanBuilder compilation rules are too aggressive → runtime failures | Medium | Medium (fallback to Dynamic) | CompiledIfSafe tier validates before caching; integration tests cover all rules |
| Phase 2 behavioral change breaks existing test expectations | Medium | Low (internal framework, no consumers) | Feature flag allows instant revert; dual execution validates correctness |
| Clock eviction algorithm has subtle concurrency bug | Low | Medium (cache stops evicting → memory growth) | Stress test with 100 concurrent threads; monitor eviction counter |
| IAggregationDescriptor interface design needs iteration | Low | Low (additive change, backward compatible) | Legacy IAggregationSpecification fallback preserved; descriptor is additive |

## Appendix B: Phase Dependency Graph

```
Phase 0 (Foundation Types)
  │
  ├──▶ Phase 1 (QueryPlanBuilder)     ← depends on QueryShape, QueryShapeKey, QueryPlan
  │       │
  │       ├──▶ Phase 2 (Engine)       ← depends on QueryPlanBuilder, QueryPlan, IAggregationDescriptor
  │       │       │
  │       │       ├──▶ Phase 3 (Validation) ← depends on Engine (to validate against)
  │       │       │       │
  │       │       │       └──▶ Phase 4 (Cleanup) ← depends on all prior phases being stable
  │       │       │
  │       │       └──▶ [V14.5 Signals collected during Phase 2+3]
  │       │
  │       └──▶ [Fitness functions FF-042 enabled]
  │
  └──▶ [Fitness functions FF-044, FF-051 enabled immediately]
```

## Appendix C: Deleted Components (Phase 4)

| File | Reason for Deletion |
|------|-------------------|
| `Observability/ShadowSpecificationExecutor.cs` | Replaced by `MigrationValidationStrategy` |
| `Observability/ShadowExecutionChannel.cs` | No longer needed without shadow executor |
| `Observability/CanarySpecificationExecutor.cs` | Replaced by `UseQueryExecutionEngine` flag |
| `Observability/LoggingSpecificationExecutor.cs` | Logging moved into evaluator and engine directly |
| `Observability/BoundedCompiledQueryCache.cs` | Replaced by engine's own bounded cache with clock eviction |
| `Observability/CollectionComparer.cs` | Replaced by typed comparison in `MigrationValidationStrategy` |
| `CompiledQueries/AutoCompiledSpecificationExecutor.cs` | Replaced by `QueryExecutionEngine` |
| `CompiledQueries/SpecificationComplexityAnalyzer.cs` | Replaced by `QueryPlanBuilder` compilation rules |
| `CompiledQueries/SpecificationAnalysisCache.cs` | Replaced by plan cache in `QueryPlanBuilder` |

**Net impact:** ~1,200 lines deleted, ~600 lines added = **~600 line reduction**.

---

*End of V14.4.1 Integration & Validation Strategy*
