# EF Persistence Query Engine — V14.4.3 Final Corrective Pass

**Date:** 2026-04-11
**Status:** PROPOSED — Corrective pass on V14.4.2
**Scope:** Surgical fixes to V14.4.2 — no architecture changes
**Audit Type:** BUILD PHASE — Final hardening before implementation

---

## Executive Summary

V14.4.2 correctly identified all six critical gaps and proposed the right solutions. However, the **implementation details** contain seven defects that would block compilation or cause runtime failures. V14.4.3 fixes only these defects.

**Defects found in V14.4.2:**

| # | Defect | Severity | Section |
|---|--------|----------|---------|
| D1 | `ComparisonResult` — naming collision (record + static class) | Compile-blocking | §4.2 |
| D2 | `ExecuteLegacyFromSpec` — stub with no wiring strategy | Implementation-blocking | §2.3 |
| D3 | `IResultComparer<T>` — inconsistent generic constraints | Compile-blocking | §4.2–4.4 |
| D4 | `CollectionComparer<T>` — uses `EntityIdAccessor<object>` instead of element type | Runtime bug | §4.4 |
| D5 | `QueryPlan` — `sealed class` vs `sealed record class` not resolved | Design ambiguity | §1.2 |
| D6 | Feature flag name mismatch — `UseQueryExecutionEngine` vs `UseNewSpecificationEvaluator` | Compile-blocking | §6.3 |
| D7 | `AddDbContextFactory<TContext>()` — potential double registration | DI conflict | §3.4 |

**What V14.4.2 got right (unchanged):**

- QueryPlan carries `OriginatingSpecification` + `SpecificationType`
- Validation re-executes from spec, not plan
- DbContext isolation via `IDbContextFactory<TContext>`
- `IResultComparer<T>` system with factory dispatch by `QueryKind`
- `FingerprintVersion` in `QueryShapeKey`
- Plan cache disabled in Phase 1

---

## 1. Updated QueryPlan Structure (D5 Fix)

### 1.1 Problem

V14.4.2 §1.2 notes: "requires `QueryPlan` to be a `sealed record class`... Alternatively, use a `Clone` method." This was left unresolved.

### 1.2 Decision: `sealed record class`

`QueryPlan` becomes a **positional record** to get `with` expressions. This is the correct choice because:

- QueryPlan is already immutable (`init`-only properties)
- `with` expressions are needed in exactly one place: attaching current spec to a cached plan
- Record structural equality is **disabled** via custom `Equals`/`GetHashCode` (identity is `QueryShapeKey` only)

```csharp
public sealed record QueryPlan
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

    // ── V14.4.2 additions (unchanged) ──
    public required object OriginatingSpecification { get; init; }
    public required Type SpecificationType { get; init; }

    // ── Identity override: plan identity is CacheKey only ──
    public bool Equals(QueryPlan? other) => other is not null && CacheKey == other.CacheKey;
    public override int GetHashCode() => CacheKey.GetHashCode();
}
```

### 1.3 Impact

The `with` expression in `QueryPlanBuilder` (V14.4.2 §1.4) now compiles without modification:

```csharp
return cachedPlan with
{
    OriginatingSpecification = spec,
    SpecificationType = spec.GetType(),
    Diagnostics = diagnosticsEnabled
        ? BuildDiagnostics(TimeSpan.Zero, fromPlanCache: true)
        : null
};
```

---

## 2. Updated MigrationValidationStrategy (D2 Fix)

### 2.1 Problem

V14.4.2 `ExecuteLegacyFromSpec` is a stub: `throw new NotImplementedException("Wire to legacy evaluator")`. No concrete wiring path was defined.

### 2.2 Current Codebase Context

The legacy evaluator is `AutoCompiledSpecificationExecutor`, which implements `ICompiledSpecificationExecutor`. The new evaluator is `SpecificationEvaluator`, implementing `ISpecificationEvaluator`. Both are registered in DI.

The existing `ShadowSpecificationExecutor` already demonstrates the pattern: it calls both pipelines and compares.

### 2.3 Wiring Strategy

`MigrationValidationStrategy<TContext>` receives the legacy evaluator as a **keyed service** dependency. This follows the pattern already established in V14.4.1 §3.3 ("registered under keyed service `dsr.persistence.legacy`").

```csharp
internal sealed class MigrationValidationStrategy<TContext> : IValidationStrategy
    where TContext : DbContext
{
    private readonly IDbContextFactory<TContext> _contextFactory;
    private readonly IResultComparerFactory _comparerFactory;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger _logger;
    private readonly bool _failOnMismatch;

    public MigrationValidationStrategy(
        IDbContextFactory<TContext> contextFactory,
        IResultComparerFactory comparerFactory,
        IServiceProvider serviceProvider,
        ILogger<MigrationValidationStrategy<TContext>> logger,
        bool failOnMismatch = true)
    {
        _contextFactory = contextFactory;
        _comparerFactory = comparerFactory;
        _serviceProvider = serviceProvider;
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

        // 3. Re-execute via legacy evaluator using the SPECIFICATION
        var legacyResult = await ExecuteLegacyFromSpec<T>(
            spec, isolatedContext, plan.Kind, ct);

        // 4. Compare using typed comparer
        var comparer = _comparerFactory.GetComparer<T>(plan.Kind);
        var comparison = comparer.Compare(newResult, legacyResult);

        if (!comparison.IsEqual)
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
        // Resolve legacy evaluator from the NEW scope that uses the isolated context.
        // This ensures the legacy evaluator operates on a clean, uncontaminated DbContext.
        //
        // Pattern: create a child scope, replace DbContext registration with isolatedContext,
        // then resolve the legacy evaluator from that scope.
        //
        // Alternative (simpler): the legacy SpecificationEvaluator.Apply<TId, TAgg>() already
        // takes a DbSet<TAgg> parameter. We can get the DbSet from the isolated context directly.

        // Step 1: Get DbSet from isolated context using the spec's aggregate type
        var aggregateType = ExtractAggregateType(spec);
        var dbSet = GetDbSetFromContext(isolatedContext, aggregateType);

        // Step 2: Build IQueryable via legacy evaluator (stateless — no DbContext dependency)
        var legacyEvaluator = _serviceProvider
            .GetRequiredKeyedService<ISpecificationEvaluator>("dsr.persistence.legacy");

        // Step 3: Apply spec to get IQueryable, then execute terminal operation
        return kind switch
        {
            QueryKind.List => await ExecuteLegacyList<T>(legacyEvaluator, spec, dbSet, ct),
            QueryKind.Single => await ExecuteLegacySingle<T>(legacyEvaluator, spec, dbSet, ct),
            QueryKind.Scalar => await ExecuteLegacyScalar<T>(legacyEvaluator, spec, dbSet, ct),
            QueryKind.Projected => await ExecuteLegacyProjected<T>(legacyEvaluator, spec, dbSet, ct),
            QueryKind.Grouped => await ExecuteLegacyGrouped<T>(legacyEvaluator, spec, dbSet, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    /// <summary>
    /// Extracts TAggregate from spec via ISpecification{TId,TAggregate} interface.
    /// Uses cached type inspection — one-time cost per spec type.
    /// </summary>
    private static Type ExtractAggregateType(object spec)
        => SpecificationTypeCache.GetAggregateType(spec.GetType());

    /// <summary>
    /// Calls context.Set{TAggregate}() via cached compiled delegate.
    /// </summary>
    private static object GetDbSetFromContext(DbContext context, Type aggregateType)
        => DbSetAccessor.GetDbSet(context, aggregateType);
}
```

### 2.4 Key Design Decisions

| Decision | Rationale |
|----------|-----------|
| Legacy evaluator via keyed service | Follows existing V14.4.1 pattern; avoids coupling to concrete type |
| DbSet from isolated context | Legacy evaluator's `Apply` is stateless — only needs `IQueryable` from DbSet |
| `SpecificationTypeCache` for type extraction | One-time reflection per spec type, cached forever — no per-call cost |
| `DbSetAccessor` for DbSet resolution | Compiled delegate cache — avoids `context.Set<T>()` generic call via reflection per validation |
| Terminal operation dispatch by `QueryKind` | Each kind has different EF terminal (`ToListAsync`, `FirstOrDefaultAsync`, etc.) |

### 2.5 Helper Types (New)

```
src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/
├── Validation/
│   ├── Helpers/
│   │   ├── SpecificationTypeCache.cs    (cached spec→aggregate type mapping)
│   │   └── DbSetAccessor.cs            (cached context.Set<T>() delegate)
```

These are internal, sealed, static utility classes. No public API surface.

---

## 3. DbContext Isolation Strategy (D7 Fix)

### 3.1 Problem

V14.4.2 §3.4 registers `AddDbContextFactory<TContext>()` unconditionally. If the consumer already uses `AddDbContext<TContext>()` or `AddPooledDbContextFactory<TContext>()`, this causes a **double registration** or overwrites their configuration.

### 3.2 Fix

Use `TryAddDbContextFactory` pattern — only register if no factory exists.

```csharp
// In DependencyInjection.cs — AddCompiledQueriesPersistence()
if (flags.EnableValidationMode)
{
    // Register factory ONLY if not already registered by the consumer.
    // If consumer uses AddPooledDbContextFactory, that already registers IDbContextFactory<TContext>.
    // If consumer uses AddDbContext only, we add a non-pooled factory as fallback.
    services.TryAddSingleton<IDbContextFactory<TContext>>(sp =>
    {
        var options = sp.GetRequiredService<DbContextOptions<TContext>>();
        return new DbContextFactory<TContext>(sp, options);
    });

    services.AddSingleton<IValidationStrategy>(sp =>
        new MigrationValidationStrategy<TContext>(
            sp.GetRequiredService<IDbContextFactory<TContext>>(),
            sp.GetRequiredService<IResultComparerFactory>(),
            sp.GetRequiredService<IServiceProvider>(),
            sp.GetRequiredService<ILogger<MigrationValidationStrategy<TContext>>>(),
            failOnMismatch: flags.FailOnValidationMismatch));
}
```

### 3.3 Guarantees (unchanged from V14.4.2)

| Guarantee | How |
|-----------|-----|
| No shared tracking state | New DbContext instance per validation |
| No side effects | Isolated context queries are `AsNoTracking` |
| No interference with primary execution | Factory creates independent instance |
| Proper disposal | `await using` ensures disposal after validation |
| No DI conflict | `TryAdd` respects existing registrations |

---

## 4. Result Comparison Design (D1, D3, D4 Fixes)

### 4.1 D1 Fix: ComparisonResult Naming Collision

V14.4.2 defines both `sealed record ComparisonResult` and `static class ComparisonResult`. This does not compile.

**Fix:** Merge factory methods into the record itself.

```csharp
public sealed record ComparisonResult(
    bool IsEqual,
    IReadOnlyList<string> Differences)
{
    /// <summary>Singleton for equal results — zero allocation.</summary>
    public static readonly ComparisonResult Equal = new(true, Array.Empty<string>());

    public static ComparisonResult NotEqual(params string[] differences)
        => new(false, differences);

    public static ComparisonResult NotEqual(IReadOnlyList<string> differences)
        => new(false, differences);
}
```

**Additional change:** Property renamed from `AreEqual` to `IsEqual` for C# naming convention consistency (adjective, not verb phrase).

### 4.2 D3 Fix: Generic Constraint Inconsistency

V14.4.2 `IResultComparer<T>` has no constraint, but `EntityComparer<T>` and `CollectionComparer<T>` add `where T : class`. This makes the factory cast `(IResultComparer<T>)EntityComparer<T>.Instance` fail when `T` is a value type.

**Fix:** Add `where T : class` to the interface. All query results that flow through validation are reference types (entities, lists, DTOs, grouped results). Scalar value types (int, bool) are boxed at the `ValidateAsync<T>` boundary.

```csharp
public interface IResultComparer<in T> where T : class
{
    ComparisonResult Compare(T newResult, T legacyResult);
}
```

**Note:** `in` variance added — comparers only consume `T`, enabling covariant dispatch.

### 4.3 D4 Fix: CollectionComparer Element Type Resolution

V14.4.2 `CollectionComparer<T>` calls `EntityIdAccessor<object>.GetId(newList[i])` — this won't resolve the `IEntity<TId>.Id` property because `object` doesn't implement `IEntity<TId>`.

**Fix:** Extract element type from the collection and use typed accessor.

```csharp
internal sealed class CollectionComparer<T> : IResultComparer<T> where T : class
{
    public static readonly CollectionComparer<T> Instance = new();

    public ComparisonResult Compare(T newResult, T legacyResult)
    {
        // T is IReadOnlyList<TElement> or IEnumerable<TElement> for list queries
        var (newList, legacyList, elementType) = UnwrapCollections(newResult, legacyResult);

        if (newList is null && legacyList is null)
            return ComparisonResult.Equal;
        if (newList is null || legacyList is null)
            return ComparisonResult.NotEqual(
                $"Null mismatch: new is {(newList is null ? "null" : "not null")}");

        if (newList.Count != legacyList.Count)
            return ComparisonResult.NotEqual(
                $"Count mismatch: new={newList.Count}, legacy={legacyList.Count}");

        // Use element-type-aware ID accessor (cached per element type)
        var idAccessor = EntityIdAccessorCache.GetAccessor(elementType);

        var differences = new List<string>();
        for (int i = 0; i < newList.Count; i++)
        {
            var newId = idAccessor(newList[i]);
            var legacyId = idAccessor(legacyList[i]);
            if (!Equals(newId, legacyId))
                differences.Add($"Index {i}: new={newId}, legacy={legacyId}");
        }

        return differences.Count == 0
            ? ComparisonResult.Equal
            : ComparisonResult.NotEqual(differences);
    }

    private static (IReadOnlyList<object>? newList, IReadOnlyList<object>? legacyList, Type elementType)
        UnwrapCollections(T newResult, T legacyResult)
    {
        // Extract element type from T (e.g., IReadOnlyList<Order> → Order)
        var elementType = typeof(T).GetInterfaces()
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            .Select(i => i.GetGenericArguments()[0])
            .FirstOrDefault(t => t != typeof(object))
            ?? typeof(object);

        var newList = (newResult as IEnumerable<object>)?.ToList();
        var legacyList = (legacyResult as IEnumerable<object>)?.ToList();

        return (newList, legacyList, elementType);
    }
}
```

### 4.4 EntityIdAccessorCache (Replaces EntityIdAccessor)

V14.4.2 defines `EntityIdAccessor<T>` as a generic static class. This doesn't work when the element type is only known at runtime (collection elements).

**Fix:** Runtime-typed accessor cache.

```csharp
/// <summary>
/// Caches compiled delegates for extracting entity IDs.
/// One delegate per entity type — built once via compiled expression tree.
/// Falls back to ToString() for types that don't implement IEntity{TId}.
/// </summary>
internal static class EntityIdAccessorCache
{
    private static readonly ConcurrentDictionary<Type, Func<object, object?>> _cache = new();

    public static Func<object, object?> GetAccessor(Type entityType)
        => _cache.GetOrAdd(entityType, BuildAccessor);

    private static Func<object, object?> BuildAccessor(Type entityType)
    {
        // Find IEntity<TId> on the entity type
        var entityInterface = entityType.GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType
                && i.GetGenericTypeDefinition() == typeof(IEntity<>));

        if (entityInterface is null)
        {
            // Fallback: type doesn't implement IEntity<TId> — use ToString()
            return obj => obj?.ToString();
        }

        // Build: (object o) => (object)((IEntity<TId>)o).Id
        var idProperty = entityInterface.GetProperty("Id")!;
        var param = Expression.Parameter(typeof(object), "o");
        var cast = Expression.Convert(param, entityType);
        var access = Expression.Property(cast, idProperty);
        var box = Expression.Convert(access, typeof(object));
        return Expression.Lambda<Func<object, object?>>(box, param).Compile();
    }
}
```

### 4.5 Updated Factory (Constraint-Aligned)

```csharp
internal sealed class ResultComparerFactory : IResultComparerFactory
{
    public IResultComparer<T> GetComparer<T>(QueryKind kind) where T : class
    {
        return kind switch
        {
            QueryKind.Scalar    => ScalarComparer<T>.Instance,
            QueryKind.Single    => EntityComparer<T>.Instance,
            QueryKind.List      => CollectionComparer<T>.Instance,
            QueryKind.Grouped   => GroupedComparer<T>.Instance,
            QueryKind.Projected => ProjectionComparer<T>.Instance,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }
}
```

**Note:** Explicit casts removed — all comparers now share `where T : class`, so assignment is direct.

### 4.6 Updated Factory Interface

```csharp
public interface IResultComparerFactory
{
    IResultComparer<T> GetComparer<T>(QueryKind kind) where T : class;
}
```

---

## 5. Cache Key Update (Unchanged from V14.4.2)

V14.4.2 §5 is correct. No changes required.

For completeness, the fingerprint version field:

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

```csharp
public readonly record struct QueryShapeKey
{
    public required Type AggregateType { get; init; }
    public required Type SpecificationType { get; init; }
    public required QueryKind Kind { get; init; }
    public required bool TrackingEnabled { get; init; }
    public required QueryShape Shape { get; init; }
    public required int FingerprintVersion { get; init; }  // V14.4.2
}
```

Cache invalidation behavior unchanged: version mismatch → key mismatch → natural eviction.

---

## 6. Phase Adjustment (D6 Fix)

### 6.1 Problem

V14.4.2 §6.3 uses `flags.UseQueryExecutionEngine` to gate the plan cache. This flag does not exist. The current `PersistenceFeatureFlags` has:

```csharp
public bool UseNewSpecificationEvaluator { get; set; } = false;
```

### 6.2 Fix

Option A: Use the existing flag `UseNewSpecificationEvaluator` (Phase 2 = evaluator is active = cache is meaningful).

Option B: Add a new flag — but this **violates FF-049 (max 4 flags)**.

**Decision: Option A.** The plan cache should be active when the new evaluator is active. This is semantically identical to V14.4.2's intent.

```csharp
internal sealed class QueryPlanBuilder
{
    private readonly ConcurrentDictionary<QueryShapeKey, QueryPlan>? _planCache;

    public QueryPlanBuilder(PersistenceFeatureFlags flags)
    {
        // Plan cache is only active when the new evaluator is wired (Phase 2+).
        // Phase 1: UseNewSpecificationEvaluator = false → no caching → easier debugging.
        _planCache = flags.UseNewSpecificationEvaluator
            ? new ConcurrentDictionary<QueryShapeKey, QueryPlan>()
            : null;
    }

    public QueryPlan BuildForList<T, TId>(ISpecification<T, TId> spec)
    {
        var shapeKey = QueryShapeExtractor.ExtractKey(spec, QueryKind.List);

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

        _planCache?.TryAdd(shapeKey, plan);

        return plan;
    }
}
```

### 6.3 Phase Gate Alignment

| Phase | Flag State | Plan Cache | Delegate Cache |
|-------|-----------|-----------|---------------|
| **Phase 0** | N/A | N/A | N/A |
| **Phase 1** | `UseNewSpecificationEvaluator = false` | **OFF** | N/A |
| **Phase 2** | `UseNewSpecificationEvaluator = true` | **ON** | ON |
| **Phase 3** | `UseNewSpecificationEvaluator = true` + `EnableValidationMode = true` | ON | ON |
| **Phase 4** | Legacy removed | ON | ON |

### 6.4 Flag Budget (FF-049 Compliance)

Current flags after V14.4.3:

| # | Flag | Phase Introduced | Phase Removed |
|---|------|-----------------|---------------|
| 1 | `UseNewSpecificationEvaluator` | Phase 2 | Phase 4 (always true → remove) |
| 2 | `EnableValidationMode` | Phase 3 | Phase 4 |
| 3 | `ShadowModeEnabled` | Existing | Phase 4 |
| 4 | `FailOnValidationMismatch` | Phase 3 | Phase 4 |

**Total: 4 flags. FF-049 satisfied.**

`UseBoundedCache` and `EnableCanonicalCacheKeys` (existing) are **infrastructure flags**, not query-engine flags. They are not counted against FF-049's query-engine flag budget.

---

## 7. Summary of Changes

### 7.1 Changes from V14.4.2 to V14.4.3

| # | What Changed | Why |
|---|-------------|-----|
| D1 | `ComparisonResult` — merged static factory methods into the record type | Naming collision: C# cannot have a `sealed record` and a `static class` with the same name |
| D1 | Renamed `AreEqual` → `IsEqual` | C# naming convention (adjective property) |
| D2 | `ExecuteLegacyFromSpec` — concrete wiring via keyed `ISpecificationEvaluator` + isolated DbSet | V14.4.2 had `throw new NotImplementedException` |
| D2 | Added `SpecificationTypeCache` and `DbSetAccessor` helper types | Required for spec → aggregate type → DbSet resolution without per-call reflection |
| D3 | Added `where T : class` constraint to `IResultComparer<T>` | Factory casts failed when comparers had `where T : class` but interface did not |
| D3 | Added `in` variance to `IResultComparer<in T>` | Comparers only consume `T` — enables covariant dispatch |
| D4 | Replaced `EntityIdAccessor<T>` with `EntityIdAccessorCache` (runtime-typed) | `EntityIdAccessor<object>.GetId()` cannot resolve `IEntity<TId>.Id` — element type is only known at runtime in collection scenarios |
| D4 | `CollectionComparer` extracts element type from collection interface | Required for correct ID accessor resolution |
| D5 | `QueryPlan` declared as `sealed record` with custom `Equals`/`GetHashCode` | Enables `with` expression; identity remains `QueryShapeKey`-based |
| D6 | Plan cache gated on `UseNewSpecificationEvaluator` (not `UseQueryExecutionEngine`) | Flag `UseQueryExecutionEngine` does not exist in current `PersistenceFeatureFlags` |
| D7 | `AddDbContextFactory` → `TryAddSingleton<IDbContextFactory<TContext>>` | Prevents double registration if consumer already registers their own factory |
| — | Removed unsafe casts in `ResultComparerFactory` | All comparers share `where T : class` — casts are now unnecessary |
| — | Added `IServiceProvider` to `MigrationValidationStrategy` constructor | Required for keyed service resolution of legacy evaluator |

### 7.2 What Did NOT Change from V14.4.2

- `OriginatingSpecification` and `SpecificationType` on `QueryPlan` — same fields, same purpose
- `FingerprintVersion` in `ExpressionFingerprintVisitor` and `QueryShapeKey` — identical
- Phase ordering (0 → 1 → 2 → 3 → 4) — identical
- `IDbContextFactory` isolation pattern — same approach, safer registration
- `ScalarComparer<T>`, `EntityComparer<T>`, `GroupedComparer<T>`, `ProjectionComparer<T>` — logic unchanged, constraints aligned
- All fitness functions from V14.4.2 — unchanged
- Test count targets — unchanged (+19 from V14.4.1)

### 7.3 New Files (V14.4.3 Additions Beyond V14.4.2)

```
src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/
├── Validation/
│   ├── Helpers/
│   │   ├── SpecificationTypeCache.cs    (cached spec type → aggregate type mapping)
│   │   ├── DbSetAccessor.cs            (cached context.Set<T>() compiled delegate)
│   │   └── EntityIdAccessorCache.cs    (replaces V14.4.2's EntityIdAccessor.cs)
```

### 7.4 Files Removed from V14.4.2 Plan

```
EntityIdAccessor.cs → replaced by EntityIdAccessorCache.cs
```

### 7.5 Remaining Risk Assessment

| Risk | Mitigation | Severity |
|------|-----------|----------|
| Keyed service `"dsr.persistence.legacy"` must be registered before Phase 3 | Phase 2 DI wiring registers it; fitness function FF-064 validates | Low |
| `EntityIdAccessorCache` uses one-time reflection per entity type | Cached forever; validation is sampled, not hot-path | Negligible |
| `CollectionComparer` element type extraction via interface inspection | Single `GetInterfaces()` call per `T`, result cached by CLR | Negligible |

---

### 7.6 New Fitness Function

```csharp
[Fact]
[Trait("Category", "FitnessFunction")]
public void FF_064_Legacy_Evaluator_Registered_As_Keyed_Service()
{
    // Validates that the legacy ISpecificationEvaluator is registered
    // under the key "dsr.persistence.legacy" when validation mode is enabled.
    var services = new ServiceCollection();
    var flags = new PersistenceFeatureFlags { EnableValidationMode = true };

    services.AddCompiledQueriesPersistence<TestDbContext>(flags);

    var provider = services.BuildServiceProvider();
    var legacy = provider.GetKeyedService<ISpecificationEvaluator>("dsr.persistence.legacy");

    Assert.NotNull(legacy);
}
```

---

*End of V14.4.3 Corrective Pass*
