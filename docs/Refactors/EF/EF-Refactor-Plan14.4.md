# EF Persistence Query Engine — Production Certification Plan V14.4

**Date:** 2026-04-11
**Status:** PROPOSED — Supersedes V14.3
**Scope:** Final architecture for the DSR.Architecture query execution engine
**Audit Type:** PRODUCTION CERTIFICATION — Architecture Design Review

---

## 1. Executive Summary

V14.3 established the right architectural direction: QueryPlan as first-class abstraction, centralized compilation in CompiledQueryEngine, and specs as pure descriptions. However, V14.3 left **six critical gaps** that V14.4 resolves:

| Gap | V14.3 State | V14.4 Resolution |
|-----|-------------|------------------|
| **Aggregation execution** | `spec.ExecuteAsync(query, ct)` — spec owns execution | Engine owns all aggregation compilation and execution |
| **Plan cache key** | Per spec type only | Per **shape** (spec type + query shape + execution kind) |
| **Compilation strategy** | Binary (compiled vs dynamic) | Progressive 3-tier (compiled / compiled-if-safe / dynamic) |
| **Validation sampling** | Not specified | Configurable: global %, per-spec, reservoir sampling |
| **AI spec constraints** | Not enforced at runtime | `SpecCapabilities` constraint system with fail-fast validation |
| **Cache key safety** | `ExpressionFingerprint` (long) — collision risk | Structural `QueryShapeKey` with fingerprint + metadata |

### Architectural Invariant (Unchanged from V14.3, Strengthened)

```
Specification (pure intent description — NO compilation, NO execution)
  → QueryPlanBuilder (analysis, shape extraction, strategy selection)
    → QueryPlan (immutable execution blueprint — cacheable, reusable)
      → QueryExecutionEngine (compilation, caching, materialization, aggregation)
        → Typed Result
```

**Key principle:** Specifications describe WHAT. The engine decides HOW. No exceptions.

---

## 2. Final Execution Architecture

### 2.1 Pipeline Overview

```
┌─────────────────────────────────────────────────────────────────────┐
│                        SPECIFICATION LAYER                          │
│  ISpecification<TId,TAgg>                                          │
│  IAggregationSpecification<TId,TAgg,TResult>  ← pure descriptor   │
│  IGroupedAnalyticsSpecification<TId,TAgg,TKey,TResult>             │
│                                                                     │
│  Specs declare: criteria, includes, ordering, paging, grouping,    │
│  aggregation type, selector expression, result projection          │
│  Specs NEVER: compile, execute, access DbContext, call EF APIs     │
└──────────────────────────────┬──────────────────────────────────────┘
                               │
                               ▼
┌─────────────────────────────────────────────────────────────────────┐
│                     QUERY PLAN BUILDER                              │
│  QueryPlanBuilder (stateless, thread-safe, singleton)              │
│                                                                     │
│  Responsibilities:                                                  │
│  1. Extract QueryShape from specification                          │
│  2. Determine QueryKind (List/Single/Projected/Scalar/Grouped)     │
│  3. Determine AggregationPlan (if applicable)                      │
│  4. Select ExecutionStrategy (Compiled/CompiledIfSafe/Dynamic)     │
│  5. Build immutable QueryPlan                                      │
│  6. Cache plan per QueryShapeKey                                   │
└──────────────────────────────┬──────────────────────────────────────┘
                               │
                               ▼
┌─────────────────────────────────────────────────────────────────────┐
│                        QUERY PLAN                                   │
│  Immutable. Cacheable. Reusable across requests.                   │
│                                                                     │
│  Contains: QueryShapeKey, QueryKind, ExecutionStrategy,            │
│  MaterializationStrategy, AggregationPlan?, GroupingPlan?,         │
│  Diagnostics?                                                       │
└──────────────────────────────┬──────────────────────────────────────┘
                               │
                               ▼
┌─────────────────────────────────────────────────────────────────────┐
│                   QUERY EXECUTION ENGINE                            │
│  QueryExecutionEngine (scoped — needs DbContext)                   │
│                                                                     │
│  Responsibilities:                                                  │
│  1. Apply specification to IQueryable (criteria, includes, etc.)   │
│  2. Compile queries (EF.CompileQuery / EF.CompileAsyncQuery)       │
│  3. Cache compiled delegates per QueryShapeKey                     │
│  4. Execute aggregations (Sum, Count, Avg, Max, Min, Any)          │
│  5. Execute grouped queries                                        │
│  6. Materialize results (buffered or streaming)                    │
│  7. Report telemetry via ActivitySource                            │
│                                                                     │
│  SOLE owner of: EF.CompileQuery, EF.CompileAsyncQuery,            │
│  all EF LINQ terminal operations (ToListAsync, CountAsync, etc.)   │
└──────────────────────────────┬──────────────────────────────────────┘
                               │
                               ▼
┌─────────────────────────────────────────────────────────────────────┐
│                    VALIDATION MODE (optional)                       │
│  ValidationMode (singleton, zero overhead when disabled)           │
│                                                                     │
│  Post-execution validation with configurable sampling.             │
│  Strategies: AiSpecValidation, MigrationValidation, Profiling     │
└─────────────────────────────────────────────────────────────────────┘
```

### 2.2 Component Ownership Rules

| Concern | Owner | Forbidden Elsewhere |
|---------|-------|---------------------|
| `EF.CompileQuery` / `EF.CompileAsyncQuery` | `QueryExecutionEngine` | All other types |
| `DbContext.Set<T>()` | `QueryExecutionEngine` | Specifications, PlanBuilder |
| `ToListAsync` / `CountAsync` / `SumAsync` / etc. | `QueryExecutionEngine` | Specifications |
| Query shape analysis | `QueryPlanBuilder` | Engine (engine trusts plan) |
| Strategy selection | `QueryPlanBuilder` | Engine (engine follows plan) |
| Expression fingerprinting | `QueryShapeExtractor` | Ad-hoc construction |
| Spec validation | `ValidationMode` | Inline in engine |

### 2.3 SpecificationEvaluator (V14.4 — Thin Orchestrator)

The evaluator becomes a pure dispatch layer:

```csharp
internal sealed class SpecificationEvaluator : ISpecificationEvaluator
{
    private readonly QueryPlanBuilder _planBuilder;
    private readonly QueryExecutionEngine _engine;
    private readonly ValidationMode? _validation;

    // ExecuteListAsync
    public async Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(
        DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct)
    {
        var plan = _planBuilder.BuildForList(spec);
        var result = await _engine.ExecuteListAsync(context, spec, plan, ct);
        _validation?.ValidateIfActive(plan, result, ct);
        return result;
    }

    // ExecuteScalarAsync — engine handles aggregation
    public async Task<T> ExecuteScalarAsync<T, TId, TAggregate>(
        DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct)
        where T : struct
    {
        var plan = _planBuilder.BuildForScalar<T, TId, TAggregate>(spec);
        var result = await _engine.ExecuteScalarAsync<T, TId, TAggregate>(context, spec, plan, ct);
        _validation?.ValidateIfActive(plan, result, ct);
        return result;
    }

    // ExecuteGroupedAsync — NEW (P0 gap from V14.2)
    public async Task<IReadOnlyList<TResult>> ExecuteGroupedAsync<TId, TAggregate, TKey, TResult>(
        DbContext context, IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> spec,
        CancellationToken ct)
    {
        var plan = _planBuilder.BuildForGrouped<TId, TAggregate, TKey, TResult>(spec);
        var result = await _engine.ExecuteGroupedAsync(context, spec, plan, ct);
        _validation?.ValidateIfActive(plan, result, ct);
        return result;
    }
}
```

---

## 3. QueryPlan Design

### 3.1 Core Types

```csharp
/// <summary>
/// Classifies the terminal operation of a query.
/// </summary>
public enum QueryKind : byte
{
    List = 0,
    Single = 1,
    Projected = 2,
    Scalar = 3,
    Grouped = 4
}

/// <summary>
/// Determines how the query will be executed.
/// </summary>
public enum ExecutionStrategy : byte
{
    /// <summary>Query is compiled via EF.CompileQuery and cached.</summary>
    Compiled = 0,

    /// <summary>Query is compiled if runtime safety checks pass (e.g., expression tree validation).</summary>
    CompiledIfSafe = 1,

    /// <summary>Query is built dynamically via IQueryable composition.</summary>
    Dynamic = 2
}

/// <summary>
/// Determines how results are materialized.
/// </summary>
public enum MaterializationStrategy : byte
{
    Buffered = 0,   // ToListAsync — default
    Streaming = 1   // IAsyncEnumerable — future V15
}

/// <summary>
/// Describes how an aggregation should be executed.
/// </summary>
public readonly record struct AggregationPlan
{
    public required AggregationType AggregationType { get; init; }
    public required Type SelectorReturnType { get; init; }
    public required Type ResultType { get; init; }

    /// <summary>
    /// Pre-resolved delegate type for the aggregation.
    /// Example: for Sum(int), this is typeof(Func&lt;TAggregate, int&gt;).
    /// Avoids runtime type resolution in the engine.
    /// </summary>
    public required Type SelectorDelegateType { get; init; }
}

/// <summary>
/// Describes how a grouped query should be executed.
/// </summary>
public readonly record struct GroupingPlan
{
    public required Type KeyType { get; init; }
    public required Type ResultType { get; init; }
    public required bool IsSimpleGroupBy { get; init; }

    /// <summary>
    /// True if the GroupBy + projection can be compiled.
    /// Simple cases: GroupBy(x => x.Region).Select(g => new { Key = g.Key, Count = g.Count() })
    /// </summary>
    public required bool IsCompilable { get; init; }
}
```

### 3.2 QueryShape — Structural Fingerprint

```csharp
/// <summary>
/// Captures the structural shape of a specification for plan caching.
/// Two specs with the same shape produce identical query plans.
/// Stack-allocated (readonly record struct). No heap allocations.
/// </summary>
public readonly record struct QueryShape
{
    public bool HasCriteria { get; init; }
    public byte ExpressionIncludeCount { get; init; }
    public byte StringIncludeCount { get; init; }
    public bool HasOrderBy { get; init; }
    public bool HasOrderByDescending { get; init; }
    public bool HasPagination { get; init; }
    public bool IsSplitQuery { get; init; }
    public bool IsNoTracking { get; init; }
    public bool HasGroupBy { get; init; }
    public bool HasProjection { get; init; }
    public bool HasAggregation { get; init; }

    /// <summary>
    /// Structural fingerprint of the expression trees (criteria, includes, ordering).
    /// Computed via ExpressionFingerprintVisitor using System.HashCode.
    /// Captures expression SHAPE (node types, member names, method names),
    /// NOT runtime values (constants are hashed as type placeholders).
    /// </summary>
    public long ExpressionFingerprint { get; init; }
}
```

### 3.3 QueryShapeKey — Plan Cache Key

```csharp
/// <summary>
/// Composite key for plan and compiled query caching.
/// Shape-based: two specs with the same shape share the same plan and compiled delegate.
///
/// Design rationale:
/// - Type fields prevent cross-entity collisions without string allocation
/// - QueryKind prevents list/scalar/grouped collisions
/// - QueryShape captures structural differences within the same spec type
/// - ExpressionFingerprint (in shape) handles predicate/include differences
/// - No string fields — allocation-free comparison via struct equality
/// </summary>
public readonly record struct QueryShapeKey
{
    /// <summary>Aggregate root type (e.g., typeof(Order)).</summary>
    public required Type AggregateType { get; init; }

    /// <summary>Specification concrete type (e.g., typeof(OrdersByRegionSpec)).</summary>
    public required Type SpecificationType { get; init; }

    /// <summary>Terminal operation kind.</summary>
    public required QueryKind Kind { get; init; }

    /// <summary>Result type for scalar/grouped queries. Null for list/single.</summary>
    public Type? ResultType { get; init; }

    /// <summary>Grouping key type. Null unless Kind == Grouped.</summary>
    public Type? GroupKeyType { get; init; }

    /// <summary>Full structural shape including expression fingerprint.</summary>
    public required QueryShape Shape { get; init; }

    /// <summary>
    /// Tracking mode. Same spec with/without tracking must cache separately
    /// because EF.CompileQuery bakes tracking behavior into the delegate.
    /// </summary>
    public required bool NoTracking { get; init; }

    /// <summary>Split query mode. Same rationale as NoTracking.</summary>
    public required bool SplitQuery { get; init; }
}
```

### 3.4 QueryPlan — Immutable Execution Blueprint

```csharp
/// <summary>
/// Immutable execution plan for a specification query.
/// Created by QueryPlanBuilder. Consumed by QueryExecutionEngine.
/// Cached per QueryShapeKey.
/// </summary>
public sealed class QueryPlan
{
    public required QueryShapeKey CacheKey { get; init; }
    public required QueryKind Kind { get; init; }
    public required ExecutionStrategy Strategy { get; init; }
    public required MaterializationStrategy Materialization { get; init; }
    public required QueryShape Shape { get; init; }

    /// <summary>Present when Kind == Scalar.</summary>
    public AggregationPlan? Aggregation { get; init; }

    /// <summary>Present when Kind == Grouped.</summary>
    public GroupingPlan? Grouping { get; init; }

    /// <summary>Populated when diagnostics/validation are enabled.</summary>
    public QueryPlanDiagnostics? Diagnostics { get; init; }

    /// <summary>
    /// Reason the selected strategy was chosen.
    /// Always populated — enables debugging without enabling full diagnostics.
    /// </summary>
    public required string StrategyReason { get; init; }
}

public sealed class QueryPlanDiagnostics
{
    public required long PlanBuiltTimestampTicks { get; init; }
    public required bool FromPlanCache { get; init; }
    public TimeSpan? PlanBuildDuration { get; init; }
}
```

### 3.5 QueryShape Extraction

The `QueryShapeExtractor` is a stateless utility that analyzes a specification and produces a `QueryShape`:

```csharp
internal static class QueryShapeExtractor
{
    public static QueryShape Extract<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var fingerprint = ComputeFingerprint(spec);

        return new QueryShape
        {
            HasCriteria = spec.Criteria != null,
            ExpressionIncludeCount = (byte)Math.Min(spec.Includes.Count, 255),
            StringIncludeCount = (byte)Math.Min(spec.IncludeStrings.Count, 255),
            HasOrderBy = spec.OrderByExpression != null,
            HasOrderByDescending = spec.OrderByDescendingExpression != null,
            HasPagination = spec.Skip.HasValue || spec.Take.HasValue,
            IsSplitQuery = spec.SplitQuery,
            IsNoTracking = spec.NoTracking,
            HasGroupBy = spec is IGroupedAnalyticsSpecification<TId, TAggregate, _, _>,
            HasProjection = false, // set by caller for projected queries
            HasAggregation = spec is IAggregationSpecification<TId, TAggregate, _>,
            ExpressionFingerprint = fingerprint
        };
    }

    private static long ComputeFingerprint<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var hash = new HashCode();

        // Hash criteria structure (NOT values)
        if (spec.Criteria != null)
            hash.Add(ExpressionFingerprintVisitor.ComputeStructuralHash(spec.Criteria));

        // Hash include expressions structurally
        foreach (var include in spec.Includes)
            hash.Add(ExpressionFingerprintVisitor.ComputeStructuralHash(include));

        // Hash string includes literally (they're already structural)
        foreach (var include in spec.IncludeStrings)
            hash.Add(include);

        // Hash ordering
        if (spec.OrderByExpression != null)
            hash.Add(ExpressionFingerprintVisitor.ComputeStructuralHash(spec.OrderByExpression));
        if (spec.OrderByDescendingExpression != null)
            hash.Add(ExpressionFingerprintVisitor.ComputeStructuralHash(spec.OrderByDescendingExpression));

        return hash.ToHashCode();
    }
}
```

### 3.6 ExpressionFingerprintVisitor (Corrected)

The current `ExpressionStructuralHasher` has a critical flaw: it includes constant **values** in the hash, making structurally identical queries with different parameter values produce different fingerprints. V14.4 replaces it:

```csharp
/// <summary>
/// Computes a structural hash of an expression tree.
/// Captures SHAPE only: node types, member names, method names, parameter types.
/// Constants are hashed as type placeholders, NOT by value.
/// This ensures that "x => x.Price > 100" and "x => x.Price > 200"
/// produce the SAME fingerprint (same shape, different parameters).
/// </summary>
internal sealed class ExpressionFingerprintVisitor : ExpressionVisitor
{
    private HashCode _hash;

    public static long ComputeStructuralHash(Expression expression)
    {
        var visitor = new ExpressionFingerprintVisitor();
        visitor.Visit(expression);
        return visitor._hash.ToHashCode();
    }

    protected override Expression VisitBinary(BinaryExpression node)
    {
        _hash.Add((int)node.NodeType);
        base.VisitBinary(node);
        return node;
    }

    protected override Expression VisitMember(MemberExpression node)
    {
        _hash.Add(node.Member.Name);
        _hash.Add(node.Member.DeclaringType?.MetadataToken ?? 0);
        base.VisitMember(node);
        return node;
    }

    protected override Expression VisitConstant(ConstantExpression node)
    {
        // Hash the TYPE of the constant, not its value.
        // This is the critical difference from ExpressionStructuralHasher.
        _hash.Add(node.Type.MetadataToken);
        return node;
    }

    protected override Expression VisitParameter(ParameterExpression node)
    {
        _hash.Add(node.Type.MetadataToken);
        return node;
    }

    protected override Expression VisitMethodCall(MethodCallExpression node)
    {
        _hash.Add(node.Method.MetadataToken);
        foreach (var arg in node.Arguments)
            Visit(arg);
        return node;
    }

    protected override Expression VisitUnary(UnaryExpression node)
    {
        _hash.Add((int)node.NodeType);
        base.VisitUnary(node);
        return node;
    }

    protected override Expression VisitLambda<T>(Expression<T> node)
    {
        _hash.Add(node.Parameters.Count);
        base.VisitLambda(node);
        return node;
    }

    protected override Expression VisitNew(NewExpression node)
    {
        _hash.Add(node.Constructor?.MetadataToken ?? 0);
        base.VisitNew(node);
        return node;
    }

    protected override Expression VisitMemberInit(MemberInitExpression node)
    {
        foreach (var binding in node.Bindings)
            _hash.Add(binding.Member.MetadataToken);
        base.VisitMemberInit(node);
        return node;
    }
}
```

---

## 4. Aggregation Engine Design

### 4.1 The Problem with Current Design

Currently, `IAggregationSpecification<TId, TAggregate, TResult>.ExecuteAsync(IQueryable, ct)` means:

1. The **spec** calls `query.SumAsync(selector, ct)` — the spec is executing EF operations
2. The engine cannot compile or cache the aggregation delegate
3. The engine cannot control execution strategy or add observability
4. Aggregations are second-class citizens compared to list queries

### 4.2 V14.4 Solution: Declarative Aggregation Specs

Aggregation specs must declare their **intent** (what to aggregate, with what selector) but NOT execute. The engine reads the declaration and executes.

#### New Interface: `IAggregationDescriptor`

```csharp
/// <summary>
/// Declarative aggregation description. Specs implement this to declare
/// WHAT aggregation to perform. The engine decides HOW to execute it.
/// </summary>
public interface IAggregationDescriptor<TId, TAggregate, TValue, TResult>
    : ISpecification<TId, TAggregate>
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <summary>The type of aggregation (Sum, Count, Avg, Max, Min, Any).</summary>
    AggregationType AggregationType { get; }

    /// <summary>
    /// The selector expression. Null for Count/Any (they don't need a selector).
    /// Strongly typed — no LambdaExpression.
    /// </summary>
    Expression<Func<TAggregate, TValue>>? Selector { get; }
}
```

#### Migration Path for IAggregationSpecification

`IAggregationSpecification<TId, TAggregate, TResult>` is retained for backward compatibility but marked `[Obsolete]` in V15. The new path is `IAggregationDescriptor`. During V14.4, the engine supports **both**:

1. If spec implements `IAggregationDescriptor` → engine compiles and executes
2. If spec implements only `IAggregationSpecification` → engine delegates to `spec.ExecuteAsync` (legacy, logged)
3. Base classes (`SumSpecification`, `CountSpecification`, etc.) are updated to implement `IAggregationDescriptor`

#### Updated Base Classes (Example: SumSpecification)

```csharp
public abstract class SumSpecification<TId, TAggregate, TValue>
    : Specification<TId, TAggregate>,
      IAggregationDescriptor<TId, TAggregate, TValue, TValue>,
      IAggregationSpecification<TId, TAggregate, TValue>  // backward compat
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
    where TValue : struct
{
    public AggregationType AggregationType => AggregationType.Sum;

    /// <summary>Selector expression — declared, not executed.</summary>
    public abstract Expression<Func<TAggregate, TValue>> Selector { get; }

    /// <summary>
    /// Legacy execution path. V14.4: engine will prefer IAggregationDescriptor.
    /// Retained for backward compatibility with custom specs.
    /// </summary>
    [Obsolete("Engine handles execution. This method exists for backward compatibility.")]
    public async Task<TValue> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct)
    {
        // Pattern-matched dispatch — same as current, preserved for compat
        return Selector switch
        {
            Expression<Func<TAggregate, int>> s when typeof(TValue) == typeof(int)
                => (TValue)(object)await query.SumAsync(s, ct),
            Expression<Func<TAggregate, long>> s when typeof(TValue) == typeof(long)
                => (TValue)(object)await query.SumAsync(s, ct),
            Expression<Func<TAggregate, decimal>> s when typeof(TValue) == typeof(decimal)
                => (TValue)(object)await query.SumAsync(s, ct),
            Expression<Func<TAggregate, double>> s when typeof(TValue) == typeof(double)
                => (TValue)(object)await query.SumAsync(s, ct),
            Expression<Func<TAggregate, float>> s when typeof(TValue) == typeof(float)
                => (TValue)(object)await query.SumAsync(s, ct),
            _ => throw new NotSupportedException($"SumAsync not supported for {typeof(TValue).Name}")
        };
    }
}
```

### 4.3 Engine Aggregation Execution

The engine handles all aggregation execution with zero boxing for the primary numeric types:

```csharp
// Inside QueryExecutionEngine
public async Task<TResult> ExecuteScalarAsync<TResult, TId, TAggregate>(
    DbContext context,
    ISpecification<TId, TAggregate> spec,
    QueryPlan plan,
    CancellationToken ct)
    where TResult : struct
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    var query = ApplyCriteria(context.Set<TAggregate>(), spec);

    // V14.4: Prefer IAggregationDescriptor — engine owns execution
    if (spec is IAggregationDescriptor<TId, TAggregate, TResult, TResult> descriptor)
    {
        return await ExecuteAggregationFromDescriptor(query, descriptor, plan, ct);
    }

    // Handle TValue != TResult cases (e.g., Avg<int> returns double)
    // Engine inspects the plan.Aggregation to dispatch correctly
    if (plan.Aggregation is { } aggPlan)
    {
        return await ExecuteAggregationFromPlan<TResult, TAggregate>(query, aggPlan, spec, ct);
    }

    // Legacy: IAggregationSpecification fallback
    if (spec is IAggregationSpecification<TId, TAggregate, TResult> legacyAgg)
    {
        _logger.LogWarning("Spec {SpecType} uses legacy IAggregationSpecification.ExecuteAsync. " +
            "Migrate to IAggregationDescriptor for engine-managed execution.", spec.GetType().Name);
        return await legacyAgg.ExecuteAsync(query, ct);
    }

    throw new InvalidOperationException(
        $"Cannot execute scalar query: {spec.GetType().Name} does not implement " +
        "IAggregationDescriptor or IAggregationSpecification.");
}

private async Task<TResult> ExecuteAggregationFromDescriptor<TResult, TId, TAggregate>(
    IQueryable<TAggregate> query,
    IAggregationDescriptor<TId, TAggregate, TResult, TResult> descriptor,
    QueryPlan plan,
    CancellationToken ct)
    where TResult : struct
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    using var activity = _activitySource.StartActivity("ExecuteAggregation");
    activity?.SetTag("dsr.aggregation.type", descriptor.AggregationType.ToString());

    return descriptor.AggregationType switch
    {
        AggregationType.Count => (TResult)(object)await query.CountAsync(ct),
        AggregationType.Any => (TResult)(object)await query.AnyAsync(ct),
        AggregationType.Sum => await DispatchSumAsync(query, descriptor.Selector!, ct),
        AggregationType.Avg => await DispatchAvgAsync(query, descriptor.Selector!, ct),
        AggregationType.Max => await query.MaxAsync(descriptor.Selector!, ct),
        AggregationType.Min => await query.MinAsync(descriptor.Selector!, ct),
        _ => throw new NotSupportedException($"Aggregation type {descriptor.AggregationType} is not supported.")
    };
}
```

### 4.4 Aggregation Delegate Caching

For compiled aggregation queries, the engine caches typed delegates:

```csharp
// Cache structure inside QueryExecutionEngine
private readonly ConcurrentDictionary<QueryShapeKey, Delegate> _aggregationCache = new();

/// <summary>
/// Attempts to retrieve a cached aggregation delegate.
/// Key includes: spec type, aggregation type, selector expression fingerprint, tracking mode.
/// </summary>
private Func<DbContext, Task<TResult>>? TryGetCachedAggregation<TResult>(QueryShapeKey key)
{
    if (_aggregationCache.TryGetValue(key, out var cached))
    {
        return cached as Func<DbContext, Task<TResult>>;
    }
    return null;
}
```

### 4.5 Convert.ChangeType Elimination

The `DispatchSumAsync` and `DispatchAvgAsync` methods use compile-time generic constraints and pattern matching to avoid `Convert.ChangeType`:

```csharp
private static async Task<TResult> DispatchSumAsync<TResult, TAggregate>(
    IQueryable<TAggregate> query,
    Expression<Func<TAggregate, TResult>> selector,
    CancellationToken ct)
    where TResult : struct
{
    // The generic TResult IS the selector return type — no conversion needed.
    // EF Core's SumAsync overloads handle the numeric type dispatch.
    // This only works when TValue == TResult (which it does for Sum/Max/Min).
    return selector switch
    {
        Expression<Func<TAggregate, int>> s when s is var _ =>
            (TResult)(object)await query.SumAsync((Expression<Func<TAggregate, int>>)(object)selector, ct),
        Expression<Func<TAggregate, long>> s when s is var _ =>
            (TResult)(object)await query.SumAsync((Expression<Func<TAggregate, long>>)(object)selector, ct),
        Expression<Func<TAggregate, decimal>> s when s is var _ =>
            (TResult)(object)await query.SumAsync((Expression<Func<TAggregate, decimal>>)(object)selector, ct),
        Expression<Func<TAggregate, double>> s when s is var _ =>
            (TResult)(object)await query.SumAsync((Expression<Func<TAggregate, double>>)(object)selector, ct),
        Expression<Func<TAggregate, float>> s when s is var _ =>
            (TResult)(object)await query.SumAsync((Expression<Func<TAggregate, float>>)(object)selector, ct),
        _ => throw new NotSupportedException($"SumAsync not supported for {typeof(TResult).Name}")
    };
}
```

> **Note:** Boxing to `object` then back to `TResult` is unavoidable when dispatching to EF's non-generic `SumAsync` overloads. This is a single box/unbox at the terminal operation boundary — not per-element. `Convert.ChangeType` is eliminated entirely because `TValue == TResult` for Sum/Max/Min. For `Avg` where `TValue != TResult` (e.g., avg of int returns double), the `AggregationPlan.ResultType` carries the correct output type, and the engine dispatches to the correct `AverageAsync` overload.

---

## 5. Compiled Query Engine (Final Form)

### 5.1 Structure

```csharp
/// <summary>
/// Sole owner of query compilation, caching, and execution.
/// Thread-safe. Singleton lifetime (compiled delegates are context-independent).
/// </summary>
internal sealed class QueryExecutionEngine
{
    private readonly ConcurrentDictionary<QueryShapeKey, Delegate> _compiledQueries;
    private readonly ConcurrentDictionary<QueryShapeKey, Delegate> _aggregationCache;
    private readonly ActivitySource _activitySource;
    private readonly ILogger<QueryExecutionEngine> _logger;

    // Compilation statistics
    private long _compilationCount;
    private long _cacheHits;
    private long _cacheMisses;
    private long _dynamicExecutions;

    public QueryExecutionEngine(ILogger<QueryExecutionEngine> logger)
    {
        _compiledQueries = new ConcurrentDictionary<QueryShapeKey, Delegate>();
        _aggregationCache = new ConcurrentDictionary<QueryShapeKey, Delegate>();
        _activitySource = new ActivitySource("Dsr.Architecture.Persistence.QueryEngine", "1.0.0");
        _logger = logger;
    }
}
```

### 5.2 Compilation Trigger Rules

Compilation is triggered by the `ExecutionStrategy` in the `QueryPlan`:

| Strategy | Trigger | Behavior |
|----------|---------|----------|
| `Compiled` | First execution with this shape | `EF.CompileQuery` → cache delegate → execute |
| `CompiledIfSafe` | First execution, after runtime validation | Validate expression tree → if safe, compile + cache; if not, fall back to Dynamic |
| `Dynamic` | Every execution | Build IQueryable pipeline → execute → no caching |

### 5.3 Reuse Model

```
Request 1 (OrdersByRegionSpec, criteria: Region == "US"):
  → PlanBuilder extracts shape, fingerprint, builds QueryPlan
  → Engine: cache miss → compile → cache delegate under QueryShapeKey
  → Execute compiled delegate

Request 2 (OrdersByRegionSpec, criteria: Region == "EU"):
  → PlanBuilder extracts shape — SAME fingerprint (shape-based, not value-based)
  → Engine: cache HIT → execute cached delegate
  → ✓ Same compiled query, different parameters

Request 3 (OrdersByStatusSpec — different spec type):
  → PlanBuilder: different SpecificationType in key → different QueryShapeKey
  → Engine: cache miss → compile new delegate
```

### 5.4 Cardinality Control

The compiled query cache must be bounded to prevent unbounded memory growth:

```csharp
/// <summary>
/// Maximum number of compiled query delegates to cache.
/// Beyond this, new compilations replace least-recently-used entries.
/// Default: 1024 — sufficient for most applications.
/// </summary>
public int MaxCompiledQueries { get; set; } = 1024;

/// <summary>
/// Maximum number of cached aggregation delegates.
/// Default: 256 — aggregations are fewer and more uniform.
/// </summary>
public int MaxAggregationDelegates { get; set; } = 256;
```

Eviction strategy: **Clock algorithm** (approximation of LRU, O(1) amortized, no lock contention). Each entry has a `used` bit. On eviction scan, entries with `used=true` get `used=false` and survive; entries with `used=false` are evicted.

---

## 6. Cache Strategy

### 6.1 Two-Level Cache Architecture

```
Level 1: Plan Cache (QueryShapeKey → QueryPlan)
  ├── Lifetime: Singleton (plans are immutable, context-independent)
  ├── Backing: ConcurrentDictionary<QueryShapeKey, QueryPlan>
  ├── Key: Full QueryShapeKey (spec type + shape + kind + tracking)
  ├── Cardinality: Bounded at 2048 (plans are small — ~100 bytes each)
  └── Eviction: None (bounded by spec type cardinality in practice)

Level 2: Compiled Delegate Cache (QueryShapeKey → Delegate)
  ├── Lifetime: Singleton (compiled delegates are context-independent)
  ├── Backing: ConcurrentDictionary<QueryShapeKey, Delegate>
  ├── Key: Same QueryShapeKey as plan cache
  ├── Cardinality: Bounded at 1024 (delegates are heavier — closures)
  └── Eviction: Clock algorithm when at capacity
```

### 6.2 Cache Key Correctness Properties

| Property | Mechanism |
|----------|-----------|
| No cross-entity collisions | `AggregateType` in key |
| No cross-spec collisions | `SpecificationType` in key |
| No list/scalar/grouped collisions | `QueryKind` in key |
| No tracking-mode collisions | `NoTracking` + `SplitQuery` in key |
| No structural collisions | `ExpressionFingerprint` in shape |
| No result-type collisions | `ResultType` + `GroupKeyType` in key |
| Allocation-free comparison | `readonly record struct` — stack-allocated |
| Deterministic across restarts | Fingerprint uses `MetadataToken` (stable per assembly load) |

### 6.3 Cache Key Safety Analysis

**Why `ExpressionFingerprint` alone is insufficient:**

A 64-bit hash has a collision probability of ~1 in 10^18 for random inputs, but expression trees are NOT random — they share structure (same member names, same method calls). The `QueryShapeKey` adds `SpecificationType` and `AggregateType` as collision barriers. Two specs must share ALL of:
- Same aggregate type
- Same specification type
- Same query kind
- Same expression fingerprint
- Same tracking/split mode

The probability of a false cache hit (wrong compiled delegate returned) requires collision on ALL fields simultaneously. This is effectively zero in practice.

**Why structural fingerprint (not value-based):**

Value-based cache keys (e.g., `"Price > 100"` vs `"Price > 200"`) cause cache pollution — each parameter value creates a new entry. Structural keys collapse these into one entry because EF.CompileQuery parameterizes automatically.

### 6.4 Warmup Integration

```csharp
/// <summary>
/// Pre-compiles queries for known specification types at startup.
/// Eliminates first-request compilation latency.
/// </summary>
internal sealed class CompiledQueryWarmupService : IHostedService
{
    private readonly QueryExecutionEngine _engine;
    private readonly QueryPlanBuilder _planBuilder;
    private readonly IEnumerable<IWarmableSpecification> _warmables;

    public async Task StartAsync(CancellationToken ct)
    {
        foreach (var warmable in _warmables)
        {
            var plan = warmable.BuildWarmupPlan(_planBuilder);
            if (plan.Strategy == ExecutionStrategy.Compiled)
            {
                _engine.WarmUp(plan.CacheKey, warmable.CreateWarmupDelegate());
            }
        }
    }
}
```

---

## 7. Validation Mode (Final)

### 7.1 Architecture

```csharp
/// <summary>
/// Optional post-execution validation. Zero overhead when disabled.
/// Singleton lifetime. Thread-safe.
/// </summary>
internal sealed class ValidationMode
{
    private readonly IReadOnlyList<IValidationStrategy> _strategies;
    private readonly ValidationSamplingConfig _sampling;
    private readonly bool _enabled;

    /// <summary>
    /// Single check: if disabled, this is a predicted-not-taken branch.
    /// JIT will inline this to a single boolean comparison.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ValidateIfActive<T>(QueryPlan plan, T result, CancellationToken ct)
    {
        if (!_enabled) return;
        if (!ShouldSample(plan)) return;
        ValidateCore(plan, result, ct);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ValidateCore<T>(QueryPlan plan, T result, CancellationToken ct)
    {
        foreach (var strategy in _strategies)
        {
            strategy.Validate(plan, result, ct);
        }
    }
}
```

### 7.2 Sampling Strategy

```csharp
/// <summary>
/// Configurable sampling for validation overhead control.
/// </summary>
public sealed class ValidationSamplingConfig
{
    /// <summary>
    /// Global sampling rate: 0.0 = disabled, 1.0 = validate all queries.
    /// Default: 0.0 (disabled).
    /// </summary>
    public double GlobalSampleRate { get; set; } = 0.0;

    /// <summary>
    /// Per-specification-type overrides.
    /// Key: specification type full name.
    /// Value: sampling rate for that spec type.
    /// Example: { "MyApp.Specs.CriticalOrderSpec": 1.0 } — validate 100% of this spec.
    /// </summary>
    public Dictionary<string, double> PerSpecRates { get; set; } = new();

    /// <summary>
    /// Maximum validations per minute across all specs.
    /// Prevents validation from overwhelming the system under high load.
    /// Default: 100.
    /// </summary>
    public int MaxValidationsPerMinute { get; set; } = 100;
}
```

Sampling implementation uses `Random.Shared.NextDouble()` (thread-safe, no allocation) and a sliding window counter for rate limiting:

```csharp
private bool ShouldSample(QueryPlan plan)
{
    // Check per-spec override first
    var specTypeName = plan.CacheKey.SpecificationType.FullName;
    if (specTypeName != null && _sampling.PerSpecRates.TryGetValue(specTypeName, out var specRate))
    {
        return Random.Shared.NextDouble() < specRate && !IsRateLimited();
    }

    // Fall back to global rate
    return Random.Shared.NextDouble() < _sampling.GlobalSampleRate && !IsRateLimited();
}

private bool IsRateLimited()
{
    // Sliding window: count validations in current minute
    var now = Environment.TickCount64;
    var windowStart = Interlocked.Read(ref _windowStart);

    if (now - windowStart > 60_000)
    {
        Interlocked.Exchange(ref _windowStart, now);
        Interlocked.Exchange(ref _windowCount, 0);
    }

    return Interlocked.Increment(ref _windowCount) > _sampling.MaxValidationsPerMinute;
}
```

### 7.3 Validation Strategies

| Strategy | Purpose | When Active |
|----------|---------|-------------|
| `AiSpecValidationStrategy` | Validates specs generated by AI match declared constraints | When AI-generated specs are detected (via marker interface) |
| `MigrationValidationStrategy` | Compares V14.4 engine results against legacy path | During V14→V14.4 migration |
| `PerformanceProfilingStrategy` | Tracks execution time, allocations per plan | During performance tuning |

### 7.4 AI Spec Validation

```csharp
internal sealed class AiSpecValidationStrategy : IValidationStrategy
{
    public void Validate<T>(QueryPlan plan, T result, CancellationToken ct)
    {
        var specType = plan.CacheKey.SpecificationType;

        // Check: does the spec implement IAiGenerated?
        if (!typeof(IAiGenerated).IsAssignableFrom(specType)) return;

        // Validate constraints
        var constraints = SpecCapabilityRegistry.GetConstraints(specType);
        if (constraints == null) return;

        if (!constraints.SupportsGrouping && plan.Kind == QueryKind.Grouped)
            throw new SpecConstraintViolationException(
                $"AI-generated spec {specType.Name} does not support grouping but produced a Grouped plan.");

        if (!constraints.SupportsAggregation && plan.Kind == QueryKind.Scalar)
            throw new SpecConstraintViolationException(
                $"AI-generated spec {specType.Name} does not support aggregation but produced a Scalar plan.");

        if (!constraints.SupportsIncludes && plan.Shape.ExpressionIncludeCount > 0)
            throw new SpecConstraintViolationException(
                $"AI-generated spec {specType.Name} does not support includes but has {plan.Shape.ExpressionIncludeCount} includes.");
    }
}
```

---

## 8. AI-Friendly Design Rules

### 8.1 Spec Capabilities / Constraints

```csharp
/// <summary>
/// Marker interface for AI-generated specifications.
/// AI systems should implement this on specs they generate.
/// Enables additional validation in ValidationMode.
/// </summary>
public interface IAiGenerated { }

/// <summary>
/// Declares what capabilities a specification type supports.
/// Used by the engine to validate specs before execution (fail-fast).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class SpecCapabilitiesAttribute : Attribute
{
    public bool SupportsGrouping { get; init; }
    public bool SupportsIncludes { get; init; } = true;
    public bool SupportsAggregation { get; init; }
    public bool SupportsPagination { get; init; } = true;
    public bool SupportsProjection { get; init; } = true;
    public int MaxIncludeDepth { get; init; } = 3;
}
```

### 8.2 Constraint Enforcement in QueryPlanBuilder

```csharp
// Inside QueryPlanBuilder
private void ValidateConstraints<TId, TAggregate>(
    ISpecification<TId, TAggregate> spec, QueryShape shape)
{
    var capabilities = spec.GetType().GetCustomAttribute<SpecCapabilitiesAttribute>();
    if (capabilities == null) return; // no constraints declared — anything goes

    if (!capabilities.SupportsGrouping && shape.HasGroupBy)
        throw new SpecConstraintViolationException(
            $"{spec.GetType().Name} declares SupportsGrouping=false but has GroupBy.");

    if (!capabilities.SupportsIncludes && (shape.ExpressionIncludeCount > 0 || shape.StringIncludeCount > 0))
        throw new SpecConstraintViolationException(
            $"{spec.GetType().Name} declares SupportsIncludes=false but has includes.");

    if (!capabilities.SupportsAggregation && shape.HasAggregation)
        throw new SpecConstraintViolationException(
            $"{spec.GetType().Name} declares SupportsAggregation=false but has aggregation.");

    if (shape.ExpressionIncludeCount > capabilities.MaxIncludeDepth)
        throw new SpecConstraintViolationException(
            $"{spec.GetType().Name} has {shape.ExpressionIncludeCount} includes but MaxIncludeDepth is {capabilities.MaxIncludeDepth}.");
}
```

### 8.3 Safe Spec Generation Rules for AI Systems

AI systems generating specifications MUST follow these rules:

| Rule | Description | Enforcement |
|------|-------------|-------------|
| **R1: Inherit from typed base classes** | Use `Specification<TId,TAgg>`, `SumSpecification<TId,TAgg,TValue>`, `CountSpecification<TId,TAgg>`, `GroupedAnalyticsSpecification<TId,TAgg,TKey,TResult>` | `SpecCapabilitiesAttribute` + compile-time |
| **R2: Never import EF namespaces** | Specs must not reference `Microsoft.EntityFrameworkCore` | Fitness function FF-041 |
| **R3: Never call terminal operations** | No `ToListAsync`, `CountAsync`, `SumAsync` in specs | Fitness function FF-041 |
| **R4: Declare capabilities** | Apply `[SpecCapabilities]` attribute with accurate flags | AI validation strategy |
| **R5: Implement IAiGenerated** | AI-generated specs must implement `IAiGenerated` marker | Convention, validated at registration |
| **R6: Use typed selectors** | Use `Expression<Func<TAgg, int>>` not `LambdaExpression` | Compile-time generic constraints |
| **R7: No dynamic/object returns** | All spec return types must be known at compile time | Fitness function FF-045/FF-047 |
| **R8: Single responsibility** | One spec = one query intent. Don't mix list + aggregation | `SpecCapabilitiesAttribute` |

### 8.4 Safe Extension Model

For custom aggregation types or domain-specific operations, AI systems should:

```csharp
// ✅ CORRECT: Declare a descriptor, let the engine execute
[SpecCapabilities(SupportsAggregation = true)]
public sealed class TotalRevenueByRegionSpec
    : SumSpecification<Guid, Order, decimal>, IAiGenerated
{
    public TotalRevenueByRegionSpec(string region)
        : base(o => o.Region == region) { }

    public override Expression<Func<Order, decimal>> Selector => o => o.Amount;
}

// ❌ WRONG: Executing inside the spec
public sealed class BadSpec : Specification<Guid, Order>, IAiGenerated
{
    public async Task<decimal> GetTotal(DbContext ctx)
    {
        return await ctx.Set<Order>().SumAsync(o => o.Amount);
    }
}
```

---

## 9. Fitness Functions

### 9.1 Compilation Ownership

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public void FF_040_Only_QueryExecutionEngine_May_Call_EF_CompileQuery()
{
    var engineFile = "QueryExecutionEngine.cs";
    var allCsFiles = Directory.GetFiles(EfProjectPath, "*.cs", SearchOption.AllDirectories);

    foreach (var file in allCsFiles)
    {
        var content = File.ReadAllText(file);
        var fileName = Path.GetFileName(file);

        if (fileName == engineFile) continue;

        Assert.DoesNotContain("EF.CompileQuery", content,
            $"FF-040 VIOLATION: {fileName} calls EF.CompileQuery. Only {engineFile} is allowed.");
        Assert.DoesNotContain("EF.CompileAsyncQuery", content,
            $"FF-040 VIOLATION: {fileName} calls EF.CompileAsyncQuery. Only {engineFile} is allowed.");
    }
}
```

### 9.2 Spec Purity

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public void FF_041_No_EF_Or_DbContext_In_Specification_Interfaces()
{
    var specProjectPath = Path.Combine(SolutionRoot,
        "src/Dsr.Architecture.Domain.Specifications");
    var allCsFiles = Directory.GetFiles(specProjectPath, "*.cs", SearchOption.AllDirectories);

    foreach (var file in allCsFiles)
    {
        var content = File.ReadAllText(file);
        var fileName = Path.GetFileName(file);

        Assert.DoesNotContain("DbContext", content,
            $"FF-041 VIOLATION: {fileName} references DbContext.");
        Assert.DoesNotContain("EF.CompileQuery", content,
            $"FF-041 VIOLATION: {fileName} references EF.CompileQuery.");
        Assert.DoesNotContain("ToListAsync", content,
            $"FF-041 VIOLATION: {fileName} calls ToListAsync (terminal operation).");
        Assert.DoesNotContain("Microsoft.EntityFrameworkCore", content,
            $"FF-041 VIOLATION: {fileName} imports EF Core namespace.");
    }
}
```

### 9.3 QueryPlan Mandatory

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public void FF_042_Every_Execute_Method_Must_Create_QueryPlan()
{
    var evaluatorContent = File.ReadAllText(
        Path.Combine(EfProjectPath, "Evaluators/SpecificationEvaluator.cs"));

    // Find all Execute*Async method bodies
    var executeMethodPattern = new Regex(
        @"public\s+async\s+Task<.*?>\s+Execute\w+Async.*?\{",
        RegexOptions.Singleline);
    var matches = executeMethodPattern.Matches(evaluatorContent);

    Assert.True(matches.Count > 0, "No Execute*Async methods found.");

    foreach (Match match in matches)
    {
        // Each method body must reference _planBuilder.Build
        var methodStart = match.Index;
        var nextMethodOrEnd = evaluatorContent.IndexOf("public ", methodStart + 1);
        if (nextMethodOrEnd == -1) nextMethodOrEnd = evaluatorContent.Length;
        var methodBody = evaluatorContent[methodStart..nextMethodOrEnd];

        Assert.Contains("_planBuilder.Build", methodBody,
            $"FF-042 VIOLATION: Execute method starting at position {methodStart} " +
            "does not create a QueryPlan via _planBuilder.Build*.");
    }
}
```

### 9.4 No Dynamic/Object in Pipeline

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public void FF_045_No_Dynamic_In_Execution_Pipeline()
{
    var pipelineFiles = new[]
    {
        "Evaluators/SpecificationEvaluator.cs",
        "QueryExecutionEngine.cs",
        "QueryPlanBuilder.cs",
        "QueryPlan.cs"
    };

    foreach (var relPath in pipelineFiles)
    {
        var fullPath = Path.Combine(EfProjectPath, relPath);
        if (!File.Exists(fullPath)) continue;

        var content = File.ReadAllText(fullPath);

        Assert.DoesNotContain(" dynamic ", content,
            $"FF-045 VIOLATION: {relPath} uses 'dynamic' keyword.");
        Assert.DoesNotContain("<dynamic>", content,
            $"FF-045 VIOLATION: {relPath} uses 'dynamic' generic argument.");
    }
}

[Fact]
[Trait("Category", "FitnessFunction")]
public void FF_047_No_Task_Object_In_Execution_Pipeline()
{
    var pipelineFiles = new[]
    {
        "Evaluators/SpecificationEvaluator.cs",
        "Evaluators/ISpecificationEvaluator.cs",
        "QueryExecutionEngine.cs"
    };

    foreach (var relPath in pipelineFiles)
    {
        var fullPath = Path.Combine(EfProjectPath, relPath);
        if (!File.Exists(fullPath)) continue;

        var content = File.ReadAllText(fullPath);

        Assert.DoesNotContain("Task<object>", content,
            $"FF-047 VIOLATION: {relPath} returns Task<object>.");
        Assert.DoesNotContain("Task<object?>", content,
            $"FF-047 VIOLATION: {relPath} returns Task<object?>.");
    }
}
```

### 9.5 No Reflection in Hot Paths

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public void FF_020_Zero_Reflection_In_Persistence_Layer()
{
    var allCsFiles = Directory.GetFiles(EfProjectPath, "*.cs", SearchOption.AllDirectories)
        .Where(f => !f.Contains("/obj/") && !f.Contains("/bin/"));

    var forbiddenPatterns = new[]
    {
        "MethodInfo.Invoke",
        "MakeGenericMethod",
        "Activator.CreateInstance",
        "Type.GetMethod(",
        "Type.GetProperty(",
        "BindingFlags."
    };

    foreach (var file in allCsFiles)
    {
        var content = File.ReadAllText(file);
        var fileName = Path.GetFileName(file);

        // Skip [Obsolete] legacy files
        if (content.Contains("[Obsolete")) continue;

        foreach (var pattern in forbiddenPatterns)
        {
            Assert.DoesNotContain(pattern, content,
                $"FF-020 VIOLATION: {fileName} uses reflection ({pattern}).");
        }
    }
}
```

### 9.6 Aggregation Engine Ownership

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public void FF_050_Aggregation_Executed_By_Engine_Not_Specs()
{
    var specProjectPath = Path.Combine(SolutionRoot,
        "src/Dsr.Architecture.Domain.Specifications");
    var allCsFiles = Directory.GetFiles(specProjectPath, "*.cs", SearchOption.AllDirectories);

    var terminalOps = new[] { "SumAsync", "CountAsync", "AverageAsync", "MaxAsync", "MinAsync", "AnyAsync" };

    foreach (var file in allCsFiles)
    {
        var content = File.ReadAllText(file);
        var fileName = Path.GetFileName(file);

        // Skip [Obsolete] backward-compat methods
        if (content.Contains("[Obsolete")) continue;

        foreach (var op in terminalOps)
        {
            Assert.DoesNotContain(op, content,
                $"FF-050 VIOLATION: {fileName} calls {op}. " +
                "Aggregation terminal operations belong in QueryExecutionEngine.");
        }
    }
}
```

### 9.7 No Silent Fallback

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public void FF_043_No_Silent_Exception_Swallowing()
{
    var pipelineFiles = Directory.GetFiles(EfProjectPath, "*.cs", SearchOption.AllDirectories)
        .Where(f => !f.Contains("/obj/") && !f.Contains("/bin/"));

    var silentCatchPattern = new Regex(
        @"catch\s*(\([^)]*\))?\s*\{[^}]*return\s+(default|null|false|0|Array\.Empty)",
        RegexOptions.Singleline);

    foreach (var file in pipelineFiles)
    {
        var content = File.ReadAllText(file);
        var matches = silentCatchPattern.Matches(content);

        Assert.True(matches.Count == 0,
            $"FF-043 VIOLATION: {Path.GetFileName(file)} has {matches.Count} " +
            "catch block(s) that silently return default values.");
    }
}
```

### 9.8 Cache Key Structural Safety

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public void FF_044_QueryShapeKey_Is_Readonly_Record_Struct_Without_String_Fields()
{
    var type = typeof(QueryShapeKey);

    Assert.True(type.IsValueType, "FF-044: QueryShapeKey must be a value type.");
    Assert.True(type.GetCustomAttribute<System.Runtime.CompilerServices.IsReadOnlyAttribute>() != null
        || type.IsReadOnly(),
        "FF-044: QueryShapeKey must be readonly.");

    var stringFields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        .Where(f => f.FieldType == typeof(string));

    Assert.Empty(stringFields);
}
```

### 9.9 Fitness Function Summary

| FF | Rule | Enforcement |
|----|------|-------------|
| FF-020 | Zero reflection in persistence layer (non-obsolete) | Static analysis |
| FF-040 | Only `QueryExecutionEngine.cs` may call `EF.CompileQuery` | Static analysis |
| FF-041 | No `DbContext` / EF imports in specification interfaces | Static analysis |
| FF-042 | Every `Execute*Async` must create a `QueryPlan` | Regex on evaluator |
| FF-043 | No catch blocks returning default (no silent fallback) | Regex on all files |
| FF-044 | `QueryShapeKey` is `readonly record struct` without strings | Reflection test |
| FF-045 | No `dynamic` in execution pipeline | Static analysis |
| FF-046 | No `Convert.ChangeType` outside `[Obsolete]` methods | Static analysis |
| FF-047 | No `Task<object>` in execution pipeline | Static analysis |
| FF-048 | `ValidateIfActive` must be `[AggressiveInlining]` | Reflection test |
| FF-049 | `PersistenceFeatureFlags` <= 4 boolean properties | Reflection test |
| FF-050 | No EF terminal operations in spec project (non-obsolete) | Static analysis |
| FF-051 | `ExpressionFingerprintVisitor` must NOT hash constant values | Unit test |

---

## 10. Implementation Plan

### Phase 0: Foundation Types (Day 1)

**Goal:** Introduce new types with zero behavioral change.

| Task | Files | Risk |
|------|-------|------|
| Add `QueryKind`, `ExecutionStrategy`, `MaterializationStrategy` enums | New: `QueryPlan/Enums.cs` | None |
| Add `QueryShape`, `QueryShapeKey` readonly record structs | New: `QueryPlan/QueryShape.cs`, `QueryPlan/QueryShapeKey.cs` | None |
| Add `AggregationPlan`, `GroupingPlan` readonly record structs | New: `QueryPlan/AggregationPlan.cs`, `QueryPlan/GroupingPlan.cs` | None |
| Add `QueryPlan` sealed class | New: `QueryPlan/QueryPlan.cs` | None |
| Add `IAggregationDescriptor` interface | New in Domain.Specifications | None |
| Add `SpecCapabilitiesAttribute` | New in Domain.Specifications | None |
| Add `IAiGenerated` marker interface | New in Domain.Specifications | None |
| Replace `ExpressionStructuralHasher` with `ExpressionFingerprintVisitor` | Modified: `CompiledQueries/ExpressionFingerprintVisitor.cs` | Low — existing code unused in new pipeline |

**Tests:** Unit tests for `QueryShape`, `QueryShapeKey` equality/hashing, `ExpressionFingerprintVisitor` structural-only hashing.

**Backward compatibility:** 100% — no existing code modified.

---

### Phase 1: QueryPlanBuilder (Day 2-3)

**Goal:** Build plans from specs. No execution changes yet.

| Task | Files | Risk |
|------|-------|------|
| Implement `QueryShapeExtractor` | New: `QueryPlan/QueryShapeExtractor.cs` | None |
| Implement `QueryPlanBuilder` with all `BuildFor*` methods | New: `QueryPlan/QueryPlanBuilder.cs` | None |
| Implement progressive compilation rules | Inside `QueryPlanBuilder` | None |
| Add plan cache (`ConcurrentDictionary<QueryShapeKey, QueryPlan>`) | Inside `QueryPlanBuilder` | None |
| Register `QueryPlanBuilder` as singleton | Modified: `DependencyInjection.cs` | Low |

**Progressive compilation rules (implemented in QueryPlanBuilder):**

```
Rule 1: Grouped + simple projection (Count/Sum only, no Having) → CompiledIfSafe
Rule 2: Grouped + complex projection → Dynamic
Rule 3: String includes (any count) → Dynamic
Rule 4: No criteria + List kind → Dynamic (full scan, compilation overhead > benefit)
Rule 5: SplitQuery → Dynamic (EF limitation — compiled split queries unreliable)
Rule 6: ExpressionIncludeCount > 4 → Dynamic (diminishing returns)
Rule 7: Aggregation (Count, Any) → Compiled (trivial to compile)
Rule 8: Aggregation (Sum, Max, Min) → CompiledIfSafe
Rule 9: Aggregation (Avg) where TValue != TResult → Dynamic (type conversion)
Rule 10: Everything else → Compiled
```

**Tests:** Unit tests for each compilation rule. Property test: `BuildForList(anySpec).Kind == QueryKind.List`.

**Backward compatibility:** 100% — builder produces plans but nobody consumes them yet.

---

### Phase 2: QueryExecutionEngine (Day 4-6)

**Goal:** Centralize all execution in the engine. Wire to evaluator.

| Task | Files | Risk |
|------|-------|------|
| Implement `QueryExecutionEngine` with `ExecuteListAsync`, `ExecuteSingleAsync`, `ExecuteProjectedAsync` | New: `QueryExecutionEngine.cs` | Medium — core change |
| Implement `ExecuteScalarAsync` with `IAggregationDescriptor` support | Inside engine | Medium |
| Implement `ExecuteGroupedAsync` using `TypedAnalyticsQueryBuilder` | Inside engine | Medium |
| Update base classes to implement `IAggregationDescriptor` | Modified: `CountSpecification.cs`, `SumSpecification.cs`, etc. | Low — additive |
| Rewrite `SpecificationEvaluator` as thin orchestrator | Modified: `Evaluators/SpecificationEvaluator.cs` | **High — behavioral change** |
| Add `ExecuteGroupedAsync` to `ISpecificationEvaluator` | Modified: `Evaluators/ISpecificationEvaluator.cs` | Medium — interface change |
| Update DI registrations | Modified: `DependencyInjection.cs` | Medium |

**Migration strategy for SpecificationEvaluator:**

1. Create `QueryExecutionEngine` alongside existing evaluator
2. Add feature flag `UseQueryExecutionEngine` (default: `false`)
3. When flag is `true`, evaluator delegates to engine
4. When flag is `false`, evaluator uses existing code paths
5. Once validated in production, remove flag and legacy paths

**Tests:**
- Integration test: engine produces same results as current evaluator for list queries
- Integration test: engine produces same results for scalar aggregations
- Integration test: engine produces same results for grouped queries
- Unit test: aggregation descriptor dispatch for all numeric types
- Unit test: compiled delegate cache hit on second execution

**Backward compatibility:** Feature-flagged. Old path preserved.

---

### Phase 3: Validation Mode (Day 7)

**Goal:** Replace shadow/canary infrastructure with validation mode.

| Task | Files | Risk |
|------|-------|------|
| Implement `ValidationMode` with sampling | New: `Validation/ValidationMode.cs` | None |
| Implement `ValidationSamplingConfig` | New: `Validation/ValidationSamplingConfig.cs` | None |
| Implement `AiSpecValidationStrategy` | New: `Validation/AiSpecValidationStrategy.cs` | None |
| Implement `MigrationValidationStrategy` | New: `Validation/MigrationValidationStrategy.cs` | Low |
| Wire validation into evaluator | Modified: `SpecificationEvaluator.cs` | Low |
| Register in DI | Modified: `DependencyInjection.cs` | Low |

**Tests:** Unit tests for sampling (deterministic with seeded random), rate limiting, AI validation.

**Backward compatibility:** 100% — validation is opt-in.

---

### Phase 4: Cleanup (Day 8-9)

**Goal:** Remove legacy code. Enforce fitness functions.

| Task | Files | Risk |
|------|-------|------|
| Delete `ShadowSpecificationExecutor.cs` | Deleted | Low — behind flag |
| Delete `ShadowExecutionChannel.cs` | Deleted | Low |
| Delete `CanarySpecificationExecutor.cs` | Deleted | Low |
| Delete `LoggingSpecificationExecutor.cs` | Deleted | Low |
| Delete `BoundedCompiledQueryCache.cs` | Deleted | Low |
| Delete `CollectionComparer.cs` | Deleted | Low |
| Delete `AutoCompiledSpecificationExecutor.cs` | Deleted | Medium — ensure no references |
| Delete `SpecificationComplexityAnalyzer.cs` | Deleted | Medium — replaced by plan builder |
| Delete `SpecificationAnalysisCache.cs` | Deleted | Medium |
| Mark legacy `IAnalyticsSpecification` path as `[Obsolete]` | Modified | Low |
| Remove shadow/canary feature flags | Modified: `PersistenceFeatureFlags.cs` | Low |
| Add all fitness function tests | New test files | None |

**Expected net line change:** ~-1,200 lines deleted, ~+600 added = ~-600 net reduction.

**Final feature flags (max 4):**
1. `UseQueryExecutionEngine` (migration — remove in V15)
2. `EnableValidationMode`
3. `EnableCanonicalCacheKeys` (remove in V15 — becomes default)
4. `EnforceSpecCardinality`

**Backward compatibility:** Feature flags protect all behavioral changes.

---

### Phase 5: Hardening (Day 10)

**Goal:** Production readiness.

| Task | Files | Risk |
|------|-------|------|
| Run all fitness functions — all must pass | Test project | None |
| Load test: compiled query cache under concurrency | Test project | None |
| Load test: plan cache under concurrency | Test project | None |
| Verify: zero `Convert.ChangeType` in non-obsolete code | Fitness function | None |
| Verify: zero reflection in non-obsolete code | Fitness function | None |
| Document migration guide for consumers | `docs/migration-v14.4.md` | None |
| Wire `CompiledQueryWarmupService` to new engine | Modified | Low |
| Update `CacheEfficiencyVerifier` for new cache structure | Modified | Low |

---

### Path to V15

V15 removes all backward-compatibility code:

| V14.4 Component | V15 Action |
|-----------------|------------|
| `UseQueryExecutionEngine` flag | Remove flag, remove legacy evaluator paths |
| `IAggregationSpecification.ExecuteAsync` | Remove from interface and base classes |
| `IAnalyticsSpecification` | Delete interface and all supporting code |
| `AnalyticsQueryBuilder` (legacy) | Delete |
| `AutoCompiledSpecificationExecutor` | Already deleted in V14.4 Phase 4 |
| `ICompiledSpecificationExecutor` | Delete interface |
| `EnableCanonicalCacheKeys` flag | Remove flag, structural keys become default |
| `ExecuteAnalyticsAsync` (dynamic return) | Remove from `ISpecificationEvaluator` — replaced by `ExecuteGroupedAsync` |
| `Convert.ChangeType` in aggregation base classes | Remove legacy `ExecuteAsync` implementations |
| `MaterializationStrategy.Streaming` | Implement `IAsyncEnumerable` support |

---

## 11. Risks & Mitigations

### Risk 1: QueryShapeKey Hash Collisions

**Risk:** Two structurally different specs produce the same `ExpressionFingerprint`, leading to wrong compiled delegate being served.

**Probability:** Extremely low — `QueryShapeKey` has 7+ discriminating fields. Collision requires ALL fields to match.

**Mitigation:**
- `CompiledIfSafe` strategy validates expression tree compatibility before reusing cached delegate
- Validation mode can detect result divergence in production
- Fitness function FF-051 tests that known-different expressions produce different fingerprints

### Risk 2: IAggregationDescriptor Migration Breaks Custom Specs

**Risk:** Consumers who wrote custom `IAggregationSpecification` implementations may not implement `IAggregationDescriptor`.

**Probability:** Medium — depends on how many custom specs exist.

**Mitigation:**
- Engine falls back to `IAggregationSpecification.ExecuteAsync` if `IAggregationDescriptor` is not implemented
- Warning logged on legacy path — consumers can migrate at their pace
- `[Obsolete]` attribute guides migration with compiler warnings

### Risk 3: EF.CompileQuery Limitations with Complex Expressions

**Risk:** Some expression trees may not be compilable by EF Core (e.g., client evaluation, unsupported translations).

**Probability:** Medium — especially for `CompiledIfSafe` tier.

**Mitigation:**
- `CompiledIfSafe` validates before caching — falls back to Dynamic on failure
- `Compiled` tier only used for shapes known to be safe (simple criteria, basic includes)
- Engine catches `InvalidOperationException` from EF compilation and falls back to Dynamic with a warning log

### Risk 4: Performance Regression During Migration

**Risk:** New pipeline has additional overhead (plan building, shape extraction) vs current direct execution.

**Probability:** Low — plan building is O(1) with caching, shape extraction is cheap (no expression tree traversal after first call).

**Mitigation:**
- Plan cache eliminates repeated plan building
- Feature flag allows instant rollback
- Validation mode with profiling strategy measures regression
- Benchmark tests compare old vs new pipeline latency

### Risk 5: Concurrent Dictionary Memory Pressure

**Risk:** `ConcurrentDictionary` grows unbounded if many distinct spec shapes exist.

**Probability:** Low in practice — most applications have <100 distinct spec types.

**Mitigation:**
- Plan cache bounded at 2048 entries
- Compiled delegate cache bounded at 1024 with clock eviction
- `GetStats()` exposes entry count for monitoring
- Health check warns when caches exceed 80% capacity

### Risk 6: ExpressionFingerprintVisitor Correctness

**Risk:** The visitor may not visit all relevant expression nodes, causing structurally different expressions to produce the same fingerprint.

**Probability:** Low — the visitor overrides all common expression types.

**Mitigation:**
- Comprehensive unit tests with known-different expression pairs
- Default `Visit` behavior hashes the `NodeType`, providing a baseline for unhandled nodes
- Fitness function FF-051 serves as regression gate

---

## Appendix A: Type Inventory (New Files)

| File | Type | Responsibility |
|------|------|---------------|
| `QueryPlan/Enums.cs` | `QueryKind`, `ExecutionStrategy`, `MaterializationStrategy` | Enumerations |
| `QueryPlan/QueryShape.cs` | `QueryShape` (readonly record struct) | Structural fingerprint |
| `QueryPlan/QueryShapeKey.cs` | `QueryShapeKey` (readonly record struct) | Cache key |
| `QueryPlan/AggregationPlan.cs` | `AggregationPlan` (readonly record struct) | Aggregation description |
| `QueryPlan/GroupingPlan.cs` | `GroupingPlan` (readonly record struct) | Grouping description |
| `QueryPlan/QueryPlan.cs` | `QueryPlan` (sealed class) | Immutable execution blueprint |
| `QueryPlan/QueryPlanBuilder.cs` | `QueryPlanBuilder` | Plan construction + caching |
| `QueryPlan/QueryShapeExtractor.cs` | `QueryShapeExtractor` (static) | Shape extraction |
| `QueryPlan/ExpressionFingerprintVisitor.cs` | `ExpressionFingerprintVisitor` | Structural hash (replaces `ExpressionStructuralHasher`) |
| `QueryExecutionEngine.cs` | `QueryExecutionEngine` | Compilation + caching + execution |
| `Validation/ValidationMode.cs` | `ValidationMode` | Post-execution validation |
| `Validation/ValidationSamplingConfig.cs` | `ValidationSamplingConfig` | Sampling configuration |
| `Validation/IValidationStrategy.cs` | `IValidationStrategy` | Strategy interface |
| `Validation/AiSpecValidationStrategy.cs` | `AiSpecValidationStrategy` | AI-generated spec validation |
| `Validation/MigrationValidationStrategy.cs` | `MigrationValidationStrategy` | V14→V14.4 migration validation |
| `Validation/PerformanceProfilingStrategy.cs` | `PerformanceProfilingStrategy` | Execution profiling |
| Domain.Specifications: `IAggregationDescriptor.cs` | `IAggregationDescriptor<>` | Declarative aggregation |
| Domain.Specifications: `SpecCapabilitiesAttribute.cs` | `SpecCapabilitiesAttribute` | Constraint declaration |
| Domain.Specifications: `IAiGenerated.cs` | `IAiGenerated` | AI marker interface |
| Domain.Specifications: `SpecConstraintViolationException.cs` | `SpecConstraintViolationException` | Constraint violation |

**Estimated new code:** ~600 lines
**Estimated deleted code:** ~1,200 lines
**Net change:** ~-600 lines

---

## Appendix B: Decision Record

| Decision | Rationale | Alternatives Considered |
|----------|-----------|------------------------|
| `IAggregationDescriptor` (declarative) over `IAggregationSpecification.ExecuteAsync` (imperative) | Engine must own all execution for compilation, caching, and observability | Keep spec-based execution — rejected because it prevents engine optimization |
| Shape-based cache key over type-only key | Same spec type with different shapes (e.g., with/without pagination) must cache separately | Type-only key — rejected due to collision risk between shapes |
| Progressive compilation (3-tier) over binary (compiled/dynamic) | Some queries benefit from attempted compilation with dynamic fallback | Binary — rejected because it over-compiles complex queries and under-compiles simple grouped queries |
| `readonly record struct` for cache key over string key | Zero allocation, O(1) equality, no GC pressure | String keys — rejected due to allocation overhead and hash collision risk |
| Clock eviction over LRU for compiled cache | O(1) amortized, no lock contention, good enough approximation | Full LRU with linked list — rejected due to contention under high concurrency |
| `ExpressionFingerprintVisitor` with value-blind hashing over value-aware hashing | Value-aware causes cache pollution (one entry per parameter value) | Value-aware — rejected because EF.CompileQuery parameterizes automatically |
| Feature flag migration over big-bang switch | Allows production validation before committing | Big-bang — rejected due to risk |
| `SpecCapabilitiesAttribute` over runtime constraint checking | Declarative, visible at compile time, enables tooling | Runtime-only — rejected because errors surface too late |

---

*End of V14.4 Plan*
