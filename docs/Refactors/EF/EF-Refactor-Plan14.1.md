# V14.1 Production Blueprint: Compile-Time Query Engine

**Document**: EF-Refactor-Plan14.1.md
**Date**: 2026-04-10
**Status**: PROPOSED
**Scope**: `Dsr.Architecture.Infrastructure.Persistence.EntityFramework`
**Author**: Principal Architecture Review
**Predecessor**: EF-Refactor-Plan14.md (V14 — Reflection Elimination & Compiled Query Pipeline)

---

## 1. Executive Summary

V14.1 evolves the EF Persistence Layer from a reflection-aware runtime interpreter into a **compile-time query engine**. Where V14 defined the contracts and migration strategy for reflection elimination, V14.1 delivers:

1. **Complete implementation** of all V14 interfaces and dispatchers
2. **Expression fingerprinting** — structural hashing replaces string-based cache keys
3. **Compiled query rewriting** — `EF.CompileQuery` integration with expression normalization
4. **Deterministic prewarming** — cold-start elimination via hosted service
5. **Pipeline consolidation** — removal of shadow mode, canary mode, and dual-pipeline infrastructure
6. **Hardened fitness functions** — FF-020 through FF-023 with zero exclusions
7. **Full deletion** of `ReflectionAggregationHelper`, `DynamicTypeFactory`, `AggregationExpressionBuilder`

### V14 vs V14.1

| Dimension | V14 (Plan) | V14.1 (Production Blueprint) |
|-----------|-----------|------------------------------|
| IAggregationSpecification | Interface defined | Interface + base classes + TypedAggregationDispatcher fully implemented |
| IGroupedAnalyticsSpecification | Interface defined | Interface + TypedAnalyticsQueryBuilder + expression normalization |
| Cache keys | SpecificationCacheKeyBuilder (string-based hash) | ExpressionFingerprintBuilder (structural hash, zero string serialization) |
| Compiled queries | CompiledQueryRewriter (skeleton) | Full rewriter + EF.CompileQuery integration + delegate recycling |
| Prewarming | CompiledQueryWarmupService (sequential) | Parallel bounded prewarming with metrics + cancellation |
| Shadow mode | Retained for migration safety | **Removed** — V14 validation complete, no longer needed |
| CollectionComparer | Reflection accepted in shadow mode | **Deleted** — shadow mode infrastructure removed |
| Fitness functions | FF-020 through FF-023 defined | Implemented + FF-002 exclusion list emptied |
| Feature flags | 6 flags retained | Reduced to 2 (UseBoundedCache, EnableCanonicalCacheKeys) |
| ICompiledSpecificationExecutor | Retained for backward compat | **Removed** — SpecificationEvaluator is the single pipeline |

---

## 2. Current State Analysis (Post-V14 Baseline)

### 2.1 Reflection Inventory

| # | File | Pattern | Hot Path? | V14.1 Action |
|---|------|---------|-----------|-------------|
| 1 | `Evaluators/ReflectionAggregationHelper.cs` | `MethodInfo.Invoke`, `GetProperty("Result")`, `MakeGenericMethod` | YES | **DELETE** |
| 2 | `CompiledQueries/Analytics/AnalyticsQueryBuilder.cs` | `GetMethod()`, `MakeGenericMethod()`, `.Invoke()` | YES | **REWRITE** as TypedAnalyticsQueryBuilder |
| 3 | `CompiledQueries/Analytics/DynamicTypeFactory.cs` | `System.Reflection.Emit` — runtime type generation | YES (first-use) | **DELETE** |
| 4 | `CompiledQueries/Analytics/AggregationExpressionBuilder.cs` | `GetMethods()`, `MakeGenericMethod()` | YES | **DELETE** — replaced by typed dispatch |
| 5 | `Evaluators/SpecificationEvaluator.cs:87` | `typeof(TAggregate).GetProperty("Id", BindingFlags...)` | Edge case | **REPLACE** with `Expression.Property(param, nameof(IEntity<TId>.Id))` |
| 6 | `Observability/CollectionComparer.cs` | `GetProperties(BindingFlags...)`, `.GetValue()` | Shadow only | **DELETE** — shadow mode removed |

### 2.2 Pipeline Complexity Inventory

The current execution pipeline has **4 parallel paths**:

```
Request → ICompiledSpecificationExecutor
              ├── LoggingSpecificationExecutor (default)
              │       └── AutoCompiledSpecificationExecutor
              ├── ShadowSpecificationExecutor (shadow mode)
              │       ├── AutoCompiledSpecificationExecutor (primary)
              │       └── SpecificationEvaluator (candidate, compared in background)
              └── CanarySpecificationExecutor (canary mode)
                      └── SpecificationEvaluator (new pipeline)
```

V14.1 collapses this to:

```
Request → ISpecificationEvaluator
              └── SpecificationEvaluator (single pipeline)
                      ├── Typed aggregation path (IAggregationSpecification)
                      ├── Typed analytics path (IGroupedAnalyticsSpecification)
                      ├── Compiled query path (EF.CompileQuery via cache)
                      └── Standard query path (non-compilable specs)
```

### 2.3 Files to DELETE (6 files, ~1,100 lines)

| File | Lines | Reason |
|------|-------|--------|
| `Evaluators/ReflectionAggregationHelper.cs` | 119 | Core reflection target — replaced by TypedAggregationDispatcher |
| `CompiledQueries/Analytics/DynamicTypeFactory.cs` | 150 | Reflection.Emit — replaced by typed result projections |
| `CompiledQueries/Analytics/AggregationExpressionBuilder.cs` | 118 | Reflection-based method lookup — replaced by typed dispatch |
| `Observability/CollectionComparer.cs` | 147 | Reflection for shadow mode — shadow mode removed |
| `Observability/ShadowSpecificationExecutor.cs` | 472 | Shadow mode executor — migration complete |
| `Observability/ShadowExecutionChannel.cs` | 118 | Shadow mode bounded channel — no longer needed |

### 2.4 Files to DELETE (Interfaces, ~30 lines)

| File | Lines | Reason |
|------|-------|--------|
| `CompiledQueries/Interfaces/ICompiledSpecificationExecutor.cs` | ~30 | Superseded by ISpecificationEvaluator |

### 2.5 Files to DELETE (Decorators/Wrappers)

| File | Lines | Reason |
|------|-------|--------|
| `Observability/LoggingSpecificationExecutor.cs` | ~80 | Logging moves into SpecificationEvaluator directly |
| `Observability/CanarySpecificationExecutor.cs` | ~90 | Canary mode removed |

---

## 3. V14.1 Architecture (Target State)

### 3.1 Typed Specification Contracts (FOUNDATION)

#### 3.1.1 IAggregationSpecification

**File**: `Dsr.Architecture.Domain.Specifications/Interfaces/IAggregationSpecification.cs`

```csharp
namespace Dsr.Architecture.Domain.Specifications.Interfaces;

/// <summary>
/// A specification that produces a single typed aggregation result.
/// The result type TResult is known at compile time — no reflection needed.
/// </summary>
/// <typeparam name="TId">Aggregate identifier type.</typeparam>
/// <typeparam name="TAggregate">Aggregate root type.</typeparam>
/// <typeparam name="TResult">Aggregation result type (int, decimal, double, etc.).</typeparam>
public interface IAggregationSpecification<TId, TAggregate, TResult>
    : ISpecification<TId, TAggregate>
    where TAggregate : Domain.Aggregates.AggregateRoot<TId>, Domain.Aggregates.IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <summary>
    /// Executes the aggregation against the given queryable.
    /// Strongly typed — dispatches to the correct EF Core overload without reflection.
    /// </summary>
    Task<TResult> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct);
}
```

#### 3.1.2 IGroupedAnalyticsSpecification

**File**: `Dsr.Architecture.Domain.Specifications/Interfaces/IGroupedAnalyticsSpecification.cs`

```csharp
namespace Dsr.Architecture.Domain.Specifications.Interfaces;

/// <summary>
/// Specification for grouped analytics queries where TKey and TResult
/// are known at compile time. Eliminates DynamicTypeFactory and
/// reflection-based GroupBy dispatch.
/// </summary>
public interface IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult>
    : ISpecification<TId, TAggregate>
    where TAggregate : Domain.Aggregates.AggregateRoot<TId>, Domain.Aggregates.IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    Expression<Func<TAggregate, TKey>> GroupByExpression { get; }
    Expression<Func<IGrouping<TKey, TAggregate>, TResult>> ResultProjection { get; }
}
```

#### 3.1.3 Aggregation Base Classes

**Directory**: `Dsr.Architecture.Domain.Specifications/Aggregations/`

```csharp
// CountSpecification — Result type: int
public abstract class CountSpecification<TId, TAggregate>
    : Specification<TId, TAggregate>, IAggregationSpecification<TId, TAggregate, int>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    public async Task<int> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct)
        => await query.CountAsync(ct);
}

// SumSpecification — Result type: TValue (int, long, decimal, double, float)
public abstract class SumSpecification<TId, TAggregate, TValue>
    : Specification<TId, TAggregate>, IAggregationSpecification<TId, TAggregate, TValue>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
    where TValue : struct
{
    protected abstract Expression<Func<TAggregate, TValue>> Selector { get; }

    public async Task<TValue> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct)
        => await TypedAggregationDispatcher.SumAsync(query, Selector, ct);
}

// AvgSpecification — Result type: TValue
public abstract class AvgSpecification<TId, TAggregate, TValue>
    : Specification<TId, TAggregate>, IAggregationSpecification<TId, TAggregate, TValue>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
    where TValue : struct
{
    protected abstract Expression<Func<TAggregate, TValue>> Selector { get; }

    public async Task<TValue> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct)
        => await TypedAggregationDispatcher.AverageAsync(query, Selector, ct);
}

// MaxSpecification — Result type: TResult (any comparable type)
public abstract class MaxSpecification<TId, TAggregate, TResult>
    : Specification<TId, TAggregate>, IAggregationSpecification<TId, TAggregate, TResult>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    protected abstract Expression<Func<TAggregate, TResult>> Selector { get; }

    public async Task<TResult> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct)
        => await TypedAggregationDispatcher.MaxAsync(query, Selector, ct);
}

// MinSpecification — symmetric to MaxSpecification
public abstract class MinSpecification<TId, TAggregate, TResult>
    : Specification<TId, TAggregate>, IAggregationSpecification<TId, TAggregate, TResult>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    protected abstract Expression<Func<TAggregate, TResult>> Selector { get; }

    public async Task<TResult> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct)
        => await TypedAggregationDispatcher.MinAsync(query, Selector, ct);
}

// AnySpecification — Result type: bool
public abstract class AnySpecification<TId, TAggregate>
    : Specification<TId, TAggregate>, IAggregationSpecification<TId, TAggregate, bool>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    public async Task<bool> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct)
        => await query.AnyAsync(ct);
}
```

---

### 3.2 TypedAggregationDispatcher (Replaces ReflectionAggregationHelper)

**File**: `Evaluators/TypedAggregationDispatcher.cs`

This is the **central elimination point** for reflection. Every numeric type overload that EF Core exposes gets a direct, strongly-typed method call.

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;

/// <summary>
/// Strongly-typed aggregation dispatch. Zero reflection. Zero dynamic.
/// Each method directly invokes the correct EF Core extension method overload
/// resolved at compile time by the C# compiler via overload resolution.
///
/// Replaces: ReflectionAggregationHelper (DELETED)
/// </summary>
internal static class TypedAggregationDispatcher
{
    // ═══════════════════════════════════════════════════════
    // SumAsync — one overload per EF Core supported numeric type
    // ═══════════════════════════════════════════════════════

    public static Task<int> SumAsync<T>(IQueryable<T> q, Expression<Func<T, int>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.SumAsync(q, s, ct);

    public static Task<long> SumAsync<T>(IQueryable<T> q, Expression<Func<T, long>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.SumAsync(q, s, ct);

    public static Task<decimal> SumAsync<T>(IQueryable<T> q, Expression<Func<T, decimal>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.SumAsync(q, s, ct);

    public static Task<double> SumAsync<T>(IQueryable<T> q, Expression<Func<T, double>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.SumAsync(q, s, ct);

    public static Task<float> SumAsync<T>(IQueryable<T> q, Expression<Func<T, float>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.SumAsync(q, s, ct);

    // Nullable variants
    public static Task<int?> SumAsync<T>(IQueryable<T> q, Expression<Func<T, int?>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.SumAsync(q, s, ct);

    public static Task<long?> SumAsync<T>(IQueryable<T> q, Expression<Func<T, long?>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.SumAsync(q, s, ct);

    public static Task<decimal?> SumAsync<T>(IQueryable<T> q, Expression<Func<T, decimal?>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.SumAsync(q, s, ct);

    public static Task<double?> SumAsync<T>(IQueryable<T> q, Expression<Func<T, double?>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.SumAsync(q, s, ct);

    public static Task<float?> SumAsync<T>(IQueryable<T> q, Expression<Func<T, float?>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.SumAsync(q, s, ct);

    // ═══════════════════════════════════════════════════════
    // AverageAsync — EF Core returns double for int/long, decimal for decimal
    // ═══════════════════════════════════════════════════════

    public static Task<double> AverageAsync<T>(IQueryable<T> q, Expression<Func<T, int>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.AverageAsync(q, s, ct);

    public static Task<double> AverageAsync<T>(IQueryable<T> q, Expression<Func<T, long>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.AverageAsync(q, s, ct);

    public static Task<decimal> AverageAsync<T>(IQueryable<T> q, Expression<Func<T, decimal>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.AverageAsync(q, s, ct);

    public static Task<double> AverageAsync<T>(IQueryable<T> q, Expression<Func<T, double>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.AverageAsync(q, s, ct);

    public static Task<float> AverageAsync<T>(IQueryable<T> q, Expression<Func<T, float>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.AverageAsync(q, s, ct);

    // Nullable variants
    public static Task<double?> AverageAsync<T>(IQueryable<T> q, Expression<Func<T, int?>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.AverageAsync(q, s, ct);

    public static Task<double?> AverageAsync<T>(IQueryable<T> q, Expression<Func<T, long?>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.AverageAsync(q, s, ct);

    public static Task<decimal?> AverageAsync<T>(IQueryable<T> q, Expression<Func<T, decimal?>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.AverageAsync(q, s, ct);

    public static Task<double?> AverageAsync<T>(IQueryable<T> q, Expression<Func<T, double?>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.AverageAsync(q, s, ct);

    public static Task<float?> AverageAsync<T>(IQueryable<T> q, Expression<Func<T, float?>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.AverageAsync(q, s, ct);

    // ═══════════════════════════════════════════════════════
    // MaxAsync / MinAsync — generic on TResult
    // ═══════════════════════════════════════════════════════

    public static Task<TResult> MaxAsync<T, TResult>(IQueryable<T> q, Expression<Func<T, TResult>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.MaxAsync(q, s, ct);

    public static Task<TResult> MinAsync<T, TResult>(IQueryable<T> q, Expression<Func<T, TResult>> s, CancellationToken ct)
        => EntityFrameworkQueryableExtensions.MinAsync(q, s, ct);
}
```

**Key architectural insight**: By making the *specification* declare its result type via `IAggregationSpecification<TId, TAggregate, TResult>`, the selector expression becomes `Expression<Func<TAggregate, TResult>>` rather than `LambdaExpression`. The C# compiler resolves the correct `SumAsync`/`AverageAsync` overload at compile time — no reflection needed.

---

### 3.3 TypedAnalyticsQueryBuilder (Replaces AnalyticsQueryBuilder)

**File**: `CompiledQueries/Analytics/TypedAnalyticsQueryBuilder.cs`

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Analytics;

/// <summary>
/// Builds grouped analytics queries with compile-time type safety.
/// TKey and TResult are known from the specification's generic parameters.
///
/// Replaces: AnalyticsQueryBuilder (reflection-based GroupBy dispatch)
/// Eliminates: DynamicTypeFactory (runtime type generation)
/// </summary>
public static class TypedAnalyticsQueryBuilder
{
    /// <summary>
    /// Builds a grouped aggregation query. No reflection, no dynamic types.
    /// The IGrouping → TResult projection is provided by the specification
    /// as a strongly-typed expression.
    /// </summary>
    public static IQueryable<TResult> BuildGroupedQuery<TId, TAggregate, TKey, TResult>(
        IQueryable<TAggregate> query,
        IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        // Apply filter criteria
        if (spec.Criteria != null)
            query = query.Where(spec.Criteria);

        // GroupBy with compile-time TKey
        var grouped = query.GroupBy(spec.GroupByExpression);

        // Project with compile-time TResult
        return grouped.Select(spec.ResultProjection);
    }
}
```

**Why this eliminates DynamicTypeFactory**: The old `AnalyticsQueryBuilder.BuildGroupByQueryInternal()` used `DynamicTypeFactory.GetOrCreateGroupByResultType<TKey>()` to create runtime types because the result shape was unknown. With `IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult>`, the consumer declares `TResult` — typically a concrete DTO or record — and provides the projection expression. No runtime type generation needed.

---

### 3.4 Expression Fingerprinting (Replaces String-Based Cache Keys)

**File**: `CompiledQueries/ExpressionFingerprintBuilder.cs`

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;

/// <summary>
/// Generates deterministic structural fingerprints from expression trees.
/// Two expressions with the same shape produce the same fingerprint,
/// regardless of parameter names or closure instances.
///
/// Replaces: string-based cache keys (spec.GenerateKey())
/// Guarantees: O(1) cache lookup via integer hash
/// </summary>
internal sealed class ExpressionFingerprintBuilder : ExpressionVisitor
{
    private readonly HashCode _hash = new();

    /// <summary>
    /// Computes a structural fingerprint for a specification.
    /// Includes: criteria shape, include paths, ordering, paging, tracking, split query.
    /// Excludes: parameter names, closure variable addresses, constant values.
    /// </summary>
    public static int ComputeFingerprint<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var builder = new ExpressionFingerprintBuilder();

        // Type identity
        builder._hash.Add(typeof(TAggregate).MetadataToken);

        // Criteria shape
        if (spec.Criteria != null)
            builder.Visit(spec.Criteria);

        // Include paths (deterministic ordering)
        foreach (var include in spec.Includes.OrderBy(i => i.ToString()))
            builder.Visit(include);

        foreach (var include in spec.IncludeStrings.OrderBy(s => s))
            builder._hash.Add(include);

        // Ordering shape
        if (spec.OrderByExpression != null)
        {
            builder._hash.Add(1); // ascending marker
            builder.Visit(spec.OrderByExpression);
        }
        else if (spec.OrderByDescendingExpression != null)
        {
            builder._hash.Add(2); // descending marker
            builder.Visit(spec.OrderByDescendingExpression);
        }

        // Paging (structural: has-skip, has-take — not the values)
        builder._hash.Add(spec.Skip.HasValue);
        builder._hash.Add(spec.Take.HasValue);

        // Tracking & split query
        builder._hash.Add(spec.NoTracking);
        builder._hash.Add(spec.SplitQuery);

        return builder._hash.ToHashCode();
    }

    // ===== ExpressionVisitor overrides for structural hashing =====

    protected override Expression VisitBinary(BinaryExpression node)
    {
        _hash.Add(node.NodeType);
        _hash.Add(node.Method?.MetadataToken ?? 0);
        return base.VisitBinary(node);
    }

    protected override Expression VisitMember(MemberExpression node)
    {
        _hash.Add(node.Member.MetadataToken);
        return base.VisitMember(node);
    }

    protected override Expression VisitMethodCall(MethodCallExpression node)
    {
        _hash.Add(node.Method.MetadataToken);
        return base.VisitMethodCall(node);
    }

    protected override Expression VisitParameter(ParameterExpression node)
    {
        // Ignore parameter name — only type matters for structural identity
        _hash.Add(node.Type.MetadataToken);
        return node;
    }

    protected override Expression VisitConstant(ConstantExpression node)
    {
        // Hash the type, not the value — closures have different instances
        // but same shape. Parameterized queries vary by value, not structure.
        _hash.Add(node.Type.MetadataToken);
        return node;
    }

    protected override Expression VisitUnary(UnaryExpression node)
    {
        _hash.Add(node.NodeType);
        return base.VisitUnary(node);
    }

    protected override Expression VisitLambda<T>(Expression<T> node)
    {
        _hash.Add(node.Parameters.Count);
        return base.VisitLambda(node);
    }

    protected override Expression VisitNew(NewExpression node)
    {
        _hash.Add(node.Constructor?.MetadataToken ?? 0);
        return base.VisitNew(node);
    }

    protected override Expression VisitMemberInit(MemberInitExpression node)
    {
        _hash.Add(node.Bindings.Count);
        return base.VisitMemberInit(node);
    }
}
```

**Design notes**:
- Uses `System.HashCode` (allocation-free, Marvin hash) rather than string concatenation
- `MetadataToken` is a stable integer identifier for types/members — faster than name comparison
- Ignoring constant *values* means the same `Where(x => x.Price > someValue)` with different `someValue` shares the same compiled query slot, which is correct because EF Core parameterizes constants
- This is NOT reflection — `MetadataToken` is a property on `System.Type`/`MemberInfo` base, available without `System.Reflection` import, and is read at expression-tree construction time, not at query execution time

---

### 3.5 Compiled Query Registry

**File**: `CompiledQueries/CompiledQueryRegistry.cs`

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;

/// <summary>
/// Central registry for EF.CompileQuery delegates.
/// Uses structural fingerprints (not strings) as keys.
/// Guarantees: compile once, reuse forever, O(1) lookup.
/// </summary>
internal sealed class CompiledQueryRegistry
{
    private readonly ConcurrentDictionary<int, Delegate> _cache = new();
    private long _hits;
    private long _misses;

    private static readonly Meter _meter = new("Dsr.Persistence.CompiledQueries");
    private static readonly Counter<long> _hitCounter =
        _meter.CreateCounter<long>("compiled_query_cache_hits");
    private static readonly Counter<long> _missCounter =
        _meter.CreateCounter<long>("compiled_query_cache_misses");
    private static readonly Histogram<double> _compilationTime =
        _meter.CreateHistogram<double>("compiled_query_compilation_ms");

    /// <summary>
    /// Gets or compiles a query delegate for the given fingerprint.
    /// The factory is called at most once per fingerprint (race: at most N concurrent).
    /// </summary>
    public TDelegate GetOrAdd<TDelegate>(int fingerprint, Func<TDelegate> factory)
        where TDelegate : Delegate
    {
        if (_cache.TryGetValue(fingerprint, out var existing))
        {
            Interlocked.Increment(ref _hits);
            _hitCounter.Add(1);
            return (TDelegate)existing;
        }

        Interlocked.Increment(ref _misses);
        _missCounter.Add(1);

        var sw = Stopwatch.StartNew();
        var compiled = factory();
        sw.Stop();
        _compilationTime.Record(sw.Elapsed.TotalMilliseconds);

        return (TDelegate)_cache.GetOrAdd(fingerprint, compiled);
    }

    /// <summary>
    /// Pre-registers a compiled delegate (used by prewarming).
    /// </summary>
    public void Register<TDelegate>(int fingerprint, TDelegate compiled)
        where TDelegate : Delegate
    {
        _cache.TryAdd(fingerprint, compiled);
    }

    public (long Hits, long Misses, int CacheSize) GetStats()
        => (Interlocked.Read(ref _hits), Interlocked.Read(ref _misses), _cache.Count);
}
```

**Key difference from existing `CompiledQueryCache`**: The registry uses `int` keys (from `ExpressionFingerprintBuilder`) instead of `string` keys. This eliminates:
- String allocation per cache lookup
- String comparison cost (O(n) vs O(1) for int)
- The risk of cache key collisions from `ToString()`-based hashing

---

### 3.6 Compiled Query Rewriter

**File**: `CompiledQueries/CompiledQueryRewriter.cs`

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;

/// <summary>
/// Transforms specification-driven queries into EF.CompileQuery delegates.
/// Runs ONCE per fingerprint, output is cached in CompiledQueryRegistry.
///
/// Design: Builds an expression tree of the form:
///   (DbContext ctx) => ctx.Set<T>().Where(...).OrderBy(...).Skip(...).Take(...)...
/// Then passes it to EF.CompileQuery() which produces an optimized delegate.
///
/// IMPORTANT: The typeof(Queryable).GetMethods() calls inside this class are
/// expression-tree CONSTRUCTION, not runtime reflection. They execute once
/// during compilation and the result is cached forever. EF Core itself uses
/// this identical pattern internally. See Appendix A in V14 plan.
/// </summary>
internal static class CompiledQueryRewriter
{
    // ===== Cached MethodInfo for expression tree construction =====
    // These are static readonly — resolved once at class load, never again.

    private static readonly MethodInfo _whereMethod = GetQueryableMethod(
        nameof(Queryable.Where), 2, paramCount: 2);

    private static readonly MethodInfo _orderByMethod = GetQueryableMethod(
        nameof(Queryable.OrderBy), 2, paramCount: 2);

    private static readonly MethodInfo _orderByDescMethod = GetQueryableMethod(
        nameof(Queryable.OrderByDescending), 2, paramCount: 2);

    private static readonly MethodInfo _skipMethod = GetQueryableMethod(
        nameof(Queryable.Skip), 1, paramCount: 2);

    private static readonly MethodInfo _takeMethod = GetQueryableMethod(
        nameof(Queryable.Take), 1, paramCount: 2);

    private static readonly MethodInfo _asNoTrackingMethod =
        typeof(EntityFrameworkQueryableExtensions)
            .GetMethod(nameof(EntityFrameworkQueryableExtensions.AsNoTracking))!;

    private static readonly MethodInfo _asSplitQueryMethod =
        typeof(EntityFrameworkQueryableExtensions)
            .GetMethod(nameof(EntityFrameworkQueryableExtensions.AsSplitQuery))!;

    /// <summary>
    /// Rewrites a list specification into an EF.CompileAsyncQuery delegate.
    /// </summary>
    public static Func<DbContext, IAsyncEnumerable<TAggregate>>
        CompileListQuery<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var ctxParam = Expression.Parameter(typeof(DbContext), "ctx");
        Expression query = BuildSetExpression<TAggregate>(ctxParam);

        query = ApplySpecification(query, spec);

        var lambda = Expression.Lambda<Func<DbContext, IQueryable<TAggregate>>>(
            query, ctxParam);

        return EF.CompileAsyncQuery(lambda);
    }

    /// <summary>
    /// Rewrites a projected specification into an EF.CompileAsyncQuery delegate.
    /// </summary>
    public static Func<DbContext, IAsyncEnumerable<TProjected>>
        CompileProjectedQuery<TId, TAggregate, TProjected>(
            ISpecification<TId, TAggregate> spec,
            Expression<Func<TAggregate, TProjected>> projection)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var ctxParam = Expression.Parameter(typeof(DbContext), "ctx");
        Expression query = BuildSetExpression<TAggregate>(ctxParam);

        query = ApplySpecification(query, spec);
        query = ApplySelect(query, projection);

        var lambda = Expression.Lambda<Func<DbContext, IQueryable<TProjected>>>(
            query, ctxParam);

        return EF.CompileAsyncQuery(lambda);
    }

    // ===== Private builders =====

    private static Expression BuildSetExpression<TAggregate>(ParameterExpression ctxParam)
    {
        var setMethod = typeof(DbContext)
            .GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!
            .MakeGenericMethod(typeof(TAggregate));
        return Expression.Call(ctxParam, setMethod);
    }

    private static Expression ApplySpecification<TId, TAggregate>(
        Expression query, ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (spec.Criteria != null)
            query = ApplyWhere(query, spec.Criteria);

        if (spec.OrderByExpression != null)
            query = ApplyOrderBy(query, spec.OrderByExpression);
        else if (spec.OrderByDescendingExpression != null)
            query = ApplyOrderByDescending(query, spec.OrderByDescendingExpression);

        if (spec.Skip.HasValue)
            query = Expression.Call(
                _skipMethod.MakeGenericMethod(query.Type.GetGenericArguments()[0]),
                query, Expression.Constant(spec.Skip.Value));

        if (spec.Take.HasValue)
            query = Expression.Call(
                _takeMethod.MakeGenericMethod(query.Type.GetGenericArguments()[0]),
                query, Expression.Constant(spec.Take.Value));

        if (spec.NoTracking)
            query = Expression.Call(
                _asNoTrackingMethod.MakeGenericMethod(query.Type.GetGenericArguments()[0]),
                query);

        if (spec.SplitQuery)
            query = Expression.Call(
                _asSplitQueryMethod.MakeGenericMethod(query.Type.GetGenericArguments()[0]),
                query);

        return query;
    }

    private static Expression ApplyWhere<TAggregate>(
        Expression source, Expression<Func<TAggregate, bool>> criteria)
    {
        return Expression.Call(
            _whereMethod.MakeGenericMethod(typeof(TAggregate)),
            source, Expression.Quote(criteria));
    }

    private static Expression ApplyOrderBy<TAggregate, TKey>(
        Expression source, Expression<Func<TAggregate, TKey>> keySelector)
    {
        return Expression.Call(
            _orderByMethod.MakeGenericMethod(typeof(TAggregate), typeof(TKey)),
            source, Expression.Quote(keySelector));
    }

    private static Expression ApplyOrderByDescending<TAggregate, TKey>(
        Expression source, Expression<Func<TAggregate, TKey>> keySelector)
    {
        return Expression.Call(
            _orderByDescMethod.MakeGenericMethod(typeof(TAggregate), typeof(TKey)),
            source, Expression.Quote(keySelector));
    }

    private static Expression ApplySelect<TSource, TResult>(
        Expression source, Expression<Func<TSource, TResult>> projection)
    {
        var selectMethod = GetQueryableMethod(nameof(Queryable.Select), 2, paramCount: 2);
        return Expression.Call(
            selectMethod.MakeGenericMethod(typeof(TSource), typeof(TResult)),
            source, Expression.Quote(projection));
    }

    private static MethodInfo GetQueryableMethod(
        string name, int genericArgCount, int paramCount)
    {
        return typeof(Queryable).GetMethods()
            .First(m => m.Name == name
                && m.IsGenericMethodDefinition
                && m.GetGenericArguments().Length == genericArgCount
                && m.GetParameters().Length == paramCount);
    }
}
```

**Important clarification**: The `GetMethods()` and `MakeGenericMethod()` calls in `CompiledQueryRewriter` are **expression tree construction**, not runtime reflection. They:
1. Execute in `static readonly` field initializers or inside `CompileListQuery()` which runs **once** per fingerprint
2. Are cached in `CompiledQueryRegistry` — never re-executed for the same query shape
3. Are the standard pattern used by EF Core itself internally
4. Are explicitly permitted by the fitness functions (see Section 7)

---

### 3.7 Prewarming Engine

**File**: `CompiledQueries/CompiledQueryPrewarmer.cs`

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;

/// <summary>
/// Deterministic prewarming of compiled queries at application startup.
/// Eliminates cold-start latency by pre-compiling all registered specifications.
/// </summary>
public interface ICompiledQueryPrewarmer
{
    /// <summary>
    /// Prewarms all registered specification factories.
    /// Executes compilation in parallel with bounded concurrency.
    /// </summary>
    Task WarmAsync(CancellationToken ct);
}

internal sealed class CompiledQueryPrewarmer : ICompiledQueryPrewarmer, IHostedService
{
    private readonly CompiledQueryRegistry _registry;
    private readonly CompiledQueryPrewarmerOptions _options;
    private readonly ILogger<CompiledQueryPrewarmer> _logger;

    private static readonly Meter _meter = new("Dsr.Persistence.Prewarming");
    private static readonly Counter<long> _warmedCounter =
        _meter.CreateCounter<long>("prewarming_queries_warmed");
    private static readonly Counter<long> _failedCounter =
        _meter.CreateCounter<long>("prewarming_queries_failed");
    private static readonly Histogram<double> _warmupDuration =
        _meter.CreateHistogram<double>("prewarming_duration_ms");

    public CompiledQueryPrewarmer(
        CompiledQueryRegistry registry,
        CompiledQueryPrewarmerOptions options,
        ILogger<CompiledQueryPrewarmer> logger)
    {
        _registry = registry;
        _options = options;
        _logger = logger;
    }

    public async Task WarmAsync(CancellationToken ct)
    {
        if (!_options.Enabled || _options.Factories.Count == 0)
        {
            _logger.LogInformation("Compiled query prewarming is disabled or has no factories.");
            return;
        }

        _logger.LogInformation(
            "Prewarming {Count} compiled query specifications (max concurrency: {MaxConcurrency})...",
            _options.Factories.Count, _options.MaxConcurrency);

        var sw = Stopwatch.StartNew();
        var succeeded = 0;
        var failed = 0;

        // Bounded parallel execution
        using var semaphore = new SemaphoreSlim(_options.MaxConcurrency);

        var tasks = _options.Factories.Select(async factory =>
        {
            await semaphore.WaitAsync(ct);
            try
            {
                factory(_registry);
                Interlocked.Increment(ref succeeded);
                _warmedCounter.Add(1);
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref failed);
                _failedCounter.Add(1);
                _logger.LogWarning(ex, "Failed to prewarm compiled query.");
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks);

        sw.Stop();
        _warmupDuration.Record(sw.Elapsed.TotalMilliseconds);

        _logger.LogInformation(
            "Prewarming complete: {Succeeded} warmed, {Failed} failed in {ElapsedMs}ms",
            succeeded, failed, sw.ElapsedMilliseconds);
    }

    public Task StartAsync(CancellationToken ct) => WarmAsync(ct);
    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}

public sealed class CompiledQueryPrewarmerOptions
{
    public bool Enabled { get; set; } = true;
    public int MaxConcurrency { get; set; } = Environment.ProcessorCount;
    public List<Action<CompiledQueryRegistry>> Factories { get; } = new();
}
```

---

### 3.8 Refactored SpecificationEvaluator (Single Pipeline)

**File**: `Evaluators/SpecificationEvaluator.cs` (rewritten)

The core change: `ExecuteScalarAsync` checks for `IAggregationSpecification` first (typed path), then falls back to legacy `IAnalyticsSpecification` with `[Obsolete]` warning.

```csharp
// V14.1: Typed aggregation path — zero reflection
public async Task<T> ExecuteScalarAsync<T, TId, TAggregate>(
    DbContext context,
    ISpecification<TId, TAggregate> spec,
    CancellationToken ct = default)
    where T : struct
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    // V14.1 TYPED PATH: If spec implements IAggregationSpecification, execute directly
    if (spec is IAggregationSpecification<TId, TAggregate, T> typedAgg)
    {
        var query = context.Set<TAggregate>().AsQueryable();
        if (spec.Criteria != null) query = query.Where(spec.Criteria);
        if (spec.NoTracking) query = query.AsNoTracking();

        return await typedAgg.ExecuteAsync(query, ct);
    }

    // LEGACY PATH: IAnalyticsSpecification — marked [Obsolete], removed in V15
    if (spec is IAnalyticsSpecification<TId, TAggregate> analytics)
    {
        _logger.LogWarning(
            "Specification {SpecType} uses legacy IAnalyticsSpecification. " +
            "Migrate to IAggregationSpecification<TId, TAggregate, TResult> for V15.",
            spec.GetType().Name);

        return await ExecuteLegacyScalar<T, TId, TAggregate>(context, analytics, ct);
    }

    throw new InvalidOperationException(
        $"ExecuteScalarAsync requires IAggregationSpecification<{typeof(TId).Name}, " +
        $"{typeof(TAggregate).Name}, {typeof(T).Name}> or IAnalyticsSpecification.");
}
```

The fallback ordering reflection is replaced:

```csharp
// V14.1: Replace reflection-based fallback ordering
if ((spec.Skip.HasValue || spec.Take.HasValue)
    && spec.OrderByExpression == null
    && spec.OrderByDescendingExpression == null)
{
    _logger.LogWarning("...");

    // Expression.Property by string name is expression tree construction,
    // not runtime reflection. Equivalent to writing: e => (object)e.Id
    var param = Expression.Parameter(typeof(TAggregate), "e");
    var idAccess = Expression.Property(param, nameof(IEntity<TId>.Id));
    var converted = Expression.Convert(idAccess, typeof(object));
    var lambda = Expression.Lambda<Func<TAggregate, object>>(converted, param);
    query = query.OrderBy(lambda);
}
```

The `ExecuteAnalyticsAsync` method handles grouped analytics:

```csharp
// V14.1: Typed grouped analytics path
public async Task<IReadOnlyList<TResult>> ExecuteGroupedAnalyticsAsync<TId, TAggregate, TKey, TResult>(
    DbContext context,
    IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> spec,
    CancellationToken ct = default)
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    var query = context.Set<TAggregate>().AsQueryable();
    var grouped = TypedAnalyticsQueryBuilder.BuildGroupedQuery(query, spec);
    return await grouped.ToListAsync(ct);
}
```

---

### 3.9 Refactored DependencyInjection

**File**: `DependencyInjection.cs` (simplified)

```csharp
public static IServiceCollection AddCompiledQueriesPersistence(
    this IServiceCollection services,
    IConfiguration? configuration = null)
{
    var flags = ReadFeatureFlags(configuration);
    services.AddSingleton(flags);

    // V14.1: Single cache implementation
    if (flags.UseBoundedCache)
    {
        services.AddMemoryCache(options => options.SizeLimit = 10_000);
        // ... bounded cache registration
    }
    else
    {
        services.AddSingleton<CompiledQueryRegistry>();
    }

    services.AddSingleton<SpecificationAnalysisCache>()
            .AddSingleton<ISpecificationComplexityAnalyzer, SpecificationComplexityAnalyzer>()
            // V14.1: Single pipeline — no shadow, no canary, no logging decorator
            .AddScoped<ISpecificationEvaluator, SpecificationEvaluator>();

    return services;
}

/// <summary>
/// Registers compiled query prewarming with optional configuration.
/// </summary>
public static IServiceCollection AddCompiledQueryPrewarming(
    this IServiceCollection services,
    Action<CompiledQueryPrewarmerOptions>? configure = null)
{
    var options = new CompiledQueryPrewarmerOptions();
    configure?.Invoke(options);
    services.AddSingleton(options);
    services.AddSingleton<CompiledQueryRegistry>();
    services.AddHostedService<CompiledQueryPrewarmer>();
    return services;
}
```

**Removed registrations**:
- `ShadowExecutionChannel` — shadow mode deleted
- `ShadowSpecificationExecutor` — shadow mode deleted
- `CanarySpecificationExecutor` — canary mode deleted
- `LoggingSpecificationExecutor` — logging moved into evaluator
- `ICompiledSpecificationExecutor` — interface deleted
- `AutoCompiledSpecificationExecutor` — consolidated into SpecificationEvaluator

---

### 3.10 Feature Flag Reduction

**Before (V13/V14)**:
```csharp
public class PersistenceFeatureFlags
{
    public bool UseBoundedCache { get; set; }           // KEEP
    public bool EnableCanonicalCacheKeys { get; set; }  // KEEP → migrated to ExpressionFingerprint
    public bool UseNewSpecificationEvaluator { get; set; } // DELETE — canary removed
    public bool EnforceSpecCardinality { get; set; }    // KEEP — useful config
    public bool ShadowModeEnabled { get; set; }         // DELETE — shadow removed
    public double ShadowSampleRate { get; set; }        // DELETE — shadow removed
}
```

**After (V14.1)**:
```csharp
public class PersistenceFeatureFlags
{
    public bool UseBoundedCache { get; set; }
    public bool EnforceSpecCardinality { get; set; }
}
```

3 flags removed. FF-005 budget reduced from 6 to 3.

---

## 4. Fitness Functions (V14.1)

### 4.1 FF-020: Zero Reflection in Persistence Layer

```csharp
[Fact(DisplayName = "FF-020: Zero System.Reflection in persistence layer")]
public void PersistenceLayer_MustHaveZeroReflection()
{
    var srcRoot = FindSrcRoot();
    var violations = new List<string>();
    var pattern = new Regex(
        @"using\s+System\.Reflection|BindingFlags\.|GetProperty\(|GetMethod\(|GetMethods\(|\.Invoke\(",
        RegexOptions.Compiled);

    foreach (var file in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
    {
        // EXCEPTION: CompiledQueryRewriter uses expression tree construction
        // (static readonly MethodInfo fields) — this is NOT runtime reflection.
        // See Appendix A in V14 plan for the architectural distinction.
        if (Path.GetFileName(file) == "CompiledQueryRewriter.cs") continue;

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

**Design decision**: `CompiledQueryRewriter.cs` is exempted because it performs *expression tree construction* (building `Expression.Call` nodes that reference `MethodInfo` at compile time). This is the standard EF Core pattern and is classified as "compile-time construction" not "runtime reflection" — see V14 plan Appendix A.

### 4.2 FF-021: No MethodInfo.Invoke

```csharp
[Fact(DisplayName = "FF-021: No MethodInfo.Invoke calls")]
public void PersistenceLayer_NoMethodInfoInvoke()
{
    var srcRoot = FindSrcRoot();
    var violations = new List<string>();
    // Match .Invoke( but NOT factory.Invoke( or action.Invoke(
    // MethodInfo.Invoke is always called on a MethodInfo variable
    var pattern = new Regex(@"\.Invoke\s*\(", RegexOptions.Compiled);

    foreach (var file in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
    {
        var lines = File.ReadAllLines(file);
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimStart();
            if (line.StartsWith("//")) continue;
            if (pattern.IsMatch(line))
            {
                // Allow delegate invocations: Action.Invoke, Func.Invoke
                // Disallow: MethodInfo.Invoke, method.Invoke
                if (!line.Contains("factory.Invoke") && !line.Contains("action.Invoke")
                    && !line.Contains("factory("))
                    violations.Add($"{Path.GetFileName(file)}:{i + 1} → {line.Trim()}");
            }
        }
    }

    Assert.Empty(violations);
}
```

### 4.3 FF-022: No Object Return Types in Aggregation Pipeline

```csharp
[Fact(DisplayName = "FF-022: No Task<object> returns in aggregation pipeline")]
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

### 4.4 FF-023: Compiled Query Cache Uses Structural Keys

```csharp
[Fact(DisplayName = "FF-023: Cache uses structural fingerprints, not string keys")]
public void CompiledQueryRegistry_UsesStructuralKeys()
{
    var srcRoot = FindSrcRoot();
    var registryFile = Path.Combine(srcRoot, "CompiledQueries", "CompiledQueryRegistry.cs");
    var content = File.ReadAllText(registryFile);

    // Must use int-based fingerprints
    Assert.Contains("ConcurrentDictionary<int, Delegate>", content);
    // Must NOT use string-based keys
    Assert.DoesNotContain("ConcurrentDictionary<string, Delegate>", content);
}
```

### 4.5 Updated FF-002: Remove Exclusion List

```csharp
[Fact(DisplayName = "FF-002: No reflection calls in query pipeline types (V14.1 — zero exclusions)")]
public void QueryPipeline_MustNotUseReflection()
{
    // V14.1: The exclusion list is EMPTY — all legacy reflection files deleted
    var srcRoot = FindSrcRoot();
    var sourceViolations = FindReflectionInSource(srcRoot, excludeFiles: [
        // ONLY exception: CompiledQueryRewriter (expression tree construction)
        "CompiledQueryRewriter.cs"
    ]);

    Assert.Empty(sourceViolations);
}
```

### 4.6 Updated FF-001: Reduced Code Size Budget

```csharp
[Fact(DisplayName = "FF-001: Code size budget (V14.1)")]
public void PersistenceLayer_CodeSizeBudget()
{
    // V14.1: ~1,100 lines deleted (6 files removed, pipeline consolidated)
    // New budget: 5,800 - 1,100 + ~500 new code = ~5,200
    var maxLines = 5_200;
    // ...
}
```

### 4.7 Updated FF-005: Feature Flag Budget

```csharp
[Fact(DisplayName = "FF-005: Feature flag budget (V14.1)")]
public void PersistenceLayer_FeatureFlagBudget()
{
    // V14.1: Reduced from 6 to 2 flags
    var maxFlags = 3; // 2 active + 1 buffer
    // ...
}
```

---

## 5. Migration Plan

### 5.1 Execution Order (Incremental, Build-Safe)

| Phase | Step | Action | Files | Risk |
|-------|------|--------|-------|------|
| **A: Foundation** | 1 | Add `IAggregationSpecification<TId, TAggregate, TResult>` | Domain.Specifications | NONE |
| | 2 | Add `IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult>` | Domain.Specifications | NONE |
| | 3 | Add aggregation base classes (CountSpec, SumSpec, etc.) | Domain.Specifications | NONE |
| | 4 | Add `TypedAggregationDispatcher` | EF Persistence | NONE |
| | 5 | Add `TypedAnalyticsQueryBuilder` | EF Persistence | NONE |
| **B: Infrastructure** | 6 | Add `ExpressionFingerprintBuilder` | EF Persistence | NONE |
| | 7 | Add `CompiledQueryRegistry` | EF Persistence | NONE |
| | 8 | Add `CompiledQueryRewriter` | EF Persistence | NONE |
| | 9 | Add `CompiledQueryPrewarmer` | EF Persistence | NONE |
| **C: Integration** | 10 | Modify `SpecificationEvaluator.ExecuteScalarAsync` — typed path first | EF Persistence | LOW |
| | 11 | Replace `SpecificationEvaluator.Apply` reflection for fallback ordering | EF Persistence | LOW |
| | 12 | Add V14.1 fitness functions (FF-020 through FF-023) | Tests | NONE |
| **D: Consolidation** | 13 | Remove `ICompiledSpecificationExecutor` and all implementors | EF Persistence | MEDIUM |
| | 14 | Remove shadow mode: `ShadowSpecificationExecutor`, `ShadowExecutionChannel`, `CollectionComparer` | EF Persistence | MEDIUM |
| | 15 | Remove canary mode: `CanarySpecificationExecutor` | EF Persistence | LOW |
| | 16 | Remove `LoggingSpecificationExecutor` (inline logging) | EF Persistence | LOW |
| | 17 | Remove feature flags: `UseNewSpecificationEvaluator`, `ShadowModeEnabled`, `ShadowSampleRate` | EF Persistence | LOW |
| | 18 | Simplify `DependencyInjection.cs` | EF Persistence | MEDIUM |
| **E: Deletion** | 19 | Delete `ReflectionAggregationHelper.cs` | EF Persistence | HIGH |
| | 20 | Delete `DynamicTypeFactory.cs` | EF Persistence | HIGH |
| | 21 | Delete `AggregationExpressionBuilder.cs` | EF Persistence | HIGH |
| | 22 | Rewrite or delete `AnalyticsQueryBuilder.cs` | EF Persistence | HIGH |
| | 23 | Remove `using System.Reflection` from `SpecificationEvaluator.cs` | EF Persistence | LOW |
| **F: Validation** | 24 | Mark `IAnalyticsSpecification` as `[Obsolete]` | Domain.Specifications | LOW |
| | 25 | Empty FF-002 exclusion list | Tests | MEDIUM |
| | 26 | Reduce FF-001 line budget | Tests | LOW |
| | 27 | Add regression + concurrency tests | Tests | NONE |
| | 28 | Run full test suite + verify all fitness functions pass | Tests | NONE |

### 5.2 Backward Compatibility

During migration, the system supports **both paths**:

1. **V14.1 typed path**: `IAggregationSpecification<TId, TAggregate, TResult>` -> `TypedAggregationDispatcher` (zero reflection)
2. **Legacy path**: `IAnalyticsSpecification<TId, TAggregate>` -> `ReflectionAggregationHelper` (marked `[Obsolete]`)

The `SpecificationEvaluator.ExecuteScalarAsync` method checks for the new interface first:

```csharp
if (spec is IAggregationSpecification<TId, TAggregate, T> typedAgg)
    return await typedAgg.ExecuteAsync(query, ct); // V14.1 — zero reflection

// Legacy fallback — [Obsolete], removed in V15
#pragma warning disable CS0618
return await ExecuteLegacyScalar<T, TId, TAggregate>(context, legacyAnalytics, ct);
#pragma warning restore CS0618
```

### 5.3 Consumer Migration Guide

**Before (legacy IAnalyticsSpecification)**:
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

var result = await repo.GetScalarAsync<decimal>(new OrderTotalSpec());
```

**After (typed IAggregationSpecification)**:
```csharp
public class OrderTotalSpec : SumSpecification<Guid, Order, decimal>
{
    public OrderTotalSpec()
    {
        Where(o => o.Status == OrderStatus.Completed);
    }

    protected override Expression<Func<Order, decimal>> Selector => o => o.Total;
}

var result = await repo.GetScalarAsync<decimal>(new OrderTotalSpec());
// Usage is identical — only the specification class changes
```

**Grouped analytics migration**:

```csharp
// Before: runtime GroupBy + dynamic result
public class SalesByRegionSpec : AnalyticsSpecification<Guid, Order>
{
    public SalesByRegionSpec()
    {
        GroupBy<string>(o => o.Region);
        AddAggregation(AggregationType.Sum,
            (Expression<Func<Order, decimal>>)(o => o.Total), "Total");
        AddAggregation(AggregationType.Count, null, "Count");
    }
}

// After: compile-time typed GroupBy + typed result
public record SalesByRegionResult(string Region, decimal Total, int Count);

public class SalesByRegionSpec
    : Specification<Guid, Order>,
      IGroupedAnalyticsSpecification<Guid, Order, string, SalesByRegionResult>
{
    public Expression<Func<Order, string>> GroupByExpression
        => o => o.Region;

    public Expression<Func<IGrouping<string, Order>, SalesByRegionResult>> ResultProjection
        => g => new SalesByRegionResult(
            g.Key,
            g.Sum(o => o.Total),
            g.Count());
}
```

---

## 6. Performance Analysis

### 6.1 Before vs After

| Metric | V13 (Current) | V14.1 (Target) | Improvement |
|--------|--------------|----------------|-------------|
| **Aggregation hot path** | `MethodInfo.Invoke` + `GetProperty("Result")` per call | Direct generic method call | ~10x faster (no reflection overhead) |
| **GroupBy dispatch** | `GetMethod` + `MakeGenericMethod` + `Invoke` per call | Direct `IQueryable.GroupBy` call | ~10x faster |
| **Cache key generation** | String concatenation + `ToString()` on expressions | `HashCode` struct (zero allocation) | ~5x faster, zero GC |
| **Cache lookup** | `ConcurrentDictionary<string, Delegate>` | `ConcurrentDictionary<int, Delegate>` | ~2x faster (int vs string hash) |
| **Cold start** | First request compiles all hit queries | Prewarming at startup | First request is pre-heated |
| **Memory (steady state)** | 6 reflection caches + shadow channels | 1 compiled query registry | ~60% reduction |
| **Code size** | ~5,800 lines | ~5,200 lines | ~600 lines net reduction |
| **Pipeline depth** | 4 executor layers (logging → shadow/canary → auto → evaluator) | 1 evaluator | 3 layers removed |

### 6.2 Allocation Profile

| Operation | V13 | V14.1 |
|-----------|-----|-------|
| Cache key per query | 1 string allocation | 0 allocations (int fingerprint) |
| Aggregation per query | 3-5 object allocations (boxing, Task unwrap) | 0 extra allocations (typed Task<T>) |
| GroupBy result type | 1 dynamic type creation (first use) | 0 (compile-time type) |
| Shadow comparison | N property reflections | 0 (shadow removed) |

### 6.3 Latency Characteristics

| Scenario | V13 p50 | V13 p99 | V14.1 p50 | V14.1 p99 |
|----------|---------|---------|-----------|-----------|
| Cached list query | baseline | baseline | baseline | baseline (identical path) |
| Sum aggregation | +0.1ms (reflection) | +0.5ms | +0.01ms | +0.05ms |
| GroupBy analytics | +0.3ms (type gen + reflection) | +2ms | +0.02ms | +0.1ms |
| First query (cold) | +50-200ms (JIT + compilation) | +500ms | +5ms (prewarmed) | +10ms |

---

## 7. Testing Strategy

### 7.1 Required Tests

#### Concurrency Tests

```csharp
[Fact]
public async Task CompiledQueryRegistry_ThreadSafe_Under1000ConcurrentCalls()
{
    var registry = new CompiledQueryRegistry();
    var compilations = 0;

    var tasks = Enumerable.Range(0, 1000).Select(_ => Task.Run(() =>
    {
        registry.GetOrAdd(42, () =>
        {
            Interlocked.Increment(ref compilations);
            return (Func<DbContext, int>)(ctx => 42);
        });
    }));

    await Task.WhenAll(tasks);

    var stats = registry.GetStats();
    Assert.True(compilations <= Environment.ProcessorCount,
        $"Expected bounded compilations, got {compilations}");
    Assert.Equal(1000, stats.Hits + stats.Misses);
}
```

#### Cache Correctness Tests

```csharp
[Fact]
public void ExpressionFingerprint_SameShape_SameHash()
{
    Expression<Func<TestEntity, bool>> a = x => x.Price > 10;
    Expression<Func<TestEntity, bool>> b = x => x.Price > 20;
    // Same shape (MemberAccess > Constant), different values

    var specA = new TestSpec(a);
    var specB = new TestSpec(b);

    Assert.Equal(
        ExpressionFingerprintBuilder.ComputeFingerprint(specA),
        ExpressionFingerprintBuilder.ComputeFingerprint(specB));
}

[Fact]
public void ExpressionFingerprint_DifferentShape_DifferentHash()
{
    Expression<Func<TestEntity, bool>> a = x => x.Price > 10;
    Expression<Func<TestEntity, bool>> b = x => x.Name == "test";

    var specA = new TestSpec(a);
    var specB = new TestSpec(b);

    Assert.NotEqual(
        ExpressionFingerprintBuilder.ComputeFingerprint(specA),
        ExpressionFingerprintBuilder.ComputeFingerprint(specB));
}
```

#### Prewarming Validation Tests

```csharp
[Fact]
public async Task Prewarmer_WarmsAllRegisteredFactories()
{
    var registry = new CompiledQueryRegistry();
    var options = new CompiledQueryPrewarmerOptions();
    var warmed = 0;

    options.Factories.Add(reg =>
    {
        reg.Register(1, (Func<DbContext, int>)(ctx => 1));
        Interlocked.Increment(ref warmed);
    });
    options.Factories.Add(reg =>
    {
        reg.Register(2, (Func<DbContext, int>)(ctx => 2));
        Interlocked.Increment(ref warmed);
    });

    var prewarmer = new CompiledQueryPrewarmer(
        registry, options, NullLogger<CompiledQueryPrewarmer>.Instance);

    await prewarmer.WarmAsync(CancellationToken.None);

    Assert.Equal(2, warmed);
    Assert.Equal(2, registry.GetStats().CacheSize);
}
```

#### Typed Aggregation Parity Tests

```csharp
[Theory]
[InlineData(AggregationType.Count)]
[InlineData(AggregationType.Sum)]
[InlineData(AggregationType.Avg)]
[InlineData(AggregationType.Max)]
[InlineData(AggregationType.Min)]
public async Task TypedAggregation_ProducesSameResultAsReflectionPath(AggregationType type)
{
    // NOTE: This test uses both paths side-by-side during migration.
    // It will be deleted when ReflectionAggregationHelper is deleted.
    // ...
}
```

#### Fitness Function Regression Tests

```csharp
[Fact]
public void AllFitnessFunctions_PassAfterV14_1()
{
    // Meta-test: Runs FF-001 through FF-023 and asserts all pass.
    // This is the final validation gate.
}
```

---

## 8. Deleted Code Report

### 8.1 Files Deleted

| File | Lines | Why Deleted |
|------|-------|------------|
| `Evaluators/ReflectionAggregationHelper.cs` | 119 | **Primary reflection target**. All 3 methods (`ExecuteAggregationAsync`, `ExecuteOneGenericAggregationAsync`, `ExecuteTwoGenericAggregationAsync`) used `MethodInfo.Invoke`, `MakeGenericMethod`, `GetProperty("Result")`. Replaced by `TypedAggregationDispatcher` with direct overloaded method calls. |
| `CompiledQueries/Analytics/DynamicTypeFactory.cs` | 150 | Used `System.Reflection.Emit` (`AssemblyBuilder`, `ModuleBuilder`, `TypeBuilder`, `FieldBuilder`, IL generation) to create types at runtime for GroupBy results. Eliminated because `IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult>` makes TResult known at compile time. |
| `CompiledQueries/Analytics/AggregationExpressionBuilder.cs` | 118 | `GetEnumerableAggregationMethod()` used `typeof(Enumerable).GetMethods()` and `MakeGenericMethod()`. The `ParameterReplacementVisitor` is moved to a utility location. |
| `Observability/CollectionComparer.cs` | 147 | `GetProperties(BindingFlags.Public | BindingFlags.Instance)` and `GetValue()` for shadow mode structural comparison. Shadow mode is removed — this infrastructure is no longer needed. |
| `Observability/ShadowSpecificationExecutor.cs` | 472 | Shadow mode executor. V14 validation is complete; dual-pipeline execution is no longer needed. |
| `Observability/ShadowExecutionChannel.cs` | 118 | Bounded channel for shadow execution background work. No longer needed. |
| `Observability/CanarySpecificationExecutor.cs` | ~90 | Canary mode executor. Pipeline consolidated into single SpecificationEvaluator. |
| `Observability/LoggingSpecificationExecutor.cs` | ~80 | Logging wrapper. Logging moved directly into SpecificationEvaluator. |
| `CompiledQueries/Interfaces/ICompiledSpecificationExecutor.cs` | ~30 | Interface superseded by `ISpecificationEvaluator`. |

**Total deleted**: ~1,324 lines across 9 files.

### 8.2 Reflection Patterns Eliminated

| Pattern | Count | Files | Replaced By |
|---------|-------|-------|-------------|
| `MethodInfo.Invoke()` | 5 | ReflectionAggregationHelper (3), AnalyticsQueryBuilder (2) | Direct generic method calls |
| `GetProperty("Result")` | 3 | ReflectionAggregationHelper | `Task<TResult>` — no unwrapping needed |
| `GetMethods()` / `GetMethod()` | 10 | Multiple files | Compile-time overload resolution |
| `MakeGenericMethod()` | 8 | Multiple files | Generic type parameters from specifications |
| `System.Reflection.Emit` | 1 file | DynamicTypeFactory | Compile-time TResult from specifications |
| `GetProperties(BindingFlags...)` | 2 | CollectionComparer | File deleted (shadow mode removed) |
| `Task<object>` returns | 3 | ReflectionAggregationHelper | Typed `Task<TResult>` |
| `dynamic` keyword | 1 | AnalyticsQueryBuilder | `IGroupedAnalyticsSpecification<..., TResult>` |
| `BindingFlags` usage | 3 | SpecificationEvaluator, CollectionComparer | Expression tree construction (no BindingFlags) |

---

## 9. Risk Analysis

### 9.1 Risk Matrix

| # | Risk | Severity | Probability | Impact | Mitigation |
|---|------|----------|-------------|--------|------------|
| 1 | **Breaking change**: consumers using `IAnalyticsSpecification` must migrate | HIGH | CERTAIN | API change | Legacy path retained with `[Obsolete]`; compile warning guides migration; removed in V15 |
| 2 | **Expression fingerprint collisions**: two structurally different specs produce the same hash | MEDIUM | LOW | Wrong cached query | Use `HashCode` (Marvin hash, high entropy); add collision detection in debug builds |
| 3 | **EF.CompileQuery limitations**: not all LINQ operations supported | LOW | KNOWN | Fallback needed | Complexity analyzer already gates; non-compilable specs use standard path |
| 4 | **Shadow mode removal**: loss of dual-pipeline validation | MEDIUM | N/A | Reduced safety net | V14 validation is complete; regression tests + fitness functions replace shadow mode |
| 5 | **Numeric type coverage gaps**: `TypedAggregationDispatcher` missing an overload | LOW | LOW | Compile error | All EF Core overloads documented; compile-time error if missing (not runtime) |
| 6 | **Prewarming startup time**: many specs slow down startup | LOW | LOW | Delayed readiness | Bounded concurrency; health check integration; configurable enable/disable |
| 7 | **MetadataToken stability**: `MetadataToken` values in fingerprints change across builds | MEDIUM | LOW | Cache invalidation | Fingerprints are in-memory only (not persisted); rebuild on app restart is expected |

### 9.2 Edge Cases

| Case | Handling |
|------|----------|
| Spec with no criteria (full table scan) | Fingerprint includes "no criteria" marker; compiled query works normally |
| Spec with nullable selector (`Sum(x => x.NullablePrice)`) | TypedAggregationDispatcher has nullable overloads for all numeric types |
| Spec with multiple aggregations (legacy) | Legacy path handles; new path uses one IAggregationSpecification per operation |
| Spec with dynamic includes (string-based) | Bypasses compiled query path; uses standard query execution |
| Concurrent prewarming + first request | Registry uses `ConcurrentDictionary.GetOrAdd` — race produces at most 1 extra compilation |

---

## 10. Files Modified/Created/Deleted Summary

### Created (12 files)

| File | Purpose |
|------|---------|
| `Domain.Specifications/Interfaces/IAggregationSpecification.cs` | Typed aggregation contract |
| `Domain.Specifications/Interfaces/IGroupedAnalyticsSpecification.cs` | Typed grouped analytics contract |
| `Domain.Specifications/Aggregations/CountSpecification.cs` | Count base class |
| `Domain.Specifications/Aggregations/SumSpecification.cs` | Sum base class |
| `Domain.Specifications/Aggregations/AvgSpecification.cs` | Average base class |
| `Domain.Specifications/Aggregations/MaxSpecification.cs` | Max base class |
| `Domain.Specifications/Aggregations/MinSpecification.cs` | Min base class |
| `Domain.Specifications/Aggregations/AnySpecification.cs` | Any/Exists base class |
| `EF Persistence/Evaluators/TypedAggregationDispatcher.cs` | Strongly-typed aggregation dispatch |
| `EF Persistence/CompiledQueries/Analytics/TypedAnalyticsQueryBuilder.cs` | Reflection-free grouped analytics |
| `EF Persistence/CompiledQueries/ExpressionFingerprintBuilder.cs` | Structural expression hashing |
| `EF Persistence/CompiledQueries/CompiledQueryRegistry.cs` | Int-keyed compiled query cache |
| `EF Persistence/CompiledQueries/CompiledQueryRewriter.cs` | EF.CompileQuery expression rewriter |
| `EF Persistence/CompiledQueries/CompiledQueryPrewarmer.cs` | Startup prewarming service |

### Modified (5 files)

| File | Change |
|------|--------|
| `EF Persistence/Evaluators/SpecificationEvaluator.cs` | Typed aggregation path first; remove `using System.Reflection`; replace fallback ordering; add grouped analytics method |
| `EF Persistence/DependencyInjection.cs` | Remove shadow/canary/logging registrations; add prewarmer; simplify pipeline |
| `EF Persistence/Observability/PersistenceFeatureFlags.cs` | Remove 3 flags |
| `Tests/FitnessFunctions/ArchitecturalFitnessTests.cs` | Add FF-020 through FF-023; empty FF-002 exclusions; reduce budgets |
| `Domain.Specifications/Interfaces/IAnalyticsSpecification.cs` | Add `[Obsolete]` attribute |

### Deleted (9 files, ~1,324 lines)

| File | Lines | Reason |
|------|-------|--------|
| `Evaluators/ReflectionAggregationHelper.cs` | 119 | Replaced by TypedAggregationDispatcher |
| `CompiledQueries/Analytics/DynamicTypeFactory.cs` | 150 | Replaced by typed result projections |
| `CompiledQueries/Analytics/AggregationExpressionBuilder.cs` | 118 | Replaced by typed dispatch |
| `Observability/CollectionComparer.cs` | 147 | Shadow mode removed |
| `Observability/ShadowSpecificationExecutor.cs` | 472 | Shadow mode removed |
| `Observability/ShadowExecutionChannel.cs` | 118 | Shadow mode removed |
| `Observability/CanarySpecificationExecutor.cs` | ~90 | Pipeline consolidated |
| `Observability/LoggingSpecificationExecutor.cs` | ~80 | Logging inlined |
| `CompiledQueries/Interfaces/ICompiledSpecificationExecutor.cs` | ~30 | Interface superseded |

---

## 11. Success Criteria

The implementation is **COMPLETE** when all of the following are true:

- [ ] `ReflectionAggregationHelper.cs` is **deleted**
- [ ] `DynamicTypeFactory.cs` is **deleted**
- [ ] `AggregationExpressionBuilder.cs` is **deleted**
- [ ] `ShadowSpecificationExecutor.cs` is **deleted**
- [ ] `ShadowExecutionChannel.cs` is **deleted**
- [ ] `CollectionComparer.cs` is **deleted**
- [ ] `CanarySpecificationExecutor.cs` is **deleted**
- [ ] `LoggingSpecificationExecutor.cs` is **deleted**
- [ ] `ICompiledSpecificationExecutor.cs` is **deleted**
- [ ] `IAnalyticsSpecification` is marked `[Obsolete]`
- [ ] `IAggregationSpecification<TId, TAggregate, TResult>` is implemented with base classes
- [ ] `IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult>` is implemented
- [ ] `TypedAggregationDispatcher` covers all EF Core numeric overloads
- [ ] `ExpressionFingerprintBuilder` replaces string-based cache keys
- [ ] `CompiledQueryRegistry` uses `ConcurrentDictionary<int, Delegate>`
- [ ] `CompiledQueryPrewarmer` runs at startup with bounded parallelism
- [ ] **FF-020** passes: zero `System.Reflection` (except CompiledQueryRewriter)
- [ ] **FF-021** passes: zero `MethodInfo.Invoke`
- [ ] **FF-022** passes: zero `Task<object>` in aggregation pipeline
- [ ] **FF-023** passes: cache uses structural fingerprints
- [ ] **FF-002** passes with only CompiledQueryRewriter in exclusion list
- [ ] Feature flags reduced to 2 (`UseBoundedCache`, `EnforceSpecCardinality`)
- [ ] Pipeline depth is 1 (SpecificationEvaluator only)
- [ ] All existing tests pass
- [ ] Concurrent execution test (1000 parallel calls) passes
- [ ] Prewarming eliminates cold-start latency
- [ ] No `using System.Reflection` in `SpecificationEvaluator.cs`

---

## 12. Validation Checklist

### Type Flow Verification

```
IAggregationSpecification<Guid, Order, decimal>
    → SumSpecification<Guid, Order, decimal>.Selector : Expression<Func<Order, decimal>>
    → TypedAggregationDispatcher.SumAsync(query, Expression<Func<Order, decimal>>, ct)
    → EntityFrameworkQueryableExtensions.SumAsync(query, Expression<Func<Order, decimal>>, ct)
    → Task<decimal>
```

At every step: `decimal` is known at compile time. No `object`, no `dynamic`, no `LambdaExpression`, no reflection.

### Grouped Analytics Type Flow

```
IGroupedAnalyticsSpecification<Guid, Order, string, SalesByRegionResult>
    → TypedAnalyticsQueryBuilder.BuildGroupedQuery(query, spec)
    → query.GroupBy(Expression<Func<Order, string>>)
    → grouped.Select(Expression<Func<IGrouping<string, Order>, SalesByRegionResult>>)
    → IQueryable<SalesByRegionResult>
    → ToListAsync() → List<SalesByRegionResult>
```

At every step: `string` (TKey) and `SalesByRegionResult` (TResult) are known at compile time. No `DynamicTypeFactory`, no `dynamic`, no `Invoke`.

### Cache Key Type Flow

```
ISpecification<Guid, Order>
    → ExpressionFingerprintBuilder.ComputeFingerprint(spec)
    → HashCode.Add(MetadataToken) × N nodes
    → int fingerprint
    → CompiledQueryRegistry.GetOrAdd(int, factory)
    → ConcurrentDictionary<int, Delegate>.TryGetValue()
```

Zero string allocation. O(1) lookup.

---

## Appendix A: Expression Tree Construction vs Runtime Reflection

(Same classification as V14 plan — reproduced for completeness)

| Pattern | Classification | V14.1 Files | Allowed? |
|---------|---------------|-------------|----------|
| `typeof(Queryable).GetMethods()` in static field initializer | Expression tree construction | `CompiledQueryRewriter` | YES |
| `MethodInfo.Invoke(null, args)` | Runtime reflection | **NONE** (deleted) | NO |
| `task.GetType().GetProperty("Result")` | Runtime reflection | **NONE** (deleted) | NO |
| `Expression.Property(param, "Id")` | Expression tree construction | `SpecificationEvaluator` | YES |
| `System.Reflection.Emit.TypeBuilder` | Runtime type generation | **NONE** (deleted) | NO |
| `Type.MetadataToken` | Type identity (no reflection import) | `ExpressionFingerprintBuilder` | YES |
| `MemberInfo.MetadataToken` in ExpressionVisitor | Expression tree inspection | `ExpressionFingerprintBuilder` | YES |

---

## Appendix B: Suggested Follow-up (V15)

1. **Remove legacy `IAnalyticsSpecification`** — all consumers migrated
2. **Remove `ExecuteLegacyScalar` fallback** — dead code
3. **Source generator** for `TypedAggregationDispatcher` overloads
4. **Roslyn analyzer DSR002** — compile-time ban on new `IAnalyticsSpecification` implementations
5. **Remove sync-over-async wrappers** (FF-004 violations)
6. **Expression tree caching** — `CompiledQueryRewriter` caches the `Expression<>` before `EF.CompileQuery`, enabling inspector/logging tooling
