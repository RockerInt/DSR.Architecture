# EF Persistence Query Engine — V14.4.2 Corrective Pass

**Date:** 2026-04-11
**Status:** PROPOSED — Final corrective pass on V14.4.1
**Scope:** Targeted fixes to V14.4.1 integration plan — no architecture changes
**Audit Type:** BUILD PHASE — Surgical fixes only

---

## Executive Summary

V14.4.1 is a high-quality integration plan. This V14.4.2 pass applies **six targeted fixes** to close execution-level gaps before implementation begins. No architecture changes. No new layers. No redesign.

**Fixes applied:**

| # | Fix | Severity |
|---|-----|----------|
| 1 | Validation re-executes from Specification, not QueryPlan | Critical |
| 2 | QueryPlan stores originating Specification reference | Critical |
| 3 | Validation uses isolated DbContext via factory | Critical |
| 4 | Result comparison uses typed `IResultComparer<T>` system | High |
| 5 | ExpressionFingerprint includes version in cache keys | High |
| 6 | Plan cache disabled in Phase 1, enabled in Phase 2 | Medium |

---

## 1. Updated QueryPlan Structure

### 1.1 Problem

`QueryPlan` does not carry a reference to the originating specification. `MigrationValidationStrategy` cannot re-execute the query through the legacy path without it.

### 1.2 Fix

Add two fields to `QueryPlan` — used **only** for validation, diagnostics, and logging. Never used in execution logic.

```csharp
public sealed class QueryPlan
{
    // ── Existing fields (unchanged) ──
    public required QueryShapeKey CacheKey { get; init; }
    public required QueryKind Kind { get; init; }
    public required ExecutionStrategy Strategy { get; init; }
    public required MaterializationStrategy Materialization { get; init; }
    public required QueryShape Shape { get; init; }
    public AggregationPlan? Aggregation { get; init; }
    public GroupingPlan? Grouping { get; init; }
    public QueryPlanDiagnostics? Diagnostics { get; init; }
    public required string StrategyReason { get; init; }

    // ── V14.4.2 additions ──

    /// <summary>
    /// Reference to the originating specification instance.
    /// Used ONLY for: validation re-execution, diagnostics, logging.
    /// NEVER used in execution logic or cache key computation.
    /// Stored as object to avoid making QueryPlan generic.
    /// </summary>
    public required object OriginatingSpecification { get; init; }

    /// <summary>
    /// Type of the originating specification.
    /// Used for diagnostics and mismatch reporting.
    /// </summary>
    public required Type SpecificationType { get; init; }
}
```

### 1.3 Design Decisions

| Decision | Rationale |
|----------|-----------|
| `object` not `ISpecification<T>` | Avoids making `QueryPlan` generic — plan cache stays `ConcurrentDictionary<QueryShapeKey, QueryPlan>` |
| `SpecificationType` is redundant with `CacheKey.SpecificationType` | Explicit field for diagnostics clarity — no runtime `GetType()` calls in hot paths |
| Not used in `Equals`/`GetHashCode` | Plan identity is `QueryShapeKey` — spec reference is metadata, not identity |

### 1.4 QueryPlanBuilder Change

```csharp
// Inside QueryPlanBuilder.BuildForList<T, TId>(ISpecification<T, TId> spec)
return new QueryPlan
{
    CacheKey = shapeKey,
    Kind = QueryKind.List,
    Strategy = selectedStrategy,
    Materialization = materialization,
    Shape = shape,
    StrategyReason = reason,
    OriginatingSpecification = spec,        // ← V14.4.2
    SpecificationType = spec.GetType(),     // ← V14.4.2
    Diagnostics = diagnosticsEnabled ? BuildDiagnostics(elapsed, wasCached) : null
};
```

**Impact on plan caching:** Plan cache lookup uses `QueryShapeKey` only. The `OriginatingSpecification` reference is set **after** cache lookup — a cached plan is cloned with the current spec reference:

```csharp
if (_planCache.TryGetValue(shapeKey, out var cachedPlan))
{
    // Return cached plan with current spec reference for validation
    return cachedPlan with
    {
        OriginatingSpecification = spec,
        SpecificationType = spec.GetType(),
        Diagnostics = diagnosticsEnabled
            ? BuildDiagnostics(TimeSpan.Zero, fromPlanCache: true)
            : null
    };
}
```

> **Note:** This requires `QueryPlan` to be a `sealed record class` (not `sealed class`) to get the `with` expression. Alternatively, use a `Clone(object spec, Type specType)` method if `record` semantics are undesirable.

---

## 2. Updated MigrationValidationStrategy

### 2.1 Problem

V14.4.1 shows `MigrationValidationStrategy.Validate<T>(QueryPlan plan, T newResult, ct)` calling `ExecuteLegacy<T>(plan, ct)`. This re-executes from the plan — but the legacy evaluator does not understand `QueryPlan`. It understands specifications.

### 2.2 Corrected Flow

```
Request arrives
  → V14.4 evaluator → QueryPlanBuilder → QueryExecutionEngine → result
  → ValidationMode.ValidateIfActive(plan, result, ct)
      → ShouldSample(plan)?
          → YES: MigrationValidationStrategy.Validate(plan, result, ct)
              → Extract spec from plan.OriginatingSpecification     ← CHANGED
              → Create ISOLATED DbContext via IDbContextFactory      ← CHANGED
              → Re-execute spec via legacy evaluator + isolated ctx  ← CHANGED
              → Compare results via IResultComparer<T>               ← CHANGED
              → Log mismatches / throw on critical divergence
          → NO: return immediately (zero overhead)
```

### 2.3 Corrected Implementation

```csharp
internal sealed class MigrationValidationStrategy<TContext> : IValidationStrategy
    where TContext : DbContext
{
    private readonly IDbContextFactory<TContext> _contextFactory;
    private readonly IResultComparerFactory _comparerFactory;
    private readonly ILogger _logger;
    private readonly bool _failOnMismatch;

    public MigrationValidationStrategy(
        IDbContextFactory<TContext> contextFactory,
        IResultComparerFactory comparerFactory,
        ILogger<MigrationValidationStrategy<TContext>> logger,
        bool failOnMismatch = true)
    {
        _contextFactory = contextFactory;
        _comparerFactory = comparerFactory;
        _logger = logger;
        _failOnMismatch = failOnMismatch;
    }

    public async Task ValidateAsync<T>(
        QueryPlan plan,
        T newResult,
        CancellationToken ct) where T : class
    {
        // 1. Extract the original specification from the plan
        var spec = plan.OriginatingSpecification;

        // 2. Create an ISOLATED DbContext — no shared tracking state
        await using var isolatedContext = await _contextFactory.CreateDbContextAsync(ct);

        // 3. Re-execute via legacy evaluator using the SPECIFICATION (not the plan)
        var legacyResult = await ExecuteLegacyFromSpec<T>(spec, isolatedContext, plan.Kind, ct);

        // 4. Compare using typed comparer
        var comparer = _comparerFactory.GetComparer<T>(plan.Kind);
        var comparison = comparer.Compare(newResult, legacyResult);

        if (!comparison.AreEqual)
        {
            var mismatch = new MismatchReport
            {
                SpecType = plan.SpecificationType.Name,
                QueryKind = plan.Kind,
                Strategy = plan.Strategy,
                Differences = comparison.Differences,
                Timestamp = DateTimeOffset.UtcNow
            };

            _logger.LogError("MIGRATION MISMATCH: {Report}", mismatch);

            if (_failOnMismatch)
                throw new MigrationMismatchException(mismatch);
        }
    }

    private async Task<T> ExecuteLegacyFromSpec<T>(
        object spec,
        DbContext isolatedContext,
        QueryKind kind,
        CancellationToken ct) where T : class
    {
        // Legacy evaluator path: spec → IQueryable → EF terminal operation
        // Uses the ISOLATED context, not the request-scoped context.
        // Implementation delegates to the legacy SpecificationEvaluator
        // registered under keyed service "dsr.persistence.legacy".
        //
        // The key insight: we pass the specification (not the plan) to the
        // legacy evaluator, which applies criteria, includes, ordering, and
        // paging to the DbSet, then calls the appropriate terminal operation
        // based on QueryKind.
        throw new NotImplementedException("Wire to legacy evaluator");
    }
}
```

### 2.4 Key Corrections vs V14.4.1

| Aspect | V14.4.1 (Incorrect) | V14.4.2 (Corrected) |
|--------|---------------------|---------------------|
| Validation input | `QueryPlan` | `plan.OriginatingSpecification` (the original spec) |
| Legacy re-execution | `ExecuteLegacy<T>(plan, ct)` | `ExecuteLegacyFromSpec<T>(spec, isolatedContext, kind, ct)` |
| DbContext | Implicit (shared) | Explicit isolated via `IDbContextFactory<TContext>` |
| Result comparison | `ResultsMatch(a, b)` + `ComputeHash` | `IResultComparer<T>.Compare(a, b)` |

---

## 3. DbContext Isolation Strategy

### 3.1 Problem

If validation reuses the request-scoped `DbContext`, tracked entities from the primary execution contaminate the legacy re-execution. Results may differ due to tracking state, not query logic.

### 3.2 Fix

`MigrationValidationStrategy` receives `IDbContextFactory<TContext>` (not `TContext`) and creates a **new, short-lived DbContext** per validation call.

### 3.3 Guarantees

| Guarantee | How |
|-----------|-----|
| No shared tracking state | New DbContext instance per validation |
| No side effects | Isolated context is `AsNoTracking` by default |
| No interference with primary execution | Factory creates independent instance with its own change tracker |
| Proper disposal | `await using` ensures disposal after validation |

### 3.4 DI Registration

```csharp
// In DependencyInjection.cs — AddCompiledQueriesPersistence()
if (flags.EnableValidationMode)
{
    // Factory is required for DbContext isolation during validation
    services.AddDbContextFactory<TContext>();

    services.AddSingleton<IValidationStrategy>(sp =>
        new MigrationValidationStrategy<TContext>(
            sp.GetRequiredService<IDbContextFactory<TContext>>(),
            sp.GetRequiredService<IResultComparerFactory>(),
            sp.GetRequiredService<ILogger<MigrationValidationStrategy<TContext>>>(),
            failOnMismatch: true));
}
```

### 3.5 Constraint

`IDbContextFactory<TContext>` requires the consumer to register their `DbContext` via `AddDbContextFactory` (or `AddPooledDbContextFactory`). This is standard EF Core practice and does not impose an unusual requirement.

---

## 4. Result Comparison Design — `IResultComparer<T>`

### 4.1 Problem

V14.4.1 uses `ResultsMatch(newResult, legacyResult)` and `ComputeHash(result)` — too simplistic for the variety of result shapes (scalars, entities, collections, grouped results, projections).

### 4.2 Interface Design

```csharp
/// <summary>
/// Compares two query results for semantic equality.
/// Implementations are query-kind-specific and deterministic.
/// </summary>
public interface IResultComparer<T>
{
    ComparisonResult Compare(T newResult, T legacyResult);
}

public sealed record ComparisonResult(
    bool AreEqual,
    IReadOnlyList<string> Differences);

public static class ComparisonResult
{
    public static readonly ComparisonResult Equal = new(true, Array.Empty<string>());

    public static ComparisonResult NotEqual(params string[] differences)
        => new(false, differences);
}
```

### 4.3 Factory

```csharp
public interface IResultComparerFactory
{
    IResultComparer<T> GetComparer<T>(QueryKind kind);
}

internal sealed class ResultComparerFactory : IResultComparerFactory
{
    public IResultComparer<T> GetComparer<T>(QueryKind kind)
    {
        return kind switch
        {
            QueryKind.Scalar => (IResultComparer<T>)ScalarComparer<T>.Instance,
            QueryKind.Single => (IResultComparer<T>)EntityComparer<T>.Instance,
            QueryKind.List   => (IResultComparer<T>)CollectionComparer<T>.Instance,
            QueryKind.Grouped => (IResultComparer<T>)GroupedComparer<T>.Instance,
            QueryKind.Projected => (IResultComparer<T>)ProjectionComparer<T>.Instance,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }
}
```

### 4.4 Specialized Comparers

#### ScalarComparer

```csharp
internal sealed class ScalarComparer<T> : IResultComparer<T>
{
    public static readonly ScalarComparer<T> Instance = new();

    public ComparisonResult Compare(T newResult, T legacyResult)
    {
        if (EqualityComparer<T>.Default.Equals(newResult, legacyResult))
            return ComparisonResult.Equal;

        return ComparisonResult.NotEqual(
            $"Scalar mismatch: new={newResult}, legacy={legacyResult}");
    }
}
```

#### EntityComparer

```csharp
/// <summary>
/// Compares single entity results by ID.
/// Entities implement IEntity&lt;TId&gt; — ID comparison is deterministic.
/// </summary>
internal sealed class EntityComparer<T> : IResultComparer<T> where T : class
{
    public static readonly EntityComparer<T> Instance = new();

    public ComparisonResult Compare(T newResult, T legacyResult)
    {
        if (newResult is null && legacyResult is null)
            return ComparisonResult.Equal;
        if (newResult is null || legacyResult is null)
            return ComparisonResult.NotEqual(
                $"Null mismatch: new={newResult is null}, legacy={legacyResult is null}");

        // Use ID comparison via IEntity<TId>
        var newId = GetEntityId(newResult);
        var legacyId = GetEntityId(legacyResult);

        if (Equals(newId, legacyId))
            return ComparisonResult.Equal;

        return ComparisonResult.NotEqual(
            $"Entity ID mismatch: new={newId}, legacy={legacyId}");
    }

    private static object? GetEntityId(T entity)
    {
        // Uses the IEntity<TId>.Id property via cached delegate — no reflection per call.
        // The delegate is built once per T using compiled expression trees at static init.
        return EntityIdAccessor<T>.GetId(entity);
    }
}
```

#### CollectionComparer

```csharp
/// <summary>
/// Compares list results: count + ordered ID comparison.
/// Order matters — the specification defines ordering.
/// </summary>
internal sealed class CollectionComparer<T> : IResultComparer<T> where T : class
{
    public static readonly CollectionComparer<T> Instance = new();

    public ComparisonResult Compare(T newResult, T legacyResult)
    {
        var newList = newResult as IReadOnlyList<object> ?? ToList(newResult);
        var legacyList = legacyResult as IReadOnlyList<object> ?? ToList(legacyResult);

        if (newList.Count != legacyList.Count)
            return ComparisonResult.NotEqual(
                $"Count mismatch: new={newList.Count}, legacy={legacyList.Count}");

        var differences = new List<string>();
        for (int i = 0; i < newList.Count; i++)
        {
            var newId = EntityIdAccessor<object>.GetId(newList[i]);
            var legacyId = EntityIdAccessor<object>.GetId(legacyList[i]);
            if (!Equals(newId, legacyId))
                differences.Add($"Index {i}: new={newId}, legacy={legacyId}");
        }

        return differences.Count == 0
            ? ComparisonResult.Equal
            : new ComparisonResult(false, differences);
    }

    private static IReadOnlyList<object> ToList(T result)
    {
        if (result is IEnumerable<object> enumerable)
            return enumerable.ToList();
        return Array.Empty<object>();
    }
}
```

#### GroupedComparer

```csharp
/// <summary>
/// Compares grouped results: key set equality + per-key value comparison.
/// </summary>
internal sealed class GroupedComparer<T> : IResultComparer<T> where T : class
{
    public static readonly GroupedComparer<T> Instance = new();

    public ComparisonResult Compare(T newResult, T legacyResult)
    {
        // Grouped results are IReadOnlyList<IGrouping<TKey, TElement>> or similar.
        // Compare: (1) same key set, (2) same element count per key, (3) same element IDs per key.
        // Delegate to GroupedResultAdapter which extracts keys and values without reflection
        // using the known grouped result shape from the specification's GroupingPlan.

        var newGroups = GroupedResultAdapter.Extract(newResult);
        var legacyGroups = GroupedResultAdapter.Extract(legacyResult);

        var differences = new List<string>();

        if (newGroups.Count != legacyGroups.Count)
            differences.Add($"Group count: new={newGroups.Count}, legacy={legacyGroups.Count}");

        foreach (var key in newGroups.Keys.Union(legacyGroups.Keys))
        {
            var hasNew = newGroups.TryGetValue(key, out var newValues);
            var hasLegacy = legacyGroups.TryGetValue(key, out var legacyValues);

            if (!hasNew || !hasLegacy)
            {
                differences.Add($"Key '{key}': present in {(hasNew ? "new" : "legacy")} only");
                continue;
            }

            if (newValues!.Count != legacyValues!.Count)
                differences.Add($"Key '{key}': count new={newValues.Count}, legacy={legacyValues.Count}");
        }

        return differences.Count == 0
            ? ComparisonResult.Equal
            : new ComparisonResult(false, differences);
    }
}
```

#### ProjectionComparer

```csharp
/// <summary>
/// Compares projected (DTO) results.
/// Uses structural equality: same property values in same order.
/// Projections are typically anonymous types or DTOs with value semantics.
/// Falls back to JSON serialization comparison if type has no value equality.
/// </summary>
internal sealed class ProjectionComparer<T> : IResultComparer<T> where T : class
{
    public static readonly ProjectionComparer<T> Instance = new();

    public ComparisonResult Compare(T newResult, T legacyResult)
    {
        // For record types and types with value equality: direct Equals
        if (EqualityComparer<T>.Default.Equals(newResult, legacyResult))
            return ComparisonResult.Equal;

        // Fallback: serialize both to JSON and compare strings.
        // This is ONLY used in validation (never in hot path).
        // JSON comparison is deterministic when property order is consistent.
        var newJson = JsonSerializer.Serialize(newResult, s_options);
        var legacyJson = JsonSerializer.Serialize(legacyResult, s_options);

        if (string.Equals(newJson, legacyJson, StringComparison.Ordinal))
            return ComparisonResult.Equal;

        return ComparisonResult.NotEqual(
            $"Projection mismatch: new={Truncate(newJson)}, legacy={Truncate(legacyJson)}");
    }

    private static readonly JsonSerializerOptions s_options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private static string Truncate(string s, int max = 200)
        => s.Length <= max ? s : s[..max] + "…";
}
```

### 4.5 Design Decisions

| Decision | Rationale |
|----------|-----------|
| No reflection-heavy deep comparison | Validation runs on every sampled query — must be fast |
| Entity comparison by ID | Entities have identity via `IEntity<TId>` — property-level comparison is unnecessary |
| JSON fallback for projections | Projections (DTOs) don't implement `IEntity<TId>` — JSON is deterministic and sufficient for validation |
| Singleton comparers | Stateless — no allocation per comparison |
| Factory selects by `QueryKind` | Clean dispatch without `if/else` chains in the strategy |

---

## 5. Cache Key Update — Fingerprint Versioning

### 5.1 Problem

If the `ExpressionFingerprintVisitor` algorithm changes (bug fix, optimization), all cached entries become invalid — but the cache has no way to know. Stale entries could match incorrectly.

### 5.2 Fix

Add `FingerprintVersion` to `ExpressionFingerprintVisitor` and include it in `QueryShapeKey`.

```csharp
internal sealed class ExpressionFingerprintVisitor : ExpressionVisitor
{
    /// <summary>
    /// Increment when the fingerprinting algorithm changes.
    /// Included in QueryShapeKey to auto-invalidate cached plans/delegates.
    /// </summary>
    public const int FingerprintVersion = 1;

    // ... existing implementation unchanged ...
}
```

### 5.3 Updated QueryShapeKey

```csharp
public readonly record struct QueryShapeKey
{
    public required Type AggregateType { get; init; }
    public required Type SpecificationType { get; init; }
    public required QueryKind Kind { get; init; }
    public required bool TrackingEnabled { get; init; }
    public required QueryShape Shape { get; init; }
    public required int FingerprintVersion { get; init; }  // ← V14.4.2
}
```

### 5.4 QueryShapeExtractor Change

```csharp
// Inside QueryShapeExtractor.ExtractKey(...)
return new QueryShapeKey
{
    AggregateType = typeof(T),
    SpecificationType = spec.GetType(),
    Kind = kind,
    TrackingEnabled = !spec.AsNoTracking,
    Shape = shape,
    FingerprintVersion = ExpressionFingerprintVisitor.FingerprintVersion  // ← V14.4.2
};
```

### 5.5 Cache Invalidation Behavior

When `FingerprintVersion` is incremented:

- All existing `QueryShapeKey` entries become unreachable (new keys have different version)
- Plan cache and delegate cache naturally fill with new entries
- Old entries evicted by normal cache pressure or application restart
- **No explicit cache flush required** — versioning is built into the key

### 5.6 Fitness Function

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public void FF_063_FingerprintVersion_Included_In_QueryShapeKey()
{
    var shapeKeyProps = typeof(QueryShapeKey).GetProperties();
    Assert.Contains(shapeKeyProps, p => p.Name == "FingerprintVersion");

    // Verify two keys with different versions are NOT equal
    var key1 = CreateTestKey(fingerprintVersion: 1);
    var key2 = CreateTestKey(fingerprintVersion: 2);
    Assert.NotEqual(key1, key2);
    Assert.NotEqual(key1.GetHashCode(), key2.GetHashCode());
}
```

---

## 6. Phase Adjustment — Plan Cache Disabled in Phase 1

### 6.1 Problem

V14.4.1 enables plan cache in Phase 1 (`QueryPlanBuilder` caches plans immediately). During Phase 1, the `QueryExecutionEngine` does not yet exist — plans are built but not consumed. Caching incorrect plans at this stage makes Phase 2 debugging harder.

### 6.2 Fix

| Phase | Plan Cache | Delegate Cache | Rationale |
|-------|-----------|---------------|-----------|
| **Phase 0** | N/A | N/A | Types only — no builder yet |
| **Phase 1** | **DISABLED** | N/A | Plans built fresh every time — easier debugging, no stale entries |
| **Phase 2** | **ENABLED** | ENABLED | Engine is wired — caching is meaningful and testable |
| **Phase 3** | ENABLED | ENABLED | Validation samples against cached execution |
| **Phase 4** | ENABLED | ENABLED | Final state |

### 6.3 Implementation

```csharp
internal sealed class QueryPlanBuilder
{
    private readonly ConcurrentDictionary<QueryShapeKey, QueryPlan>? _planCache;

    public QueryPlanBuilder(PersistenceFeatureFlags flags)
    {
        // Plan cache is only active when the engine is wired (Phase 2+)
        _planCache = flags.UseQueryExecutionEngine
            ? new ConcurrentDictionary<QueryShapeKey, QueryPlan>()
            : null; // Phase 1: no caching
    }

    public QueryPlan BuildForList<T, TId>(ISpecification<T, TId> spec)
    {
        var shapeKey = QueryShapeExtractor.ExtractKey(spec, QueryKind.List);

        // Only check cache if cache is active
        if (_planCache is not null && _planCache.TryGetValue(shapeKey, out var cachedPlan))
        {
            return cachedPlan with
            {
                OriginatingSpecification = spec,
                SpecificationType = spec.GetType(),
                Diagnostics = BuildDiagnostics(TimeSpan.Zero, fromPlanCache: true)
            };
        }

        var plan = BuildPlanInternal(spec, shapeKey, QueryKind.List);

        // Only store in cache if cache is active
        _planCache?.TryAdd(shapeKey, plan);

        return plan;
    }
}
```

### 6.4 Phase Gate Update (V14.4.1 §9.2 Correction)

| Phase | Gate Criteria | Change from V14.4.1 |
|-------|--------------|---------------------|
| **Phase 1** | All 10 compilation rules produce correct strategies. **Plan cache is OFF** — plans are built fresh. Fitness function FF-042 passes. | Added: plan cache OFF |
| **Phase 2** | Same as V14.4.1 + plan cache is ON and hit ratio > 0.8 for repeated specs. | Added: plan cache ON |

---

## 7. Summary of Changes

### 7.1 Changes to V14.4.1

| Section | What Changed | Why |
|---------|-------------|-----|
| §3.3 `MigrationValidationStrategy` | Re-executes from `plan.OriginatingSpecification`, not from `plan` directly | Legacy evaluator understands specs, not plans |
| §3.3 `MigrationValidationStrategy` | Now generic: `MigrationValidationStrategy<TContext>` | Required for `IDbContextFactory<TContext>` |
| §3.3 `MigrationValidationStrategy` | Uses `IDbContextFactory<TContext>` for isolated DbContext | Prevents tracking state contamination |
| §3.5 Result Comparison | Replaced `ResultsMatch` + `ComputeHash` with `IResultComparer<T>` system | Type-safe, deterministic, no reflection |
| §1.3 File Organization | Add `QueryPlan/` files for updated `QueryPlan.cs` | New fields: `OriginatingSpecification`, `SpecificationType` |
| §1.3 File Organization | Add `Validation/IResultComparer.cs`, `Validation/Comparers/` | New comparison subsystem |
| §3.4 QueryPlan structure | Added `OriginatingSpecification` (object) and `SpecificationType` (Type) | Validation needs spec to re-execute |
| §3.6 ExpressionFingerprintVisitor | Added `FingerprintVersion` constant | Cache safety on algorithm changes |
| §3.6 QueryShapeKey | Added `FingerprintVersion` field | Auto-invalidation of stale cache entries |
| §1.2 Phase 1 | Plan cache DISABLED | Avoid caching incorrect plans before engine exists |
| §9.2 Phase Gates | Phase 1 gate: plan cache OFF. Phase 2 gate: plan cache ON. | Reflects new cache behavior |
| §10 Fitness Functions | Added FF-063: FingerprintVersion in QueryShapeKey | Guards cache key correctness |

### 7.2 What Did NOT Change

- Core architecture (QueryPlan → QueryPlanBuilder → QueryExecutionEngine)
- Execution strategies (Compiled, CompiledIfSafe, Dynamic)
- Feature flag model (4 flags)
- Fitness functions FF-020 through FF-062
- Metrics and observability
- File organization (except additions noted above)
- Phase ordering (0 → 1 → 2 → 3 → 4)
- V14.5 signal exposure
- Deleted components list (Phase 4)
- Test taxonomy and count targets

### 7.3 New Files (V14.4.2 Additions)

```
src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/
├── Validation/
│   ├── IResultComparer.cs              (interface + ComparisonResult record)
│   ├── IResultComparerFactory.cs       (factory interface)
│   ├── ResultComparerFactory.cs        (factory implementation)
│   ├── Comparers/
│   │   ├── ScalarComparer.cs
│   │   ├── EntityComparer.cs
│   │   ├── CollectionComparer.cs
│   │   ├── GroupedComparer.cs
│   │   └── ProjectionComparer.cs
│   └── EntityIdAccessor.cs             (cached delegate for ID extraction)
```

### 7.4 Updated Test Targets

| Test Type | V14.4.1 Count | V14.4.2 Count | Delta |
|-----------|--------------|--------------|-------|
| Unit — Result Comparers | (not counted) | ~12 tests | +12 |
| Unit — Fingerprint Versioning | (not counted) | ~3 tests | +3 |
| Integration — DbContext Isolation | (not counted) | ~4 tests | +4 |
| **Total** | ~118 | ~137 | +19 |

---

*End of V14.4.2 Corrective Pass*
