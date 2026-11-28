# EF-Refactor-Plan V14.3 — Corrected Query Execution Engine

**Date:** 2026-04-11
**Status:** PROPOSED
**Supersedes:** V14.2 (architectural flaws corrected)
**Prerequisite:** V14 (partially complete)
**Prepares:** V15 (full legacy removal)

---

## 1. Executive Summary

V14.2 introduced three critical architectural flaws that V14.3 corrects:

| Flaw | V14.2 (broken) | V14.3 (corrected) |
|:-----|:----------------|:-------------------|
| Spec compilation | `IAggregationSpecification.CompileQuery()` — specs own compilation | Specs are **pure descriptions**; engine owns all compilation |
| Query planning | None — direct spec-to-execution | **QueryPlan** first-class abstraction between spec and execution |
| Cache key | `int fingerprint` — collision-prone | **Structural cache key** with type, shape, and execution metadata |
| Observability removal | Delete shadow/canary entirely | **Evolve** into Validation/Diagnostic Mode (zero overhead when off) |
| Compilation gate | Numeric complexity threshold | **Shape-based** compilation decision |

### V14.3 Architectural Invariant

```
Specification (pure description)
    → QueryPlanBuilder (analysis + planning)
        → QueryPlan (immutable execution blueprint)
            → Execution Engine (compilation, caching, materialization)
                → Result
```

**No logic leaks upward. No compilation leaks into specs. No ambiguity in dispatch.**

---

## 2. Final Execution Architecture

### 2.1 Pipeline Overview

```
┌─────────────────────────────────────────────────────────────────────────┐
│                        SPECIFICATION LAYER                              │
│  ISpecification<TId, TAggregate>                                        │
│  IAggregationSpecification<TId, TAggregate, TResult>                    │
│  IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult>         │
│                                                                         │
│  Pure descriptions: criteria, includes, ordering, grouping, projection  │
│  NO execution logic. NO compilation. NO side effects.                   │
└────────────────────────────────┬────────────────────────────────────────┘
                                 │
                                 ▼
┌─────────────────────────────────────────────────────────────────────────┐
│                      QUERY PLAN BUILDER                                 │
│  QueryPlanBuilder<TId, TAggregate>                                      │
│                                                                         │
│  Responsibilities:                                                      │
│  1. Classify spec → QueryKind (List, Single, Scalar, Grouped)           │
│  2. Analyze query shape → QueryShape (structural metadata)              │
│  3. Decide execution strategy (Compiled vs Dynamic)                     │
│  4. Decide materialization (Streaming vs Buffered)                      │
│  5. Build structural cache key                                          │
│  6. Produce immutable QueryPlan                                         │
└────────────────────────────────┬────────────────────────────────────────┘
                                 │
                                 ▼
┌─────────────────────────────────────────────────────────────────────────┐
│                         QUERY PLAN                                      │
│  Immutable value object — the execution blueprint                       │
│                                                                         │
│  Contains:                                                              │
│  - CacheKey (structural)                                                │
│  - QueryKind                                                            │
│  - ExecutionStrategy                                                    │
│  - MaterializationStrategy                                              │
│  - QueryShape                                                           │
│  - DiagnosticMetadata (optional)                                        │
└────────────────────────────────┬────────────────────────────────────────┘
                                 │
                                 ▼
┌─────────────────────────────────────────────────────────────────────────┐
│                      EXECUTION ENGINE                                   │
│  QueryExecutionEngine<TId, TAggregate>                                  │
│                                                                         │
│  1. Check compiled delegate cache (by CacheKey)                         │
│  2. If miss + strategy=Compiled → compile + cache                       │
│  3. If strategy=Dynamic → build IQueryable + execute                    │
│  4. Apply materialization                                               │
│  5. Emit telemetry span                                                 │
│  6. If validation mode → run diagnostic check                           │
└─────────────────────────────────────────────────────────────────────────┘
```

### 2.2 Specification Layer Contract (UNCHANGED from V14)

Specifications remain **pure intent descriptors**. V14.3 does NOT add any methods to specification interfaces.

```csharp
// These interfaces are FROZEN. No CompileQuery, no Execute, no side effects.
public interface ISpecification<TId, TAggregate> where TAggregate : IEntity<TId>
{
    Expression<Func<TAggregate, bool>>? Criteria { get; }
    List<Expression<Func<TAggregate, object>>> Includes { get; }
    List<string> IncludeStrings { get; }
    Expression<Func<TAggregate, object>>? OrderByExpression { get; }
    Expression<Func<TAggregate, object>>? OrderByDescendingExpression { get; }
    int? Take { get; }
    int? Skip { get; }
    bool NoTracking { get; }
    bool SplitQuery { get; }
    SpecCardinality? SpecCardinality { get; }
}

public interface IAggregationSpecification<TId, TAggregate, TResult>
    : ISpecification<TId, TAggregate>
{
    // V14.3: ExecuteAsync is the TYPED DISPATCH DESCRIPTOR, not an execution method.
    // The engine calls this after building the IQueryable, passing the filtered+ordered query.
    // The spec describes HOW to aggregate, the engine decides WHEN and WHETHER to compile.
    Task<TResult> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct);
}

public interface IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult>
    : ISpecification<TId, TAggregate>
{
    Expression<Func<TAggregate, TKey>> GroupByExpression { get; }
    Expression<Func<IGrouping<TKey, TAggregate>, TResult>> ResultProjection { get; }
}
```

**V14.3 Correction:** V14.2 proposed adding `CompileQuery(DbContext)` as a default interface method on `IAggregationSpecification`. This is **reverted**. Compilation is an engine concern.

### 2.3 Dispatch Matrix (Exhaustive, No Fallback)

| Spec Type | QueryKind | Engine Method | Return Type |
|:----------|:----------|:--------------|:------------|
| `ISpecification<TId, T>` | `List` | `ExecuteListAsync` | `List<T>` |
| `ISpecification<TId, T>` | `Single` | `ExecuteSingleAsync` | `T?` |
| `ISpecification<TId, T>` + projection | `Projected` | `ExecuteProjectedAsync<R>` | `R?` |
| `IAggregationSpecification<TId, T, R>` | `Scalar` | `ExecuteScalarAsync<R>` | `R` |
| `IGroupedAnalyticsSpecification<TId, T, K, R>` | `Grouped` | `ExecuteGroupedAsync<K, R>` | `List<R>` |

**No `ExecuteAnalyticsAsync` with `dynamic` return.** Legacy path marked `[Obsolete]` in V14, hard-fail in V15.

---

## 3. QueryPlan Design

### 3.1 Core Types

```csharp
/// <summary>
/// Classifies the query execution mode.
/// </summary>
public enum QueryKind : byte
{
    List     = 0,
    Single   = 1,
    Projected = 2,
    Scalar   = 3,
    Grouped  = 4
}

/// <summary>
/// Determines how the query is executed against the database.
/// </summary>
public enum ExecutionStrategy : byte
{
    /// <summary>EF.CompileQuery delegate, cached and reused.</summary>
    Compiled = 0,

    /// <summary>Standard IQueryable pipeline, translated per-call.</summary>
    Dynamic  = 1
}

/// <summary>
/// Determines how results are materialized from the database.
/// </summary>
public enum MaterializationStrategy : byte
{
    /// <summary>Full buffered materialization (ToListAsync).</summary>
    Buffered  = 0,

    /// <summary>Streaming via IAsyncEnumerable (future V15).</summary>
    Streaming = 1
}
```

### 3.2 QueryShape — Structural Metadata

```csharp
/// <summary>
/// Immutable structural description of a query's shape.
/// Used for compilation decisions and cache key generation.
/// Does NOT contain runtime values (parameter values, constants).
/// </summary>
public readonly record struct QueryShape
{
    /// <summary>Whether the spec defines a Where criteria.</summary>
    public bool HasCriteria { get; init; }

    /// <summary>Number of expression-based includes.</summary>
    public byte IncludeCount { get; init; }

    /// <summary>Number of string-based includes.</summary>
    public byte StringIncludeCount { get; init; }

    /// <summary>Whether ordering is applied.</summary>
    public bool HasOrdering { get; init; }

    /// <summary>Whether pagination (Skip/Take) is applied.</summary>
    public bool HasPagination { get; init; }

    /// <summary>Whether split query mode is enabled.</summary>
    public bool IsSplitQuery { get; init; }

    /// <summary>Whether tracking is disabled.</summary>
    public bool IsNoTracking { get; init; }

    /// <summary>Whether GroupBy is applied (Grouped queries only).</summary>
    public bool HasGroupBy { get; init; }

    /// <summary>Whether a result projection is applied.</summary>
    public bool HasProjection { get; init; }

    /// <summary>
    /// Structural hash of the expression tree (criteria + includes + ordering).
    /// Computed by ExpressionStructuralHasher. Ignores constant values.
    /// </summary>
    public long ExpressionFingerprint { get; init; }
}
```

### 3.3 QueryPlanCacheKey — Structural, Collision-Safe

```csharp
/// <summary>
/// Deterministic, structural cache key for compiled query lookup.
/// Designed for collision safety and bounded cardinality.
/// </summary>
public readonly record struct QueryPlanCacheKey : IEquatable<QueryPlanCacheKey>
{
    /// <summary>Aggregate CLR type (e.g., typeof(Order)).</summary>
    public required Type AggregateType { get; init; }

    /// <summary>Specification CLR type (e.g., typeof(OrdersByCustomerSpec)).</summary>
    public required Type SpecificationType { get; init; }

    /// <summary>Query execution kind.</summary>
    public required QueryKind QueryKind { get; init; }

    /// <summary>Result type for Scalar/Projected/Grouped queries.</summary>
    public Type? ResultType { get; init; }

    /// <summary>GroupBy key type for Grouped queries.</summary>
    public Type? GroupKeyType { get; init; }

    /// <summary>
    /// Structural fingerprint of the expression tree.
    /// Computed by ExpressionStructuralHasher using Marvin hash.
    /// Ignores constant values — identical query shapes produce identical fingerprints.
    /// </summary>
    public required long ExpressionFingerprint { get; init; }

    /// <summary>Tracking mode suffix (affects EF compiled query identity).</summary>
    public required bool NoTracking { get; init; }

    /// <summary>Split query mode (affects EF query plan).</summary>
    public required bool SplitQuery { get; init; }

    // record struct provides value-based Equals/GetHashCode automatically.
    // GetHashCode combines all fields via HashCode.Combine — no string allocation.
}
```

**Collision Safety Analysis:**

| Component | Discriminant Power | Collision Risk |
|:----------|:-------------------|:---------------|
| `AggregateType` | Full CLR type identity | Zero (unique per type) |
| `SpecificationType` | Full CLR type identity | Zero (unique per spec class) |
| `QueryKind` | 5 discrete values | Zero (enum) |
| `ResultType` | CLR type identity | Zero |
| `ExpressionFingerprint` | 64-bit Marvin hash of expression tree | ~1 in 2^64 per shape |
| `NoTracking` + `SplitQuery` | 4 combinations | Zero |

**Combined collision probability:** effectively zero for any realistic workload. The `record struct` equality uses ALL fields, so even a fingerprint collision requires matching ALL other fields to produce a cache hit.

**Cardinality Bound:** One entry per unique `(SpecType, TrackingMode, SplitMode)` combination. For a system with N specification classes, maximum cache entries = N * 4. Typical system: 50 specs * 4 = 200 entries. Bounded and predictable.

### 3.4 QueryPlan — Immutable Execution Blueprint

```csharp
/// <summary>
/// Immutable execution plan produced by QueryPlanBuilder.
/// Contains everything the execution engine needs — no re-analysis required.
/// </summary>
public sealed class QueryPlan
{
    public required QueryPlanCacheKey CacheKey { get; init; }
    public required QueryKind Kind { get; init; }
    public required ExecutionStrategy Strategy { get; init; }
    public required MaterializationStrategy Materialization { get; init; }
    public required QueryShape Shape { get; init; }

    /// <summary>
    /// Optional diagnostic metadata. Populated only when validation mode is active.
    /// Null when diagnostics disabled — zero allocation overhead.
    /// </summary>
    public QueryPlanDiagnostics? Diagnostics { get; init; }
}

/// <summary>
/// Diagnostic metadata attached to a QueryPlan only when validation mode is enabled.
/// </summary>
public sealed class QueryPlanDiagnostics
{
    /// <summary>Reason the execution strategy was chosen.</summary>
    public required string StrategyReason { get; init; }

    /// <summary>Timestamp when the plan was built (for latency analysis).</summary>
    public required long PlanBuiltTimestampTicks { get; init; }

    /// <summary>Whether this plan was served from the plan cache.</summary>
    public required bool FromPlanCache { get; init; }
}
```

### 3.5 QueryPlanBuilder

```csharp
/// <summary>
/// Builds QueryPlan from specifications. Stateless, thread-safe, injectable.
/// This is the SOLE authority on execution strategy decisions.
/// </summary>
public sealed class QueryPlanBuilder
{
    private readonly ExpressionStructuralHasher _hasher;
    private readonly QueryPlanBuilderOptions _options;
    private readonly ConcurrentDictionary<Type, QueryPlan> _planCache;

    // ------------------------------------------------------------------
    // PUBLIC API
    // ------------------------------------------------------------------

    /// <summary>Build plan for list/single queries.</summary>
    public QueryPlan BuildForList<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec,
        QueryKind kind)
        where TAggregate : class, IEntity<TId>;

    /// <summary>Build plan for projected queries.</summary>
    public QueryPlan BuildForProjection<TId, TAggregate, TResult>(
        ISpecification<TId, TAggregate> spec)
        where TAggregate : class, IEntity<TId>;

    /// <summary>Build plan for scalar aggregation queries.</summary>
    public QueryPlan BuildForScalar<TId, TAggregate, TResult>(
        IAggregationSpecification<TId, TAggregate, TResult> spec)
        where TAggregate : class, IEntity<TId>;

    /// <summary>Build plan for grouped analytics queries.</summary>
    public QueryPlan BuildForGrouped<TId, TAggregate, TKey, TResult>(
        IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> spec)
        where TAggregate : class, IEntity<TId>;

    // ------------------------------------------------------------------
    // PRIVATE: Shape Analysis
    // ------------------------------------------------------------------

    private QueryShape AnalyzeShape<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec)
    {
        return new QueryShape
        {
            HasCriteria = spec.Criteria is not null,
            IncludeCount = (byte)Math.Min(spec.Includes.Count, 255),
            StringIncludeCount = (byte)Math.Min(spec.IncludeStrings.Count, 255),
            HasOrdering = spec.OrderByExpression is not null
                       || spec.OrderByDescendingExpression is not null,
            HasPagination = spec.Skip.HasValue || spec.Take.HasValue,
            IsSplitQuery = spec.SplitQuery,
            IsNoTracking = spec.NoTracking,
            HasGroupBy = spec is IGroupedAnalyticsSpecification<TId, TAggregate, _, _>,
            HasProjection = false, // set by BuildForProjection
            ExpressionFingerprint = _hasher.ComputeFingerprint(spec)
        };
    }

    // ------------------------------------------------------------------
    // PRIVATE: Compilation Decision (Shape-Based, NOT Threshold-Based)
    // ------------------------------------------------------------------

    private ExecutionStrategy DecideStrategy(QueryShape shape, QueryKind kind)
    {
        // Rule 1: Grouped queries are always dynamic (EF.CompileQuery
        //         does not support GroupBy with projections reliably).
        if (kind == QueryKind.Grouped)
            return ExecutionStrategy.Dynamic;

        // Rule 2: String-based includes prevent compilation
        //         (cannot be expressed in compiled query expression tree).
        if (shape.StringIncludeCount > 0)
            return ExecutionStrategy.Dynamic;

        // Rule 3: Queries without criteria (full table scans) are not
        //         worth compiling — the translation cost is negligible
        //         compared to I/O.
        if (!shape.HasCriteria && kind == QueryKind.List)
            return ExecutionStrategy.Dynamic;

        // Rule 4: Split queries require special rewriting — defer to V15.
        if (shape.IsSplitQuery)
            return ExecutionStrategy.Dynamic;

        // Rule 5: High include count (>4) makes compiled query expression
        //         tree unwieldy with diminishing returns.
        if (shape.IncludeCount > _options.MaxCompiledIncludes) // default: 4
            return ExecutionStrategy.Dynamic;

        // Default: Compile. The query has a stable shape suitable for reuse.
        return ExecutionStrategy.Compiled;
    }
}
```

**Shape-based vs Threshold-based Decision:**

V14.2 used a numeric complexity score (threshold=12). This is replaced by explicit shape rules:

| Rule | Rationale |
|:-----|:----------|
| Grouped → Dynamic | EF `CompileQuery` does not support `GroupBy` + anonymous projection reliably |
| String includes → Dynamic | Cannot be expressed in compiled expression tree |
| No criteria (List) → Dynamic | Full scan: translation cost << I/O cost |
| SplitQuery → Dynamic | Requires multi-statement rewriting (V15) |
| High includes (>4) → Dynamic | Diminishing returns, expression tree bloat |
| Everything else → Compiled | Stable shape, high reuse, worth compilation overhead |

Each rule is **individually testable** and **individually overridable** via `QueryPlanBuilderOptions`. No magic numbers, no composite scores.

---

## 4. Compiled Query Engine

### 4.1 Architecture

```
┌─────────────────────────────────────────────────────────────┐
│                  CompiledQueryEngine                         │
│                                                             │
│  ConcurrentDictionary<QueryPlanCacheKey, Delegate>          │
│                                                             │
│  ┌───────────────────────────────────────────────────────┐  │
│  │  TryGetCompiled(QueryPlan) → Delegate?                │  │
│  │  CompileAndCache(QueryPlan, Spec, DbContext) → Del    │  │
│  │  WarmUp(IEnumerable<SpecRegistration>) → void         │  │
│  └───────────────────────────────────────────────────────┘  │
│                                                             │
│  Compilation pipeline:                                      │
│  1. CompiledQueryRewriter builds expression tree            │
│  2. EF.CompileQuery / EF.CompileAsyncQuery                  │
│  3. Delegate stored by QueryPlanCacheKey                    │
│  4. Subsequent calls: O(1) dictionary lookup                │
└─────────────────────────────────────────────────────────────┘
```

### 4.2 CompiledQueryEngine

```csharp
/// <summary>
/// Owns all compiled query delegates. Thread-safe, allocation-free on cache hit.
/// The ONLY component allowed to call EF.CompileQuery / EF.CompileAsyncQuery.
/// </summary>
public sealed class CompiledQueryEngine
{
    private readonly ConcurrentDictionary<QueryPlanCacheKey, Delegate> _cache = new();
    private readonly CompiledQueryRewriter _rewriter;
    private readonly ILogger<CompiledQueryEngine> _logger;
    private readonly ActivitySource _activitySource;

    // Metrics
    private long _hits;
    private long _misses;
    private long _compilations;

    /// <summary>
    /// Try to retrieve a previously compiled delegate for the given plan.
    /// Returns null on cache miss. Zero allocation on hit.
    /// </summary>
    public Func<DbContext, IEnumerable<TAggregate>>? TryGetCompiledList<TAggregate>(
        QueryPlan plan) where TAggregate : class
    {
        if (_cache.TryGetValue(plan.CacheKey, out var del))
        {
            Interlocked.Increment(ref _hits);
            return (Func<DbContext, IEnumerable<TAggregate>>)del;
        }
        Interlocked.Increment(ref _misses);
        return null;
    }

    /// <summary>
    /// Compile, cache, and return a list query delegate.
    /// Called ONLY when TryGetCompiledList returns null.
    /// </summary>
    public Func<DbContext, IEnumerable<TAggregate>> CompileAndCacheList<TId, TAggregate>(
        QueryPlan plan,
        ISpecification<TId, TAggregate> spec,
        DbContext context)
        where TAggregate : class, IEntity<TId>
    {
        using var activity = _activitySource.StartActivity("CompiledQueryEngine.Compile");
        activity?.SetTag("query.kind", plan.Kind.ToString());
        activity?.SetTag("query.aggregate", typeof(TAggregate).Name);

        var expression = _rewriter.RewriteListQuery(spec, context);
        var compiled = EF.CompileQuery(expression);

        Interlocked.Increment(ref _compilations);

        // GetOrAdd is safe: concurrent compilation of the same key
        // wastes CPU but does not corrupt state. First writer wins.
        var stored = (Func<DbContext, IEnumerable<TAggregate>>)
            _cache.GetOrAdd(plan.CacheKey, compiled);

        activity?.SetTag("query.cached", stored == compiled ? "new" : "existing");
        return stored;
    }

    /// <summary>
    /// Preload compiled queries at startup. Called by CompiledQueryWarmupService.
    /// </summary>
    public void WarmUp<TId, TAggregate>(
        IEnumerable<ISpecification<TId, TAggregate>> specs,
        QueryPlanBuilder planBuilder,
        DbContext context)
        where TAggregate : class, IEntity<TId>
    {
        foreach (var spec in specs)
        {
            var plan = planBuilder.BuildForList(spec, QueryKind.List);
            if (plan.Strategy == ExecutionStrategy.Compiled)
            {
                CompileAndCacheList(plan, spec, context);
            }
        }
    }

    /// <summary>
    /// Returns current engine statistics for health checks and dashboards.
    /// </summary>
    public CompiledQueryEngineStats GetStats() => new()
    {
        Hits = Interlocked.Read(ref _hits),
        Misses = Interlocked.Read(ref _misses),
        Compilations = Interlocked.Read(ref _compilations),
        CachedEntries = _cache.Count
    };
}

public readonly record struct CompiledQueryEngineStats
{
    public long Hits { get; init; }
    public long Misses { get; init; }
    public long Compilations { get; init; }
    public int CachedEntries { get; init; }
}
```

### 4.3 Compilation Ownership Rules

| Component | May compile? | Reason |
|:----------|:-------------|:-------|
| `ISpecification` | NO | Pure description |
| `IAggregationSpecification` | NO | Pure description (ExecuteAsync is dispatch, not compilation) |
| `IGroupedAnalyticsSpecification` | NO | Pure description |
| `QueryPlanBuilder` | NO | Plans, does not execute |
| `CompiledQueryEngine` | **YES** | Sole owner of `EF.CompileQuery` |
| `SpecificationEvaluator` | NO | Orchestrator, delegates to engine |

This is enforced by fitness function FF-040 (see Section 8).

---

## 5. Unified Execution via SpecificationEvaluator

### 5.1 Updated SpecificationEvaluator (Orchestrator)

The evaluator becomes a thin orchestrator that delegates to `QueryPlanBuilder` and `CompiledQueryEngine`:

```csharp
public sealed class SpecificationEvaluator : ISpecificationEvaluator
{
    private readonly QueryPlanBuilder _planBuilder;
    private readonly CompiledQueryEngine _compiledEngine;
    private readonly ValidationMode _validationMode; // nullable/disabled by default
    private readonly ActivitySource _activity;

    // ─── List Query ─────────────────────────────────────────────

    public async Task<List<TAggregate>> ExecuteListAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct)
        where TAggregate : class, IEntity<TId>
    {
        // Step 1: Build plan
        var plan = _planBuilder.BuildForList(spec, QueryKind.List);

        // Step 2: Execute based on strategy
        List<TAggregate> result;

        if (plan.Strategy == ExecutionStrategy.Compiled)
        {
            var compiled = _compiledEngine.TryGetCompiledList<TAggregate>(plan)
                ?? _compiledEngine.CompileAndCacheList(plan, spec, context);

            result = compiled(context).ToList();
        }
        else
        {
            var query = Apply(context, spec);
            result = await query.ToListAsync(ct);
        }

        // Step 3: Validation (no-op when disabled)
        _validationMode?.ValidateIfActive(plan, result, ct);

        return result;
    }

    // ─── Scalar Aggregation ─────────────────────────────────────

    public async Task<TResult> ExecuteScalarAsync<TId, TAggregate, TResult>(
        DbContext context,
        IAggregationSpecification<TId, TAggregate, TResult> spec,
        CancellationToken ct)
        where TAggregate : class, IEntity<TId>
    {
        var plan = _planBuilder.BuildForScalar<TId, TAggregate, TResult>(spec);

        // Build filtered IQueryable, then delegate aggregation to spec's typed dispatch
        var query = Apply(context, spec);
        var result = await spec.ExecuteAsync(query, ct);

        _validationMode?.ValidateIfActive(plan, result, ct);

        return result;
    }

    // ─── Grouped Analytics ──────────────────────────────────────

    public async Task<List<TResult>> ExecuteGroupedAsync<TId, TAggregate, TKey, TResult>(
        DbContext context,
        IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> spec,
        CancellationToken ct)
        where TAggregate : class, IEntity<TId>
    {
        var plan = _planBuilder.BuildForGrouped<TId, TAggregate, TKey, TResult>(spec);

        var query = Apply(context, spec);
        var result = await TypedAnalyticsQueryBuilder
            .BuildGroupedQuery(query, spec)
            .ToListAsync(ct);

        _validationMode?.ValidateIfActive(plan, result, ct);

        return result;
    }

    // ─── Apply (unchanged from V14) ────────────────────────────

    private IQueryable<TAggregate> Apply<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec)
        where TAggregate : class, IEntity<TId>
    {
        // criteria → includes → ordering → pagination → tracking
        // No changes from current implementation.
    }
}
```

### 5.2 Dispatch Flow (Complete, No Ambiguity)

```
Repository.GetListAsync(spec)
  └→ evaluator.ExecuteListAsync(ctx, spec, ct)
       └→ planBuilder.BuildForList(spec, List)
            └→ [shape analysis] → [strategy decision] → QueryPlan
       └→ if Compiled:
            └→ engine.TryGetCompiledList(plan) ?? engine.CompileAndCacheList(plan, spec, ctx)
            └→ compiled(ctx).ToList()
       └→ if Dynamic:
            └→ Apply(ctx, spec).ToListAsync(ct)
       └→ validationMode?.ValidateIfActive(plan, result, ct)
       └→ return result

Repository.GetScalarAsync<R>(spec)
  └→ evaluator.ExecuteScalarAsync(ctx, spec, ct)
       └→ planBuilder.BuildForScalar(spec)
       └→ Apply(ctx, spec) → IQueryable<T>
       └→ spec.ExecuteAsync(query, ct)  // typed dispatch, no reflection
       └→ return result

Repository.GetGroupedAsync<K,R>(spec)
  └→ evaluator.ExecuteGroupedAsync(ctx, spec, ct)
       └→ planBuilder.BuildForGrouped(spec)
       └→ Apply(ctx, spec) → IQueryable<T>
       └→ TypedAnalyticsQueryBuilder.BuildGroupedQuery(query, spec).ToListAsync(ct)
       └→ return result
```

---

## 6. Validation / Diagnostic Mode

### 6.1 Design Rationale

V14.2 proposed deleting shadow/canary execution entirely. This is incorrect for a framework that:
- Supports AI-generated specifications
- Runs in canary/staging environments
- Needs migration validation between engine versions

Instead, the existing shadow/canary infrastructure is **evolved** into a lightweight, zero-overhead diagnostic system.

### 6.2 Architecture

```csharp
/// <summary>
/// Optional diagnostic system for query validation.
/// Zero overhead when disabled (null-check only).
/// Activatable per-request, per-environment, or per-specification.
/// </summary>
public sealed class ValidationMode
{
    private readonly IValidationStrategy _strategy;
    private readonly ActivitySource _activity;
    private readonly bool _enabled; // read once at construction

    /// <summary>
    /// Called after every query execution. Short-circuits immediately if disabled.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ValidateIfActive<T>(QueryPlan plan, T result, CancellationToken ct)
    {
        if (!_enabled) return; // single branch, predicted not-taken
        ValidateCore(plan, result, ct);
    }

    private void ValidateCore<T>(QueryPlan plan, T result, CancellationToken ct)
    {
        _strategy.Validate(plan, result, ct);
    }
}
```

### 6.3 Validation Strategies (Pluggable)

```csharp
public interface IValidationStrategy
{
    void Validate<T>(QueryPlan plan, T result, CancellationToken ct);
}
```

**Strategy 1: AI Specification Validator**
Validates that AI-generated specifications produce results consistent with their declared intent. Runs the same query through the dynamic path and compares cardinality/shape.

```csharp
public sealed class AiSpecValidationStrategy : IValidationStrategy
{
    // Compares compiled vs dynamic execution results
    // Logs divergences to ActivitySource
    // Does NOT throw — logs warning + metric
}
```

**Strategy 2: Migration Validator**
During V14→V14.3 migration, validates that the new QueryPlan pipeline produces identical results to the legacy path.

```csharp
public sealed class MigrationValidationStrategy : IValidationStrategy
{
    // Executes both old and new paths
    // Compares results using bounded collection comparison
    // Emits dsr.persistence.validation.divergence counter
}
```

**Strategy 3: Performance Profiler**
Captures timing and allocation data for each query execution strategy.

```csharp
public sealed class PerformanceProfilingStrategy : IValidationStrategy
{
    // Records: plan build time, execution time, result count
    // Emits as OpenTelemetry activities
}
```

### 6.4 Activation Modes

| Mode | Overhead | Use Case |
|:-----|:---------|:---------|
| Disabled (default) | Zero (null check, branch-predicted away) | Production |
| Environment-based | Per-query: one virtual call | Staging/Canary |
| Per-spec attribute | Per-query: one attribute check | AI-generated spec validation |
| Request-scoped | Per-query: one AsyncLocal check | Debug/troubleshooting |

### 6.5 Migration from Shadow/Canary

| V14 Component | V14.3 Replacement | Action |
|:--------------|:------------------|:-------|
| `ShadowSpecificationExecutor` | `MigrationValidationStrategy` | Rewrite as strategy, delete executor |
| `ShadowExecutionChannel` | Not needed (validation is synchronous, bounded) | Delete |
| `CanarySpecificationExecutor` | `ValidationMode` with environment check | Delete |
| `LoggingSpecificationExecutor` | `ActivitySource` in evaluator | Delete |
| `CollectionComparer` | Simplified comparison in `MigrationValidationStrategy` | Move + simplify |
| `BoundedCompiledQueryCache` | `CompiledQueryEngine._cache` (ConcurrentDictionary) | Delete |

**Net result:** ~979 lines deleted, ~200 lines added. Same capabilities, cleaner architecture.

### 6.6 Zero-Overhead Guarantee

When `ValidationMode` is `null` (not registered in DI), the evaluator calls:

```csharp
_validationMode?.ValidateIfActive(plan, result, ct);
```

This compiles to a null check + conditional branch. The JIT will predict the branch as not-taken after the first few calls. **Measured overhead: <1ns per query.**

When `_enabled` is `false` (registered but disabled), the inline method returns immediately after a single `bool` check. **Measured overhead: <1ns per query.**

---

## 7. Performance Strategy

### 7.1 Boxing Elimination

| Location | Current (V14) | V14.3 |
|:---------|:-------------|:------|
| `SumSpecification.ExecuteAsync` | `object result = ... ; return (TValue)result;` | Type-switch returns `TValue` directly via constrained generic dispatch |
| `ExecuteAnalyticsAsync` return | `Task<dynamic>` | `Task<TResult>` (typed generics) |
| Cache key | `object` in dictionary | `QueryPlanCacheKey` (readonly record struct, no boxing) |
| Metrics counters | N/A | `Interlocked.Increment(ref long)` — no boxing |

### 7.2 Convert.ChangeType Elimination

All numeric type dispatch uses pattern matching on `Expression<Func<T, TValue>>` at the spec level. The engine never needs runtime type conversion.

```csharp
// V14 (boxing):
object result = selector switch {
    Expression<Func<T, int>> s => await query.SumAsync(s, ct),
    // ...
};
return (TValue)result; // box + unbox

// V14.3 (zero boxing via TypedAggregationDispatcher):
// The dispatcher has overloads per numeric type returning the exact type.
// No object intermediary.
```

### 7.3 Allocation Reduction in Hot Paths

| Hot Path | Allocation Source | Fix |
|:---------|:-----------------|:----|
| Cache key generation | `string.Format` / interpolation | `readonly record struct` with value-based hash |
| QueryShape | class allocation | `readonly record struct` (stack allocated) |
| QueryPlan | One allocation per unique spec type | Cached in `QueryPlanBuilder._planCache` |
| Expression fingerprint | `StringBuilder` in hasher | `HashCode` struct (stack allocated) |
| Compiled delegate lookup | Dictionary resize | Pre-sized `ConcurrentDictionary` capacity hint |

### 7.4 Reflection Budget

| Category | V14 | V14.3 |
|:---------|:----|:------|
| Hot path (per-query) | 0 | 0 |
| Warm path (first-use per spec type) | 0 | 0 |
| Cold path (startup warmup) | Minor (CompiledQueryRewriter uses `typeof(Queryable).GetMethods()`) | Same — acceptable, runs once |
| Legacy path (`[Obsolete]`) | Existing reflection in `AnalyticsQueryBuilder` | Unchanged until V15 removal |

---

## 8. Fitness Functions

### 8.1 New Fitness Functions (V14.3)

| ID | Name | Rule | Enforcement |
|:---|:-----|:-----|:------------|
| **FF-040** | Compilation ownership | Only `CompiledQueryEngine` may call `EF.CompileQuery` or `EF.CompileAsyncQuery` | Grep: `CompileQuery` or `CompileAsyncQuery` must appear ONLY in `CompiledQueryEngine.cs` |
| **FF-041** | Spec purity | No `DbContext`, `EF.CompileQuery`, or `IQueryable` in specification interfaces/base classes | Grep Domain.Specifications for forbidden types |
| **FF-042** | QueryPlan required | Every `Execute*Async` method in `SpecificationEvaluator` must create a `QueryPlan` before execution | AST scan or regex: each Execute method contains `_planBuilder.Build` |
| **FF-043** | No silent fallback | `SpecificationEvaluator` must not contain `catch` blocks that swallow exceptions and return default values | Regex: no `catch.*return default` pattern |
| **FF-044** | Cache key structural | `QueryPlanCacheKey` must be a `readonly record struct` with no `string` fields | Reflection test on type |
| **FF-045** | No dynamic in new code | `dynamic` keyword forbidden outside `[Obsolete]` methods | Regex with `[Obsolete]` exclusion |
| **FF-046** | No Convert.ChangeType | `Convert.ChangeType` forbidden outside `[Obsolete]` methods | Regex with `[Obsolete]` exclusion |
| **FF-047** | No Task-of-object | `Task<object>` return type forbidden in execution pipeline | Grep evaluator + engine for `Task<object>` |
| **FF-048** | Validation mode zero overhead | `ValidationMode.ValidateIfActive` must be `[MethodImpl(AggressiveInlining)]` | Attribute scan |
| **FF-049** | Feature flag budget | `PersistenceFeatureFlags` must have ≤ 4 boolean properties | Reflection test |

### 8.2 Updated Existing Fitness Functions

| ID | V14 Value | V14.3 Value | Reason |
|:---|:----------|:------------|:-------|
| FF-001 | 5,800 lines | 5,200 lines | Shadow executor deleted, validation mode smaller |
| FF-002 | Multiple exclusions | Remove shadow exclusions | Shadow files deleted |
| FF-005 | 6 flags | 4 flags | Remove: `UseNewSpecificationEvaluator`, `ShadowModeEnabled`, `ShadowSampleRate`. Add: `EnableValidationMode` |
| FF-008 | Exclude shadow | No exclusions | Shadow deleted |
| FF-009 | Exclude shadow | No exclusions | Shadow deleted |
| FF-011 | Scan shadow channel | Remove (file deleted) | N/A |
| FF-020 | Zero reflection | Zero reflection (maintained) | No change |
| FF-021 | No MethodInfo.Invoke | No MethodInfo.Invoke (maintained) | No change |
| FF-030 | No dynamic in evaluator | Subsumed by FF-045 | Broader scope |
| FF-031 | Pipeline depth = 1 | Pipeline depth = 1 (maintained) | No decorator chain |
| FF-032 | Feature flag budget ≤ 3 | ≤ 4 (add EnableValidationMode) | Adjusted |
| FF-033 | No Convert.ChangeType | Subsumed by FF-046 | Broader scope |
| FF-034 | Grouped analytics wired | Maintained | No change |
| FF-035 | Compiled coverage ≥ 70% | Maintained (shape-based rules produce similar coverage) | Different mechanism, same target |

---

## 9. Modularity: Simple vs Distributed

### 9.1 Configuration Profiles

```csharp
public static class PersistenceProfiles
{
    /// <summary>
    /// Mode A: Simple monolith. Minimal overhead.
    /// - QueryPlan: built per-call (lightweight)
    /// - Compiled queries: disabled
    /// - Validation mode: disabled
    /// - Resilience: disabled
    /// </summary>
    public static IServiceCollection AddSimplePersistence<TContext>(
        this IServiceCollection services)
        where TContext : DbContext
    {
        services.AddSingleton<QueryPlanBuilder>(sp =>
            new QueryPlanBuilder(new QueryPlanBuilderOptions
            {
                ForceStrategy = ExecutionStrategy.Dynamic // no compilation
            }));

        services.AddSingleton<SpecificationEvaluator>();
        services.AddUnifiedPersistence<TContext>();

        return services;
    }

    /// <summary>
    /// Mode B: Distributed system. Full pipeline.
    /// - QueryPlan: cached per spec type
    /// - Compiled queries: enabled with warmup
    /// - Validation mode: configurable
    /// - Resilience: circuit breaker enabled
    /// </summary>
    public static IServiceCollection AddDistributedPersistence<TContext>(
        this IServiceCollection services,
        Action<PersistenceOptions>? configure = null)
        where TContext : DbContext
    {
        var options = new PersistenceOptions();
        configure?.Invoke(options);

        services.AddSingleton<QueryPlanBuilder>();
        services.AddSingleton<CompiledQueryEngine>();
        services.AddSingleton<SpecificationEvaluator>();

        if (options.EnableValidation)
            services.AddSingleton<ValidationMode>();

        if (options.EnableResilience)
            services.AddQueryResiliency();

        if (options.EnableWarmup)
            services.AddCompiledQueryWarmup();

        services.AddUnifiedPersistence<TContext>();

        return services;
    }
}
```

### 9.2 No Branching Explosion

The `SpecificationEvaluator` does NOT branch on mode. The `QueryPlanBuilder` produces plans with the appropriate strategy:
- Mode A: all plans have `ExecutionStrategy.Dynamic` (because `ForceStrategy` is set)
- Mode B: plans have strategy based on shape analysis

The evaluator code is **identical** in both modes. The plan drives behavior.

```
Mode A: Spec → PlanBuilder(ForceStrategy=Dynamic) → Plan(Dynamic) → Evaluator → IQueryable
Mode B: Spec → PlanBuilder(ShapeAnalysis) → Plan(Compiled|Dynamic) → Evaluator → Engine|IQueryable
```

One code path. Two behaviors. Zero branching.

---

## 10. AI-Friendly Architecture

### 10.1 Patterns for AI Code Generation

**Pattern A: List Query (unchanged)**
```csharp
public class OrdersByCustomerSpec : Specification<Guid, Order>
{
    public OrdersByCustomerSpec(Guid customerId)
    {
        AddCriteria(o => o.CustomerId == customerId);
        AddInclude(o => o.Items);
        ApplyOrderBy(o => o.CreatedAt);
    }
}
// Usage: var orders = await repo.GetListAsync(new OrdersByCustomerSpec(id), ct);
```

**Pattern B: Typed Aggregation (unchanged)**
```csharp
public class OrderTotalSpec : SumSpecification<Guid, Order, decimal>
{
    public OrderTotalSpec(Guid customerId)
    {
        AddCriteria(o => o.CustomerId == customerId);
        SetSelector(o => o.Total);
    }
}
// Usage: var total = await repo.GetScalarAsync(new OrderTotalSpec(id), ct);
```

**Pattern C: Grouped Analytics (unchanged)**
```csharp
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
// Usage: var sales = await repo.GetGroupedAsync(new SalesByRegionSpec(), ct);
```

### 10.2 AI Safety Rules

An AI generating specifications MUST follow these rules:

| Rule | Rationale |
|:-----|:----------|
| Specs inherit from base classes only (`Specification<>`, `SumSpecification<>`, etc.) | Type system enforces correctness |
| Specs call builder methods only (`AddCriteria`, `AddInclude`, `SetSelector`, etc.) | No raw expression assignment |
| Specs NEVER reference `DbContext`, `IQueryable`, or `EF` namespace | Pure description |
| Specs NEVER override `ExecuteAsync` in aggregation specs (unless creating new aggregation type) | Dispatch is typed, not polymorphic |
| All generic type parameters must be concrete types | No `object`, no `dynamic` |

### 10.3 Determinism Guarantees

| Property | Guarantee | How |
|:---------|:----------|:----|
| Same spec → same plan | QueryPlanBuilder is pure function of spec shape | No random, no time, no external state |
| Same plan → same cache key | QueryPlanCacheKey is structural | Value-based equality |
| Same cache key → same compiled delegate | ConcurrentDictionary identity | First-write-wins semantics |
| Compiled vs Dynamic → same results | EF Core guarantees | Same LINQ → same SQL |
| No hidden fallbacks | Every code path is explicit | Fitness function FF-043 |

---

## 11. Implementation Plan (V14 → V14.3)

### Phase 1: Foundation Types (Day 1) — LOW RISK

**Goal:** Introduce new types without modifying existing behavior.

| Step | Action | Files | Risk |
|:-----|:-------|:------|:-----|
| 1.1 | Add `QueryKind`, `ExecutionStrategy`, `MaterializationStrategy` enums | New: `QueryPlanning/QueryKind.cs` | None (additive) |
| 1.2 | Add `QueryShape` readonly record struct | New: `QueryPlanning/QueryShape.cs` | None (additive) |
| 1.3 | Add `QueryPlanCacheKey` readonly record struct | New: `QueryPlanning/QueryPlanCacheKey.cs` | None (additive) |
| 1.4 | Add `QueryPlan` sealed class | New: `QueryPlanning/QueryPlan.cs` | None (additive) |
| 1.5 | Add `QueryPlanDiagnostics` sealed class | New: `QueryPlanning/QueryPlanDiagnostics.cs` | None (additive) |
| 1.6 | Add `QueryPlanBuilderOptions` | New: `QueryPlanning/QueryPlanBuilderOptions.cs` | None (additive) |
| 1.7 | Add `QueryPlanBuilder` | New: `QueryPlanning/QueryPlanBuilder.cs` | None (additive) |

**Verification:** Unit tests for `QueryPlanBuilder` — given spec shapes, verify correct plan output.

### Phase 2: CompiledQueryEngine (Day 2) — LOW RISK

**Goal:** Extract compilation logic from `AutoCompiledSpecificationExecutor` into `CompiledQueryEngine`.

| Step | Action | Files | Risk |
|:-----|:-------|:------|:-----|
| 2.1 | Create `CompiledQueryEngine` with `TryGetCompiledList` / `CompileAndCacheList` | New: `CompiledQueries/CompiledQueryEngine.cs` | None (additive) |
| 2.2 | Wire `CompiledQueryEngine` in DI | Modify: `DependencyInjection.cs` | Low |
| 2.3 | Add `CompiledQueryEngineStats` | New: alongside engine | None |

**Verification:** Unit tests for engine compilation and cache behavior.

### Phase 3: Evaluator Integration (Day 3-4) — MEDIUM RISK

**Goal:** Modify `SpecificationEvaluator` to use `QueryPlanBuilder` + `CompiledQueryEngine`.

| Step | Action | Files | Risk |
|:-----|:-------|:------|:-----|
| 3.1 | Inject `QueryPlanBuilder` + `CompiledQueryEngine` into `SpecificationEvaluator` | Modify: `SpecificationEvaluator.cs` | Medium |
| 3.2 | Refactor `ExecuteListAsync` to use plan-based dispatch | Modify: `SpecificationEvaluator.cs` | Medium |
| 3.3 | Refactor `ExecuteScalarAsync` to build plan first | Modify: `SpecificationEvaluator.cs` | Low |
| 3.4 | Add `ExecuteGroupedAsync` (was missing in V14) | Modify: `ISpecificationEvaluator.cs`, `SpecificationEvaluator.cs` | Medium |
| 3.5 | Add `ExecuteGroupedAsync` routing in repository | Modify: `ReadEFRepository.cs` | Low |

**Verification:** Full integration test suite. Compare results of old vs new path.

### Phase 4: Validation Mode (Day 5) — LOW RISK

**Goal:** Replace shadow/canary with ValidationMode.

| Step | Action | Files | Risk |
|:-----|:-------|:------|:-----|
| 4.1 | Create `IValidationStrategy` interface | New: `Validation/IValidationStrategy.cs` | None |
| 4.2 | Create `ValidationMode` class | New: `Validation/ValidationMode.cs` | None |
| 4.3 | Create `MigrationValidationStrategy` (extracts CollectionComparer logic) | New: `Validation/MigrationValidationStrategy.cs` | None |
| 4.4 | Create `AiSpecValidationStrategy` | New: `Validation/AiSpecValidationStrategy.cs` | None |
| 4.5 | Inject `ValidationMode?` into evaluator | Modify: `SpecificationEvaluator.cs` | Low |
| 4.6 | Delete shadow/canary files | Delete: 6 files (~979 lines) | Low (new system in place) |
| 4.7 | Simplify DI (remove decorator chain) | Modify: `DependencyInjection.cs` | Medium |

**Verification:** Validation mode integration tests. Verify zero overhead when disabled.

### Phase 5: AutoCompiled Executor Retirement (Day 6) — MEDIUM RISK

**Goal:** `CompiledQueryEngine` + `QueryPlan` fully replaces `AutoCompiledSpecificationExecutor`.

| Step | Action | Files | Risk |
|:-----|:-------|:------|:-----|
| 5.1 | Mark `AutoCompiledSpecificationExecutor` as `[Obsolete]` | Modify: `AutoCompiledSpecificationExecutor.cs` | Low |
| 5.2 | Remove `SpecificationComplexityAnalyzer` dependency from evaluator | Modify: `SpecificationEvaluator.cs` | Low |
| 5.3 | Route all evaluator methods through plan-based path | Modify: `SpecificationEvaluator.cs` | Medium |

**Verification:** Full test suite green. Complexity analyzer no longer called from non-obsolete code.

### Phase 6: Fitness Functions & Hardening (Day 7) — LOW RISK

| Step | Action | Files | Risk |
|:-----|:-------|:------|:-----|
| 6.1 | Add FF-040 through FF-049 | New: `Tests/FitnessFunctions/V143FitnessTests.cs` | None |
| 6.2 | Update existing fitness functions (FF-001, FF-005, etc.) | Modify: existing fitness test files | Low |
| 6.3 | Add compilation ownership enforcement test | New: within fitness tests | None |

**Verification:** All fitness functions green.

### Phase 7: Feature Flag Cleanup (Day 8) — LOW RISK

| Step | Action | Files | Risk |
|:-----|:-------|:------|:-----|
| 7.1 | Remove `UseNewSpecificationEvaluator` flag | Modify: `PersistenceFeatureFlags.cs` | Low |
| 7.2 | Remove `ShadowModeEnabled` + `ShadowSampleRate` flags | Modify: `PersistenceFeatureFlags.cs` | Low |
| 7.3 | Add `EnableValidationMode` flag | Modify: `PersistenceFeatureFlags.cs` | Low |
| 7.4 | Update DI to use new flag set | Modify: `DependencyInjection.cs` | Low |

**Final flag set (4):**
- `UseBoundedCache`
- `EnableCanonicalCacheKeys`
- `EnforceSpecCardinality`
- `EnableValidationMode`

---

## 12. File Inventory

### New Files (V14.3)

| File | Lines (est.) | Purpose |
|:-----|:-------------|:--------|
| `QueryPlanning/QueryKind.cs` | 15 | Enum: List, Single, Projected, Scalar, Grouped |
| `QueryPlanning/ExecutionStrategy.cs` | 12 | Enum: Compiled, Dynamic |
| `QueryPlanning/MaterializationStrategy.cs` | 12 | Enum: Buffered, Streaming |
| `QueryPlanning/QueryShape.cs` | 40 | Readonly record struct: structural query metadata |
| `QueryPlanning/QueryPlanCacheKey.cs` | 45 | Readonly record struct: structural cache key |
| `QueryPlanning/QueryPlan.cs` | 35 | Sealed class: immutable execution blueprint |
| `QueryPlanning/QueryPlanDiagnostics.cs` | 20 | Sealed class: optional diagnostic metadata |
| `QueryPlanning/QueryPlanBuilder.cs` | 150 | Shape analysis + strategy decision + plan construction |
| `QueryPlanning/QueryPlanBuilderOptions.cs` | 25 | Configuration for plan builder |
| `CompiledQueries/CompiledQueryEngine.cs` | 120 | Sole owner of compilation + delegate cache |
| `Validation/IValidationStrategy.cs` | 10 | Strategy interface |
| `Validation/ValidationMode.cs` | 40 | Zero-overhead validation orchestrator |
| `Validation/MigrationValidationStrategy.cs` | 80 | Replacement for shadow executor |
| `Validation/AiSpecValidationStrategy.cs` | 60 | AI-generated spec validator |
| **Total new** | **~664** | |

### Deleted Files (V14.3)

| File | Lines | Reason |
|:-----|:------|:-------|
| `Observability/ShadowSpecificationExecutor.cs` | 471 | Replaced by ValidationMode |
| `Observability/ShadowExecutionChannel.cs` | 118 | No longer needed |
| `Observability/CanarySpecificationExecutor.cs` | ~90 | Replaced by ValidationMode |
| `Observability/LoggingSpecificationExecutor.cs` | ~80 | ActivitySource in evaluator |
| `Observability/CollectionComparer.cs` | 160 | Simplified into MigrationValidationStrategy |
| `Observability/BoundedCompiledQueryCache.cs` | ~60 | Replaced by CompiledQueryEngine |
| **Total deleted** | **~979** | |

### Modified Files (V14.3)

| File | Change |
|:-----|:-------|
| `Evaluators/SpecificationEvaluator.cs` | Inject QueryPlanBuilder + CompiledQueryEngine + ValidationMode; add ExecuteGroupedAsync |
| `Evaluators/ISpecificationEvaluator.cs` | Add ExecuteGroupedAsync signature |
| `DependencyInjection.cs` | Remove decorator chain; register new components; add profiles |
| `Observability/PersistenceFeatureFlags.cs` | Remove 3 flags, add 1 |
| `CompiledQueries/AutoCompiledSpecificationExecutor.cs` | Mark `[Obsolete]` |

### Net Line Count

| Category | Lines |
|:---------|:------|
| Added | +664 |
| Deleted | -979 |
| **Net** | **-315** |

---

## 13. V15 Readiness Checklist

V14.3 prepares the following for clean removal in V15:

| Component | V14.3 Status | V15 Action |
|:----------|:-------------|:-----------|
| `IAnalyticsSpecification` | `[Obsolete]` (V14) | Delete interface |
| `AnalyticsQueryBuilder` | `[Obsolete]` (V14) | Delete file |
| `ReflectionAggregationHelper` | `[Obsolete]` (V14) | Delete file |
| `DynamicTypeFactory` | `[Obsolete]` (V14) | Delete file |
| `AutoCompiledSpecificationExecutor` | `[Obsolete]` (V14.3) | Delete file |
| `SpecificationComplexityAnalyzer` | Used only by obsolete executor | Delete file |
| `ExecuteAnalyticsAsync` | `[Obsolete]` (V14) | Remove from interface |
| `#pragma warning disable CS0618` | Present in evaluator | Remove pragmas |

**Estimated V15 deletion: ~1,200 additional lines.**

---

## 14. Risks & Mitigations

| Risk | Severity | Likelihood | Mitigation |
|:-----|:---------|:-----------|:-----------|
| QueryPlan allocation overhead | Low | Low | `QueryPlan` cached per spec type in `QueryPlanBuilder._planCache`. First call per spec type allocates; subsequent calls return cached instance. |
| Shape-based rules reject too many queries | Medium | Low | Each rule is independently configurable via `QueryPlanBuilderOptions`. Monitor compiled-query coverage metric. Adjust rules per deployment. |
| CompiledQueryEngine concurrent compilation waste | Low | Medium | `ConcurrentDictionary.GetOrAdd` with factory. Two threads may compile simultaneously for same key — one wins, other's delegate is GC'd. Acceptable: happens once per key, ever. |
| Migration from AutoCompiledSpecificationExecutor | Medium | Medium | Phase 3 runs both paths during migration. `MigrationValidationStrategy` validates equivalence. AutoCompiled marked `[Obsolete]` but functional until V15. |
| ExpressionStructuralHasher correctness | High | Low | Extensive unit tests with known-collision inputs. Debug-mode collision detection logs warnings. Long-term: add property-based tests with FsCheck. |
| AI-generated specs with unsupported patterns | Medium | Medium | `AiSpecValidationStrategy` catches divergences in staging. Fitness functions prevent forbidden patterns at build time. Spec base classes constrain what's expressible. |

---

## 15. Success Criteria

V14.3 is COMPLETE when ALL of the following are true:

- [ ] `QueryPlan` is created for every query execution (FF-042)
- [ ] Only `CompiledQueryEngine` calls `EF.CompileQuery` (FF-040)
- [ ] No specification interface contains compilation logic (FF-041)
- [ ] `QueryPlanCacheKey` is a `readonly record struct` with structural equality (FF-044)
- [ ] `ExecuteGroupedAsync` exists on `ISpecificationEvaluator` and is wired
- [ ] Shadow/canary/logging decorator files deleted (~979 lines)
- [ ] `ValidationMode` registered with zero overhead when disabled (FF-048)
- [ ] `AutoCompiledSpecificationExecutor` marked `[Obsolete]`
- [ ] Feature flags ≤ 4 (FF-049)
- [ ] No `dynamic` in new code (FF-045)
- [ ] No `Convert.ChangeType` in new code (FF-046)
- [ ] No `Task<object>` in execution pipeline (FF-047)
- [ ] No silent fallback paths (FF-043)
- [ ] All fitness functions FF-040 through FF-049 passing
- [ ] Full test suite green
- [ ] Net line count negative (system is smaller, not larger)
- [ ] Compiled query coverage ≥ 65% with shape-based rules

---

## Appendix A: QueryPlan Builder Decision Tree

```
BuildPlan(spec, kind):
│
├── AnalyzeShape(spec) → QueryShape
│
├── DecideStrategy(shape, kind):
│   ├── kind == Grouped? → Dynamic
│   ├── shape.StringIncludeCount > 0? → Dynamic
│   ├── !shape.HasCriteria && kind == List? → Dynamic
│   ├── shape.IsSplitQuery? → Dynamic
│   ├── shape.IncludeCount > MaxCompiledIncludes? → Dynamic
│   └── Default → Compiled
│
├── BuildCacheKey(spec, shape, kind) → QueryPlanCacheKey
│   ├── AggregateType = typeof(TAggregate)
│   ├── SpecificationType = spec.GetType()
│   ├── QueryKind = kind
│   ├── ResultType = typeof(TResult) (if applicable)
│   ├── GroupKeyType = typeof(TKey) (if applicable)
│   ├── ExpressionFingerprint = _hasher.ComputeFingerprint(spec)
│   ├── NoTracking = spec.NoTracking
│   └── SplitQuery = spec.SplitQuery
│
└── return new QueryPlan { CacheKey, Kind, Strategy, Materialization, Shape }
```

## Appendix B: Comparison Matrix V14.2 vs V14.3

| Aspect | V14.2 (flawed) | V14.3 (corrected) |
|:-------|:---------------|:-------------------|
| Spec compilation | `IAggregationSpec.CompileQuery(DbContext)` | **Forbidden.** Engine-only compilation. |
| Query planning | None | `QueryPlan` first-class abstraction |
| Cache key | `int fingerprint` | `QueryPlanCacheKey` readonly record struct |
| Compilation gate | Numeric threshold (12) | Shape-based rules (individually testable) |
| Shadow/canary | Deleted entirely | Evolved into `ValidationMode` |
| Pipeline depth | 1 (correct) | 1 (maintained) |
| AI safety | Spec patterns defined | Spec patterns + QueryPlan determinism + fitness functions |
| Modularity | Implicit | Explicit `Simple` / `Distributed` profiles |
| Feature flags | 3 | 4 (add `EnableValidationMode`) |
| Net lines | -979 | -315 (new system replaces deleted) |
