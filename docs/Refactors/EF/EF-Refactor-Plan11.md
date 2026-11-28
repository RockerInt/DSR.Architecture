# EF-Refactor-Plan11 — Surgical Correctness Patch (V11)

**Status:** Draft
**Parent:** EF-Refactor-Plan10.md
**Type:** Surgical correctness fixes — NOT a redesign
**Compatibility:** Fully backward-compatible with V10 public API

---

## Executive Summary

Seven targeted fixes to address correctness, determinism, and production safety issues identified in V10. Every change is surgical: no architecture redesign, no public API changes, no feature removal. All fixes maintain full backward compatibility.

---

## 1. Deterministic Ordering for Truth Verification (CRITICAL)

### Problem

`TruthVerificationSpecificationEvaluator.AreEquivalent<T>()` compares results by index (`a[i]` vs `b[i]`), but the spec may not have an `OrderBy`. Two correct executions can return identical rows in different order, producing false mismatches.

The same issue exists in `ShadowSpecificationExecutor.ExecuteShadowListAsync()` when deep comparison is applied (V10 §1).

### Solution

Normalize result ordering before comparison. Apply ONLY in verification/shadow paths — never modify the original query result returned to the caller.

### Files Modified

- `Observability/CollectionComparer.cs`

### New Files

- `Observability/VerificationOrderNormalizer.cs`

### Implementation

```csharp
// Observability/VerificationOrderNormalizer.cs
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;

/// <summary>
/// Normalizes collection ordering for verification comparison ONLY.
/// Never applied to results returned to callers.
/// </summary>
internal static class VerificationOrderNormalizer
{
    /// <summary>
    /// Returns a deterministically ordered copy of the source list.
    /// Uses Id property if available (entity convention), otherwise stable hash.
    /// </summary>
    public static IReadOnlyList<T> Normalize<T>(IReadOnlyList<T> source)
    {
        if (source.Count <= 1) return source;

        // Fast path: check for Id property (entity convention)
        var idProperty = typeof(T).GetProperty("Id");
        if (idProperty is not null)
        {
            return source
                .OrderBy(x => idProperty.GetValue(x))
                .ToList();
        }

        // Fallback: stable hash-based ordering
        return source
            .OrderBy(x => x?.GetHashCode() ?? 0)
            .ThenBy(x => x?.ToString() ?? string.Empty)
            .ToList();
    }
}
```

### Changes to `TruthVerificationSpecificationEvaluator.AreEquivalent<T>()`

Replace V10's index-based comparison:

```csharp
private static (bool isMatch, string mismatchType) AreEquivalent<T>(
    IReadOnlyList<T> a, IReadOnlyList<T> b)
{
    if (a.Count != b.Count) return (false, "count");

    // Normalize ordering to prevent false mismatches from non-deterministic query ordering
    var normalizedA = VerificationOrderNormalizer.Normalize(a);
    var normalizedB = VerificationOrderNormalizer.Normalize(b);

    var comparer = EqualityComparer<T>.Default;
    for (int i = 0; i < normalizedA.Count; i++)
    {
        if (!comparer.Equals(normalizedA[i], normalizedB[i]))
            return (false, "data");
    }

    return (true, string.Empty);
}
```

### Changes to `ShadowSpecificationExecutor.ExecuteShadowListAsync()`

Apply the same normalization before calling `LogComparison` or future deep comparison:

```csharp
// In ExecuteShadowListAsync, before comparison:
var normalizedPrimary = VerificationOrderNormalizer.Normalize<TAggregate>(primaryResult);
var normalizedCandidate = VerificationOrderNormalizer.Normalize<TAggregate>(candidateResult.ToList());
LogComparison(normalizedPrimary.Count, normalizedCandidate.Count, ...);
```

### Constraints

- `GetProperty("Id")` is called once per type per normalization — NOT in a hot loop
- Normalization is only invoked in background verification paths (fire-and-forget)
- ThenBy on ToString prevents unstable ordering when hash collisions occur
- Does NOT modify the original result returned to callers

---

## 2. Correct Deep Comparison Strategy (CRITICAL)

### Problem

`EqualityComparer<T>.Default` falls back to `Object.Equals()` / reference equality for types that don't implement `IEquatable<T>`. EF Core entities typically don't implement `IEquatable<T>`, so two independently materialized entities with identical data will compare as NOT equal.

### Solution

Introduce a pluggable entity comparison strategy with a sensible default chain. No new public interfaces — this is internal infrastructure.

### New Files

- `Observability/IEntityComparer.cs`
- `Observability/DefaultEntityComparer.cs`

### Files Modified

- `Evaluators/Decorators/TruthVerificationSpecificationEvaluator.cs`
- `Observability/ShadowSpecificationExecutor.cs`

### Implementation

```csharp
// Observability/IEntityComparer.cs
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;

/// <summary>
/// Comparison strategy for verification. Internal only — not a public API.
/// </summary>
internal interface IEntityComparer
{
    bool AreEqual<T>(T a, T b);
}
```

```csharp
// Observability/DefaultEntityComparer.cs
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;

/// <summary>
/// Default comparison strategy with fallback chain:
/// 1. IEquatable<T> → use it (zero reflection)
/// 2. Entity with Id property → compare by Id
/// 3. Fallback → CollectionComparer.StructurallyEqual (reflection-based, safe)
/// </summary>
internal sealed class DefaultEntityComparer : IEntityComparer
{
    public static readonly DefaultEntityComparer Instance = new();

    public bool AreEqual<T>(T a, T b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;

        // Strategy 1: IEquatable<T> — zero reflection, best performance
        if (a is IEquatable<T> equatable)
            return equatable.Equals(b);

        // Strategy 2: Entity with Id — compare by primary key
        var idProperty = typeof(T).GetProperty("Id");
        if (idProperty is not null)
        {
            var idA = idProperty.GetValue(a);
            var idB = idProperty.GetValue(b);
            if (idA is not null && idB is not null)
                return idA.Equals(idB);
        }

        // Strategy 3: Structural comparison via existing CollectionComparer
        return CollectionComparer.AreEqual(
            new[] { (object?)a },
            new[] { (object?)b });
    }
}
```

### Changes to `TruthVerificationSpecificationEvaluator.AreEquivalent<T>()`

Replace `EqualityComparer<T>.Default` with `DefaultEntityComparer`:

```csharp
private static (bool isMatch, string mismatchType) AreEquivalent<T>(
    IReadOnlyList<T> a, IReadOnlyList<T> b)
{
    if (a.Count != b.Count) return (false, "count");

    var normalizedA = VerificationOrderNormalizer.Normalize(a);
    var normalizedB = VerificationOrderNormalizer.Normalize(b);

    var comparer = DefaultEntityComparer.Instance;
    for (int i = 0; i < normalizedA.Count; i++)
    {
        if (!comparer.AreEqual(normalizedA[i], normalizedB[i]))
            return (false, "data");
    }

    return (true, string.Empty);
}
```

### Constraints

- `DefaultEntityComparer` is a singleton — no allocations per comparison
- `GetProperty("Id")` result could be cached via `ConcurrentDictionary<Type, PropertyInfo?>` if profiling shows it's needed, but for background verification the current approach is acceptable
- `CollectionComparer.AreEqual` is the existing structural comparison that already handles anonymous types, floating-point tolerance, and nested collections
- No new public interfaces introduced

---

## 3. Correct DbContext Resolution in Truth Verification (CRITICAL)

### Problem

`TruthVerificationSpecificationEvaluator.VerifyInBackground()` resolves `DbContext` directly:

```csharp
var verifyContext = scope.ServiceProvider.GetRequiredService<DbContext>();
```

In multi-context systems (e.g., `OrdersDbContext`, `InventoryDbContext`), this resolves the wrong context or fails entirely. The base `DbContext` is typically not registered — only concrete subclasses are.

### Solution

Capture the original context's runtime type and resolve the same type from the new scope.

### Files Modified

- `Evaluators/Decorators/TruthVerificationSpecificationEvaluator.cs`

### Implementation

Change `VerifyInBackground` to accept and use the original context's type:

```csharp
public async Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(
    DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct = default)
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    var result = await _inner.ExecuteListAsync(context, spec, ct);

    if (ShouldVerify())
    {
        // Capture the concrete context type for correct resolution in background scope
        var contextType = context.GetType();
        _ = VerifyInBackground(contextType, spec, result);
    }

    return result;
}
```

```csharp
private async Task VerifyInBackground<TId, TAggregate>(
    Type contextType,
    ISpecification<TId, TAggregate> spec,
    IReadOnlyList<TAggregate> primaryResult)
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    try
    {
        using var cts = new CancellationTokenSource(_timeout);
        await using var scope = _serviceProvider.CreateAsyncScope();

        // Resolve the SAME concrete context type as the original query
        var verifyContext = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);

        var coreEvaluator = scope.ServiceProvider
            .GetRequiredKeyedService<ISpecificationEvaluator>("dsr.persistence.core");
        var verifyResult = await coreEvaluator.ExecuteListAsync(
            verifyContext, spec, cts.Token);

        var (isMatch, mismatchType) = AreEquivalent(primaryResult, verifyResult);

        if (!isMatch)
        {
            s_mismatches.Add(1, new TagList
            {
                { "spec_type", spec.GetType().Name },
                { "mismatch_type", mismatchType },
                { "context_type", contextType.Name }
            });

            _logger.LogWarning(
                "TRUTH MISMATCH: {SpecType} — MismatchType={MismatchType}, " +
                "PrimaryCount={PrimaryCount}, VerifyCount={VerifyCount}, ContextType={ContextType}",
                spec.GetType().Name, mismatchType,
                primaryResult.Count, verifyResult.Count, contextType.Name);
        }
    }
    catch (OperationCanceledException)
    {
        _logger.LogDebug("Truth verification timed out for {SpecType}", spec.GetType().Name);
    }
    catch (Exception ex)
    {
        _logger.LogDebug(ex, "Truth verification failed for {SpecType}", spec.GetType().Name);
    }
}
```

### Same Fix for `ShadowSpecificationExecutor`

The existing shadow executor already has this issue. Update all `ExecuteShadow*Async` methods:

```csharp
// Before (current code):
await using var shadowContext = scope.ServiceProvider.GetRequiredService<DbContext>();

// After:
var contextType = _originalContext.GetType(); // already a parameter
await using var shadowContext = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
```

However, the shadow methods receive `DbContext _originalContext` as a parameter (currently unused). Rename to use it:

```csharp
private async Task ExecuteShadowListAsync<TId, TAggregate>(
    DbContext originalContext,  // was _originalContext — now used to derive type
    ...)
{
    try
    {
        await using var scope = _serviceProvider.CreateAsyncScope();
        var contextType = originalContext.GetType();
        await using var shadowContext = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
        // ... rest unchanged
    }
}
```

### Constraints

- `GetType()` is a zero-cost operation on the original context
- `GetRequiredService(Type)` is the standard DI overload — no custom reflection
- Works correctly with tenant-scoped contexts (the scope inherits the tenant from the request pipeline)
- No changes to DI registration — concrete DbContext types are already registered by `AddDbContext<TContext>()`

---

## 4. Remove Metrics Duplication

### Problem

V10 introduces `TelemetrySpecificationEvaluator` which emits:
- `persistence.query.duration_ms`
- `persistence.query.rows_returned`
- `persistence.query.count`

V10 also adds `persistence.query.rows_returned` to `LoggingSpecificationExecutor` (V10 §2).

When both decorators are active, rows/duration are double-counted. Even in `Simple` mode, `LoggingSpecificationExecutor` wraps the old pipeline AND calls `CardinalityTelemetry.RecordUsage()` — which overlaps with the telemetry decorator's `persistence.query.count`.

### Solution

Centralize ALL metrics emission in `TelemetrySpecificationEvaluator` (new pipeline). Remove metrics from `LoggingSpecificationExecutor` — keep it as a pure logging decorator.

### Files Modified

- `Observability/LoggingSpecificationExecutor.cs`
- `Evaluators/Decorators/TelemetrySpecificationEvaluator.cs`

### Implementation

#### Remove from `LoggingSpecificationExecutor`

1. Remove the static `Meter`, `Histogram<int>` fields proposed in V10 §2
2. Remove `s_rowsReturned.Record(...)` calls from all `ExecuteAsync` methods
3. Remove `CardinalityTelemetry.RecordUsage<TAggregate>(...)` call from `ExecuteAsync`
4. Keep all structured logging (`LogInformation`, `LogError`, `LogDebug`) — these are NOT metrics

```csharp
// REMOVE these lines from LoggingSpecificationExecutor:
// - private static readonly Meter s_meter = ...
// - private static readonly Histogram<int> s_rowsReturned = ...
// - s_rowsReturned.Record(result.Count, ...)
// - CardinalityTelemetry.RecordUsage<TAggregate>(...)
```

After this change, `LoggingSpecificationExecutor` is purely a structured logging decorator with stopwatch timing. No OpenTelemetry metrics.

#### Enhance `TelemetrySpecificationEvaluator`

Add cardinality tracking (moved from `LoggingSpecificationExecutor`):

```csharp
public async Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(
    DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct = default)
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    var tags = new TagList { { "spec_type", spec.GetType().Name } };
    s_queryCount.Add(1, tags);

    // Cardinality tracking (moved from LoggingSpecificationExecutor)
    CardinalityTelemetry.RecordUsage<TAggregate>(spec.SpecCardinality);

    var sw = Stopwatch.StartNew();
    var result = await _inner.ExecuteListAsync(context, spec, ct);
    sw.Stop();

    s_duration.Record(sw.Elapsed.TotalMilliseconds, tags);
    s_rowsReturned.Record(result.Count, tags);

    return result;
}
```

### Metric Ownership Summary

| Metric | Owner | Removed From |
|--------|-------|-------------|
| `persistence.query.duration_ms` | TelemetrySpecificationEvaluator | — |
| `persistence.query.rows_returned` | TelemetrySpecificationEvaluator | LoggingSpecificationExecutor (V10 §2) |
| `persistence.query.count` | TelemetrySpecificationEvaluator | — |
| `CardinalityTelemetry.RecordUsage` | TelemetrySpecificationEvaluator | LoggingSpecificationExecutor |
| `persistence.truth.mismatch_count` | TruthVerificationSpecificationEvaluator | — |
| `persistence.circuit.rejected` | QueryCircuitBreaker | — |
| Structured log events | LoggingSpecificationExecutor | — |

### Constraints

- `LoggingSpecificationExecutor` remains useful in `Simple` mode for structured logging
- Metrics are ONLY emitted when `TelemetrySpecificationEvaluator` is in the chain (ProductionSafe/Governed)
- No double-counting possible — each metric has exactly one emitter
- `CardinalityTelemetry` static class remains; only the call site changes

---

## 5. Safer FailSafe Behavior

### Problem

`FailSafeSpecificationEvaluator` (V10 §4.1) silently catches ALL exceptions (except OOM/SOE) and returns empty/default results. This masks critical failures:
- Connection pool exhaustion → returns empty list (looks like no data)
- Authentication failure → returns empty list (looks like no data)
- Schema mismatch → returns empty list (looks like no data)

### Solution

Introduce configurable `FailSafeMode` to control behavior. Default remains `Silent` for backward compatibility.

### Files Modified

- `Evaluators/Decorators/FailSafeSpecificationEvaluator.cs`
- `Observability/PersistenceFeatureFlags.cs`

### New Files

- `Evaluators/Decorators/FailSafeMode.cs`

### Implementation

```csharp
// Evaluators/Decorators/FailSafeMode.cs
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators.Decorators;

/// <summary>
/// Controls how the FailSafe decorator handles exceptions.
/// </summary>
public enum FailSafeMode
{
    /// <summary>
    /// Current V10 behavior: catch, log, return safe default.
    /// </summary>
    Silent,

    /// <summary>
    /// Log the error AND rethrow. Useful for alerting without masking failures.
    /// </summary>
    LogAndRethrow,

    /// <summary>
    /// Rethrow critical infrastructure exceptions (connection, auth, timeout).
    /// Swallow only known-safe exceptions (translation errors, cancelled queries).
    /// </summary>
    RethrowCritical
}
```

#### Add to `PersistenceFeatureFlags`

```csharp
/// <summary>
/// Controls FailSafe exception handling behavior.
/// Silent = swallow and return default (V10 behavior).
/// LogAndRethrow = log and rethrow all exceptions.
/// RethrowCritical = rethrow infrastructure failures, swallow safe exceptions.
/// Default: Silent (backward compatible).
/// </summary>
public FailSafeMode FailSafeMode { get; set; } = FailSafeMode.Silent;
```

#### Update `ReadFeatureFlags` in `DependencyInjection.cs`

```csharp
case "FailSafeMode":
    if (Enum.TryParse<FailSafeMode>(child.Value, true, out var fsMode))
        flags.FailSafeMode = fsMode;
    break;
```

#### Update `FailSafeSpecificationEvaluator`

```csharp
internal sealed class FailSafeSpecificationEvaluator : ISpecificationEvaluator
{
    private readonly ISpecificationEvaluator _inner;
    private readonly ILogger<FailSafeSpecificationEvaluator> _logger;
    private readonly FailSafeMode _mode;

    public FailSafeSpecificationEvaluator(
        ISpecificationEvaluator inner,
        ILogger<FailSafeSpecificationEvaluator> logger,
        FailSafeMode mode = FailSafeMode.Silent)
    {
        _inner = inner;
        _logger = logger;
        _mode = mode;
    }

    public async Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(
        DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        try
        {
            return await _inner.ExecuteListAsync(context, spec, ct);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex,
                "FailSafe: ExecuteListAsync failed for {SpecType}",
                spec.GetType().Name);

            if (ShouldRethrow(ex))
                throw;

            return Array.Empty<TAggregate>();
        }
    }

    // Same pattern for ExecuteProjectedAsync, ExecuteSingleAsync,
    // ExecuteScalarAsync, ExecuteAnalyticsAsync

    private bool ShouldRethrow(Exception ex) => _mode switch
    {
        FailSafeMode.Silent => false,
        FailSafeMode.LogAndRethrow => true,
        FailSafeMode.RethrowCritical => IsCritical(ex),
        _ => false
    };

    /// <summary>
    /// Classifies exceptions as critical (infrastructure) vs safe (query/translation).
    /// Critical = connection loss, auth failure, timeout, pool exhaustion.
    /// Safe = EF translation errors, cancelled operations.
    /// </summary>
    private static bool IsCritical(Exception ex) => ex switch
    {
        // Infrastructure failures — always rethrow
        System.Data.Common.DbException { IsTransient: true } => true,
        InvalidOperationException when ex.Message.Contains("pool", StringComparison.OrdinalIgnoreCase) => true,
        TimeoutException => true,

        // Safe to swallow
        OperationCanceledException => false,
        InvalidOperationException when ex.Message.Contains("could not be translated", StringComparison.OrdinalIgnoreCase) => false,

        // Unknown — rethrow to be safe
        _ => true
    };
}
```

#### DI Wiring Change

```csharp
// In AddCompiledQueriesPersistence, update the FailSafe decorator creation:
evaluator = new FailSafeSpecificationEvaluator(
    evaluator,
    sp.GetRequiredService<ILogger<FailSafeSpecificationEvaluator>>(),
    flags.FailSafeMode);  // NEW: pass mode from flags
```

### Constraints

- Default is `Silent` — zero behavioral change for existing deployments
- `IsCritical` is a pure function — no reflection, no I/O
- `DbException.IsTransient` is provided by ADO.NET providers (SqlClient, Npgsql) — reliable signal
- The classification can be extended by consumers via custom `ISpecificationEvaluator` decorator if needed

---

## 6. Optimize Data Drift Detection

### Problem

`DataDriftDetector` (V10 §5) runs `COUNT(DISTINCT [column])` on every check interval. For large tables (100M+ rows), this is expensive — it requires a full scan or a very large index scan.

### Solution

Add configurable sampling and per-column opt-out for distinct counting.

### Files Modified

- `Verification/DataDriftOptions.cs`
- `Verification/DataDriftDetector.cs`

### Implementation

#### New Options

```csharp
// Add to DataDriftOptions:

/// <summary>
/// Sampling rate for drift detection queries (0.0 to 1.0).
/// At < 1.0, uses TOP(N) to limit rows scanned.
/// Default: 1.0 (full table — use for smaller tables).
/// </summary>
public double SamplingRate { get; set; } = 1.0;

/// <summary>
/// Maximum rows to sample when SamplingRate < 1.0.
/// Only used when SamplingRate is less than 1.0.
/// Default: 100_000.
/// </summary>
public int MaxSampleRows { get; set; } = 100_000;

/// <summary>
/// Columns that should skip COUNT(DISTINCT) check.
/// Useful for high-cardinality columns (e.g., UUIDs, timestamps).
/// NullCount check still runs for these columns.
/// Key: table name. Value: column names to skip distinct count.
/// </summary>
public Dictionary<string, List<string>> SkipDistinctCountColumns { get; set; } = new();
```

#### Update `CaptureSnapshot`

```csharp
private async Task<DriftSnapshot> CaptureSnapshot(
    DbContext context, string tableName, List<string> columns, CancellationToken ct)
{
    var snapshot = new DriftSnapshot
    {
        TableName = tableName,
        Timestamp = DateTimeOffset.UtcNow
    };

    // Row count — always full table (COUNT is cheap, uses index)
    var countSql = $"SELECT COUNT(*) FROM [{tableName}]";
    snapshot.RowCount = await context.Database
        .SqlQueryRaw<long>(countSql).FirstAsync(ct);

    // Determine sampling clause
    var samplingClause = string.Empty;
    if (_options.SamplingRate < 1.0 && snapshot.RowCount > _options.MaxSampleRows)
    {
        samplingClause = $"TOP({_options.MaxSampleRows})";
    }

    var skipDistinct = _options.SkipDistinctCountColumns
        .GetValueOrDefault(tableName, new List<string>());

    foreach (var column in columns)
    {
        var conn = context.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
            await conn.OpenAsync(ct);

        using var cmd = conn.CreateCommand();

        if (skipDistinct.Contains(column))
        {
            // NullCount only — skip expensive DISTINCT
            cmd.CommandText = $@"
                SELECT SUM(CASE WHEN [{column}] IS NULL THEN 1 ELSE 0 END) AS NullCount
                FROM (SELECT {(string.IsNullOrEmpty(samplingClause) ? "" : samplingClause)} [{column}] FROM [{tableName}]) AS sampled";
        }
        else
        {
            cmd.CommandText = $@"
                SELECT
                    SUM(CASE WHEN [{column}] IS NULL THEN 1 ELSE 0 END) AS NullCount,
                    COUNT(DISTINCT [{column}]) AS DistinctCount
                FROM (SELECT {(string.IsNullOrEmpty(samplingClause) ? "" : samplingClause)} [{column}] FROM [{tableName}]) AS sampled";
        }

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (await reader.ReadAsync(ct))
        {
            snapshot.NullCounts[column] = reader.GetInt64(0);
            if (!skipDistinct.Contains(column))
            {
                snapshot.DistinctCounts[column] = reader.GetInt64(1);
            }
        }
    }

    return snapshot;
}
```

### Constraints

- `TOP(N)` is SQL Server syntax — for PostgreSQL, use `LIMIT N`. Provider detection needed or use EF's raw SQL capabilities
- Sampling is approximate — null rates may vary slightly from full-table scan
- `SkipDistinctCountColumns` is additive — NullCount always runs
- Default `SamplingRate = 1.0` maintains V10 behavior

### Provider-Specific Note

For cross-provider support, the sampling clause should be provider-aware:

```csharp
private string GetSamplingClause(DbContext context, int maxRows)
{
    if (context.Database.IsSqlServer())
        return $"TOP({maxRows})";

    // PostgreSQL, SQLite: handled at query level
    return string.Empty;
}

private string GetSamplingLimit(DbContext context, int maxRows)
{
    if (context.Database.IsNpgsql() || context.Database.IsSqlite())
        return $"LIMIT {maxRows}";

    return string.Empty;
}
```

---

## 7. Deterministic Sampling (Truth Verification)

### Problem

`TruthVerificationSpecificationEvaluator.ShouldVerify()` uses `Random.Shared.NextDouble()`:

```csharp
private bool ShouldVerify() => Random.Shared.NextDouble() < _sampleRate;
```

Issues:
1. Non-deterministic across instances — different pods sample different requests for the same spec
2. Not reproducible — can't investigate why a specific request was/wasn't verified
3. Non-uniform distribution under contention (minor)

Similarly, `PersistenceVerificationHostedService.RunJobLoopAsync()` uses `Random.Shared.Next(0, 30)` for stagger.

### Solution

Use hash-based deterministic sampling. Same spec type at the same time window = same sampling decision across all instances.

### Files Modified

- `Evaluators/Decorators/TruthVerificationSpecificationEvaluator.cs`
- `Verification/PersistenceVerificationHostedService.cs`

### Implementation

#### Truth Verification Sampling

```csharp
// Replace Random.Shared-based sampling:
private bool ShouldVerify(string specType)
{
    // Hash-based: stable within 1-minute window, deterministic across instances
    var hash = HashCode.Combine(specType, DateTime.UtcNow.Minute);
    var normalized = Math.Abs(hash % 10000) / 10000.0;
    return normalized < _sampleRate;
}
```

Update call sites:

```csharp
// Before:
if (ShouldVerify())

// After:
if (ShouldVerify(spec.GetType().Name))
```

Benefits:
- Same spec type at the same minute → same decision across all pods
- No global randomness or thread contention
- Deterministic for debugging: "Was order spec verified at 14:32?" → Yes/No is reproducible
- Resolution: 0.01% granularity (10000 buckets) — sufficient for typical sample rates

#### Verification Hosted Service Stagger

```csharp
// Before:
var stagger = TimeSpan.FromSeconds(Random.Shared.Next(0, 30));

// After: Hash-based stagger — stable per job name + machine
var staggerHash = HashCode.Combine(job.Name, Environment.MachineName);
var stagger = TimeSpan.FromSeconds(Math.Abs(staggerHash % 30));
```

Benefits:
- Same job on same machine always starts at the same stagger offset
- Different jobs on same machine get different offsets (name varies)
- Same job on different machines get different offsets (machine name varies)
- Restarts don't change the stagger (no randomness)

### Constraints

- `DateTime.UtcNow.Minute` provides 1-minute stability windows — sufficient for typical verification intervals
- `HashCode.Combine` is deterministic within a process lifetime (uses a per-process seed in .NET 6+), but consistent within the same minute across instances if they use the same .NET runtime
- If cross-instance determinism is critical, use a simple string hash instead:

```csharp
private static int StableHash(string value)
{
    unchecked
    {
        int hash = 5381;
        foreach (char c in value)
            hash = ((hash << 5) + hash) + c;
        return hash;
    }
}
```

---

## Testing Requirements

### New Test File

- `tests/Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests/FitnessFunctions/V11PatchTests.cs`

### Test Cases

#### 1. Deterministic Ordering (Fix §1)

```csharp
[Fact]
public void NormalizeOrder_SameEntities_DifferentOrder_ProducesIdenticalSequence()
{
    var a = new List<TestEntity> { new(3, "C"), new(1, "A"), new(2, "B") };
    var b = new List<TestEntity> { new(2, "B"), new(3, "C"), new(1, "A") };

    var normalizedA = VerificationOrderNormalizer.Normalize<TestEntity>(a);
    var normalizedB = VerificationOrderNormalizer.Normalize<TestEntity>(b);

    Assert.Equal(normalizedA.Select(x => x.Id), normalizedB.Select(x => x.Id));
}
```

#### 2. Deep Comparison Without IEquatable (Fix §2)

```csharp
[Fact]
public void DefaultEntityComparer_EntitiesWithSameId_AreEqual()
{
    var a = new TestEntity(1, "Alice");
    var b = new TestEntity(1, "Alice"); // Different reference, same data

    Assert.True(DefaultEntityComparer.Instance.AreEqual(a, b));
}

[Fact]
public void DefaultEntityComparer_EntitiesWithDifferentId_AreNotEqual()
{
    var a = new TestEntity(1, "Alice");
    var b = new TestEntity(2, "Alice");

    Assert.False(DefaultEntityComparer.Instance.AreEqual(a, b));
}
```

#### 3. Multi-DbContext Resolution (Fix §3)

```csharp
[Fact]
public async Task TruthVerification_ResolvesCorrectContextType()
{
    // Arrange: register two contexts
    var services = new ServiceCollection();
    services.AddDbContext<OrdersDbContext>(o => o.UseInMemoryDatabase("orders"));
    services.AddDbContext<InventoryDbContext>(o => o.UseInMemoryDatabase("inventory"));
    var sp = services.BuildServiceProvider();

    using var scope = sp.CreateScope();
    var ordersContext = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();

    // Act: resolve by runtime type
    var contextType = ordersContext.GetType();
    var resolved = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);

    // Assert: same concrete type
    Assert.IsType<OrdersDbContext>(resolved);
}
```

#### 4. No Metrics Duplication (Fix §4)

```csharp
[Fact]
public void LoggingSpecificationExecutor_DoesNotEmitMetrics()
{
    // Verify no static Meter or Histogram fields exist on LoggingSpecificationExecutor
    var meterFields = typeof(LoggingSpecificationExecutor)
        .GetFields(BindingFlags.Static | BindingFlags.NonPublic)
        .Where(f => f.FieldType == typeof(Meter) || f.FieldType.Name.StartsWith("Histogram"));

    Assert.Empty(meterFields);
}
```

#### 5. FailSafe Mode Behaviors (Fix §5)

```csharp
[Fact]
public async Task FailSafe_Silent_ReturnsEmptyOnError()
{
    var evaluator = CreateFailingEvaluator(FailSafeMode.Silent);
    var result = await evaluator.ExecuteListAsync(context, spec);
    Assert.Empty(result);
}

[Fact]
public async Task FailSafe_LogAndRethrow_ThrowsOnError()
{
    var evaluator = CreateFailingEvaluator(FailSafeMode.LogAndRethrow);
    await Assert.ThrowsAsync<InvalidOperationException>(
        () => evaluator.ExecuteListAsync(context, spec));
}

[Fact]
public async Task FailSafe_RethrowCritical_SwallowsTranslationError()
{
    var evaluator = CreateFailingEvaluator(
        FailSafeMode.RethrowCritical,
        new InvalidOperationException("LINQ expression could not be translated"));
    var result = await evaluator.ExecuteListAsync(context, spec);
    Assert.Empty(result); // Safe exception → swallowed
}

[Fact]
public async Task FailSafe_RethrowCritical_RethrowsTimeout()
{
    var evaluator = CreateFailingEvaluator(
        FailSafeMode.RethrowCritical,
        new TimeoutException("Connection timed out"));
    await Assert.ThrowsAsync<TimeoutException>(
        () => evaluator.ExecuteListAsync(context, spec));
}
```

#### 6. Deterministic Sampling (Fix §7)

```csharp
[Fact]
public void ShouldVerify_SameInputs_SameResult()
{
    var specType = "OrdersByCustomerSpec";
    var minute = 42;

    var result1 = ComputeShouldVerify(specType, minute, 0.5);
    var result2 = ComputeShouldVerify(specType, minute, 0.5);

    Assert.Equal(result1, result2);
}

[Fact]
public void ShouldVerify_DifferentSpecs_DifferentResults()
{
    // At reasonable sample rates, different spec types should get
    // different sampling decisions at least some of the time
    var results = Enumerable.Range(0, 60)
        .Select(minute => ComputeShouldVerify("SpecA", minute, 0.5)
                       != ComputeShouldVerify("SpecB", minute, 0.5))
        .Count(different => different);

    Assert.True(results > 0, "Different specs should produce different decisions");
}

private static bool ComputeShouldVerify(string specType, int minute, double sampleRate)
{
    var hash = HashCode.Combine(specType, minute);
    var normalized = Math.Abs(hash % 10000) / 10000.0;
    return normalized < sampleRate;
}
```

---

## File Change Summary

### New Files (4)

| File | Purpose |
|------|---------|
| `Observability/VerificationOrderNormalizer.cs` | Deterministic ordering for verification comparisons |
| `Observability/IEntityComparer.cs` | Pluggable entity comparison interface (internal) |
| `Observability/DefaultEntityComparer.cs` | Default comparison strategy (IEquatable → Id → Structural) |
| `Evaluators/Decorators/FailSafeMode.cs` | Enum for configurable FailSafe behavior |

### Modified Files (7)

| File | Change |
|------|--------|
| `Evaluators/Decorators/TruthVerificationSpecificationEvaluator.cs` | Fix ordering (§1), comparison (§2), context resolution (§3), deterministic sampling (§7) |
| `Observability/ShadowSpecificationExecutor.cs` | Fix ordering (§1), context resolution (§3) |
| `Observability/LoggingSpecificationExecutor.cs` | Remove metrics emission (§4) — keep structured logging only |
| `Evaluators/Decorators/TelemetrySpecificationEvaluator.cs` | Add cardinality tracking (§4) — single source of metrics truth |
| `Evaluators/Decorators/FailSafeSpecificationEvaluator.cs` | Add configurable mode (§5) |
| `Observability/PersistenceFeatureFlags.cs` | Add `FailSafeMode` property (§5) |
| `Verification/DataDriftDetector.cs` | Add sampling, skip distinct (§6) |
| `Verification/DataDriftOptions.cs` | Add `SamplingRate`, `MaxSampleRows`, `SkipDistinctCountColumns` (§6) |
| `Verification/PersistenceVerificationHostedService.cs` | Deterministic stagger (§7) |
| `DependencyInjection.cs` | Wire FailSafeMode, parse new flags (§5) |

### Test Files (1)

| File | Purpose |
|------|---------|
| `tests/.../FitnessFunctions/V11PatchTests.cs` | All 6 test categories above |

---

## Non-Functional Requirements Checklist

| Requirement | How Addressed |
|-------------|---------------|
| No public API changes | All new types are `internal`. `FailSafeMode` enum is `public` but additive. No breaking changes |
| No architecture redesign | All fixes are surgical patches to existing V10 components |
| Thread-safe | `DefaultEntityComparer` is stateless singleton. `VerificationOrderNormalizer` is static/pure. Hash-based sampling is pure |
| No reflection in hot paths | `GetProperty("Id")` only in background verification. Production query paths untouched |
| Backward compatible defaults | `FailSafeMode.Silent` (V10 behavior), `SamplingRate = 1.0` (V10 behavior), all fixes opt-in or transparent |
| Deterministic | Ordering normalized, sampling hash-based, stagger hash-based |
| Performance preserved | All fixes in background/verification paths only. Zero impact on primary query execution |

---

## Migration Guide

### From V10 → V11

1. **Zero-change path:** All defaults match V10 behavior. Deploy V11 with no config changes — everything works identically.

2. **Enable safer FailSafe:**

```json
{
  "FeatureFlags": {
    "Persistence": {
      "FailSafeMode": "RethrowCritical"
    }
  }
}
```

3. **Optimize drift detection for large tables:**

```csharp
services.AddDataDriftDetection(options =>
{
    options.SamplingRate = 0.1;        // 10% sampling
    options.MaxSampleRows = 100_000;
    options.SkipDistinctCountColumns = new()
    {
        ["AuditLog"] = ["CorrelationId", "Timestamp"]
    };
});
```

---

## Rollout Strategy

| Phase | Action | Risk |
|-------|--------|------|
| 1 | Deploy V11 with existing V10 config | Zero — all fixes are transparent or opt-in |
| 2 | Monitor truth verification logs — false mismatches should drop to near-zero | Zero — ordering/comparison fixes are passive |
| 3 | Switch `FailSafeMode` to `RethrowCritical` in staging | Low — surfaces real failures |
| 4 | Enable drift sampling on high-volume tables | Low — reduces load |
| 5 | Promote `FailSafeMode: RethrowCritical` to production | Medium — may surface previously masked failures |
| 6 | Validate metric dashboards — no double counting | Zero — observability-only |
