# V14 Production Certification Audit Report

**Document**: EF-Review-Plan14.md
**Date**: 2026-04-10
**Auditor**: Principal Architecture Review — Production Certification
**Scope**: `Dsr.Architecture.Infrastructure.Persistence.EntityFramework` (V14 Refactor)
**Objective**: Validate reflection elimination, type safety, and production readiness

---

## 1. CERTIFICATION VERDICT

### **SAFE TO PROCEED TO V14.1 — WITH CONDITIONS**

The V14 refactor achieves its primary goal: **runtime reflection is eliminated from the new typed pipeline** (`IAggregationSpecification`, `IGroupedAnalyticsSpecification`, `TypedAggregationDispatcher`). The legacy `IAnalyticsSpecification` path retains one `MethodInfo.Invoke` call but is correctly marked `[Obsolete]`, gated behind the old pipeline, and scheduled for V15 removal.

**Conditions for V14.1 proceed:**
1. Fix CRITICAL-01 (AnalyticsQueryBuilder reflection in legacy GroupBy path)
2. Fix HIGH-01 (SumSpecification boxing/Convert.ChangeType)
3. Acknowledge HIGH-02 through HIGH-04 as V14.1 hardening scope

---

## 2. CRITICAL ISSUES

### CRITICAL-01: `AnalyticsQueryBuilder.BuildGroupByQueryInternal` — Runtime `MethodInfo.Invoke` on Legacy Path

**File**: `CompiledQueries/Analytics/AnalyticsQueryBuilder.cs:74-75`

```csharp
var method = BuildGroupByTypedMethod.MakeGenericMethod(typeof(TId), typeof(TAggregate), keyType);
return (IQueryable<dynamic>)method.Invoke(null, [query, spec, groupByExpr])!;
```

**Classification**: **DANGEROUS** — This is a runtime execution path, not bootstrapping.

**Explanation**: When `ExecuteAnalyticsAsync` is called with a `GroupByExpression`, the `SpecificationEvaluator` at line 278 delegates to `BuildAnalyticsQuery`, which calls `BuildGroupByQueryInternal`. This performs `MakeGenericMethod` + `Invoke` **per query execution**, not at static init.

**Impact**: Any consumer using `IAnalyticsSpecification` with GroupBy will hit runtime reflection on every call. While this is the legacy (`[Obsolete]`) path, it is the **only** GroupBy path currently wired into `SpecificationEvaluator.ExecuteAnalyticsAsync`. The new `TypedAnalyticsQueryBuilder` exists but is **not integrated** into the evaluator — there is no code path in `SpecificationEvaluator` that dispatches to it.

**Mitigation**: This is acceptable as a transitional state **only if**:
1. `ExecuteAnalyticsAsync` is not called in production with GroupBy specs via the new evaluator
2. The `AutoCompiledSpecificationExecutor` (old pipeline) handles all GroupBy calls
3. V14.1 adds `IGroupedAnalyticsSpecification` dispatch to `SpecificationEvaluator`

**Required Action**: Add `IGroupedAnalyticsSpecification` dispatch in `ExecuteAnalyticsAsync` or `ExecuteScalarAsync` within V14.1, routing to `TypedAnalyticsQueryBuilder` before falling through to legacy `AnalyticsQueryBuilder`.

---

## 3. HIGH PRIORITY ISSUES

### HIGH-01: Boxing and `Convert.ChangeType` in Typed Aggregation Specs

**File**: `Dsr.Architecture.Domain.Specifications/Aggregations/SumSpecification.cs:29-54`
**Also**: `Evaluators/SpecificationEvaluator.cs:350-364` (legacy path, same pattern)

```csharp
object result = Selector switch
{
    Expression<Func<TAggregate, int>> s => await ...SumAsync(query, s, ct),
    // ... all branches box to object
    _ => throw new NotSupportedException(...)
};
return (TValue)result;  // SumSpecification
return (T)Convert.ChangeType(result, typeof(T));  // SpecificationEvaluator
```

**Problem**: Every aggregation result is boxed into `object` then unboxed via cast or `Convert.ChangeType`. This contradicts the "zero boxing" goal:
- `SumSpecification<TId, TAggregate, int>` where `TValue = int`: an `int` is boxed, then unboxed to `int`
- `Convert.ChangeType` in the legacy path is worse — it goes through `IConvertible`, allocates, and can silently truncate (e.g., `double` → `int`)

**Impact**: Per-query allocation of one boxed struct. Not a production blocker, but a design smell given the "zero reflection/zero overhead" goal.

**Fix (V14.1)**: Replace pattern matching on `Selector` with overload resolution in `TypedAggregationDispatcher` — the dispatcher already exists and handles this correctly for `SumAsync`. The `SumSpecification.ExecuteAsync` should call `TypedAggregationDispatcher.SumAsync(query, Selector, ct)` directly, which uses C# overload resolution (no boxing).

---

### HIGH-02: `ExecuteMaxInternal` / `ExecuteMinInternal` — String-Based Type Dispatch

**File**: `Evaluators/SpecificationEvaluator.cs:412-438`

```csharp
object? result = selector.ReturnType.Name switch
{
    "Int32" => await query.MaxAsync((Expression<Func<TAggregate, int>>)selector, ct),
    "Int64" => await query.MaxAsync((Expression<Func<TAggregate, long>>)selector, ct),
    // ...
};
```

**Problem**: `ReturnType.Name` is a string comparison — fragile, culture-insensitive (though .NET type names are invariant), and loses compile-time safety. This is the legacy analytics path only, but it sets a bad precedent.

**Impact**: Low for production safety (type names are stable in .NET), but a maintenance hazard. Missing types (e.g., `DateTime`, `DateTimeOffset`, custom `IComparable<T>`) will throw `NotSupportedException` silently.

**Fix (V14.1)**: These methods only exist to support `ExecuteAnalyticsAsync` scalar path (no GroupBy). Once `IAggregationSpecification` is the primary path, these become dead code. Mark `[Obsolete]` and remove in V15.

---

### HIGH-03: `TypedAggregationDispatcher.AverageAsync` — Broken Generic Signature

**File**: `Dsr.Architecture.Domain.Specifications/Aggregations/TypedAggregationDispatcher.cs:79-103`

```csharp
public static async Task<TResult> AverageAsync<TAggregate, TValue, TResult>(...)
{
    object result = selector switch { ... };
    return (TResult)Convert.ChangeType(result, typeof(TResult));
}
```

**Problem**: This method has **3 generic type parameters** (`TAggregate, TValue, TResult`) but EF Core's `AverageAsync` return types are fixed:
- `int` → `double`, `long` → `double`, `decimal` → `decimal`, `double` → `double`, `float` → `float`

The caller must know both `TValue` and `TResult` at compile time, making this method harder to call correctly than the direct EF Core overloads. Additionally, `Convert.ChangeType` introduces the same boxing problem as HIGH-01.

**Impact**: Consumers may pass incorrect `TResult` (e.g., `int`) and get a runtime `InvalidCastException`. No compile-time guard.

**Fix (V14.1)**: Replace with explicit overloads per input type:
```csharp
public static Task<double> AverageAsync<T>(IQueryable<T> q, Expression<Func<T, int>> s, CancellationToken ct) => ...
public static Task<decimal> AverageAsync<T>(IQueryable<T> q, Expression<Func<T, decimal>> s, CancellationToken ct) => ...
```

---

### HIGH-04: `SpecificationEvaluator.ExecuteListAsync` — Unsafe `as` Cast from Cache

**File**: `Evaluators/SpecificationEvaluator.cs:124-125`

```csharp
var compiled = _cache.GetOrAdd(key, () => spec.Create()) as Func<DbContext, Task<List<TAggregate>>>
    ?? throw new InvalidOperationException($"Compiled query for key {key} is not a valid delegate type.");
```

**Problem**: The cache stores `Delegate` (base type). Retrieval uses `as` cast. If a cache key collision occurs (different spec types producing the same key), the `as` returns `null` and throws — correct behavior, but the error message is misleading. The real bug would be a key collision, not an invalid delegate type.

**Impact**: Functional correctness is maintained (fail-fast), but debugging a key collision would be confusing.

**Fix (V14.1)**: Use `CompiledQueryCache.GetOrAdd<TResult>()` typed overload (already exists per test FF-022) instead of untyped `GetOrAdd`. This would catch type mismatches at the cache level with a clearer error.

---

## 4. ARCHITECTURAL GAPS

### GAP-01: `TypedAnalyticsQueryBuilder` Is Not Wired Into Any Execution Path

**File**: `CompiledQueries/Analytics/TypedAnalyticsQueryBuilder.cs`

The `TypedAnalyticsQueryBuilder.BuildGroupedQuery` method exists and is fully typed (zero reflection). However, **no code in the evaluator, executor, or DI pipeline calls it**. The `SpecificationEvaluator.ExecuteAnalyticsAsync` checks for `IAnalyticsSpecification` (legacy) but never checks for `IGroupedAnalyticsSpecification`.

**Gap**: The typed replacement is built but not integrated. Consumers implementing `IGroupedAnalyticsSpecification` have no way to execute through the standard pipeline.

**Required (V14.1)**: Add dispatch in `SpecificationEvaluator`:
```csharp
if (spec is IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> grouped)
    return TypedAnalyticsQueryBuilder.BuildGroupedQuery(query, grouped);
```
Note: This requires solving the `TKey`/`TResult` type parameter problem — the evaluator's `ExecuteAnalyticsAsync` signature returns `IReadOnlyList<dynamic>`, but `IGroupedAnalyticsSpecification` returns `IQueryable<TResult>`. This is a V14.1 design decision.

---

### GAP-02: Dual Pipeline Divergence Risk

**Observation**: `SpecificationEvaluator` (new) and `AutoCompiledSpecificationExecutor` (old) both implement query execution, but with different code paths:

| Feature | `SpecificationEvaluator` | `AutoCompiledSpecificationExecutor` |
|---------|--------------------------|-------------------------------------|
| Cardinality enforcement | Yes (flag-gated) | No |
| Fallback ordering | Yes (expression tree) | Unknown |
| Scalar aggregation | Pattern matching dispatch | Delegates to evaluator? |
| Analytics/GroupBy | Delegates to `AnalyticsQueryBuilder` | Delegates to `AnalyticsQueryBuilder` |

Both pipelines exist simultaneously. The `ShadowSpecificationExecutor` compares them, but the comparison is count-based only (no deep value comparison for lists). A subtle semantic difference (e.g., ordering) would not be detected.

**Risk**: Medium. Shadow mode mitigates this, but the lack of deep comparison for list results means behavioral divergence could go undetected until Phase 5.

---

### GAP-03: No Typed Aggregation Path in `ICompiledSpecificationExecutor`

The `ICompiledSpecificationExecutor` interface has `ExecuteScalarAsync<T, TId, TAggregate>` but the old pipeline (`AutoCompiledSpecificationExecutor`) does not check for `IAggregationSpecification<TId, TAggregate, T>`. Only `SpecificationEvaluator` does. This means the **new typed aggregation path only works in Phase 5** (when `CanarySpecificationExecutor` wraps the evaluator) or in shadow mode's candidate pipeline.

**Gap**: Until Phase 5 is enabled, `IAggregationSpecification` implementations will not be executed via their typed `ExecuteAsync` method through the old pipeline.

---

## 5. PERFORMANCE RISKS

### PERF-01: Expression Allocation in Fallback Ordering (Low)

**File**: `Evaluators/SpecificationEvaluator.cs:91-95`

```csharp
var param = Expression.Parameter(typeof(TAggregate), "e");
var idAccess = Expression.Property(param, nameof(IEntity<TId>.Id));
var converted = Expression.Convert(idAccess, typeof(object));
var lambda = Expression.Lambda<Func<TAggregate, object>>(converted, param);
```

This builds a new expression tree **every time** a spec uses Skip/Take without OrderBy. Expression construction is not free (~microseconds + allocations).

**Mitigation**: Cache per `TAggregate` type. Low priority — this is a warning path that should be rare in production.

---

### PERF-02: `.Cast<object>().ToListAsync()` in Analytics Path

**File**: `Evaluators/SpecificationEvaluator.cs:279`

```csharp
var results2 = await query2.Cast<object>().ToListAsync(ct);
return results2.Cast<dynamic>().ToList();
```

Double materialization: `ToListAsync` materializes to `List<object>`, then `.Cast<dynamic>().ToList()` creates a second `List<dynamic>`. Since `dynamic` is just `object` at runtime, the second `.ToList()` is a redundant allocation.

**Fix**: `return (await query2.Cast<object>().ToListAsync(ct)).Cast<dynamic>().ToList();` → just return `results2` cast directly, or change return type.

---

### PERF-03: Closure Captures in Shadow Mode

**File**: `Observability/ShadowSpecificationExecutor.cs:85-88`

```csharp
EnqueueShadowWork(async shadowCt =>
{
    await ExecuteShadowListAsync(contextType, spec, primaryResult, ...);
});
```

Each shadow execution captures `spec`, `primaryResult`, `contextType`, and string values in a closure. The closure allocates a state machine + delegate. At high throughput with `ShadowSampleRate = 1.0`, this is one allocation per query.

**Impact**: Acceptable for shadow mode (which is temporary). Not a production concern once shadow mode is disabled.

---

## 6. REFLECTION INVENTORY — FINAL CLASSIFICATION

| File | Line(s) | Pattern | Classification |
|------|---------|---------|----------------|
| `CompiledQueryRewriter.cs` | 20-42 | `GetMethods()`, static readonly fields | **SAFE** — Static init, expression tree construction |
| `CompiledQueryRewriter.cs` | 55-56 | `GetMethod().MakeGenericMethod()` | **SAFE** — Expression tree construction per call, but cheap and necessary for EF.CompileQuery |
| `CompiledQueryRewriter.cs` | 88-122 | `MakeGenericMethod()` per-call | **SAFE** — Expression tree construction, not execution. These build expressions for EF.CompileQuery, they don't invoke methods |
| `AnalyticsQueryBuilder.cs` | 22-41 | `GetMethods()`, static readonly fields | **SAFE** — Static init |
| `AnalyticsQueryBuilder.cs` | 74-75 | `MakeGenericMethod().Invoke()` | **DANGEROUS** — Runtime execution of GroupBy dispatch. Legacy path only |
| `AnalyticsQueryBuilder.cs` | 92-93 | `GetConstructor()`, `GetMethod("Add")` | **SAFE** — Expression tree construction (building Dictionary init expressions) |
| `AnalyticsQueryBuilder.cs` | 138, 155 | `MakeGenericMethod()` | **SAFE** — Expression tree construction for aggregation within GroupBy projections |
| `CollectionComparer.cs` | 98 | `GetProperties(BindingFlags)` | **SAFE** — Shadow mode only, once per type, cached. V15 removal target |

**Summary**: 1 DANGEROUS reflection site (legacy GroupBy path). All others are bootstrapping or expression tree construction.

---

## 7. LEGACY PATH VALIDATION

### Obsolete Markers

| Interface/Class | Marked `[Obsolete]` | Active Usage |
|-----------------|---------------------|--------------|
| `IAnalyticsSpecification<TId, TAggregate>` | Yes — V15 removal | Used in `SpecificationEvaluator.ExecuteScalarAsync` (fallback), `ExecuteAnalyticsAsync`, `AnalyticsQueryBuilder` |
| `AnalyticsSpecification<TId, TAggregate>` | Yes — V15 removal | Base class for legacy specs |

**Finding**: The `[Obsolete]` interfaces are correctly marked. The `SpecificationEvaluator` correctly prioritizes `IAggregationSpecification` over `IAnalyticsSpecification` in `ExecuteScalarAsync` (line 188 checks `IAggregationSpecification` first). The `#pragma warning disable CS0618` is correctly scoped.

### Deleted Files

| File | Status |
|------|--------|
| `ReflectionAggregationHelper.cs` | **DELETED** — Confirmed not present |
| `DynamicTypeFactory.cs` | **DELETED** — Confirmed not present (git status shows `D`) |
| `AggregationExpressionBuilder.cs` | **DELETED** — Confirmed not present (git status shows `D`) |

### Hidden Fallback Risk

In `SpecificationEvaluator.ExecuteScalarAsync` (line 199-223): if a spec implements **neither** `IAggregationSpecification` nor `IAnalyticsSpecification`, the method throws `InvalidOperationException`. This is correct — no silent fallback.

---

## 8. SHADOW MODE COMPATIBILITY

### Verification

| Aspect | Status | Notes |
|--------|--------|-------|
| `ShadowSpecificationExecutor` works with new pipeline | **PASS** | Correctly resolves `ISpecificationEvaluator` as candidate |
| No duplicated logic | **PASS** | Shadow executor delegates to both pipelines, doesn't reimplement |
| Fail-fast on misconfiguration | **PASS** | Constructor throws if `ShadowModeEnabled=true` without channel |
| Thread-safe sampling | **PASS** | Uses `Random.Shared` (CRIT-03 fix verified) |
| Bounded backpressure | **PASS** | `ShadowExecutionChannel` with capacity 64, `DropOldest` |
| Semaphore leak prevention | **PASS** | No `CancellationToken` passed to `Task.Run` (CRIT-01) |

### Divergence Risk

The shadow executor compares:
- **Lists**: Count only (no deep comparison beyond element count)
- **Scalars**: Type-aware equality with float/double epsilon
- **Single**: `CollectionComparer.AreEqual` for deep structural comparison
- **Dynamic/Analytics**: Count only

**Gap**: List comparison is count-only. Two pipelines returning the same count but different elements would not be detected. This is a known limitation documented in V12 Fix #4 (LOH guard).

---

## 9. TEST COVERAGE QUALITY

### Strengths

| Test Suite | Coverage | Quality |
|------------|----------|---------|
| `ReflectionEliminationFitnessTests` | Reflection patterns, file deletion, typed overloads | **Excellent** — FF-020 through FF-026 form a regression safety net |
| `ConcurrencySafetyFitnessTests` | Task.Run usage, Random.Shared, CancellationToken in Task.Run | **Excellent** — Directly prevents CRIT-01, CRIT-03 |
| `ShadowExecutionChannelTests` | Semaphore leaks, bounded concurrency, metrics | **Excellent** — 100+ concurrent tasks with timeout assertions |
| `ShadowSpecificationExecutorTests` | Fail-fast, thread-safe sampling, distribution bounds | **Good** |
| `CompiledQueryRegressionTests` | Hit/miss tracking, thread safety, typed overloads | **Good** |
| `ArchitecturalFitnessTests` | Line budget, dependency graph, return types | **Good** — Drift detection |

### Critical Gaps

| Missing Test | Impact | Priority |
|--------------|--------|----------|
| **Sum/Avg/Max/Min aggregation correctness** | No test validates that `SumSpecification<..., decimal>` produces the correct SQL or returns the correct value against an actual DbContext | **HIGH** — Must add in V14.1 |
| **Grouped analytics correctness** | `SpecificationEvaluatorTests` tests a `TestAnalyticsSpec` with Count only. No test for Sum/Avg within GroupBy | **HIGH** |
| **Having clause** | `IAnalyticsSpecification.HavingExpression` is defined but no test validates it produces correct SQL | **MEDIUM** |
| **Empty collection behavior** for aggregations | No test for `SumAsync` on empty table (returns 0), `AverageAsync` on empty table (throws `InvalidOperationException`), `MaxAsync`/`MinAsync` on empty table (throws) | **HIGH** — Production edge case |
| **Nullable aggregation handling** | `SumSpecification` handles nullable selectors, but no test verifies null propagation | **MEDIUM** |
| **`IAggregationSpecification` dispatch through evaluator** | `SpecificationEvaluatorTests.ExecuteScalarAsync_ReturnsCount` tests the old analytics path, not the new `IAggregationSpecification` path at line 188 | **HIGH** |
| **Multi-aggregation scenario** | No test for spec with 2+ aggregations (Sum + Count + Avg on same query) | **MEDIUM** |
| **`TypedAnalyticsQueryBuilder` integration** | File exists, zero tests. Not wired into any execution path | **HIGH** |

---

## 10. FINAL RECOMMENDATION

### Can we proceed to V14.1?

**YES** — with the following conditions:

### MUST fix before V14.1 work begins (blockers):

1. **Document CRITICAL-01 as a known legacy limitation** — The `AnalyticsQueryBuilder.Invoke` on line 75 is acceptable ONLY because:
   - It is behind the `[Obsolete]` `IAnalyticsSpecification` interface
   - The fitness test FF-021 explicitly allows it
   - V15 will delete it entirely
   - Add a code comment on line 75: `// V14 KNOWN: Runtime reflection — scheduled for V15 removal with IAnalyticsSpecification`

### MUST fix within V14.1 scope:

2. **Wire `IGroupedAnalyticsSpecification` into `SpecificationEvaluator`** (GAP-01) — Without this, the typed GroupBy path is dead code
3. **Add aggregation correctness tests** — Sum, Avg, Max, Min against InMemory or SQLite provider for both `IAggregationSpecification` path and legacy path
4. **Add empty collection edge case tests** — Particularly for Avg/Max/Min which throw on empty sets
5. **Fix `SumSpecification` boxing** (HIGH-01) — Route through `TypedAggregationDispatcher` overloads instead of pattern matching to `object`

### SHOULD fix within V14.1 (recommended):

6. **Replace `Convert.ChangeType` in `AverageAsync` dispatcher** (HIGH-03) — Use explicit overloads per input type
7. **Use typed `GetOrAdd<TResult>` in `SpecificationEvaluator`** (HIGH-04) — Already available per FF-022
8. **Cache fallback ordering expression** (PERF-01) — Static `ConcurrentDictionary<Type, Expression>` keyed by `TAggregate`
9. **Eliminate double `.ToList()` in analytics path** (PERF-02)

### V14.1 success criteria:

- [ ] `IGroupedAnalyticsSpecification` dispatches through `TypedAnalyticsQueryBuilder` in the evaluator
- [ ] All 5 aggregation types have correctness tests (Count, Sum, Avg, Max, Min)
- [ ] Empty collection behavior is tested and documented
- [ ] No `Convert.ChangeType` in the typed aggregation path
- [ ] FF-020 through FF-026 pass (already passing)
- [ ] Shadow mode detects no regressions in staging

---

## Appendix A: File-by-File Reflection Classification

| File | Reflection Patterns | Classification | Notes |
|------|---------------------|----------------|-------|
| `Evaluators/SpecificationEvaluator.cs` | `Expression.Property()` | **NO REFLECTION** | Expression tree API, not System.Reflection |
| `CompiledQueries/CompiledQueryRewriter.cs` | `GetMethods()`, `MakeGenericMethod()` | **SAFE** | Static init + expression construction |
| `CompiledQueries/Analytics/AnalyticsQueryBuilder.cs` | Static `GetMethods()` + Runtime `Invoke` | **MIXED** | Static fields SAFE; line 75 DANGEROUS (legacy) |
| `CompiledQueries/Analytics/TypedAnalyticsQueryBuilder.cs` | None | **CLEAN** | Fully typed, zero reflection |
| `Observability/CollectionComparer.cs` | `GetProperties()` | **SAFE** | Shadow-mode only, cached, V15 removal |
| `Aggregations/TypedAggregationDispatcher.cs` | None | **CLEAN** | Fully typed overload dispatch |
| `Aggregations/SumSpecification.cs` | None | **CLEAN** | Pattern matching (not reflection) |
| All other `.cs` files | None | **CLEAN** | — |

---

*Report generated: 2026-04-10*
*Auditor: Principal Architecture Review — Production Certification*
*Next review: V14.1 completion gate*
