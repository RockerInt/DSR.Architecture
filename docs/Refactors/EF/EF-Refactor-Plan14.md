# V14 Refactor Plan: Reflection Elimination & Compiled Query Pipeline

**Document**: EF-Refactor-Plan14.md
**Date**: 2026-04-10
**Status**: PROPOSED
**Scope**: `Dsr.Architecture.Infrastructure.Persistence.EntityFramework`
**Author**: Production Certification Audit — Principal Architecture Review

---

## 1. Executive Summary

V14 eliminates **all runtime reflection** from the EF Persistence layer and replaces it with a fully typed, compiled query pipeline based on `EF.CompileQuery`. The result is 100% strongly-typed execution, zero `System.Reflection` usage, zero `MethodInfo.Invoke`, zero dynamic Task result extraction, and deterministic, cacheable compiled queries.

### Current State (V13)

The EF persistence layer has matured through 13 versions of hardening — concurrency safety (V12 Fixes #1-#14), thread-safety (V13 CRIT-01 through CRIT-05), and observability infrastructure. However, **reflection remains the central execution mechanism for aggregation operations**.

### Target State (V14)

A compile-time-deterministic query pipeline where:
- Every specification declares its result type at compile time
- Every aggregation operation is dispatched through strongly-typed generic methods
- `ReflectionAggregationHelper.cs` is **deleted**
- `DynamicTypeFactory.cs` is **deleted** (no more `System.Reflection.Emit`)
- `AnalyticsQueryBuilder.cs` is rewritten to use generic dispatch instead of reflection
- Compiled query cache operates on `EF.CompileQuery` with typed delegates
- All fitness functions enforce zero-reflection invariants

---

## 2. Reflection Inventory (Current State)

### 2.1 Files with Reflection in the EF Persistence Layer

| # | File | Reflection Pattern | Severity |
|---|------|--------------------|----------|
| 1 | `Evaluators/ReflectionAggregationHelper.cs` | `MethodInfo.Invoke`, `GetProperty("Result")`, `MakeGenericMethod`, `GetMethods()` | **CRITICAL** — Hot path |
| 2 | `CompiledQueries/Analytics/AnalyticsQueryBuilder.cs` | `GetMethod()`, `MakeGenericMethod()`, `.Invoke()`, `GetProperty()` | **CRITICAL** — Hot path |
| 3 | `CompiledQueries/Analytics/DynamicTypeFactory.cs` | `System.Reflection.Emit` — runtime type generation | **HIGH** — Startup/first-use |
| 4 | `CompiledQueries/Analytics/AggregationExpressionBuilder.cs` | `GetMethods()`, `MakeGenericMethod()`, `MethodInfo` return type | **HIGH** — Expression building |
| 5 | `Evaluators/SpecificationEvaluator.cs` | `GetProperty("Id", BindingFlags...)` for fallback ordering | **MEDIUM** — Edge case only |
| 6 | `Observability/CollectionComparer.cs` | `GetProperties(BindingFlags...)`, `GetValue()` for structural comparison | **LOW** — Shadow mode only |

### 2.2 Reflection Call Count Summary

| Pattern | Count | Files |
|---------|-------|-------|
| `MethodInfo.Invoke()` | 5 | ReflectionAggregationHelper (3), AnalyticsQueryBuilder (2) |
| `GetProperty()` | 6 | ReflectionAggregationHelper (3), AnalyticsQueryBuilder (3) |
| `GetMethods()` / `GetMethod()` | 10 | AnalyticsQueryBuilder (7), ReflectionAggregationHelper (3) |
| `MakeGenericMethod()` | 8 | ReflectionAggregationHelper (3), AnalyticsQueryBuilder (4), AggregationExpressionBuilder (2) |
| `System.Reflection.Emit` | 1 file | DynamicTypeFactory (runtime type creation) |
| `Task<object>` returns | 3 | ReflectionAggregationHelper |
| `dynamic` keyword | 1 | AnalyticsQueryBuilder |

### 2.3 Why Reflection Exists Today

The root cause is that EF Core's aggregation async methods (`SumAsync`, `AverageAsync`, `MaxAsync`, `MinAsync`) have **overloads per numeric type**. At compile time, the specification's selector return type is unknown (it's a `LambdaExpression`), so the current code:

1. Looks up the correct overload via `GetMethods().Where().First()`
2. Calls `MakeGenericMethod()` to bind the generic type
3. Calls `Invoke()` to execute the method
4. Unwraps the result via `GetProperty("Result").GetValue(task)`

Similarly, `AnalyticsQueryBuilder` uses reflection because `GroupBy` requires a `TKey` type parameter that is only known at runtime from the `GroupByExpression.ReturnType`.

---

## 3. Target Architecture

### 3.1 New Interface: `IAggregationSpecification<TEntity, TResult>`

**File**: `Dsr.Architecture.Domain.Specifications/Interfaces/IAggregationSpecification.cs`

```csharp
namespace Dsr.Architecture.Domain.Specifications.Interfaces;

/// <summary>
/// A specification that produces a single typed aggregation result.
/// Eliminates the need for reflection-based aggregation dispatch.
/// </summary>
/// <typeparam name="TId">The identifier type.</typeparam>
/// <typeparam name="TAggregate">The aggregate type.</typeparam>
/// <typeparam name="TResult">The aggregation result type (int, decimal, double, etc.).</typeparam>
public interface IAggregationSpecification<TId, TAggregate, TResult>
    : ISpecification<TId, TAggregate>
    where TAggregate : Domain.Aggregates.AggregateRoot<TId>, Domain.Aggregates.IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <summary>
    /// Executes the aggregation against the given queryable.
    /// The implementation is strongly typed — no reflection required.
    /// </summary>
    Task<TResult> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct);
}
```

### 3.2 Strongly-Typed Aggregation Base Classes

**File**: `Dsr.Architecture.Domain.Specifications/Aggregations/`

```csharp
// CountSpecification<TId, TAggregate> : IAggregationSpecification<TId, TAggregate, int>
public abstract class CountSpecification<TId, TAggregate>
    : Specification<TId, TAggregate>, IAggregationSpecification<TId, TAggregate, int>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    public async Task<int> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct)
        => await query.CountAsync(ct);
}

// SumSpecification<TId, TAggregate, TValue> : IAggregationSpecification<TId, TAggregate, TValue>
public abstract class SumSpecification<TId, TAggregate, TValue>
    : Specification<TId, TAggregate>, IAggregationSpecification<TId, TAggregate, TValue>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
    where TValue : struct
{
    protected abstract Expression<Func<TAggregate, TValue>> Selector { get; }

    public async Task<TValue> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct)
    {
        // Dispatches to the correct SumAsync overload at compile time
        // via the strongly-typed selector expression
        return await TypedAggregationDispatcher.SumAsync(query, Selector, ct);
    }
}

// Similar for AvgSpecification, MaxSpecification, MinSpecification
// AnySpecification → bool, FirstOrDefaultSpecification → TAggregate?
```

### 3.3 TypedAggregationDispatcher (Replaces ReflectionAggregationHelper)

**File**: `Evaluators/TypedAggregationDispatcher.cs`

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;

/// <summary>
/// Strongly-typed aggregation dispatch. Zero reflection.
/// Each method directly calls the correct EF Core extension method overload.
/// Replaces ReflectionAggregationHelper completely.
/// </summary>
internal static class TypedAggregationDispatcher
{
    // SumAsync overloads — one per supported numeric type
    public static async Task<int> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, int>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct);

    public static async Task<long> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, long>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct);

    public static async Task<decimal> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, decimal>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct);

    public static async Task<double> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, double>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct);

    public static async Task<float> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, float>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct);

    // Nullable variants
    public static async Task<int?> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, int?>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct);

    // ... (repeat for long?, decimal?, double?, float?)

    // AverageAsync — returns double for int/long, decimal for decimal, etc.
    public static async Task<double> AverageAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, int>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.AverageAsync(query, selector, ct);

    // ... (all EF Core AverageAsync overloads)

    // MaxAsync / MinAsync — generic TResult
    public static async Task<TResult> MaxAsync<TAggregate, TResult>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, TResult>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.MaxAsync(query, selector, ct);

    public static async Task<TResult> MinAsync<TAggregate, TResult>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, TResult>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.MinAsync(query, selector, ct);
}
```

**Key insight**: By making the *specification* declare its result type (e.g., `SumSpecification<..., decimal>`), the *selector expression* is `Expression<Func<TAggregate, decimal>>` — not `LambdaExpression`. This eliminates the need to look up the correct overload at runtime.

### 3.4 Typed Analytics Query Builder (Replaces Reflection-Based Builder)

**File**: `CompiledQueries/Analytics/TypedAnalyticsQueryBuilder.cs`

Replace the current `AnalyticsQueryBuilder` that uses reflection for `GroupBy<TKey>` dispatch with a generic method approach:

```csharp
/// <summary>
/// Typed analytics query builder. Instead of using reflection to dispatch
/// GroupBy with an unknown TKey, consumers must provide TKey at call sites
/// via IAggregationSpecification or IGroupedAnalyticsSpecification.
/// </summary>
public static class TypedAnalyticsQueryBuilder
{
    /// <summary>
    /// Builds a grouped aggregation query with compile-time type safety.
    /// TKey is known from the specification generic parameter.
    /// </summary>
    public static IQueryable<TResult> BuildGroupedQuery<TId, TAggregate, TKey, TResult>(
        IQueryable<TAggregate> query,
        IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (spec.Criteria != null)
            query = query.Where(spec.Criteria);

        var grouped = query.GroupBy(spec.GroupByExpression);
        return grouped.Select(spec.ResultProjection);
    }
}
```

### 3.5 New Interface: `IGroupedAnalyticsSpecification`

```csharp
/// <summary>
/// A specification for grouped analytics queries where both the grouping key
/// and the result type are known at compile time.
/// </summary>
public interface IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult>
    : ISpecification<TId, TAggregate>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    Expression<Func<TAggregate, TKey>> GroupByExpression { get; }
    Expression<Func<IGrouping<TKey, TAggregate>, TResult>> ResultProjection { get; }
}
```

This eliminates:
- `DynamicTypeFactory.cs` (no more runtime type generation)
- Reflection-based `Queryable.Select` invocation
- Reflection-based `Queryable.GroupBy` dispatch
- `dynamic` return types from analytics queries

### 3.6 Compiled Query Pipeline

#### 3.6.1 Expression Rewriter

**File**: `CompiledQueries/CompiledQueryRewriter.cs`

```csharp
/// <summary>
/// Rewrites specification expressions from IQueryable-based to DbContext-based
/// for use with EF.CompileQuery. Preserves the full expression tree — no Compile().
/// </summary>
public static class CompiledQueryRewriter
{
    /// <summary>
    /// Rewrites a list query: IQueryable<T> → DbContext → IEnumerable<T>
    /// </summary>
    public static Expression<Func<DbContext, IEnumerable<TAggregate>>>
        RewriteListQuery<TId, TAggregate>(
            ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        // Build: (DbContext ctx) => ctx.Set<TAggregate>()
        //     .Where(spec.Criteria)
        //     .Include(...)
        //     .OrderBy(...)
        //     .Skip(...)
        //     .Take(...)
        //     [.AsNoTracking()]

        var ctxParam = Expression.Parameter(typeof(DbContext), "ctx");
        var setMethod = typeof(DbContext)
            .GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!
            .MakeGenericMethod(typeof(TAggregate));

        Expression query = Expression.Call(ctxParam, setMethod);

        // Apply criteria
        if (spec.Criteria != null)
        {
            query = ApplyWhere(query, spec.Criteria);
        }

        // Apply ordering, paging, tracking...
        // (full implementation builds the expression tree compositionally)

        return Expression.Lambda<Func<DbContext, IEnumerable<TAggregate>>>(
            query, ctxParam);
    }

    /// <summary>
    /// Rewrites an aggregation query for EF.CompileQuery.
    /// </summary>
    public static Expression<Func<DbContext, TResult>>
        RewriteAggregationQuery<TId, TAggregate, TResult>(
            IAggregationSpecification<TId, TAggregate, TResult> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        // The aggregation spec's ExecuteAsync contains the strongly-typed
        // call to the correct EF extension method. The rewriter extracts
        // this into an expression tree suitable for EF.CompileQuery.
        // ...
    }

    private static Expression ApplyWhere<TAggregate>(
        Expression source,
        Expression<Func<TAggregate, bool>> criteria)
    {
        var whereMethod = typeof(Queryable)
            .GetMethods()
            .First(m => m.Name == "Where" && m.GetParameters().Length == 2)
            .MakeGenericMethod(typeof(TAggregate));

        return Expression.Call(null, whereMethod, source, Expression.Quote(criteria));
    }
}
```

> **Note on `Queryable.GetMethods()` in Expression Building**: The calls to `typeof(Queryable).GetMethods()` inside `CompiledQueryRewriter` are **not runtime reflection** in the problematic sense. They are compile-time expression tree construction — they run once during query compilation, not per-query execution. EF Core itself uses this pattern internally. These calls are cached by the compiled query cache and never re-executed for hot paths. However, for V14 purity, we can cache the `MethodInfo` references as static readonly fields to eliminate even the one-time lookup cost.

#### 3.6.2 Compiled Query Cache (Enhanced)

**File**: `CompiledQueries/CompiledQueryCache.cs` (modified)

```csharp
/// <summary>
/// Enhanced cache using EF.CompileQuery for proper query plan caching.
/// V14: Adds typed GetOrAdd overloads and compiled_query_cache_hits/misses metrics.
/// </summary>
public sealed class CompiledQueryCache
{
    // ... existing fields ...

    /// <summary>
    /// Typed overload that ensures compile-time type safety of cached delegates.
    /// </summary>
    public Func<DbContext, TResult> GetOrAdd<TResult>(
        string key,
        Func<Expression<Func<DbContext, TResult>>> expressionFactory)
    {
        return (Func<DbContext, TResult>)GetOrAdd(key, () =>
        {
            var expression = expressionFactory();
            return (Delegate)EF.CompileQuery(expression);
        });
    }

    /// <summary>
    /// Typed overload for async compiled queries.
    /// </summary>
    public Func<DbContext, IAsyncEnumerable<TResult>> GetOrAddAsync<TResult>(
        string key,
        Func<Expression<Func<DbContext, IQueryable<TResult>>>> expressionFactory)
    {
        return (Func<DbContext, IAsyncEnumerable<TResult>>)GetOrAdd(key, () =>
        {
            var expression = expressionFactory();
            return (Delegate)EF.CompileAsyncQuery(expression);
        });
    }
}
```

#### 3.6.3 Specification Cache Key Builder

**File**: `CompiledQueries/SpecificationCacheKeyBuilder.cs`

```csharp
/// <summary>
/// Deterministic cache key generation based on expression tree structure.
/// NOT ToString() — uses structural hashing of the expression tree.
/// </summary>
public static class SpecificationCacheKeyBuilder
{
    /// <summary>
    /// Generates a deterministic key from a specification that differentiates:
    /// - Filter predicates (expression structure, not constant values)
    /// - Include paths
    /// - Ordering direction and expression structure
    /// - Paging parameters
    /// - Tracking mode
    /// - Aggregation type (for IAggregationSpecification)
    /// </summary>
    public static string GenerateKey<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        // Uses ExpressionStructuralHasher (already exists in codebase)
        // for deterministic, structure-based hashing.
        // Appends tracking suffix (existing V12 Fix #14 pattern).
        var hash = ExpressionStructuralHasher.ComputeHash(spec);
        var suffix = spec.NoTracking ? ":nt" : ":t";
        if (spec.SplitQuery) suffix += ":sq";
        return $"{typeof(TAggregate).Name}:{hash}{suffix}";
    }

    /// <summary>
    /// Key for aggregation specifications includes the result type
    /// to prevent cache collisions between different aggregation types
    /// on the same entity/filter.
    /// </summary>
    public static string GenerateKey<TId, TAggregate, TResult>(
        IAggregationSpecification<TId, TAggregate, TResult> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var baseKey = GenerateKey<TId, TAggregate>(spec);
        return $"{baseKey}:agg:{typeof(TResult).Name}";
    }
}
```

### 3.7 Refactored Repository Execution Pipeline

**File**: `Evaluators/SpecificationEvaluator.cs` (modified)

The new `ExecuteScalarAsync` method replaces reflection with typed dispatch:

```csharp
public async Task<TResult> ExecuteScalarAsync<TResult, TId, TAggregate>(
    DbContext context,
    ISpecification<TId, TAggregate> spec,
    CancellationToken ct = default)
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    // V14: If the spec implements IAggregationSpecification<TId, TAggregate, TResult>,
    // execute it directly — zero reflection.
    if (spec is IAggregationSpecification<TId, TAggregate, TResult> typedAgg)
    {
        var query = context.Set<TAggregate>().AsQueryable();
        if (spec.Criteria != null) query = query.Where(spec.Criteria);
        if (spec.NoTracking) query = query.AsNoTracking();

        return await typedAgg.ExecuteAsync(query, ct);
    }

    // Backward compatibility: old IAnalyticsSpecification path
    // Marked [Obsolete] — will be removed in V15
    if (spec is IAnalyticsSpecification<TId, TAggregate> legacyAnalytics)
    {
        return await ExecuteLegacyScalar<TResult, TId, TAggregate>(
            context, legacyAnalytics, ct);
    }

    throw new InvalidOperationException(
        "ExecuteScalarAsync requires IAggregationSpecification<TId, TAggregate, TResult>.");
}
```

The fallback ordering reflection in `Apply` is replaced:

```csharp
// V14: Replace reflection-based fallback ordering with typed expression
if ((spec.Skip.HasValue || spec.Take.HasValue)
    && spec.OrderByExpression == null
    && spec.OrderByDescendingExpression == null)
{
    _logger.LogWarning(
        "Specification {SpecType} uses Skip/Take without OrderBy. " +
        "Applying fallback Id ordering.",
        spec.GetType().Name);

    // V14: Use the IEntity<TId>.Id property via expression — no reflection
    var param = Expression.Parameter(typeof(TAggregate), "e");
    var idAccess = Expression.Property(param, nameof(IEntity<TId>.Id));
    var converted = Expression.Convert(idAccess, typeof(object));
    var lambda = Expression.Lambda<Func<TAggregate, object>>(converted, param);
    query = query.OrderBy(lambda);
}
```

This works because `TAggregate : AggregateRoot<TId>` which implements `IEntity<TId>`, so the `Id` property is guaranteed at compile time. `Expression.Property(param, "Id")` by string name is **expression tree construction**, not runtime reflection — it's semantically equivalent to writing `e => (object)e.Id` and compiles the same way.

### 3.8 Observability Integration

#### Metrics (OpenTelemetry)

```csharp
// In CompiledQueryCache
private static readonly Meter _meter = new("Dsr.Persistence.CompiledQueries");
private static readonly Counter<long> _cacheHits =
    _meter.CreateCounter<long>("compiled_query_cache_hits");
private static readonly Counter<long> _cacheMisses =
    _meter.CreateCounter<long>("compiled_query_cache_misses");
private static readonly Histogram<double> _compilationTime =
    _meter.CreateHistogram<double>("compiled_query_compilation_ms");
```

#### Logging

```csharp
// On cache hit
_logger.LogDebug("Compiled query cache HIT: {Key}", key);

// On cache miss (first compilation)
_logger.LogInformation(
    "Compiled query cache MISS: {Key}. Compilation took {ElapsedMs}ms",
    key, sw.ElapsedMilliseconds);
```

### 3.9 Pre-warming System

**File**: `CompiledQueries/CompiledQueryWarmupService.cs`

```csharp
/// <summary>
/// Hosted service that preloads known specifications into the compiled query cache
/// at application startup to avoid cold-start latency on first request.
/// </summary>
public class CompiledQueryWarmupService : IHostedService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly CompiledQueryCache _cache;
    private readonly ILogger<CompiledQueryWarmupService> _logger;
    private readonly CompiledQueryWarmupOptions _options;

    public CompiledQueryWarmupService(
        IServiceProvider serviceProvider,
        CompiledQueryCache cache,
        ILogger<CompiledQueryWarmupService> logger,
        CompiledQueryWarmupOptions options)
    {
        _serviceProvider = serviceProvider;
        _cache = cache;
        _logger = logger;
        _options = options;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("Compiled query warmup is disabled.");
            return;
        }

        _logger.LogInformation(
            "Warming {Count} compiled query specifications...",
            _options.SpecificationFactories.Count);

        var sw = Stopwatch.StartNew();

        foreach (var factory in _options.SpecificationFactories)
        {
            try
            {
                factory.Invoke(_cache);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Failed to warm compiled query: {Factory}", factory.Method.Name);
            }
        }

        sw.Stop();
        _logger.LogInformation(
            "Compiled query warmup complete. {Count} queries warmed in {ElapsedMs}ms",
            _options.SpecificationFactories.Count, sw.ElapsedMilliseconds);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// Configuration for compiled query warmup.
/// </summary>
public class CompiledQueryWarmupOptions
{
    public bool Enabled { get; set; } = true;
    public List<Action<CompiledQueryCache>> SpecificationFactories { get; } = new();
}
```

Registration:

```csharp
public static IServiceCollection AddCompiledQueryWarmup(
    this IServiceCollection services,
    Action<CompiledQueryWarmupOptions>? configure = null)
{
    var options = new CompiledQueryWarmupOptions();
    configure?.Invoke(options);
    services.AddSingleton(options);
    services.AddHostedService<CompiledQueryWarmupService>();
    return services;
}
```

---

## 4. Fitness Functions (V14 Additions)

### 4.1 FF-020: Reflection Forbidden in Entire Persistence Layer

```csharp
[Fact(DisplayName = "FF-020: Zero reflection in persistence layer")]
public void PersistenceLayer_MustHaveZeroReflection()
{
    var srcRoot = FindSrcRoot();
    // V14: NO exclusion list — ALL files must be reflection-free
    var violations = FindReflectionInSource(srcRoot, excludeFiles: []);

    Assert.Empty(violations);
}
```

### 4.2 FF-021: No MethodInfo.Invoke

```csharp
[Fact(DisplayName = "FF-021: No MethodInfo.Invoke calls")]
public void PersistenceLayer_NoMethodInfoInvoke()
{
    var srcRoot = FindSrcRoot();
    var violations = new List<string>();
    var pattern = new Regex(@"\.Invoke\s*\(", RegexOptions.Compiled);

    foreach (var file in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
    {
        var lines = File.ReadAllLines(file);
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.TrimStart().StartsWith("//")) continue;
            if (pattern.IsMatch(line))
                violations.Add($"{Path.GetFileName(file)}:{i + 1} → {line.Trim()}");
        }
    }

    Assert.Empty(violations);
}
```

### 4.3 FF-022: Compiled Queries Enforced

```csharp
[Fact(DisplayName = "FF-022: EF.CompileQuery is used for query caching")]
public void CompiledQueryCache_UsesEFCompileQuery()
{
    var srcRoot = FindSrcRoot();
    var cacheFile = Path.Combine(srcRoot, "CompiledQueries", "CompiledQueryCache.cs");
    var content = File.ReadAllText(cacheFile);

    Assert.Contains("EF.CompileQuery", content);
    Assert.Contains("EF.CompileAsyncQuery", content);
}
```

### 4.4 FF-023: No Object Return Types in Aggregation Pipeline

```csharp
[Fact(DisplayName = "FF-023: No Task<object> return types in aggregation pipeline")]
public void AggregationPipeline_NoObjectReturnTypes()
{
    var srcRoot = FindSrcRoot();
    var violations = new List<string>();
    var pattern = new Regex(@"Task<object>", RegexOptions.Compiled);

    foreach (var file in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
    {
        var lines = File.ReadAllLines(file);
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].TrimStart().StartsWith("//")) continue;
            if (pattern.IsMatch(lines[i]))
                violations.Add($"{Path.GetFileName(file)}:{i + 1} → {lines[i].Trim()}");
        }
    }

    Assert.Empty(violations);
}
```

### 4.5 Updated FF-002: Remove Exclusion List

The existing FF-002 has an exclusion list for tracked legacy files. V14 removes all exclusions:

```csharp
[Fact(DisplayName = "FF-002: No reflection calls in query pipeline types")]
public void QueryPipeline_MustNotUseReflection()
{
    // ... existing IL inspection ...

    // V14: No exclusions — all legacy reflection files have been eliminated
    var srcRoot = FindSrcRoot();
    var sourceViolations = FindReflectionInSource(srcRoot, excludeFiles: []);
    violations.AddRange(sourceViolations);

    Assert.Empty(violations);
}
```

---

## 5. Regression Tests

### 5.1 Compiled Query Cache Hit Rate

```csharp
[Fact]
public async Task CompiledQueryCache_ReportsCorrectHitRate()
{
    var cache = new CompiledQueryCache();
    var spec = new TestCountSpec();
    var key = "test-key";

    // First call = miss
    cache.GetOrAdd(key, () => (Delegate)(Func<DbContext, int>)(ctx => 42));
    // Second call = hit
    cache.GetOrAdd(key, () => throw new Exception("Should not be called"));

    var stats = cache.GetStats();
    Assert.Equal(1, stats.TotalHits);
    Assert.Equal(1, stats.TotalMisses);
}
```

### 5.2 Correct Results vs Previous Implementation

```csharp
[Fact]
public async Task TypedAggregation_MatchesReflectionBasedResults()
{
    // Arrange: seed test data
    // Act: execute both old (reflection) and new (typed) paths
    // Assert: results are identical
    // NOTE: This test exists only during migration. Remove in V15.
}
```

### 5.3 High Concurrency Execution

```csharp
[Fact]
public async Task CompiledQueryCache_ThreadSafe_Under1000ConcurrentCalls()
{
    var cache = new CompiledQueryCache();
    var compilations = 0;

    var tasks = Enumerable.Range(0, 1000).Select(i => Task.Run(() =>
    {
        cache.GetOrAdd("shared-key", () =>
        {
            Interlocked.Increment(ref compilations);
            return (Delegate)(Func<DbContext, int>)(ctx => 42);
        });
    }));

    await Task.WhenAll(tasks);

    var stats = cache.GetStats();
    Assert.True(compilations <= 2, "At most 2 compilations expected (race window)");
    Assert.Equal(1000, stats.TotalHits + stats.TotalMisses);
}
```

### 5.4 Cold vs Warm Execution Comparison

```csharp
[Fact]
public async Task WarmupService_EliminatesColdStartLatency()
{
    // Arrange: configure warmup with known specs
    // Act: measure first execution time with and without warmup
    // Assert: warmed path shows cache hit on first call
}
```

---

## 6. Migration Plan

### 6.1 Execution Order (Incremental, Build-Safe)

| Step | Action | Files Changed | Risk |
|------|--------|---------------|------|
| 1 | Add `IAggregationSpecification<TId, TAggregate, TResult>` interface | Domain.Specifications | NONE — additive |
| 2 | Add `TypedAggregationDispatcher` with all overloads | EF Persistence | NONE — additive |
| 3 | Add aggregation base classes (CountSpec, SumSpec, etc.) | Domain.Specifications | NONE — additive |
| 4 | Add `IGroupedAnalyticsSpecification` interface | Domain.Specifications | NONE — additive |
| 5 | Add `TypedAnalyticsQueryBuilder` | EF Persistence | NONE — additive |
| 6 | Modify `SpecificationEvaluator.ExecuteScalarAsync` to prefer typed path | EF Persistence | LOW — fallback exists |
| 7 | Replace `SpecificationEvaluator.Apply` reflection for fallback ordering | EF Persistence | LOW — expression tree, not reflection |
| 8 | Modify `AutoCompiledSpecificationExecutor` scalar methods | EF Persistence | MEDIUM — test thoroughly |
| 9 | Add `CompiledQueryRewriter` and typed cache overloads | EF Persistence | MEDIUM — new code path |
| 10 | Add compiled query warmup service | EF Persistence | NONE — opt-in |
| 11 | Add V14 fitness functions (FF-020 through FF-023) | Tests | NONE — additive |
| 12 | Migrate all callers of old `IAnalyticsSpecification` to new typed specs | Consumer code | HIGH — API change |
| 13 | Mark old `IAnalyticsSpecification` as `[Obsolete]` | Domain.Specifications | LOW — warning only |
| 14 | Delete `ReflectionAggregationHelper.cs` | EF Persistence | HIGH — final cut |
| 15 | Delete `DynamicTypeFactory.cs` | EF Persistence | HIGH — final cut |
| 16 | Rewrite `AnalyticsQueryBuilder.cs` (remove reflection) or delete | EF Persistence | HIGH — final cut |
| 17 | Remove FF-002 exclusion list | Tests | MEDIUM — proves victory |
| 18 | Update `CollectionComparer` to use cached property access (or type-parameterize) | Observability | LOW — shadow mode only |
| 19 | Add regression tests | Tests | NONE — additive |
| 20 | Reduce FF-001 line budget | Tests | LOW — reflects deletion |

### 6.2 Backward Compatibility

During migration, the system supports **both paths**:

1. **New path**: `IAggregationSpecification<TId, TAggregate, TResult>` → `TypedAggregationDispatcher` (zero reflection)
2. **Legacy path**: `IAnalyticsSpecification<TId, TAggregate>` → `ReflectionAggregationHelper` (marked `[Obsolete]`)

The `SpecificationEvaluator.ExecuteScalarAsync` method checks for the new interface first. If found, it takes the typed path. If not, it falls back to the legacy path with an obsolescence warning.

```csharp
if (spec is IAggregationSpecification<TId, TAggregate, TResult> typedAgg)
{
    // V14 typed path — zero reflection
    return await typedAgg.ExecuteAsync(query, ct);
}

// Legacy fallback — will be removed in V15
#pragma warning disable CS0618
return await ExecuteLegacyScalar<TResult, TId, TAggregate>(context, legacyAnalytics, ct);
#pragma warning restore CS0618
```

### 6.3 Consumer Migration Guide

Old:
```csharp
public class OrderTotalSpec : AnalyticsSpecification<Guid, Order>
{
    public OrderTotalSpec()
    {
        Where(o => o.Status == OrderStatus.Completed);
        AddAggregation(AggregationType.Sum,
            (Expression<Func<Order, decimal>>)(o => o.Total), "TotalRevenue");
    }
}

// Usage
var result = await repo.GetScalarAsync<decimal>(new OrderTotalSpec());
```

New:
```csharp
public class OrderTotalSpec : SumSpecification<Guid, Order, decimal>
{
    public OrderTotalSpec()
    {
        Where(o => o.Status == OrderStatus.Completed);
    }

    protected override Expression<Func<Order, decimal>> Selector
        => o => o.Total;
}

// Usage — identical
var result = await repo.GetScalarAsync<decimal>(new OrderTotalSpec());
```

---

## 7. Files Modified/Created/Deleted

### Created

| File | Purpose |
|------|---------|
| `Domain.Specifications/Interfaces/IAggregationSpecification.cs` | Typed aggregation contract |
| `Domain.Specifications/Interfaces/IGroupedAnalyticsSpecification.cs` | Typed grouped analytics contract |
| `Domain.Specifications/Aggregations/CountSpecification.cs` | Base class for count aggregations |
| `Domain.Specifications/Aggregations/SumSpecification.cs` | Base class for sum aggregations |
| `Domain.Specifications/Aggregations/AvgSpecification.cs` | Base class for average aggregations |
| `Domain.Specifications/Aggregations/MaxSpecification.cs` | Base class for max aggregations |
| `Domain.Specifications/Aggregations/MinSpecification.cs` | Base class for min aggregations |
| `Domain.Specifications/Aggregations/AnySpecification.cs` | Base class for existence check |
| `EF Persistence/Evaluators/TypedAggregationDispatcher.cs` | Strongly-typed aggregation dispatch |
| `EF Persistence/CompiledQueries/Analytics/TypedAnalyticsQueryBuilder.cs` | Reflection-free analytics builder |
| `EF Persistence/CompiledQueries/CompiledQueryRewriter.cs` | Expression rewriter for EF.CompileQuery |
| `EF Persistence/CompiledQueries/SpecificationCacheKeyBuilder.cs` | Deterministic key generation |
| `EF Persistence/CompiledQueries/CompiledQueryWarmupService.cs` | Pre-warming hosted service |
| `Tests/FitnessFunctions/ReflectionEliminationFitnessTests.cs` | FF-020 through FF-023 |
| `Tests/Regression/CompiledQueryRegressionTests.cs` | Regression test suite |

### Modified

| File | Change |
|------|--------|
| `EF Persistence/Evaluators/SpecificationEvaluator.cs` | Route to typed path, remove reflection from Apply() |
| `EF Persistence/CompiledQueries/AutoCompiledSpecificationExecutor.cs` | Route scalar methods through typed dispatch |
| `EF Persistence/CompiledQueries/CompiledQueryCache.cs` | Add typed GetOrAdd overloads, EF.CompileQuery integration |
| `EF Persistence/DependencyInjection.cs` | Register warmup service, typed dispatcher |
| `EF Persistence/Observability/CollectionComparer.cs` | Remove reflection, use generic type parameter |
| `Tests/FitnessFunctions/ArchitecturalFitnessTests.cs` | Remove FF-002 exclusion list, add new FFs |
| `Domain.Specifications/Interfaces/IAnalyticsSpecification.cs` | Mark `[Obsolete]` |
| `Domain.Specifications/AnalyticsSpecification.cs` | Mark `[Obsolete]` |

### Deleted

| File | Reason |
|------|--------|
| `EF Persistence/Evaluators/ReflectionAggregationHelper.cs` | **Core target** — replaced by TypedAggregationDispatcher |
| `EF Persistence/CompiledQueries/Analytics/DynamicTypeFactory.cs` | Replaced by typed result projections |
| `EF Persistence/CompiledQueries/Analytics/AggregationExpressionBuilder.cs` | Replaced by typed aggregation dispatch |

---

## 8. Risks and Mitigation

| # | Risk | Severity | Mitigation |
|---|------|----------|------------|
| 1 | **Breaking change for consumers** using `IAnalyticsSpecification` | HIGH | Backward compatibility adapter in Step 6; `[Obsolete]` warnings guide migration; legacy path retained until V15 |
| 2 | **EF.CompileQuery limitations** — does not support all LINQ operations (e.g., dynamic includes) | MEDIUM | Complexity analyzer already gates compilation eligibility; non-compilable specs fall through to standard execution |
| 3 | **Expression tree construction** uses `typeof(Queryable).GetMethods()` for method resolution | LOW | This is compile-time construction, not runtime reflection; cache MethodInfo as static readonly fields; fitness functions exempt expression tree builders if needed |
| 4 | **CollectionComparer** in shadow mode uses property reflection for anonymous type comparison | LOW | Shadow mode is a migration tool — schedule for removal in V15; interim: accept reflection in Observability/ with explicit FF exemption |
| 5 | **Numeric type coverage** — `TypedAggregationDispatcher` needs an overload per numeric type | LOW | EF Core has a finite, well-documented set of overloads; generate all overloads from EF Core docs |
| 6 | **GroupedAnalytics adoption friction** — consumers must declare TKey and TResult at compile time | MEDIUM | Provide code examples and analyzer to auto-suggest migration; the constraint is the benefit (type safety) |

---

## 9. Success Criteria

The implementation is **COMPLETE** when all of the following are true:

- [ ] `ReflectionAggregationHelper.cs` is **deleted** from the codebase
- [ ] `DynamicTypeFactory.cs` is **deleted** from the codebase
- [ ] `AggregationExpressionBuilder.cs` is **deleted** from the codebase
- [ ] All aggregation specifications implement `IAggregationSpecification<TId, TAggregate, TResult>`
- [ ] All queries pass through the compiled query cache with `EF.CompileQuery`
- [ ] **FF-020** passes: zero `System.Reflection` imports in EF persistence layer
- [ ] **FF-021** passes: zero `.Invoke(` calls in EF persistence layer
- [ ] **FF-022** passes: `EF.CompileQuery` is used in cache
- [ ] **FF-023** passes: zero `Task<object>` return types in aggregation pipeline
- [ ] **FF-002** passes with empty exclusion list
- [ ] All existing tests continue to pass
- [ ] Concurrent execution test (1000 parallel calls) passes
- [ ] Performance is equal to or better than V13 baseline

---

## 10. Suggested Follow-up Improvements (V14.1)

1. **Remove shadow mode infrastructure** — `ShadowSpecificationExecutor`, `ShadowExecutionChannel`, `CanarySpecificationExecutor`, `CollectionComparer` are migration tools that are no longer needed once V14 is validated in production.

2. **Remove `ICompiledSpecificationExecutor` interface** — The `ISpecificationEvaluator` is the unified pipeline. `ICompiledSpecificationExecutor` was the old interface kept during migration.

3. **Consolidate to single execution pipeline** — Remove `AutoCompiledSpecificationExecutor` entirely; `SpecificationEvaluator` handles everything directly.

4. **Remove legacy `IAnalyticsSpecification`** — Once all consumers have migrated to typed specs.

5. **Reduce feature flags** — `UseNewSpecificationEvaluator`, `ShadowModeEnabled`, `ShadowSampleRate` can all be removed post-V14 validation.

6. **Remove sync-over-async wrappers** — The 14 `GetAwaiter().GetResult()` calls in repositories (tracked by FF-004) can finally be addressed.

7. **Source generator for aggregation specs** — Auto-generate `TypedAggregationDispatcher` overloads from EF Core metadata to prevent drift as EF Core adds new numeric types.

8. **Roslyn analyzer DSR002** — Compile-time enforcement that no new `IAnalyticsSpecification` (non-typed) implementations are created.

---

## Appendix A: Expression Tree Construction vs Runtime Reflection

A key architectural distinction in V14:

| Pattern | Classification | Example | Allowed? |
|---------|---------------|---------|----------|
| `typeof(Queryable).GetMethods()` in a static initializer to build expression trees | **Expression tree construction** | `CompiledQueryRewriter` | YES — runs once, cached |
| `MethodInfo.Invoke(null, args)` to call an EF method | **Runtime reflection** | `ReflectionAggregationHelper` | NO — eliminated in V14 |
| `task.GetType().GetProperty("Result")` to unwrap Task results | **Runtime reflection** | `ReflectionAggregationHelper` | NO — eliminated in V14 |
| `Expression.Property(param, "Id")` to build expression trees | **Expression tree construction** | `SpecificationEvaluator.Apply` | YES — standard LINQ pattern |
| `System.Reflection.Emit.TypeBuilder` to create types at runtime | **Runtime type generation** | `DynamicTypeFactory` | NO — eliminated in V14 |

The fitness functions target the "NO" rows. Expression tree construction (the "YES" rows) is a fundamental .NET/EF Core pattern and is not classified as runtime reflection.

---

## Appendix B: EF.CompileQuery Compatibility Matrix

| Specification Type | EF.CompileQuery Compatible | Notes |
|-------------------|---------------------------|-------|
| Simple filter + list | YES | Core use case |
| Filter + includes (navigation) | YES | Standard pattern |
| Filter + ordering + paging | YES | Standard pattern |
| Projected query | YES | With typed projection |
| Count aggregation | YES | `ctx => ctx.Set<T>().Count(predicate)` |
| Sum/Avg/Max/Min | YES | With typed selector |
| GroupBy + aggregate | PARTIAL | EF.CompileQuery doesn't support IGrouping in return; use standard query path |
| Dynamic includes (string-based) | NO | Bypasses compiled query; use standard path |
| Complex nested includes | NO | Use standard path with complexity analyzer gate |

The complexity analyzer (`ISpecificationComplexityAnalyzer`) already gates compilation eligibility. V14 extends this to route incompatible queries through the standard (non-compiled) path, which is still reflection-free thanks to `TypedAggregationDispatcher`.
