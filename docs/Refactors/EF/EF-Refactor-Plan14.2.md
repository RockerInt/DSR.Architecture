# V14.2 Evolution Plan — Compile-Time Query Engine Consolidation

**Date:** 2026-04-11
**Status:** PROPOSED
**Author:** Architecture Review (Production Certification Audit)
**Predecessor:** V14.1 (EF-Refactor-Plan14.1.md)

---

## 1. Executive Summary

V14.2 completes the architectural shift started in V14 by making the **typed + compiled pipeline the sole execution path** and eliminating every remaining gap that allows silent incorrect behavior.

**Three non-negotiable deliverables:**

1. **Wire `IGroupedAnalyticsSpecification`** — currently returns wrong results (falls back to list query).
2. **Expand compiled query coverage to 70-85%** — currently ~45%, blocked by a complexity gate that rejects common real-world queries.
3. **Remove shadow/canary/logging decorator chain** — the dual-pipeline infrastructure served its purpose; keeping it adds branching, increases line count, and blocks pipeline-depth=1.

**Net effect:**

| Metric | V14 (current) | V14.2 (target) |
|--------|--------------|----------------|
| Reflection elimination | ~92% | 100% (hot paths) |
| Compiled query coverage | ~45% | 70-85% |
| Type safety | ~70% | 95%+ |
| Concurrency safety | ~95% | ~95% (maintained) |
| Pipeline depth | 3+ (decorators) | 1 |
| Feature flags | 6 | 3 |
| Overall score | ~78% | ~92% |

---

## 2. Final Architecture

### 2.1 Unified Execution Flow

After V14.2, every query enters through a single `SpecificationEvaluator` (no decorators):

```
Request
  └─ ISpecificationEvaluator (SpecificationEvaluator — sole implementation)
       │
       ├─ Apply()                  → pure IQueryable<T> composition (no DB call)
       │
       ├─ ExecuteListAsync()       → compiled or dynamic list query
       │     ├─ ShouldCompile? → YES: cache.GetOrAdd → EF.CompileQuery delegate
       │     └─ ShouldCompile? → NO:  BuildQuery → ToListAsync
       │
       ├─ ExecuteProjectedAsync()  → compiled or dynamic projected query
       │
       ├─ ExecuteSingleAsync()     → cardinality-enforced single result
       │
       ├─ ExecuteScalarAsync()     → typed aggregation dispatch
       │     ├─ IAggregationSpecification<TId, TAgg, T>  → typedAgg.ExecuteAsync(query, ct)
       │     └─ [Obsolete] IAnalyticsSpecification        → legacy pattern-match (V15 removal)
       │
       └─ ExecuteGroupedAsync()    → NEW: typed grouped analytics
             ├─ IGroupedAnalyticsSpecification<TId, TAgg, TKey, TResult>
             │     → TypedAnalyticsQueryBuilder.BuildGroupedQuery → ToListAsync
             └─ else → InvalidOperationException (fail-fast)
```

**Key change:** `ExecuteAnalyticsAsync` is split into:
- `ExecuteScalarAsync` — already handles `IAggregationSpecification` (unchanged)
- `ExecuteGroupedAsync<TKey, TResult>` — **NEW** — handles `IGroupedAnalyticsSpecification` with compile-time types
- `ExecuteAnalyticsAsync` — retained as `[Obsolete]` legacy bridge, delegates to the above two paths. Removed in V15.

### 2.2 Dispatch Matrix

| Specification Type | Dispatch Target | Compiled? | Typed? | Reflection? |
|---|---|---|---|---|
| `ISpecification<TId, T>` (list) | `ExecuteListAsync` | Yes (if score ≤ threshold) | Yes | No |
| `ISpecification<TId, T>` (single) | `ExecuteSingleAsync` | No (cardinality requires materialization) | Yes | No |
| `ISpecification<TId, T>` (projected) | `ExecuteProjectedAsync` | Yes (if score ≤ threshold) | Yes | No |
| `IAggregationSpecification<TId, T, TResult>` | `ExecuteScalarAsync` | Yes (V14.2 new) | Yes | No |
| `IGroupedAnalyticsSpecification<TId, T, TKey, TResult>` | `ExecuteGroupedAsync` | Yes (V14.2 new) | Yes | No |
| `IAnalyticsSpecification<TId, T>` [Obsolete] | `ExecuteAnalyticsAsync` | No | No (dynamic) | Legacy bridge |

---

## 3. Key Design Decisions

### Decision 1: Split ExecuteAnalyticsAsync into typed methods

**Problem:** `ExecuteAnalyticsAsync` returns `IReadOnlyList<dynamic>`. This is inherently untyped, uncompilable, and invisible to AI code generators.

**Solution:** Add `ExecuteGroupedAsync<TId, TAggregate, TKey, TResult>` to `ISpecificationEvaluator`:

```csharp
Task<IReadOnlyList<TResult>> ExecuteGroupedAsync<TId, TAggregate, TKey, TResult>(
    DbContext context,
    IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> spec,
    CancellationToken ct = default)
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>;
```

**Implementation:**

```csharp
public async Task<IReadOnlyList<TResult>> ExecuteGroupedAsync<TId, TAggregate, TKey, TResult>(
    DbContext context,
    IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> spec,
    CancellationToken ct = default)
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    var query = context.Set<TAggregate>().AsQueryable();
    if (spec.Criteria != null)
        query = query.Where(spec.Criteria);
    if (spec.NoTracking)
        query = query.AsNoTracking();

    var grouped = TypedAnalyticsQueryBuilder
        .BuildGroupedQuery<TId, TAggregate, TKey, TResult>(query, spec);

    return await grouped.ToListAsync(ct);
}
```

**Rationale:** TKey and TResult are known at compile time. No `dynamic`. No `Dictionary<string, object?>`. No reflection. AI can generate `IGroupedAnalyticsSpecification` implementations safely.

---

### Decision 2: Raise compiled query complexity threshold

**Problem:** Current threshold = 6. A query with `WHERE + 1 Include + OrderBy` scores 1+3+2 = 6, barely passing. Adding a second Include pushes it to 9 — rejected. Most real-world queries have 1-3 includes.

**Solution:** Raise threshold to **12** and recalibrate scoring:

| Feature | Current Score | V14.2 Score | Rationale |
|---------|:---:|:---:|---|
| Criteria | 1 | 1 | Simple predicate — always compilable |
| Include (expression) | 3 | 2 | EF Core handles includes in compiled queries well |
| Include (string) | 3 | 3 | String includes are less predictable |
| OrderBy | 2 | 1 | Trivial for compiled queries |
| Skip | 1 | 1 | — |
| Take | 1 | 1 | — |
| SplitQuery | 3 | 2 | Compatible with compiled queries |
| GroupBy | 4 | 5 | Complex; excluded from compiled path initially |
| Aggregation | 2 | 3 | Per-type dispatch needed |
| Having | 3 | 5 | Complex expression rewriting |
| Projection | 2 | 2 | — |

**New threshold: 12**

**Coverage estimate:**
- `WHERE + 2 Includes + OrderBy + Take`: 1+4+1+1 = 7 ✓
- `WHERE + 3 Includes + OrderBy + Skip + Take`: 1+6+1+1+1 = 10 ✓
- `WHERE + 4 Includes + OrderBy + Skip + Take + SplitQuery`: 1+8+1+1+1+2 = 14 ✗
- `GroupBy + Aggregation`: 5+3 = 8 ✓ (if using typed specs)

This moves coverage from ~45% to an estimated **75-80%** of real-world queries.

---

### Decision 3: Compile aggregation specifications

**Problem:** `IAggregationSpecification.ExecuteAsync` runs the aggregation directly — never cached, never compiled.

**Solution:** Add compiled aggregation path via the existing cache:

```csharp
// In ExecuteScalarAsync:
if (spec is IAggregationSpecification<TId, TAggregate, T> typedAgg)
{
    var query = BuildFilteredQuery(context, spec);

    // Attempt compiled path for aggregations
    var key = BuildCacheKey(spec, spec.GenerateKey()) + ":agg";
    if (ShouldCompile(key, spec))
    {
        var compiled = _cache.GetOrAdd<T>(key, () =>
        {
            return typedAgg.CompileQuery(context);
        });
        return await compiled(context);
    }

    // Dynamic fallback
    return await typedAgg.ExecuteAsync(query, ct);
}
```

This requires adding `CompileQuery` to `IAggregationSpecification`:

```csharp
public interface IAggregationSpecification<TId, TAggregate, TResult>
    : ISpecification<TId, TAggregate>
{
    Task<TResult> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct);

    /// <summary>
    /// Returns a compiled delegate for this aggregation.
    /// Default implementation returns null (not compilable).
    /// </summary>
    Func<DbContext, Task<TResult>>? CompileQuery(DbContext context) => null;
}
```

Default interface method returns `null` — backward compatible. Aggregation base classes (`CountSpecification`, `SumSpecification`, etc.) override to provide compiled delegates.

---

### Decision 4: Remove shadow/canary/logging decorator chain

**Problem:** 4 parallel execution paths in DI wiring. Shadow mode was a migration safety net — the migration validated in V13/V14 is complete. Keeping these adds:
- ~700 lines of code
- 3 feature flags
- Non-trivial DI branching logic
- Pipeline depth > 1

**Solution:** Delete the following files:

| File | Lines | Reason |
|------|------:|--------|
| `Observability/ShadowSpecificationExecutor.cs` | 471 | Migration validated |
| `Observability/ShadowExecutionChannel.cs` | 118 | Shadow mode removed |
| `Observability/CollectionComparer.cs` | 160 | Only used by shadow mode |
| `Observability/CanarySpecificationExecutor.cs` | ~90 | Pipeline consolidated |
| `Observability/LoggingSpecificationExecutor.cs` | ~80 | Logging moved into evaluator |
| `Observability/BoundedCompiledQueryCache.cs` | ~60 | Replaced by cache profile |

**Total removed:** ~979 lines

**Feature flags removed:**
- `ShadowModeEnabled` — no longer needed
- `ShadowSampleRate` — no longer needed
- `UseNewSpecificationEvaluator` — new evaluator is now the only evaluator

**Remaining flags (3):**
- `UseBoundedCache` — controls cache memory strategy
- `EnableCanonicalCacheKeys` — fingerprint-based key generation
- `EnforceSpecCardinality` — cardinality enforcement in single queries

**DI simplification:** Remove the entire executor decorator chain. Register `SpecificationEvaluator` directly:

```csharp
// Before (V14):
if (flags.UseNewSpecificationEvaluator)
    services.AddScoped<ISpecificationEvaluator, CanarySpecificationExecutor>();
else if (flags.ShadowModeEnabled)
    services.AddScoped<ISpecificationEvaluator, ShadowSpecificationExecutor>();
else
    services.AddScoped<ISpecificationEvaluator, LoggingSpecificationExecutor>();

// After (V14.2):
services.AddScoped<ISpecificationEvaluator, SpecificationEvaluator>();
```

If resilience is enabled, the circuit breaker decorator wraps the single evaluator:

```csharp
// Optional resilience layer (AddQueryResiliency)
services.Decorate<ISpecificationEvaluator, CircuitBreakerSpecificationEvaluator>();
```

---

### Decision 5: Structural expression fingerprinting for cache keys

**Problem:** Current cache keys use `spec.GenerateKey()` (string-based). This depends on specification authors implementing correct key generation. String allocations on every query.

**Solution:** Introduce `ExpressionFingerprintBuilder` — a structural hash visitor:

```csharp
internal static class ExpressionFingerprintBuilder
{
    public static int ComputeFingerprint<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var hash = new HashCode();
        hash.Add(typeof(TAggregate).MetadataToken);

        if (spec.Criteria != null)
            VisitExpression(spec.Criteria, ref hash);

        foreach (var include in spec.Includes)
            VisitExpression(include, ref hash);

        if (spec.OrderByExpression != null)
            VisitExpression(spec.OrderByExpression, ref hash);

        hash.Add(spec.Skip ?? -1);
        hash.Add(spec.Take ?? -1);
        hash.Add(spec.NoTracking ? 1 : 0);
        hash.Add(spec.SplitQuery ? 1 : 0);

        return hash.ToHashCode();
    }
}
```

**Key properties:**
- Uses `System.HashCode` (Marvin hash) — allocation-free, thread-safe
- Hashes on `MetadataToken` (stable per-process type/member identifiers)
- Ignores constant *values* — correct for parameterized queries
- Two specs with identical shape → same fingerprint
- `ConcurrentDictionary<int, Delegate>` — O(1) lookup, zero string allocation

**Migration:** Gated behind `EnableCanonicalCacheKeys` flag. When false, falls back to `spec.GenerateKey()` string-based keys. When true, uses int fingerprints.

**Collision handling:** Marvin hash provides excellent distribution. In debug builds, a collision detector logs warnings if two structurally-different specs produce the same fingerprint.

---

### Decision 6: Eliminate boxing in aggregation hot path

**Problem:** Legacy `ExecuteSum`/`ExecuteAvg` box the result into `object`, then `Convert.ChangeType` unboxes it:

```csharp
object result = selector switch { ... };
return (T)Convert.ChangeType(result, typeof(T));  // box + unbox + reflection
```

**Solution:** The typed `IAggregationSpecification` path already avoids this — `TResult` is known at compile time. For the `[Obsolete]` legacy path, no fix needed — it dies in V15.

For `ExecuteAnalyticsAsync` (legacy scalar aggregations without GroupBy), replace `Dictionary<string, object?>` with typed execution through `IAggregationSpecification`:

```csharp
// Before:
item[agg.Alias] = agg.Type switch {
    AggregationType.Sum => await ExecuteSumInternal<long, TAggregate>(query, agg.Selector, ct),
    // ... boxing via Convert.ChangeType
};

// After (V14.2): guide consumers to IAggregationSpecification
// Legacy path retained but not improved — investment goes to typed path
```

**Net boxing elimination:** All new code (typed specs) = zero boxing. Legacy path = unchanged (deprecated).

---

### Decision 7: Inline logging into SpecificationEvaluator

**Problem:** `LoggingSpecificationExecutor` is a decorator that adds structured logging around every query. Removing it (Decision 4) would lose observability.

**Solution:** Add lightweight `Activity`-based tracing directly in `SpecificationEvaluator`:

```csharp
private static readonly ActivitySource _activitySource =
    new("Dsr.Architecture.Persistence.EF");

public async Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(
    DbContext context,
    ISpecification<TId, TAggregate> spec,
    CancellationToken ct = default)
{
    using var activity = _activitySource.StartActivity("persistence.execute_list");
    activity?.SetTag("spec.type", spec.GetType().Name);
    activity?.SetTag("spec.compiled", compiled ? "true" : "false");

    // ... execution logic ...

    activity?.SetTag("result.count", results.Count);
    return results;
}
```

**Advantages over decorator logging:**
- Zero overhead when no `ActivityListener` is registered
- OpenTelemetry-native (traces, not just logs)
- No DI complexity
- No pipeline depth increase

---

## 4. Implementation Plan

### Phase 1: Wire IGroupedAnalyticsSpecification (CRITICAL — Day 1)

**Priority:** P0 — This is a correctness bug. Grouped analytics silently return wrong results today.

**Changes:**

1. **Add `ExecuteGroupedAsync` to `ISpecificationEvaluator`:**
   - File: `CompiledQueries/Interfaces/ISpecificationEvaluator.cs`
   - Add typed method signature (see Decision 1)

2. **Implement in `SpecificationEvaluator`:**
   - File: `Evaluators/SpecificationEvaluator.cs`
   - Add `ExecuteGroupedAsync` implementation using `TypedAnalyticsQueryBuilder`
   - Add fail-fast: if spec is `IGroupedAnalyticsSpecification` but called via `ExecuteAnalyticsAsync`, throw `InvalidOperationException` with migration guidance

3. **Wire in `ReadEFRepository`:**
   - Ensure repository methods for grouped analytics call `ExecuteGroupedAsync`, not `ExecuteAnalyticsAsync`

4. **Add regression test:**
   - Test that `IGroupedAnalyticsSpecification` produces correct grouped results
   - Test that calling `ExecuteAnalyticsAsync` with `IGroupedAnalyticsSpecification` throws

**Files modified:** 3
**Lines added:** ~60
**Lines removed:** 0
**Risk:** LOW — additive change, no existing behavior modified

---

### Phase 2: Remove Shadow/Canary/Logging Decorators (Day 2-3)

**Changes:**

1. **Delete files** (6 files, ~979 lines):
   - `Observability/ShadowSpecificationExecutor.cs`
   - `Observability/ShadowExecutionChannel.cs`
   - `Observability/CollectionComparer.cs`
   - `Observability/CanarySpecificationExecutor.cs`
   - `Observability/LoggingSpecificationExecutor.cs`
   - `Observability/BoundedCompiledQueryCache.cs`

2. **Remove feature flags** (3 flags):
   - File: `Observability/PersistenceFeatureFlags.cs`
   - Remove: `ShadowModeEnabled`, `ShadowSampleRate`, `UseNewSpecificationEvaluator`

3. **Simplify DI wiring:**
   - File: `DependencyInjection.cs`
   - Remove executor decorator chain
   - Register `SpecificationEvaluator` directly
   - Remove keyed service registration (no longer needed)

4. **Add ActivitySource tracing to evaluator:**
   - File: `Evaluators/SpecificationEvaluator.cs`
   - Add `ActivitySource` tracing (Decision 7)

5. **Update test infrastructure:**
   - Delete: `ShadowExecutionChannelTests.cs`, `ShadowSpecificationExecutorTests.cs`
   - Update: `SpecificationEvaluatorTests.cs` (remove canary references)
   - Update fitness functions: FF-008, FF-009, FF-011 (remove shadow exclusions)

**Files deleted:** 6 (source) + 2 (tests)
**Files modified:** 4
**Lines removed:** ~1,200
**Lines added:** ~40 (tracing)
**Risk:** MEDIUM — large deletion, but all deleted code has regression test coverage that confirms the new pipeline matches. Run full test suite.

---

### Phase 3: Expand Compiled Query Coverage (Day 4-5)

**Changes:**

1. **Recalibrate complexity analyzer:**
   - File: `CompiledQueries/SpecificationComplexityAnalyzer.cs`
   - New scoring (see Decision 2)
   - New threshold: 12

2. **Add compiled aggregation path:**
   - File: `Evaluators/SpecificationEvaluator.cs` — update `ExecuteScalarAsync`
   - File: `IAggregationSpecification.cs` — add `CompileQuery` default interface method
   - Files: `Aggregations/CountSpecification.cs`, `SumSpecification.cs`, etc. — implement `CompileQuery`

3. **Add compiled grouped analytics path:**
   - File: `Evaluators/SpecificationEvaluator.cs` — update `ExecuteGroupedAsync`
   - Cache grouped query delegates via `CompiledQueryCache`

4. **Implement `ExpressionFingerprintBuilder`:**
   - New file: `CompiledQueries/ExpressionFingerprintBuilder.cs`
   - Structural hash visitor using `System.HashCode`
   - Integrate into `BuildCacheKey` when `EnableCanonicalCacheKeys` is true

5. **Activate warmup service:**
   - File: `CompiledQueries/CompiledQueryWarmupService.cs` — wire into DI
   - File: `DependencyInjection.cs` — register as `IHostedService`
   - Bounded concurrency (configurable, default 4)

**Files created:** 1 (ExpressionFingerprintBuilder)
**Files modified:** 6
**Lines added:** ~250
**Lines removed:** ~20 (old scoring)
**Risk:** MEDIUM — compiled query expansion may encounter EF Core limitations for complex expressions. Mitigation: complexity gate still rejects known-incompatible patterns (GroupBy+Having). Validate with integration tests.

---

### Phase 4: Fitness Functions & Hardening (Day 6)

**Changes:**

1. **New fitness functions:**

   | ID | Name | Enforcement |
   |:---|:-----|:------------|
   | FF-030 | No dynamic in evaluator | Regex `\bdynamic\b` in `Evaluators/` and `CompiledQueries/` — allowed only in `[Obsolete]` methods |
   | FF-031 | Pipeline depth = 1 | Scan DI registrations: exactly 1 concrete `ISpecificationEvaluator` implementation (excluding circuit breaker decorator) |
   | FF-032 | Feature flag budget | Reflect on `PersistenceFeatureFlags`: property count ≤ 3 |
   | FF-033 | No Convert.ChangeType in new code | Regex `Convert\.ChangeType` — allowed only in `[Obsolete]` legacy methods |
   | FF-034 | IGroupedAnalyticsSpecification wired | Scan `SpecificationEvaluator.cs` for `IGroupedAnalyticsSpecification` pattern match — must exist |
   | FF-035 | Compiled query coverage gate | `CompiledQueryCache.HitRate > 0.60` after warmup in integration test scenario |

2. **Update existing fitness functions:**

   | ID | Change |
   |:---|:-------|
   | FF-001 | Reduce line budget from 5,800 to 5,000 (net deletion of ~1,200 lines) |
   | FF-002 | Remove `CollectionComparer.cs` from exclusion list (file deleted) |
   | FF-005 | Reduce flag budget from 6 to 3 |
   | FF-008 | Remove `ShadowExecutionChannel.cs` from exclusion list (file deleted) |
   | FF-009 | Remove `ShadowExecutionChannel.cs` from exclusion list (file deleted) |
   | FF-020 | Remove `CollectionComparer.cs` and `AnalyticsQueryBuilder.cs` from exclusion list once legacy path removed |

3. **Integration test: compiled query coverage benchmark:**
   - Seed 20 representative specifications (varying complexity)
   - Assert ≥ 14/20 (70%) are compiled
   - Assert cache hit rate > 0.60 after warmup

**Files created:** 1 (new fitness function file)
**Files modified:** 2 (existing fitness function files)
**Lines added:** ~200
**Risk:** LOW — tests only

---

### Phase 5: Legacy Path Deprecation Enforcement (Day 7)

**Changes:**

1. **Add analyzer warning for `ExecuteAnalyticsAsync` callers:**
   - Runtime: Log warning when `ExecuteAnalyticsAsync` is called with `IAnalyticsSpecification`
   - Compile-time: `[Obsolete]` attribute on `ExecuteAnalyticsAsync` overload

2. **Add migration documentation:**
   - Document pattern: `IAnalyticsSpecification` → `IAggregationSpecification` + `IGroupedAnalyticsSpecification`
   - Provide concrete before/after examples

3. **V15 removal checklist:**
   - [ ] Delete `IAnalyticsSpecification` interface
   - [ ] Delete `AnalyticsQueryBuilder.cs`
   - [ ] Delete `ExecuteAnalyticsAsync` from `ISpecificationEvaluator`
   - [ ] Delete legacy aggregation helpers from `SpecificationEvaluator`
   - [ ] Remove `#pragma warning disable CS0618` blocks
   - [ ] Update FF-020 exclusion list (remove `AnalyticsQueryBuilder.cs`)
   - [ ] Update FF-001 line budget (further reduction)

**Risk:** LOW — documentation and deprecation markers only

---

## 5. Risks & Mitigations

| # | Risk | Severity | Probability | Mitigation |
|:-:|:-----|:--------:|:-----------:|:-----------|
| 1 | **Breaking change:** consumers using `ExecuteAnalyticsAsync` for grouped queries | HIGH | CERTAIN | Phase 1 adds `ExecuteGroupedAsync` as additive API. `ExecuteAnalyticsAsync` is retained as `[Obsolete]` bridge. Fail-fast if `IGroupedAnalyticsSpecification` is passed to wrong method. |
| 2 | **Shadow mode removal loses safety net** | MEDIUM | LOW | V13/V14 validation is complete (all regression tests pass). The shadow infrastructure has served its purpose. Regression tests remain as permanent guardrails. |
| 3 | **Compiled query expansion hits EF Core limitations** | MEDIUM | MEDIUM | Complexity gate still rejects known-incompatible patterns. `ShouldCompile` returns false for GroupBy+Having (score=10 with new thresholds). Integration test validates each compiled path. |
| 4 | **Expression fingerprint hash collisions** | LOW | LOW | Marvin hash (System.HashCode) provides excellent distribution. In-memory only (rebuilt on restart). Debug-mode collision detector logs warnings. Worst case: cache miss, not incorrect result. |
| 5 | **Warmup service delays startup** | LOW | LOW | Bounded concurrency (default 4). Configurable enable/disable. Non-blocking — application serves requests during warmup. |
| 6 | **Line count budget violation during Phase 3** | LOW | MEDIUM | Phase 2 deletes ~1,200 lines before Phase 3 adds ~250. Net budget should decrease. If tight, defer `ExpressionFingerprintBuilder` to Phase 3b. |
| 7 | **`CompileQuery` default interface method requires .NET 8+** | LOW | KNOWN | Project already targets net10.0. Default interface methods are supported since C# 8 / .NET Core 3.0. |

---

## 6. Fitness Functions

### New Fitness Functions

#### FF-030: No Dynamic in New Code

```
Pattern:  \bdynamic\b
Scope:    Evaluators/ and CompiledQueries/ directories
Allowed:  Only inside methods marked [Obsolete] (ExecuteAnalyticsAsync legacy bridge)
Purpose:  Prevent reintroduction of untyped execution paths
```

#### FF-031: Pipeline Depth = 1

```
Method:   Reflect on ISpecificationEvaluator implementations in assembly
Filter:   Exclude decorators (CircuitBreakerSpecificationEvaluator)
Assert:   Exactly 1 concrete evaluator (SpecificationEvaluator)
Purpose:  Prevent decorator chain regrowth
```

#### FF-032: Feature Flag Budget

```
Method:   Reflect on PersistenceFeatureFlags public properties
Assert:   Count ≤ 3
Purpose:  Prevent configuration explosion
```

#### FF-033: No Convert.ChangeType in New Code

```
Pattern:  Convert\.ChangeType
Scope:    Evaluators/ and CompiledQueries/ directories
Allowed:  Only inside methods marked [Obsolete]
Purpose:  Prevent boxing regression in aggregation pipeline
```

#### FF-034: Grouped Analytics Wired

```
Pattern:  IGroupedAnalyticsSpecification
Scope:    SpecificationEvaluator.cs
Assert:   At least one pattern match or type check exists
Purpose:  Prevent regression of the "silent wrong results" bug
```

#### FF-035: Compiled Query Coverage Gate

```
Method:   Integration test with 20 representative specifications
Assert:   ≥70% compiled (14/20 pass ShouldCompile)
Assert:   Cache hit rate > 0.60 after warmup cycle
Purpose:  Ensure compiled path remains dominant
```

### Updated Fitness Functions

| ID | Current | V14.2 |
|:---|:--------|:------|
| FF-001 | Budget: 5,800 lines | Budget: 5,000 lines |
| FF-002 | Excludes: AnalyticsQueryBuilder, CompiledQueryRewriter, CollectionComparer | Excludes: AnalyticsQueryBuilder ([Obsolete], V15 removal), CompiledQueryRewriter |
| FF-005 | Budget: 6 flags | Budget: 3 flags |
| FF-008 | Excludes: ShadowExecutionChannel.cs | No exclusions |
| FF-009 | Excludes: ShadowExecutionChannel.cs | No exclusions |
| FF-011 | Scans ShadowExecutionChannel.cs | Removed (file deleted) |

---

## 7. AI-Friendly Rules

### Rule 1: Specification Generation Contract

AI-generated specifications MUST follow one of these patterns:

```csharp
// Pattern A: List/Single query
public class OrdersByCustomerSpec : Specification<Guid, Order>
{
    public OrdersByCustomerSpec(Guid customerId)
    {
        AddCriteria(o => o.CustomerId == customerId);
        AddInclude(o => o.Items);
        ApplyOrderBy(o => o.CreatedAt);
    }
}

// Pattern B: Typed aggregation
public class OrderTotalSpec : SumSpecification<Guid, Order, decimal>
{
    public OrderTotalSpec(Guid customerId)
    {
        AddCriteria(o => o.CustomerId == customerId);
        SetSelector(o => o.Total);
    }
}

// Pattern C: Typed grouped analytics
public class SalesByRegionSpec
    : GroupedAnalyticsSpecification<Guid, Order, string, SalesByRegionResult>
{
    public SalesByRegionSpec()
    {
        SetGroupBy(o => o.Region);
        SetProjection(g => new SalesByRegionResult
        {
            Region = g.Key,
            Total = g.Sum(o => o.Total),
            Count = g.Count()
        });
    }
}
```

### Rule 2: Forbidden Patterns

AI-generated code MUST NOT:

| Pattern | Reason | Alternative |
|:--------|:-------|:------------|
| `dynamic` keyword | Bypasses type safety | Use generic type parameters |
| `System.Reflection` in execution path | Performance + correctness | Use compile-time overloads or pattern matching |
| `Convert.ChangeType` | Boxing + reflection | Use typed generics |
| `MethodInfo.Invoke` | Runtime dispatch | Use static overloaded methods |
| `Task<object>` return types | Untyped aggregation | Use `Task<TResult>` |
| `LambdaExpression` in public API | Erases type information | Use `Expression<Func<T, R>>` |
| `IAnalyticsSpecification` | Deprecated | Use `IAggregationSpecification` or `IGroupedAnalyticsSpecification` |
| New feature flags | Configuration explosion | Extend existing modular configuration |

### Rule 3: Extension Safety

To add a new specification type:

1. Define the interface in `Dsr.Architecture.Domain.Specifications` with compile-time generic parameters
2. Add a pattern match in `SpecificationEvaluator` for the new interface
3. Add a fitness function that verifies the new interface is wired
4. Never add an `else` fallback that silently degrades — always fail fast

### Rule 4: Compiled Query Compatibility

When creating specifications intended for compiled queries:

1. Avoid `string.Contains` / `string.StartsWith` with `StringComparison` overloads (not all providers support them)
2. Avoid conditional includes (includes must be deterministic per specification type)
3. Keep expression trees simple — the complexity analyzer will reject over-complex specs
4. Test with `ShouldCompile` assertion in unit tests

### Rule 5: Modular Configuration

The architecture supports two modes without code changes:

**Mode A — Simple Monolith:**
```csharp
services.AddCompiledQueriesPersistence(config);
// That's it. Compiled queries enabled by default.
// No resilience, no bounded cache, no warmup.
```

**Mode B — Distributed System:**
```csharp
services.AddCompiledQueriesPersistence(config);
services.AddQueryResiliency(options => {
    options.FailureThreshold = 5;
    options.BreakDuration = TimeSpan.FromSeconds(30);
});
services.AddPersistenceVerification(options => {
    options.EnableCacheValidator = true;
});
// Bounded cache via config: FeatureFlags:Persistence:UseBoundedCache = true
// Warmup via config: FeatureFlags:Persistence:EnableWarmup = true
```

No feature flags gate the execution pipeline itself. Feature flags only control optional infrastructure.

---

## 8. Success Criteria

### Phase 1 Complete When:
- [ ] `ExecuteGroupedAsync` exists on `ISpecificationEvaluator`
- [ ] `IGroupedAnalyticsSpecification` is dispatched via `TypedAnalyticsQueryBuilder`
- [ ] Calling `ExecuteAnalyticsAsync` with `IGroupedAnalyticsSpecification` logs deprecation warning
- [ ] Regression test proves grouped analytics return correct results

### Phase 2 Complete When:
- [ ] 6 source files + 2 test files deleted (~1,200 lines removed)
- [ ] 3 feature flags removed (ShadowModeEnabled, ShadowSampleRate, UseNewSpecificationEvaluator)
- [ ] DI registers `SpecificationEvaluator` directly (no keyed services, no decorator chain)
- [ ] `ActivitySource` tracing active in evaluator
- [ ] All existing tests pass (minus deleted shadow/canary tests)

### Phase 3 Complete When:
- [ ] Complexity threshold = 12 with recalibrated scoring
- [ ] `IAggregationSpecification` supports `CompileQuery` (default interface method)
- [ ] Aggregation base classes implement `CompileQuery`
- [ ] `ExpressionFingerprintBuilder` implemented and gated behind flag
- [ ] Warmup service registered and functional
- [ ] Integration test: ≥70% of 20 representative specs compile

### Phase 4 Complete When:
- [ ] FF-030 through FF-035 passing
- [ ] FF-001, FF-002, FF-005, FF-008, FF-009 budgets updated
- [ ] FF-011 removed (file deleted)
- [ ] Integration test: cache hit rate > 0.60

### Phase 5 Complete When:
- [ ] `ExecuteAnalyticsAsync` marked `[Obsolete]`
- [ ] V15 removal checklist documented
- [ ] Migration examples in documentation

### V14.2 Complete When:
- [ ] All phases above complete
- [ ] Zero `System.Reflection` imports in evaluator (excluding `[Obsolete]` legacy bridge)
- [ ] Zero `dynamic` in new code paths
- [ ] Pipeline depth = 1
- [ ] Feature flags ≤ 3
- [ ] Compiled query coverage ≥ 70%
- [ ] All fitness functions passing
- [ ] Full test suite green

---

## Appendix A: File Change Summary

### Files to Delete (8 files, ~1,200 lines)

| File | Lines | Phase |
|:-----|------:|:-----:|
| `Observability/ShadowSpecificationExecutor.cs` | 471 | 2 |
| `Observability/ShadowExecutionChannel.cs` | 118 | 2 |
| `Observability/CollectionComparer.cs` | 160 | 2 |
| `Observability/CanarySpecificationExecutor.cs` | ~90 | 2 |
| `Observability/LoggingSpecificationExecutor.cs` | ~80 | 2 |
| `Observability/BoundedCompiledQueryCache.cs` | ~60 | 2 |
| `Tests/.../ShadowExecutionChannelTests.cs` | ~100 | 2 |
| `Tests/.../ShadowSpecificationExecutorTests.cs` | ~120 | 2 |

### Files to Create (2 files, ~300 lines)

| File | Lines | Phase |
|:-----|------:|:-----:|
| `CompiledQueries/ExpressionFingerprintBuilder.cs` | ~100 | 3 |
| `Tests/.../FitnessFunctions/PipelineConsolidationFitnessTests.cs` | ~200 | 4 |

### Files to Modify (10 files)

| File | Phase | Nature of Change |
|:-----|:-----:|:-----------------|
| `CompiledQueries/Interfaces/ISpecificationEvaluator.cs` | 1 | Add `ExecuteGroupedAsync` |
| `Evaluators/SpecificationEvaluator.cs` | 1,2,3 | Wire grouped analytics, add tracing, add compiled aggregation |
| `DependencyInjection.cs` | 2,3 | Simplify DI, register warmup |
| `Observability/PersistenceFeatureFlags.cs` | 2 | Remove 3 flags |
| `CompiledQueries/SpecificationComplexityAnalyzer.cs` | 3 | Recalibrate scoring |
| `Domain.Specifications/IAggregationSpecification.cs` | 3 | Add `CompileQuery` default method |
| `Domain.Specifications/Aggregations/*.cs` | 3 | Implement `CompileQuery` |
| `CompiledQueries/CompiledQueryWarmupService.cs` | 3 | Wire into DI |
| `Tests/.../FitnessFunctions/ArchitecturalFitnessTests.cs` | 4 | Update budgets |
| `Tests/.../FitnessFunctions/ReflectionEliminationFitnessTests.cs` | 4 | Update exclusion lists |

---

## Appendix B: V15 Readiness

V14.2 leaves the legacy `IAnalyticsSpecification` path alive behind `[Obsolete]`. V15 removes it entirely:

```
V14.2 state:
  ├── New typed path (default, compiled)      ← all new code uses this
  └── Legacy path ([Obsolete], uncompiled)    ← existing consumers, migration window

V15 state:
  └── Typed path only                         ← legacy path deleted
```

**V15 deletion scope:**
- `IAnalyticsSpecification` interface + `AnalyticsSpecification` base class
- `AnalyticsQueryBuilder.cs` (last file with `MakeGenericMethod`)
- `ExecuteAnalyticsAsync` method from `ISpecificationEvaluator`
- Legacy aggregation helpers in `SpecificationEvaluator` (ExecuteSum, ExecuteAvg, etc.)
- All `#pragma warning disable CS0618` blocks
- FF-020/FF-021 exclusion for `AnalyticsQueryBuilder.cs`

**Estimated V15 deletion:** ~500 additional lines, bringing the persistence layer to ~4,500 lines total.
