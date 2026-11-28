# EF Core Specification Pipeline — Refactoring Plan

**Date:** 2026-04-06
**Status:**  ✅ EXECUTED — All phases completed (see [Execution Summary](SummaryPlanExecution.md))
**Scope:** `Dsr.Architecture.Infrastructure.Persistence.EntityFramework` + `Dsr.Architecture.Domain.Specifications`
**Goal:** Enterprise-grade, safe, incremental refactor of the persistence layer
**Result:** 10 tests passing, 0 build errors, feature-flag pipeline migration ready for production

---

## TABLE OF CONTENTS

1. [Phase 1: Correctness (Critical Fixes)](#1-phase-1-correctness-critical-fixes)
2. [Phase 2: Performance & Scalability](#2-phase-2-performance--scalability)
3. [Phase 3: Architectural Refactor](#3-phase-3-architectural-refactor)
4. [Task Breakdown by Issue](#4-task-breakdown-by-issue)
5. [New Component Design](#5-new-component-design)
6. [Expression System Fix](#6-expression-system-fix)
7. [Cache Redesign](#7-cache-redesign)
8. [Analytics Pipeline Redesign](#8-analytics-pipeline-redesign)
9. [Repository Simplification](#9-repository-simplification)
10. [Migration Strategy](#10-migration-strategy)
11. [Testing Strategy](#11-testing-strategy)
12. [Performance Validation](#12-performance-validation)

---

## 1. PHASE 1: CORRECTNESS (Critical Fixes)

**Objective:** Fix bugs that produce incorrect results or cause runtime failures. No API changes.

### Phase 1.1 — Fix Expression.And/Or (Expression.Invoke)

- **Problem:** `SpecificationExtensions.cs` uses `Expression.Invoke(left, param)` and `Expression.Invoke(right, param)`. EF Core's query translator cannot translate `Invoke` nodes. Specs combined with `.And()` / `.Or()` silently fail at runtime with `InvalidOperationException: The LINQ expression could not be translated`.
- **Fix:** Replace `Invoke`-based composition with `ParameterRebinder` (see Section 6 for full design).
- **Files:** `src/Dsr.Architecture.Domain.Specifications/Extensions/SpecificationExtensions.cs`
- **Risk:** **Medium** — all `.And()` / `.Or()` usage must be regression-tested
- **Rollback:** Revert to `Invoke` version; breakage resumes only for combined specs, not independent ones (those still work)

### Phase 1.2 — SpecCardinality enforcement

- **Problem:** `Specification.SpecCardinality` is set via `.Cardinality()` but `AutoCompiledSpecificationExecutor.ExecuteAsync` always calls `.ToListAsync()` — ignoring `First`, `Single`, `FirstOrDefault`, `SingleOrDefault`, `Scalar`.
- **Fix:** In `SpecificationEvaluator.EvaluateTerminal()` (new), dispatch based on `SpecCardinality`:
  ```
  List        → ToListAsync()
  First       → FirstAsync()
  FirstOrDefault → FirstOrDefaultAsync()
  Single      → SingleAsync()
  SingleOrDefault → SingleOrDefaultAsync()
  ```
- **Files:** `ReadEFRepository.cs`, `AutoCompiledSpecificationExecutor.cs`
- **Risk:** **High** — behavior change for existing consumers that set cardinality and expect List behavior
- **Rollback:** Keep old executor as fallback behind toggle

### Phase 1.3 — Replace ScalarAggregationWrapper

- **Problem:** `ScalarAggregationWrapper<T>` implements `IQueryable<object>`, breaks EF's `IQueryProvider`, uses sync `.Count()` / `.Sum()` etc. instead of async. Returns `yield return result` — materializes synchronously and loses async benefits.
- **Fix:** Remove the wrapper entirely. Execute scalar aggregations directly via `ExecuteScalarAsync` in the evaluator, which already uses reflection-based async methods. Move the logic into `AnalyticsDispatcher` (see Section 5/8).
- **Files:** `AnalyticsQueryBuilder.cs` (delete `ScalarAggregationWrapper` and `ScalarAggregationQueryProvider` classes)
- **Risk:** **Medium** — any code path that enumerates the wrapper directly will break
- **Rollback:** Re-add wrapper classes; they are self-contained

### Phase 1.4 — Fix AnyAsync / CountAsync implementations

- **Problem:**
  - `AnyAsync` creates a full `AnalyticsSpecification`, sets `Paging(0, 1)`, executes a list query, then checks `.FirstOrDefault() is not null`. This is `SELECT TOP 1 ...` overhead instead of `EXISTS`.
  - `CountAsync` wraps a `COUNT` inside the analytics pipeline + dynamic type factory + `Cast<object>()` — massive overhead for a simple SQL `COUNT(*)`.
- **Fix:** Implement directly on `IQueryable<TAggregate>`:
  ```csharp
  AnyAsync   → query.AnyAsync(cancellationToken)
  CountAsync → query.CountAsync(cancellationToken)
  ```
  Apply only the spec's Criteria + NoTracking before the call.
- **Files:** `ReadEFRepository.cs`
- **Risk:** **Low** — result semantics identical, only efficiency changes
- **Rollback:** Trivial revert

---

## 2. PHASE 2: PERFORMANCE & SCALABILITY

**Objective:** Fix the cache system and compiled query infrastructure.

### Phase 2.1 — Replace ConcurrentDictionary with bounded MemoryCache

- **Problem:** `CompiledQueryCache` uses `ConcurrentDictionary<string, Delegate>` — unbounded, no eviction, no memory pressure handling.
- **Fix:** Replace with `IMemoryCache` from `Microsoft.Extensions.Caching.Memory`:
  ```csharp
  public sealed class CompiledQueryCache(IMemoryCache cache)
  {
      public Delegate GetOrAdd(string key, Func<Delegate> factory)
          => cache.GetOrCreate(key, entry =>
          {
              entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);
              entry.Size = 1;
              return factory();
          })!;
  }
  ```
  Register with `MemoryCacheOptions.SizeLimit` (e.g., 10000 entries).
- **Files:** `CompiledQueryCache.cs`, `DependencyInjection.cs`
- **Risk:** **Medium** — eviction means compiled queries may need recompilation; this is expected and harmless
- **Rollback:** Revert to `ConcurrentDictionary`

### Phase 2.2 — Canonicalize cache keys (remove constant values)

- **Problem:** `ExpressionFingerprintVisitor` only replaces parameter expressions but leaves constant expression values in the tree. `ExpressionStructuralHasher` then hashes those constants. Result: `Where(x => x.Id == 1)` and `Where(x => x.Id == 2)` produce DIFFERENT cache keys, defeating compiled query reuse.
- **Fix:** In `ExpressionFingerprintVisitor`, also visit `ConstantExpression` nodes and replace their values with a canonical placeholder (e.g., `"__C{type}_{index}__"`). This makes all structurally-identical expressions hash the same regardless of constant values.
  ```csharp
  protected override Expression VisitConstant(ConstantExpression node)
  {
      _constIndex++;
      return Expression.Constant($"__C{_constIndex}_{node.Type.Name}__", typeof(string));
  }
  ```
- **Files:** `ExpressionFingerprintVisitor.cs`
- **Risk:** **High** — changes every cache key, invalidating the entire existing cache on deploy. This is actually desirable — the old keys were wrong.
- **Rollback:** Revert visitor; accept unbounded/incorrect caching temporarily

### Phase 2.3 — Fix SpecificationComplexityAnalyzer property name mismatch

- **Problem:** `SpecificationComplexityAnalyzer` references `spec.OrderBy` and `spec.OrderByDescending` but `Specification<TId,TAggregate>` exposes `OrderByExpression` and `OrderByDescendingExpression`. The analyzer also references `spec.Skip`, `spec.Take`, `spec.NoTracking`, `spec.SplitQuery` which exist — but the `OrderBy` vs `OrderByExpression` mismatch suggests either NuGet vs source divergence or dead code paths.
- **Fix:** Audit the compiled interfaces (`ISpecification<TId,TAggregate>`) and the concrete `Specification<TId,TAggregate>` to ensure all property names match. Fix any mismatches in the analyzer or the interface.
- **Files:** `SpecificationComplexityAnalyzer.cs`, `ISpecification.cs`, `Specification.cs`
- **Risk:** **Low** — either fixes a compilation error or confirms an unused path
- **Rollback:** N/A (trivial change)

---

## 3. PHASE 3: ARCHITECTURAL REFACTOR

**Objective:** Introduce the `SpecificationEvaluator` central pipeline and simplify repositories.

### Phase 3.1 — Create SpecificationEvaluator

- **Objective:** Central hub that receives a `DbContext`, a specification, and a dispatch mode, then routes to the appropriate dispatcher.
- **See Section 5 for full design.**
- **Files (new):**
  - `SpecificationEvaluator.cs`
  - `Dispatchers/` directory with `DynamicDispatcher`, `CompiledDispatcher`, `AnalyticsDispatcher`
- **Risk:** **High** — replaces the core execution path
- **Rollback:** Feature toggle (see Section 10)

### Phase 3.2 — Refactor AutoCompiledSpecificationExecutor → SpecificationEvaluator

- **Approach:** Defer breaking changes by having the new `SpecificationEvaluator` coexist with the old `ICompiledSpecificationExecutor`. Both registered in DI under different service keys. Repositories continue using the old one until migrated.
- **Files:** `AutoCompiledSpecificationExecutor.cs` (eventually deleted)
- **Risk:** **Medium**
- **Rollback:** Switch DI registration back

### Phase 3.3 — Simplify ReadEFRepository

- **Objective:** Reduce `ReadEFRepository` to a thin adapter that delegates to `SpecificationEvaluator`. Remove try-catch boilerplate from every method (move to a single pipeline middleware or keep if application cross-cutting requirement).
- **See Section 9 for target structure.**
- **Risk:** **High** — changes the public API surface
- **Rollback:** Swap implementations in DI

---

## 4. TASK BREAKDOWN BY ISSUE

### Issue 1: SpecCardinality ignored

**Before:**
```csharp
// ReadEFRepository.GetAsync (line 168-175):
// Always does FirstOrDefault regardless of SpecCardinality
await _executor.ExecuteAsync(_context, spec, ct)
    .ContinueWith(t => t.Result.FirstOrDefault(), ct)
```

**After:**
```csharp
// SpecificationEvaluator.EvaluateTerminal():
return spec.SpecCardinality switch
{
    List              => (IEnumerable<T>)await query.ToListAsync(ct),
    First             => new[] { await query.FirstAsync(ct) },
    FirstOrDefault    => new[] { await query.FirstOrDefaultAsync(ct) },
    Single            => new[] { await query.SingleAsync(ct) },
    SingleOrDefault   => new[] { await query.SingleOrDefaultAsync(ct) },
    _                 => throw new NotSupportedException()
};
```

**Dependencies:** Requires SpecificationEvaluator to exist (Phase 3.1). If done incrementally, fix in `GetAsync` method directly first.

### Issue 2: Expression.Invoke breaks EF translation

**Before (SpecificationExtensions.cs:17-28):**
```csharp
public static Expression<Func<T, bool>> And<T>(
    this Expression<Func<T, bool>> left,
    Expression<Func<T, bool>> right)
{
    var param = Expression.Parameter(typeof(T));
    var body = Expression.AndAlso(
        Expression.Invoke(left, param),   // ← EF can't translate this
        Expression.Invoke(right, param));
    return Expression.Lambda<Func<T, bool>>(body, param);
}
```

**After:**
```csharp
public static Expression<Func<T, bool>> And<T>(
    this Expression<Func<T, bool>> left,
    Expression<Func<T, bool>> right)
{
    var param = Expression.Parameter(typeof(T));
    var leftBody = ParameterRebinder.ReplaceParameter(left.Body, left.Parameters[0], param);
    var rightBody = ParameterRebinder.ReplaceParameter(right.Body, right.Parameters[0], param);
    return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(leftBody, rightBody), param);
}
```

`ParameterRebinder` is a standard `ExpressionVisitor` that replaces one `ParameterExpression` with another in a tree. No `Invoke` needed.

**Dependencies:** None — standalone fix. Must be done first (Phase 1.1) because all subsequent changes assume EF-translatable expressions.

### Issue 3: ScalarAggregationWrapper breaks IQueryable + sync-over-async

**Before (AnalyticsQueryBuilder.cs:36-39):**
```csharp
if (spec.GroupByExpression == null)
    return new ScalarAggregationWrapper<TAggregate>(query, spec.Aggregations);
```

The wrapper implements `IQueryable<object>` by:
- Returning a fake `IQueryProvider` (`ScalarAggregationQueryProvider`) that throws on all methods
- `GetEnumerator()` sync-blocks on aggregation execution
- Loses `IAsyncEnumerable` capability

**After:** No wrapper. Scalar aggregations are handled separately in `AnalyticsDispatcher.ExecuteScalarAsync()` which directly invokes the appropriate `Queryable`/`EFQueryableExtensions` method. The `BuildAnalyticsQuery` path is only for `GroupBy` queries that genuinely return collections.

**Dependencies:** Requires AnalyticsDispatcher (Phase 3.1).

### Issue 4: Compiled query cache has no eviction

**Before (CompiledQueryCache.cs:11-20):**
```csharp
private readonly ConcurrentDictionary<string, Delegate> _cache = new();
public Delegate GetOrAdd(string key, Func<Delegate> factory)
    => _cache.GetOrAdd(key, _ => factory());
```

**After:**
```csharp
private readonly IMemoryCache _cache;

public CompiledQueryCache(IMemoryCache cache) => _cache = cache;

public Delegate GetOrAdd(string key, Func<Delegate> factory)
    => _cache.GetOrCreate(key, entry =>
    {
        entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);
        entry.SlidingExpiration = TimeSpan.FromMinutes(5);
        entry.Size = 1;
        return factory();
    })!;
```

Registration:
```csharp
services.AddMemoryCache(options =>
{
    options.SizeLimit = 10_000; // ~10K compiled query delegates
});
```

**Dependencies:** None — standalone (Phase 2.1).

### Issue 5: Cache keys include constant values

**Before:** `ExpressionFingerprintVisitor` only remaps parameters. Constants stay in the tree → `ExpressionStructuralHasher` includes them → different keys for `x => x.Age > 18` vs `x => x.Age > 65`.

**After:** `ExpressionFingerprintVisitor` also canonicalizes constants:

```csharp
private int _constCounter = 0;

protected override Expression VisitConstant(ConstantExpression node)
{
    var placeholder = Expression.Constant(
        $"__CONST_{_constCounter++}_{node.Type.Name}__",
        typeof(string));
    return placeholder;
}
```

This ensures `x => x.Age > 18` and `x => x.Age > 65` produce the same structural hash, as they should for compiled query reuse.

**WARNING:** This assumes the constant types don't affect the query plan. For expressions like `x => x.Status == Active` vs `x => x.Status == Deleted`, the structure IS the same — correct. But if the expression tree structure actually differs (e.g., `x => x.Tags.Contains("a")` vs `x => x.Tags.Contains("b")`), the `Contains` node's constant value IS part of a `MethodCallExpression.Arguments[0]`, not a direct `ConstantExpression`, so the structural hash of the call node may still differ. **This is acceptable** — we only canonicalize leaf `ConstantExpression` nodes.

**Dependencies:** Must be coordinated with Phase 2.1 (new cache), because all existing entries will be invalidated.

### Issue 6: AnyAsync / CountAsync inefficient

**Before (ReadEFRepository.cs:214-226):**
```csharp
public async Task<Result<bool>> AnyAsync(...) =>
    new AnalyticsSpecification<TId, TAggregate>(specification.Criteria)
        .Paging(0, 1).AsNoTracking();
    // ... full list execution ... .FirstOrDefault() is not null
```

**After:**
```csharp
public async Task<Result<bool>> AnyAsync(ISpecification<TId, TAggregate> spec, CancellationToken ct = default) =>
    await this.Try(async () =>
    {
        var query = _context.Set<TAggregate>().AsNoTracking();
        if (spec.Criteria != null)
            query = query.Where(spec.Criteria);
        return new Result<bool>(await query.AnyAsync(ct));
    }).Catch(...);
```

Same pattern for `CountAsync`.

**Dependencies:** None — standalone (Phase 1.4). Can be done immediately.

### Issue 7: Reflection-based aggregation execution

**Problem:** `ExecuteSumInternalAsync`, `ExecuteMaxInternalAsync`, etc. use `typeof(EntityFrameworkQueryableExtensions).GetMethods()` with `.First(m => ...)` predicates to find the right generic overload at runtime. This is:
- Fragile (method signatures could change between EF versions)
- Slow (reflection on every call, even with cached MethodInfo lookups)
- Hard to test

**Fix:** Instead of reflection-per-call, create a **static dispatch table** that maps `(AggregationType, ResultValueType)` → pre-resolved `MethodInfo`:

```csharp
internal static class EfAggregateDispatcher
{
    private static readonly ConcurrentDictionary<(AggregationType, string), MethodInfo> _methods = new();

    public static MethodInfo Resolve<TElement, TValue>(AggregationType type)
        => _methods.GetOrAdd((type, typeof(TValue).Name), _ =>
        {
            var methodName = type switch
            {
                AggregationType.Sum => nameof(Enumerable.Sum),
                AggregationType.Avg => "Average",
                AggregationType.Max => nameof(Enumerable.Max),
                AggregationType.Min => nameof(Enumerable.Min),
                _ => throw new NotSupportedException()
            };
            // Find the EF Core async overload (select version, 3 params)
            return typeof(EntityFrameworkQueryableExtensions)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == methodName && m.IsGenericMethodDefinition)
                .Select(m => new { Method = m, Params = m.GetParameters() })
                .Where(x => x.Params.Length == 3
                    && x.Params[0].ParameterType.GetGenericTypeDefinition() == typeof(IQueryable<>))
                .Select(x => x.Method.MakeGenericMethod(typeof(TElement)))
                .First(m => m.GetParameters()[1].ParameterType
                    .GetGenericArguments()[0].GetGenericArguments()[1] == typeof(TValue));
        });
}
```

This resolves once per type combination, not per execution.

**Dependencies:** Low priority — the current reflection approach works, just isn't ideal. Schedule for Phase 2 as an optimization.

### Issue 8: NuGet vs source property name mismatch

**Problem:** `SpecificationComplexityAnalyzer` references `spec.OrderBy` / `spec.OrderByDescending` but the actual `Specification<T>` class uses `OrderByExpression` / `OrderByDescendingExpression`. The `ISpecification` interface may have different names than the implementation.

**Fix:** Audit the full contract:
1. List all properties on `ISpecification<TId, TAggregate>`
2. List all properties on `Specification<TId, TAggregate>`
3. List all references in `SpecificationComplexityAnalyzer.cs`, `SpecificationQueryBuilder.cs`, `SpecificationFingerprintShapeKeyGenerator.cs`
4. Align names — prefer the implementation's names (`OrderByExpression`)
5. Rebuild and fix any compile errors

**Dependencies:** None. Should be done early (Phase 1 or early Phase 2) to prevent working against wrong property names.

### Issue 9: Fragmented execution pipeline

**Problem:** Query execution is scattered across:
- `SpecificationQueryBuilder.BuildQuery()` — applies criteria, includes, order, paging
- `AnalyticsQueryBuilder.BuildAnalyticsQuery()` — handles GroupBy/aggregations
- `AutoCompiledSpecificationExecutor` — decides compiled vs dynamic
- Compiled query creation lives in `CompiledQueryFactory`
- Repository methods wrap each call in TryCatch

There is no single entry point that understands the full picture.

**Fix:** `SpecificationEvaluator` becomes the single entry point. It receives `DbContext + ISpecification` and handles:
1. Detect spec type (regular vs analytics)
2. Apply criteria/includes/order via `SpecificationQueryBuilder`
3. Decide compiled vs dynamic via complexity analysis
4. Apply terminal operation based on `SpecCardinality`
5. Return strongly-typed results

**Dependencies:** Requires all Phase 1 fixes to be in place first (correctness before consolidation).

---

## 5. NEW COMPONENT DESIGN

### SpecificationEvaluator

**Responsibility:** Single entry point for all query execution against a DbContext. Replaces the decision-making currently spread across `AutoCompiledSpecificationExecutor`, `SpecificationQueryBuilder`, and repository methods.

```
                    ┌─────────────────────────┐
                    │   SpecificationEvaluator │
                    └──────────┬──────────────┘
                               │
                    ┌──────────▼──────────┐
                    │  Classify(spec)     │
                    │  ┌───────────────┐  │
                    │  │ Analytics?    │──┼───► AnalyticsDispatcher
                    │  │ Complexity ≥ T?│──┼───► CompiledDispatcher
                    │  │ Otherwise      │──┼───► DynamicDispatcher
                    │  └───────────────┘  │
                    └─────────────────────┘
```

**Public API:**
```csharp
public interface ISpecificationEvaluator
{
    // Standard queries - returns IQueryable for deferred composition
    IQueryable<TAggregate> Apply<TId, TAggregate>(
        IQueryable<TAggregate> source,
        ISpecification<TId, TAggregate> spec)
        where TAggregate : IAggregateRoot<TId>;

    // Terminal operations
    Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default);

    Task<TAggregate?> ExecuteSingleAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default);

    Task<TProjected?> ExecuteProjectedAsync<TId, TAggregate, TProjected>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken ct = default);

    // Analytics
    Task<IReadOnlyList<dynamic>> ExecuteAnalyticsAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default);

    Task<T?> ExecuteScalarAsync<T, TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default) where T : struct;
}
```

**Internal flow:**
```
ExecuteListAsync(context, spec, ct):
  1. source = context.Set<TAggregate>()
  2. query = Apply(source, spec)  // criteria, includes, order, paging, tracking
  3. dispatch = Classify(spec)
     - If dynamic: query.ToListAsync(ct)
     - If compiled: GetOrCompile(context, spec).Invoke(ct)
  4. return results
```

**Interaction with repositories:**
- `ReadEFRepository` receives `ISpecificationEvaluator` via DI instead of `ICompiledSpecificationExecutor`
- Repository methods become thin adapters: validate params, call evaluator, wrap in Result<T>

### Dispatchers

#### Decision Flow

```csharp
private DispatchMode Classify<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
{
    // Analytics specs always go to AnalyticsDispatcher
    if (spec is IAnalyticsSpecification<TId, TAggregate> a && (a.GroupByExpression != null || a.Aggregations.Count > 0))
        return DispatchMode.Analytics;

    // Scalar cardinality doesn't need compilation
    if (spec.SpecCardinality == SpecificationResultCardinality.Scalar)
        return DispatchMode.Dynamic;

    // Complexity-based decision
    var analysis = _analysisCache.GetOrAdd(spec.GenerateShapeKey(), () => _analyzer.Analyze(spec));
    return analysis.ShouldUseCompiledQuery ? DispatchMode.Compiled : DispatchMode.Dynamic;
}
```

#### DynamicDispatcher
- **When:** Simple specs, low complexity, first execution (cache cold)
- **How:** `context.BuildQuery(spec).ToListAsync(ct)` — standard EF IQueryable pipeline
- **No caching overhead**, no compilation cost

#### CompiledDispatcher
- **When:** Complexity analyzer says compiled query is worth it (high number of includes, complex criteria with reusable structure)
- **How:**
  1. Generate canonical fingerprint key (parameters + structure, no constant values)
  2. Look up in `IMemoryCache`
  3. If miss: compile via `EF.CompileAsyncQuery`, store in cache with TTL
  4. Execute compiled delegate

#### AnalyticsDispatcher
- **When:** `IAnalyticsSpecification` with `GroupByExpression != null` or `Aggregations.Count > 0` or `projection != null`
- **How:**
  - If `GroupByExpression != null`: Use `BuildGroupByQueryTyped` reflection path (unchanged from current `AnalyticsQueryBuilder`)
  - If scalar aggregations only: Execute directly, no wrapper
  - If HAVING: Apply after GroupBy projection

---

## 6. EXPRESSION SYSTEM FIX

### Replace Expression.Invoke with ParameterRebinder

The current `And`/`Or` implementation creates a new lambda with `Expression.Invoke`, which EF Core cannot translate. The fix is a classic pattern:

```csharp
internal sealed class ParameterRebinder : ExpressionVisitor
{
    private readonly ParameterExpression _from;
    private readonly ParameterExpression _to;

    private ParameterRebinder(ParameterExpression from, ParameterExpression to)
    {
        _from = from;
        _to = to;
    }

    public static Expression ReplaceParameter(Expression body, ParameterExpression from, ParameterExpression to)
        => new ParameterRebinder(from, to).Visit(body);

    protected override Expression VisitParameter(ParameterExpression node)
        => node == _from ? _to : node;
}
```

Updated `SpecificationExtensions`:
```csharp
public static class SpecificationExtensions
{
    public static Expression<Func<T, bool>> And<T>(
        this Expression<Func<T, bool>> left,
        Expression<Func<T, bool>> right)
    {
        var param = Expression.Parameter(typeof(T));
        var leftBody  = ParameterRebinder.ReplaceParameter(left.Body, left.Parameters[0], param);
        var rightBody = ParameterRebinder.ReplaceParameter(right.Body, right.Parameters[0], param);
        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(leftBody, rightBody), param);
    }

    public static Expression<Func<T, bool>> Or<T>(
        this Expression<Func<T, bool>> left,
        Expression<Func<T, bool>> right)
    {
        var param = Expression.Parameter(typeof(T));
        var leftBody  = ParameterRebinder.ReplaceParameter(left.Body, left.Parameters[0], param);
        var rightBody = ParameterRebinder.ReplaceParameter(right.Body, right.Parameters[0], param);
        return Expression.Lambda<Func<T, bool>>(Expression.OrElse(leftBody, rightBody), param);
    }
}
```

**Why this works with EF Core:** The resulting expression tree contains only `AndAlso`/`OrElse` binary operations over the original expression bodies with a unified parameter — exactly what EF's query translator expects. No `InvocationExpression` nodes appear anywhere.

**Testing requirement:** Every `.And()` and `.Or()` usage across the codebase must be tested with EF's `EXPLAIN` / query plan inspection to verify translation succeeds.

---

## 7. CACHE REDESIGN

### Architecture

```
┌─────────────────────────────────────────────────┐
│              Dsr.Architecture.Caching            │
│  (IMemoryCache + optional IDistributedCache)     │
└────────────────────────┬────────────────────────┘
                         │
┌────────────────────────▼────────────────────────┐
│          CompiledQueryCache                      │
│  ┌─────────────────┐  ┌──────────────────────┐  │
│  │ IMemoryCache    │  │ CacheOptions:        │  │
│  │  - SizeLimit    │  │  - Absolute: 30min   │  │
│  │  - Entries ~10K │  │  - Sliding: 5min     │  │
│  └─────────────────┘  │  - Size per entry: 1 │  │
│                       └──────────────────────┘  │
└─────────────────────────────────────────────────┘
```

### Configuration

```csharp
// In DependencyInjection.cs:
services.AddMemoryCache(options =>
{
    options.SizeLimit = 10_000;
});

// Cache entry configuration:
entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);
entry.SlidingExpiration = TimeSpan.FromMinutes(5);
entry.Size = 1;
```

### Key Generation Strategy

The existing `SpecificationFingerprintShapeKeyGenerator` approach is sound — it generates a string key from the specification's structural shape. The fix needed is in `ExpressionFingerprintVisitor` to canonicalize constants (see Phase 2.2).

**Key format** (after fix):
```
{AggregateTypeFullName}|WHERE:{structural_hash}|INC:{count}|INCS:{count}|OB|OBD|SKIP|TAKE|NT|SQ
```

For analytics:
```
{AggregateTypeFullName}|ANALYTICS{base_key}|GB:{hash}|AGG:{type}:{alias}:{hash}|HAVING:{hash}|PROJ:{hash}
```

### Integration with Dsr.Architecture.Infrastructure.Caching

The existing caching project provides `ICacheService` with `GetAsync<T>`, `SetAsync<T>`, `RemoveAsync`. However, for compiled query caching, **async is not appropriate** — the cache lookup must be synchronous to avoid blocking the compiled query path. Use `IMemoryCache` directly (synchronous API). The `Dsr.Architecture.Infrastructure.Caching` project can be referenced for:

1. `MemoryCacheService` as the `IMemoryCache` provider
2. Configuration patterns (TTL, size limits) already established
3. Future: distributed cache support for multi-instance compiled query sharing (lower priority)

---

## 8. ANALYTICS PIPELINE REDESIGN

### Current Problem

```
AnalyticsSpecification (criteria + aggregations)
    ↓
BuildAnalyticsQuery:
    if no GroupBy → ScalarAggregationWrapper (BAD)
    if GroupBy   → BuildGroupByQueryTyped (OK but reflection-heavy)
    ↓
ExecuteDynamicAsync: .Cast<object>().ToListAsync(ct)
```

### Redesigned Flow

```
AnalyticsSpecification (criteria + aggregations)
    ↓
AnalyticsDispatcher.Dispatch():
    ┌──────────────────────────────────────┐
    │ Has GroupBy?                         │
    │  YES → BuildGroupByQueryTyped()      │
    │        → .ToListAsync<dynamic>(ct)   │
    │  NO  → ExecuteScalarAggregations()   │
    │        → Returns single dynamic obj  │
    └──────────────────────────────────────┘
```

### Scalar Aggregations (No GroupBy)

**Remove:** `ScalarAggregationWrapper`, `ScalarAggregationQueryProvider`.

**Replace with:** Direct execution path in `AnalyticsDispatcher`:

```csharp
public async Task<Dictionary<string, object>> ExecuteScalarAggregationsAsync<TId, TAggregate>(
    DbContext context,
    IAnalyticsSpecification<TId, TAggregate> spec,
    CancellationToken ct = default)
{
    var query = context.Set<TAggregate>().AsQueryable();

    // Apply criteria
    if (spec.Criteria != null)
        query = query.Where(spec.Criteria);

    if (spec.NoTracking)
        query = query.AsNoTracking();

    var results = new Dictionary<string, object>();

    foreach (var agg in spec.Aggregations)
    {
        results[agg.Alias] = agg.Type switch
        {
            AggregationType.Count => await ExecuteCountAsync(query, ct),
            AggregationType.Sum   => await ExecuteSumAsync(query, agg, ct),
            AggregationType.Avg   => await ExecuteAvgAsync(query, agg, ct),
            AggregationType.Max   => await ExecuteMaxAsync(query, agg, ct),
            AggregationType.Min   => await ExecuteMinAsync(query, agg, ct),
            _ => throw new NotSupportedException()
        };
    }

    // If multiple aggregations, execute each as a separate query
    // Or combine into a single projection if EF supports it
    return results;
}
```

**Optimization for multiple scalar aggregations:** Instead of N separate queries, combine into a single EF query with a projection:

```csharp
// For 2+ scalar aggregations on same dataset, use a single query:
var result = await query.Select(x => new
{
    Count = query.Count(),  // Actually, EF optimizes this
    Sum = query.Sum(e => e.Amount)
}).FirstOrDefaultAsync(ct);
```

However, since EF Core doesn't support multiple aggregations in a single `Select` reliably, the N-query approach is safer and still efficient (each is a single `SELECT COUNT/SUM/AVG/MIN/MAX FROM ... WHERE ...` — sub-millisecond on indexed columns).

### GroupBy Queries

The existing `BuildGroupByQueryTyped` approach works correctly:
1. Use reflection to get `TKey` from `groupByExpr.ReturnType`
2. Call `query.GroupBy(typedGroupBy)`
3. Build dynamic result type via `DynamicTypeFactory`
4. Create `Expression.MemberInit` with Key + aggregation bindings
5. Apply `Select` via reflection
6. Apply `Having` if present

**No changes needed to the GroupBy path** — only the scalar path needs replacing.

---

## 9. REPOSITORY SIMPLIFICATION

### Target ReadEFRepository (After Refactor)

```csharp
public class ReadEFRepository<TContext, TId, TAggregate> : IReadRepository<TId, TAggregate>
    where TContext : DbContext
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
{
    private readonly DbContext _context;
    private readonly ISpecificationEvaluator _evaluator;
    private readonly ILogger<ReadEFRepository<TContext, TId, TAggregate>> _logger;

    public ReadEFRepository(IUnitOfWork<TContext> uow, ISpecificationEvaluator evaluator, ILogger<...> logger)
    {
        _context = uow.Context;
        _evaluator = evaluator;
        _logger = logger;
    }

    // ─── List ───
    public Result<IEnumerable<TAggregate>> List(ISpecification<TId, TAggregate> spec)
        => ListAsync(spec).GetAwaiter().GetResult();

    public async Task<Result<IEnumerable<TAggregate>>> ListAsync(
        ISpecification<TId, TAggregate> spec, CancellationToken ct = default) =>
        await SafeExecute(async () => await _evaluator.ExecuteListAsync(_context, spec, ct));

    // ─── List with projection ───
    public Result<IEnumerable<TProjected>> List<TProjected>(
        ISpecification<TId, TAggregate> spec, Expression<Func<TAggregate, TProjected>> projection)
        => ListAsync(spec, projection).GetAwaiter().GetResult();

    public async Task<Result<IEnumerable<TProjected>>> ListAsync<TProjected>(
        ISpecification<TId, TAggregate> spec,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken ct = default) =>
        await SafeExecute(async () =>
        {
            var results = await _evaluator.ExecuteProjectedAsync(_context, spec, projection, ct);
            return results != null ? [results] : Array.Empty<TProjected>(); // Or adjust per actual return type
        });

    // ─── Get (respects SpecCardinality) ───
    public Result<TAggregate> Get(ISpecification<TId, TAggregate> spec)
        => GetAsync(spec).GetAwaiter().GetResult();

    public async Task<Result<TAggregate>> GetAsync(
        ISpecification<TId, TAggregate> spec, CancellationToken ct = default) =>
        await SafeExecute(async () => await _evaluator.ExecuteSingleAsync(_context, spec, ct));

    // ─── GetById (unchanged — direct FindAsync is optimal) ───
    public Result<TAggregate> GetById(TId id) => GetByIdAsync(id).GetAwaiter().GetResult();

    public async Task<Result<TAggregate>> GetByIdAsync(TId id, CancellationToken ct = default) =>
        await SafeExecute(async () => await _context.Set<TAggregate>().FindAsync([id], ct));

    // ─── Any / Count (direct, not via analytics) ───
    public Result<bool> Any(ISpecification<TId, TAggregate> spec) => AnyAsync(spec).GetAwaiter().GetResult();

    public async Task<Result<bool>> AnyAsync(ISpecification<TId, TAggregate> spec, CancellationToken ct = default) =>
        await SafeExecute(async () =>
        {
            var query = _context.Set<TAggregate>().AsNoTracking();
            if (spec.Criteria != null) query = query.Where(spec.Criteria);
            return await query.AnyAsync(ct);
        });

    public Result<int> Count(ISpecification<TId, TAggregate> spec) => CountAsync(spec).GetAwaiter().GetResult();

    public async Task<Result<int>> CountAsync(ISpecification<TId, TAggregate> spec, CancellationToken ct = default) =>
        await SafeExecute(async () =>
        {
            var query = _context.Set<TAggregate>().AsNoTracking();
            if (spec.Criteria != null) query = query.Where(spec.Criteria);
            return await query.CountAsync(ct);
        });

    // ─── ListDynamic (analytics) ───
    public Result<IEnumerable<dynamic>> ListDynamic(ISpecification<TId, TAggregate> spec)
        => ListDynamicAsync(spec).GetAwaiter().GetResult();

    public async Task<Result<IEnumerable<dynamic>>> ListDynamicAsync(
        ISpecification<TId, TAggregate> spec, CancellationToken ct = default) =>
        await SafeExecute(async () => await _evaluator.ExecuteAnalyticsAsync(_context, spec, ct));

    // ─── GetScalar ───
    public Result<T> GetScalar<T>(ISpecification<TId, TAggregate> spec) where T : struct
        => GetScalarAsync<T>(spec).GetAwaiter().GetResult();

    public async Task<Result<T>> GetScalarAsync<T>(ISpecification<TId, TAggregate> spec, CancellationToken ct = default)
        where T : struct =>
        await SafeExecute(async () => await _evaluator.ExecuteScalarAsync<T, TId, TAggregate>(_context, spec, ct));

    // ─── Error handling extracted to single method ───
    private async Task<Result<T>> SafeExecute<T>(Func<Task<T>> operation) =>
        await this.Try(async () => new Result<T>(await operation()))
            .Catch(async (error) =>
            {
                _logger.LogError(error, "Repository operation failed.");
                return await Task.FromResult(Result<T>.Error(error.Message));
            })
            .Apply() ?? Result<T>.Error("An unexpected error occurred.");
}
```

**Key changes vs current:**
- 268 lines → ~120 lines
- No knowledge of compiled queries, complexity analysis, or analytics internals
- All logic delegated to `ISpecificationEvaluator`
- `Any`/`Count` execute directly (not thru analytics pipeline)
- Consistent error handling via `SafeExecute<T>`

---

## 10. MIGRATION STRATEGY

### Phase-Gate Rollout (Safe for Production)

```
Gate 0: Fix critical bugs (Expression.Invoke, AnyAsync, CountAsync)
         ↓  [DEPLOY v1 — no API changes, pure bugfixes]
Gate 1: Introduce SpecificationEvaluator alongside existing executor
         Register under new DI key: ISpecificationEvaluator
         Old ICompiledSpecificationExecutor remains active
         ↓  [DEPLOY v2 — both pipelines exist, toggled]
Gate 2: Switch repositories to use ISpecificationEvaluator
         Behind feature flag: "UseNewEvaluatorPipeline" in config
         Default: false (old pipeline)
         ↓  [Deploy, toggle ON in staging, then 1 canary prod instance]
Gate 3: Monitor for 1 week. If no regression → toggle ON for all prod
         ↓  [DEPLOY v3 — new pipeline default]
Gate 4: Remove ICompiledSpecificationExecutor, AutoCompiledSpecificationExecutor
         Clean up dead code
         ↓  [DEPLOY v4 — cleanup]
```

### Feature Toggle Implementation

```csharp
// In appsettings.json:
{
  "Persistence": {
    "UseNewEvaluatorPipeline": false
  }
}

// In DependencyInjection.cs:
var useNewPipeline = config.GetValue<bool>("Persistence:UseNewEvaluatorPipeline");

if (useNewPipeline)
{
    services.AddScoped<ISpecificationEvaluator, SpecificationEvaluator>();
    services.AddScoped<IReadRepository<TId, TAggregate>>(sp =>
        new ReadEFRepositoryNew<TContext, TId, TAggregate>(
            sp.GetRequiredService<IUnitOfWork<TContext>>(),
            sp.GetRequiredService<ISpecificationEvaluator>(),
            sp.GetRequiredService<ILogger<ReadEFRepositoryNew<TContext, TId, TAggregate>>>()));
}
else
{
    services.AddScoped<IReadRepository<TId, TAggregate>>(sp =>
        new ReadEFRepository<TContext, TId, TAggregate>(...existing...));
}
```

### Monitoring During Rollout

1. **Shadow mode** (optional, highest safety): In Gate 2, run BOTH pipelines for every request:
   - Execute old pipeline (return its result to caller)
   - Execute new pipeline in background
   - Compare results; log any differences
   - If mismatch detected → alert + auto-fallback to old

2. **Canary deployment**: Route 5% of traffic to new pipeline, monitor error rates, query latency, memory usage.

3. **Key metrics to watch:**
   - Error rate (should be ≤ baseline)
   - P95/P99 query latency (should be ≤ baseline)
   - Memory usage (should decrease after cache eviction fix)
   - EF query translation failures (should be 0 after Expression.Invoke fix)

---

## 11. TESTING STRATEGY

### Unit Tests

| Test Category | What to Test | Files |
|---|---|---|
| **Expression system** | `And`/`Or` composition produces valid expression trees without `InvocationExpression` nodes | `SpecificationExtensions.Tests` |
| **ParameterRebinder** | Correctly replaces parameters in nested expression trees | `ParameterRebinder.Tests` |
| **Fingerprinting** | Same structure + different constants → same hash. Different structure → different hash | `ExpressionFingerprintVisitor.Tests`, `ExpressionStructuralHasher.Tests` |
| **Cache** | `CompiledQueryCache` respects size limit, TTL, eviction | `CompiledQueryCache.Tests` |
| **Complexity analyzer** | Score thresholds correct. Analytics specs always flagged as complex | `SpecificationComplexityAnalyzer.Tests` |
| **SpecificationEvaluator** | Each dispatcher selected correctly based on spec type | `SpecificationEvaluator.Tests` |

### Integration Tests (EF Core In-Memory or SQLite)

| Test | Description |
|---|---|
| **Specification round-trip** | Create spec → execute → verify SQL output matches expectations |
| **Combined specs** | `spec1.And(spec2)` and `spec1.Or(spec2)` translate without errors |
| **Cardinality enforcement** | First throws if empty; Single throws if multiple; FirstOrDefault returns null if empty; SingleOrDefault returns null if empty |
| **GroupBy analytics** | `GroupBy(x => x.Category).AddAggregation(Sum, x => x.Amount, "Total")` produces correct aggregated results |
| **Scalar aggregation** | Count, Sum, Avg, Max, Min each return correct values |
| **Compiled query reuse** | Same spec shape executed 100× compiles only once |
| **Projection** | `ListAsync(spec, x => new { x.Name, x.Email })` returns projected data |
| **Includes** | `spec.AddInclude(x => x.Children).AddInclude(x => x.Parent)` loads related data |

### Edge Cases

```csharp
// Single vs First behavior
[Fact] async Task First_Throws_WhenEmpty()
{
    var spec = new MySpec { SpecCardinality = First }.Where(x => x.Id == Guid.NewGuid());
    await Assert.ThrowsAsync<InvalidOperationException>(() => evaluator.ExecuteSingleAsync(ctx, spec));
}

[Fact] async Task Single_Throws_WhenMultiple()
{
    // Seed 2 matching records
    var spec = new MySpec { SpecCardinality = Single }.Where(x => x.IsActive);
    await Assert.ThrowsAsync<InvalidOperationException>(() => evaluator.ExecuteSingleAsync(ctx, spec));
}

// Complex And/Or chains
[Fact] async Task And_Chain_WithFiveSpecs_TranslatesCorrectly()
{
    var combined = spec1.And(spec2).And(spec3).And(spec4).And(spec5);
    var results = await evaluator.ExecuteListAsync(ctx, combined);
    // Verify no InvocationExpression in the resulting query
    Assert.DoesNotContain("invoke", results.Expression.ToString(), StringComparison.OrdinalIgnoreCase);
}

// Aggregation with empty result set
[Fact] async Task Sum_EmptySet_ReturnsDefaultValue()
{
    var spec = new AnalyticsSpecification(...).AddAggregation(AggregationType.Sum, x => x.Amount, "Total");
    var result = await evaluator.ExecuteScalarAsync<decimal, ...>(ctx, spec);
    Assert.Equal(0m, result); // or default, depending on nullable handling
}

// Cache eviction under pressure
[Fact] async Task Cache_RespectsSizeLimit()
{
    for (int i = 0; i < 15_000; i++)
    {
        var spec = CreateUniqueShapeSpec(i);
        await evaluator.ExecuteListAsync(ctx, spec);
    }
    // Verify memory hasn't grown unboundedly; only ~10K entries exist
}
```

### Regression Protection

1. **Baseline all existing tests** before any changes
2. **Run full integration suite** after each phase
3. **Compare SQL output** for critical queries using EF logging:
   ```csharp
   optionsBuilder.LogTo(Console.WriteLine, LogLevel.Information);
   ```
4. **Golden master tests**: Capture current query results + execution plans, assert post-refactor matches within acceptable tolerance

---

## 12. PERFORMANCE VALIDATION

### Benchmark Setup

Use **BenchmarkDotNet** for micro-benchmarks:

```csharp
[MemoryDiagnoser]
public class SpecificationExecutionBenchmarks
{
    private MyDbContext _context;
    private TestSpecification _spec;
    private ISpecificationEvaluator _evaluator;
    private ICompiledSpecificationExecutor _oldExecutor;

    [GlobalSetup]
    public void Setup() { /* seed DB, register DI */ }

    [Benchmark(Baseline = true)]
    public async Task<List<Entity>> OldPipeline()
        => await _oldExecutor.ExecuteAsync(_context, _spec, default);

    [Benchmark]
    public async Task<List<Entity>> NewPipeline()
        => await _evaluator.ExecuteListAsync(_context, _spec, default);

    [Benchmark]
    public async Task<List<Entity>> CompiledCacheHit()
        => await _evaluator.ExecuteListAsync(_context, _spec, default); // 2nd+ run
}
```

### Metrics to Track

| Metric | How to Measure | Target |
|---|---|---|
| **Query compilation count** | `DiagnosticListener` on EF Core `RelationalEventId.QueryCompilation` | ≤ 1 compilation per unique spec shape |
| **Cache hit ratio** | Log misses vs hits in `CompiledQueryCache` | ≥ 80% for production workloads |
| **Memory usage** | `GC.GetGCMemoryInfo().HeapSizeBytes` + BenchmarkDotNet `[MemoryDiagnoser]` | ≤ 50MB for 10K cache entries |
| **P50/P95/P99 latency** | Application Insights / OpenTelemetry metrics | P50 ≤ old, P95 ≤ old, P99 ≤ old |
| **Query translation failures** | Parse EF Core logs for "could not be translated" | 0 |
| **GC pressure** | BenchmarkDotNet `Allocated` column | ≤ 20% reduction vs baseline |

### Before/After Comparison Process

1. **Baseline** (before any changes):
   - Run full load test suite (e.g., k6, JMeter, or `dotnet-bench`)
   - Capture: latency percentiles, throughput QPS, memory, GC stats
   - Export EF query log (top 20 queries by frequency)

2. **After each phase**:
   - Re-run identical load test
   - Compare metrics in spreadsheet
   - Block promotion if any metric degrades > 10%

3. **Spot-check top N queries**:
   - Use EF Core `EXPLAIN` or database-native query plan analysis
   - Verify that compiled queries produce identical or better execution plans
   - Verify no N+1 regressions from Include handling

### Production Monitoring

Add telemetry to the evaluator:

```csharp
private static readonly Counter _compiledHits = Metrics.CreateCounter(
    "ef_compiled_query_hits_total", "Number of compiled query cache hits",
    new CounterConfiguration { LabelNames = new[] { "aggregate_type" } });

private static readonly Counter _compiledMisses = Metrics.CreateCounter(
    "ef_compiled_query_misses_total", "Number of compiled query cache misses",
    new CounterConfiguration { LabelNames = new[] { "aggregate_type" } });

private static readonly Histogram _evaluatorLatency = Metrics.CreateHistogram(
    "ef_evaluator_duration_seconds", "Specification evaluator execution time",
    new HistogramConfiguration { LabelNames = new[] { "aggregate_type", "dispatch_mode" },
    Buckets = Histogram.ExponentialBuckets(0.001, 2, 12) });
```

This provides real-time visibility into cache effectiveness and execution performance in production.

---

## APPENDIX A: File Inventory & Changes Summary

| File | Phase | Action |
|---|---|---|
| `SpecificationExtensions.cs` | 1.1 | Rewrite And/Or with ParameterRebinder |
| `Specification.cs` | 1.2 | Ensure SpecCardinality property is used (no code change needed here) |
| `AnalyticsSpecification.cs` | N/A | No changes needed |
| `CompiledQueryCache.cs` | 2.1 | Replace ConcurrentDictionary → IMemoryCache |
| `ExpressionFingerprintVisitor.cs` | 2.2 | Canonicalize ConstantExpression values |
| `SpecificationComplexityAnalyzer.cs` | 2.3 | Fix property name mismatches |
| `AnalyticsQueryBuilder.cs` | 1.3, 8.1 | Delete ScalarAggregationWrapper; keep GroupBy path |
| `SpecificationQueryBuilder.cs` | Phase 3 | Keep as-is; used by evaluator |
| `AutoCompiledSpecificationExecutor.cs` | Phase 3 | Eventually replaced by SpecificationEvaluator |
| `ReadEFRepository.cs` | Phase 3.3 | Simplify to thin adapter (268 → ~120 lines) |
| `DependencyInjection.cs` | Phase 3 | Register new evaluator + feature toggle |
| **NEW: `SpecificationEvaluator.cs`** | Phase 3 | Central pipeline hub |
| **NEW: `Dispatchers/*.cs`** | Phase 3 | Dynamic/Compiled/Analytics dispatchers |
| **NEW: `ParameterRebinder.cs`** | Phase 1.1 | Replace parameters without Expression.Invoke |
| **NEW: `EfAggregateDispatcher.cs`** | Phase 2 | Static dispatch table for aggregation methods |

---

## APPENDIX B: Dependency Graph

```
Phase 1 (Correctness) ──────────────────────────┐
  1.1 Expression.Invoke fix ←─────────────┐     │
  1.3 Remove ScalarAggregationWrapper     │     │
  1.4 Fix AnyAsync/CountAsync             │     │
  2.3 Fix property name mismatch ─────────┘     │
                                                 ▼
Phase 2 (Performance) ───────────────────────────┐
  2.1 Bounded cache (IMemoryCache)               │
  2.2 Canonicalize cache keys ← requires 2.1     │
  2.7 EfAggregateDispatcher (optional)           │
                                                 ▼
Phase 3 (Architecture) ──────────────────────────
  3.1 Create SpecificationEvaluator ← requires Phase 1 + 2
  3.2 Refactor AutoCompiledSpecificationExecutor
  3.3 Simplify ReadEFRepository
```

**Order of execution:** 1.1 → 1.4 → 1.3 → 2.1 → 2.2 → 2.3 → 3.1 → 3.2 → 3.3

Phases 1.1, 1.3, and 1.4 are independent of each other and can be done in parallel. Phase 3 is the last phase and depends on all Phase 1 and Phase 2 work being complete.
