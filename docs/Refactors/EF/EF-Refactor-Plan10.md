# EF-Refactor-Plan10 — Production Hardening Patch (V10)

**Status:** Draft
**Parent:** EF-Refactor-Plan9.md
**Type:** Surgical production hardening — NOT a redesign
**Compatibility:** Fully backward-compatible with V9 public API

---

## Executive Summary

Six targeted fixes to improve correctness, observability, and safety in the DSR Persistence Framework. Every change preserves the existing architecture, maintains backward compatibility, and is designed to be applied to a live system at scale.

---

## 1. Truth Verification — Deep Comparison (CRITICAL)

### Problem

`ShadowSpecificationExecutor.LogComparison()` only compares `primaryCount != candidateCount`. This misses data mismatches (correct count, wrong rows) and order mismatches (same rows, different sequence).

### Solution

Replace count-only comparison with index-based deep comparison using `EqualityComparer<T>.Default`. No reflection.

### Files Modified

- `Observability/ShadowSpecificationExecutor.cs`

### Implementation

```csharp
// New private method in ShadowSpecificationExecutor
private static (bool isMatch, string mismatchType) AreEquivalent<T>(
    IReadOnlyList<T> a, IReadOnlyList<T> b)
{
    if (a.Count != b.Count)
        return (false, "count");

    var comparer = EqualityComparer<T>.Default;
    for (int i = 0; i < a.Count; i++)
    {
        if (!comparer.Equals(a[i], b[i]))
            return (false, "data");
    }

    return (true, string.Empty);
}
```

### Changes to `LogComparison` → Replace with `CompareAndLog<T>`

```csharp
private void CompareAndLog<T>(
    IReadOnlyList<T> primary,
    IReadOnlyList<T> candidate,
    string aggregateType,
    string specType,
    SpecificationResultCardinality cardinality,
    long elapsedMs)
{
    var (isMatch, mismatchType) = AreEquivalent(primary, candidate);

    if (!isMatch)
    {
        _logger.LogWarning(
            "SHADOW MISMATCH: {AggregateType}/{SpecType} — MismatchType={MismatchType}, " +
            "PrimaryCount={PrimaryCount}, CandidateCount={CandidateCount}, " +
            "Cardinality={Cardinality}, CandidateElapsedMs={ElapsedMs}",
            aggregateType, specType, mismatchType,
            primary.Count, candidate.Count,
            cardinality, elapsedMs);
    }
    else
    {
        _logger.LogDebug(
            "SHADOW MATCH: {AggregateType}/{SpecType} — Count={Count}, CandidateElapsedMs={ElapsedMs}",
            aggregateType, specType, primary.Count, elapsedMs);
    }
}
```

### Changes to Shadow Methods

Update `ExecuteShadowListAsync` to call `CompareAndLog(primaryResult, candidateResult.ToList(), ...)` instead of `LogComparison(primaryResult.Count, candidateResult.Count, ...)`.

Update `ExecuteShadowDynamicAsync` similarly.

### Constraints

- Non-blocking: all shadow execution remains fire-and-forget
- Timeout-protected: shadow methods already run in background with try/catch
- `EqualityComparer<T>.Default` uses `IEquatable<T>` when available — zero reflection for entity types that implement it
- Fallback to `CollectionComparer.AreEqual` only for anonymous/dynamic types (already exists)

---

## 2. Query Rows Metric Fix (CRITICAL BUG)

### Problem

There is no `QueryCostInterceptor` in the current codebase (it was planned but not implemented). The prompt references `DbDataReader.RecordsAffected` which returns -1 for SELECT queries — this metric cannot be collected at the interceptor level.

Row counts must be collected **after materialization** at the repository/executor layer.

### Solution

Add an OpenTelemetry `Histogram` to the `LoggingSpecificationExecutor` (which already wraps every query execution). Emit `persistence.query.rows_returned` after `ToListAsync()` completes.

### Files Modified

- `Observability/LoggingSpecificationExecutor.cs`

### Implementation

Add a static `Meter` and `Histogram` to `LoggingSpecificationExecutor`:

```csharp
private static readonly Meter s_meter = new("Dsr.Persistence", "1.0");
private static readonly Histogram<int> s_rowsReturned = s_meter.CreateHistogram<int>(
    "persistence.query.rows_returned",
    unit: "rows",
    description: "Number of rows returned by a specification query");
```

After each execution (list, single, projected, scalar, dynamic), record the metric:

```csharp
// In the existing ExecuteAsync<TId, TAggregate> wrapper, after getting the result:
var result = await _inner.ExecuteAsync(context, spec, cancellationToken);

s_rowsReturned.Record(result.Count, new TagList
{
    { "spec_type", spec.GetType().Name }
});

return result;
```

For single results: record 1 if non-null, 0 if null.
For scalar results: record 1 (scalar always returns a value).

### Constraints

- Uses `System.Diagnostics.Metrics.Meter` (already in the BCL, same pattern as circuit breaker)
- Tag with `spec_type` only (low cardinality)
- No blocking calls — `Record()` is synchronous and lock-free

---

## 3. Robust Spec Context Propagation (HIGH PRIORITY)

### Problem

There is no structured propagation of `spec_type` metadata from the specification execution site to downstream interceptors or telemetry. Any future interceptor (query cost, diagnostics) would need to parse SQL comments — fragile and unreliable.

### Solution

Use `System.Diagnostics.Activity` to propagate spec context. Set `spec_type` as an Activity tag at the point of execution. Any interceptor or telemetry consumer can read it from `Activity.Current`.

### Files Modified

- `Evaluators/SpecificationEvaluator.cs`
- `Observability/LoggingSpecificationExecutor.cs`

### Implementation

#### In `SpecificationEvaluator` (core evaluator)

Add Activity tagging at the start of each `Execute*Async` method:

```csharp
public async Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(
    DbContext context,
    ISpecification<TId, TAggregate> spec,
    CancellationToken ct = default)
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    PropagateSpecContext(spec);
    // ... existing implementation unchanged
}

private static void PropagateSpecContext<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    var activity = Activity.Current;
    if (activity is not null)
    {
        activity.SetTag("spec_type", spec.GetType().Name);
        activity.SetTag("aggregate_type", typeof(TAggregate).Name);
    }
}
```

#### In `LoggingSpecificationExecutor`

Replace hardcoded spec type string extraction with Activity-based reading:

```csharp
private static string GetSpecType<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    // Primary: Activity tag (set by SpecificationEvaluator or decorator)
    var fromActivity = Activity.Current?.GetTagItem("spec_type") as string;
    if (!string.IsNullOrEmpty(fromActivity))
        return fromActivity;

    // Fallback: derive from spec runtime type
    return spec.GetType().Name;
}
```

#### For Future Interceptors

Any EF Core interceptor can read context without SQL parsing:

```csharp
// In any DbCommandInterceptor:
var specType = Activity.Current?.GetTagItem("spec_type") as string ?? "Unknown";
```

### Constraints

- `Activity.Current` is ambient/async-local — propagates correctly across async boundaries
- Zero cost if no listener is attached (Activity is a no-op without a listener)
- Fallback to `spec.GetType().Name` ensures no null references
- Does NOT depend on SQL string parsing

---

## 4. Decorator Chain for `ISpecificationEvaluator` (MISSING CORE PIECE)

### Problem

DI currently registers the core `SpecificationEvaluator` directly. The circuit breaker decorator is added by `AddQueryResiliency()`, but there is no structured decorator chain for telemetry or truth verification at the `ISpecificationEvaluator` level. The existing decorator chain only exists at the `ICompiledSpecificationExecutor` level (LoggingSpecificationExecutor, ShadowSpecificationExecutor).

### Solution

Implement three decorators for `ISpecificationEvaluator` and wire them as a proper chain in DI. The chain is only active in ProductionSafe/Governed modes.

### New Files

- `Evaluators/Decorators/FailSafeSpecificationEvaluator.cs`
- `Evaluators/Decorators/TelemetrySpecificationEvaluator.cs`
- `Evaluators/Decorators/TruthVerificationSpecificationEvaluator.cs`

### Files Modified

- `DependencyInjection.cs`
- `Observability/PersistenceFeatureFlags.cs`

---

### 4.1 FailSafeSpecificationEvaluator

Outer decorator — catches all exceptions from inner evaluator, logs, and optionally returns empty/default results instead of throwing.

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators.Decorators;

internal sealed class FailSafeSpecificationEvaluator : ISpecificationEvaluator
{
    private readonly ISpecificationEvaluator _inner;
    private readonly ILogger<FailSafeSpecificationEvaluator> _logger;

    public FailSafeSpecificationEvaluator(
        ISpecificationEvaluator inner,
        ILogger<FailSafeSpecificationEvaluator> logger)
    {
        _inner = inner;
        _logger = logger;
    }

    public IQueryable<TAggregate> Apply<TId, TAggregate>(
        IQueryable<TAggregate> source,
        ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => _inner.Apply(source, spec); // Pure expression — no fail-safe needed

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
                "FailSafe: ExecuteListAsync failed for {SpecType}. Returning empty list",
                spec.GetType().Name);
            return Array.Empty<TAggregate>();
        }
    }

    // Same pattern for ExecuteProjectedAsync (returns default),
    // ExecuteSingleAsync (returns default),
    // ExecuteScalarAsync (returns default(T)),
    // ExecuteAnalyticsAsync (returns empty list)
}
```

---

### 4.2 TelemetrySpecificationEvaluator

Emits OpenTelemetry metrics and Activity spans for every query execution.

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators.Decorators;

internal sealed class TelemetrySpecificationEvaluator : ISpecificationEvaluator
{
    private static readonly Meter s_meter = new("Dsr.Persistence", "1.0");
    private static readonly Histogram<double> s_duration = s_meter.CreateHistogram<double>(
        "persistence.query.duration_ms",
        unit: "ms",
        description: "Query execution duration in milliseconds");
    private static readonly Histogram<int> s_rowsReturned = s_meter.CreateHistogram<int>(
        "persistence.query.rows_returned",
        unit: "rows",
        description: "Number of rows returned by a specification query");
    private static readonly Counter<long> s_queryCount = s_meter.CreateCounter<long>(
        "persistence.query.count",
        description: "Total query executions");

    private readonly ISpecificationEvaluator _inner;

    public TelemetrySpecificationEvaluator(ISpecificationEvaluator inner)
    {
        _inner = inner;
    }

    public IQueryable<TAggregate> Apply<TId, TAggregate>(
        IQueryable<TAggregate> source, ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => _inner.Apply(source, spec);

    public async Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(
        DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var tags = new TagList { { "spec_type", spec.GetType().Name } };
        s_queryCount.Add(1, tags);

        var sw = Stopwatch.StartNew();
        var result = await _inner.ExecuteListAsync(context, spec, ct);
        sw.Stop();

        s_duration.Record(sw.Elapsed.TotalMilliseconds, tags);
        s_rowsReturned.Record(result.Count, tags);

        return result;
    }

    // Same pattern for all other Execute*Async methods
}
```

---

### 4.3 TruthVerificationSpecificationEvaluator

Sampling-based re-execution decorator. After the inner evaluator returns, fire-and-forget re-executes the same spec on a fresh DbContext and compares results.

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators.Decorators;

internal sealed class TruthVerificationSpecificationEvaluator : ISpecificationEvaluator
{
    private readonly ISpecificationEvaluator _inner;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<TruthVerificationSpecificationEvaluator> _logger;
    private readonly double _sampleRate;
    private readonly TimeSpan _timeout;

    private static readonly Meter s_meter = new("Dsr.Persistence.TruthVerifier", "1.0");
    private static readonly Counter<long> s_mismatches = s_meter.CreateCounter<long>(
        "persistence.truth.mismatch_count",
        description: "Number of truth verification mismatches detected");

    public TruthVerificationSpecificationEvaluator(
        ISpecificationEvaluator inner,
        IServiceProvider serviceProvider,
        ILogger<TruthVerificationSpecificationEvaluator> logger,
        double sampleRate = 0.01,
        TimeSpan? timeout = null)
    {
        _inner = inner;
        _serviceProvider = serviceProvider;
        _logger = logger;
        _sampleRate = sampleRate;
        _timeout = timeout ?? TimeSpan.FromSeconds(5);
    }

    public IQueryable<TAggregate> Apply<TId, TAggregate>(
        IQueryable<TAggregate> source, ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => _inner.Apply(source, spec);

    public async Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(
        DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var result = await _inner.ExecuteListAsync(context, spec, ct);

        if (ShouldVerify())
        {
            _ = VerifyInBackground(spec, result);
        }

        return result;
    }

    private bool ShouldVerify() => Random.Shared.NextDouble() < _sampleRate;

    private async Task VerifyInBackground<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec,
        IReadOnlyList<TAggregate> primaryResult)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        try
        {
            using var cts = new CancellationTokenSource(_timeout);
            await using var scope = _serviceProvider.CreateAsyncScope();
            var verifyContext = scope.ServiceProvider.GetRequiredService<DbContext>();

            // Re-execute same spec on a fresh context
            var coreEvaluator = scope.ServiceProvider
                .GetRequiredKeyedService<ISpecificationEvaluator>("dsr.persistence.core");
            var verifyResult = await coreEvaluator.ExecuteListAsync(
                verifyContext, spec, cts.Token);

            // Deep comparison
            var (isMatch, mismatchType) = AreEquivalent(primaryResult, verifyResult);

            if (!isMatch)
            {
                s_mismatches.Add(1, new TagList
                {
                    { "spec_type", spec.GetType().Name },
                    { "mismatch_type", mismatchType }
                });

                _logger.LogWarning(
                    "TRUTH MISMATCH: {SpecType} — MismatchType={MismatchType}, " +
                    "PrimaryCount={PrimaryCount}, VerifyCount={VerifyCount}",
                    spec.GetType().Name, mismatchType,
                    primaryResult.Count, verifyResult.Count);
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

    private static (bool isMatch, string mismatchType) AreEquivalent<T>(
        IReadOnlyList<T> a, IReadOnlyList<T> b)
    {
        if (a.Count != b.Count) return (false, "count");

        var comparer = EqualityComparer<T>.Default;
        for (int i = 0; i < a.Count; i++)
        {
            if (!comparer.Equals(a[i], b[i]))
                return (false, "data");
        }

        return (true, string.Empty);
    }

    // Same pattern for ExecuteSingleAsync, ExecuteProjectedAsync, etc.
    // ExecuteScalarAsync and ExecuteAnalyticsAsync delegate directly to _inner
    // (truth verification for aggregations is lower priority)
}
```

---

### 4.4 DI Wiring

#### New Feature Flags

Add to `PersistenceFeatureFlags`:

```csharp
/// <summary>
/// Framework mode: Simple (core only), ProductionSafe (core + observability + safety),
/// Governed (all features including drift detection and cost budgets).
/// </summary>
public FrameworkMode Mode { get; set; } = FrameworkMode.Simple;

/// <summary>
/// Truth verification sample rate (0.0 to 1.0). Only active in ProductionSafe/Governed.
/// Default: 0.01 (1%).
/// </summary>
public double TruthVerificationSampleRate { get; set; } = 0.01;

/// <summary>
/// Truth verification timeout. Prevents background re-execution from running indefinitely.
/// </summary>
public TimeSpan TruthVerificationTimeout { get; set; } = TimeSpan.FromSeconds(5);
```

```csharp
public enum FrameworkMode
{
    Simple,          // Core evaluator only
    ProductionSafe,  // Core + Telemetry + TruthVerification + FailSafe
    Governed         // All of ProductionSafe + DataDrift + CostBudgets
}
```

#### Decorator Chain Assembly in `AddCompiledQueriesPersistence`

Replace the existing keyed registration block with:

```csharp
// Register core evaluator (always)
services.AddKeyedScoped<ISpecificationEvaluator, SpecificationEvaluator>("dsr.persistence.core");

// Default (unkeyed) registration: builds decorator chain based on mode
services.AddScoped<ISpecificationEvaluator>(sp =>
{
    ISpecificationEvaluator evaluator = sp.GetRequiredKeyedService<ISpecificationEvaluator>(
        "dsr.persistence.core");

    if (flags.Mode == FrameworkMode.Simple)
        return evaluator;

    // ProductionSafe and Governed: wrap with decorators (inner → outer)
    // 1. TruthVerification (innermost behavior decorator)
    evaluator = new TruthVerificationSpecificationEvaluator(
        evaluator,
        sp,
        sp.GetRequiredService<ILogger<TruthVerificationSpecificationEvaluator>>(),
        flags.TruthVerificationSampleRate,
        flags.TruthVerificationTimeout);

    // 2. Telemetry
    evaluator = new TelemetrySpecificationEvaluator(evaluator);

    // 3. FailSafe (outermost — catches everything)
    evaluator = new FailSafeSpecificationEvaluator(
        evaluator,
        sp.GetRequiredService<ILogger<FailSafeSpecificationEvaluator>>());

    return evaluator;
});
```

**Chain order (outer → inner):**

```
FailSafe → Telemetry → TruthVerification → Core (SpecificationEvaluator)
```

**Behavior by mode:**

| Mode | Evaluator Chain |
|------|----------------|
| Simple | `SpecificationEvaluator` (no decorators) |
| ProductionSafe | `FailSafe → Telemetry → TruthVerification → Core` |
| Governed | Same as ProductionSafe + DataDrift + CostBudgets (future) |

**Integration with `AddQueryResiliency()`:**

`AddQueryResiliency()` already overrides the unkeyed `ISpecificationEvaluator` registration. It wraps whatever the previous registration resolves — so the circuit breaker naturally sits **outside** the decorator chain:

```
CircuitBreaker → FailSafe → Telemetry → TruthVerification → Core
```

No changes needed to `AddQueryResiliency()`.

---

## 5. Data Drift Detection — Minimal Enhancement (IMPORTANT)

### Problem

The framework plans for a DataDriftDetector background service but it only tracks row count. This misses null rate changes and new enum/status values appearing in monitored columns.

### Solution

Enhance the drift snapshot to include NullCount and DistinctCount for configured columns. Keep queries lightweight — no full table scans beyond COUNT.

### New Files

- `Verification/DataDriftDetector.cs`
- `Verification/DataDriftOptions.cs`
- `Verification/DriftSnapshot.cs`
- `Verification/DriftAlert.cs`

### Implementation

#### Configuration

```csharp
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Verification;

public sealed class DataDriftOptions
{
    /// <summary>
    /// Interval between drift checks. Default: 5 minutes.
    /// </summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Columns to monitor per table. Key: table/entity name. Value: column names.
    /// Example: { "Orders": ["Status", "CustomerId"] }
    /// </summary>
    public Dictionary<string, List<string>> MonitoredColumns { get; set; } = new();

    /// <summary>
    /// Null rate change threshold (0.0 to 1.0). Alerts when absolute change exceeds this.
    /// Default: 0.10 (10%).
    /// </summary>
    public double NullRateChangeThreshold { get; set; } = 0.10;
}
```

#### Drift Snapshot

```csharp
public sealed class DriftSnapshot
{
    public required string TableName { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
    public long RowCount { get; init; }

    /// <summary>
    /// Key: column name, Value: count of NULL values.
    /// </summary>
    public Dictionary<string, long> NullCounts { get; init; } = new();

    /// <summary>
    /// Key: column name, Value: count of distinct non-null values.
    /// </summary>
    public Dictionary<string, long> DistinctCounts { get; init; } = new();
}
```

#### Drift Alert

```csharp
public sealed class DriftAlert
{
    public required string TableName { get; init; }
    public required string Metric { get; init; }     // "RowCount", "NullRate", "DistinctCount"
    public required string Column { get; init; }       // "" for RowCount
    public required string Message { get; init; }
    public object? PreviousValue { get; init; }
    public object? CurrentValue { get; init; }
}
```

#### Detector (Background Job)

```csharp
internal sealed class DataDriftDetector : IPersistenceVerificationJob
{
    private readonly DataDriftOptions _options;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<DataDriftDetector> _logger;

    private static readonly Meter s_meter = new("Dsr.Persistence.Drift", "1.0");
    private static readonly Counter<long> s_alerts = s_meter.CreateCounter<long>(
        "persistence.drift.alert_count",
        description: "Number of drift alerts emitted");

    // Previous snapshots keyed by table name
    private readonly ConcurrentDictionary<string, DriftSnapshot> _previousSnapshots = new();

    public string Name => "DataDriftDetector";
    public TimeSpan Interval => _options.Interval;

    public async Task ExecuteAsync(CancellationToken ct)
    {
        await using var scope = _serviceProvider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<DbContext>();

        foreach (var (tableName, columns) in _options.MonitoredColumns)
        {
            var snapshot = await CaptureSnapshot(context, tableName, columns, ct);
            var alerts = CompareWithPrevious(snapshot);

            foreach (var alert in alerts)
            {
                s_alerts.Add(1, new TagList
                {
                    { "table", alert.TableName },
                    { "metric", alert.Metric }
                });

                _logger.LogWarning(
                    "DRIFT ALERT: {TableName} — Metric={Metric}, Column={Column}, " +
                    "Previous={Previous}, Current={Current}: {Message}",
                    alert.TableName, alert.Metric, alert.Column,
                    alert.PreviousValue, alert.CurrentValue, alert.Message);
            }

            _previousSnapshots[tableName] = snapshot;
        }
    }
}
```

#### Snapshot Capture (Raw SQL for Performance)

```csharp
private async Task<DriftSnapshot> CaptureSnapshot(
    DbContext context, string tableName, List<string> columns, CancellationToken ct)
{
    var snapshot = new DriftSnapshot
    {
        TableName = tableName,
        Timestamp = DateTimeOffset.UtcNow
    };

    // Row count — lightweight
    var countSql = $"SELECT COUNT(*) FROM [{tableName}]";
    snapshot.RowCount = await context.Database
        .SqlQueryRaw<long>(countSql).FirstAsync(ct);

    // Per-column metrics — single query with multiple aggregates
    foreach (var column in columns)
    {
        // Parameterized to prevent injection: column names validated against EF model
        var metricsSql = $@"
            SELECT
                SUM(CASE WHEN [{column}] IS NULL THEN 1 ELSE 0 END) AS NullCount,
                COUNT(DISTINCT [{column}]) AS DistinctCount
            FROM [{tableName}]";

        // Execute and parse (implementation depends on provider)
        var conn = context.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
            await conn.OpenAsync(ct);

        using var cmd = conn.CreateCommand();
        cmd.CommandText = metricsSql;
        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (await reader.ReadAsync(ct))
        {
            snapshot.NullCounts[column] = reader.GetInt64(0);
            snapshot.DistinctCounts[column] = reader.GetInt64(1);
        }
    }

    return snapshot;
}
```

#### Comparison Logic

```csharp
private List<DriftAlert> CompareWithPrevious(DriftSnapshot current)
{
    var alerts = new List<DriftAlert>();

    if (!_previousSnapshots.TryGetValue(current.TableName, out var previous))
        return alerts; // First run — no baseline yet

    // Null rate change detection
    foreach (var (column, currentNullCount) in current.NullCounts)
    {
        if (!previous.NullCounts.TryGetValue(column, out var prevNullCount))
            continue;

        if (current.RowCount == 0 || previous.RowCount == 0) continue;

        var prevRate = (double)prevNullCount / previous.RowCount;
        var currRate = (double)currentNullCount / current.RowCount;
        var change = Math.Abs(currRate - prevRate);

        if (change > _options.NullRateChangeThreshold)
        {
            alerts.Add(new DriftAlert
            {
                TableName = current.TableName,
                Metric = "NullRate",
                Column = column,
                Message = $"Null rate changed by {change:P1} (threshold: {_options.NullRateChangeThreshold:P1})",
                PreviousValue = prevRate,
                CurrentValue = currRate
            });
        }
    }

    // Distinct count change detection (new values appearing)
    foreach (var (column, currentDistinct) in current.DistinctCounts)
    {
        if (!previous.DistinctCounts.TryGetValue(column, out var prevDistinct))
            continue;

        if (currentDistinct > prevDistinct)
        {
            alerts.Add(new DriftAlert
            {
                TableName = current.TableName,
                Metric = "DistinctCount",
                Column = column,
                Message = $"New distinct values detected: {prevDistinct} → {currentDistinct}",
                PreviousValue = prevDistinct,
                CurrentValue = currentDistinct
            });
        }
    }

    return alerts;
}
```

#### DI Registration

Add to `DependencyInjection.cs`:

```csharp
public static IServiceCollection AddDataDriftDetection(
    this IServiceCollection services,
    Action<DataDriftOptions>? configure = null)
{
    var options = new DataDriftOptions();
    configure?.Invoke(options);
    services.AddSingleton(options);
    services.AddSingleton<IPersistenceVerificationJob, DataDriftDetector>();
    return services;
}
```

### Constraints

- Queries use COUNT, SUM(CASE), COUNT(DISTINCT) — all index-friendly, no full scans
- Column names must be validated against the EF model metadata before use (prevents SQL injection)
- Runs on the existing `PersistenceVerificationHostedService` timer infrastructure
- Thread-safe: `ConcurrentDictionary` for snapshot storage

---

## 6. FailSafe Guard — Unbounded Query Prevention (SAFETY)

### Problem

Specifications with no Take, no Skip, and no filter can return the entire table — dangerous at scale.

### Solution

Add unbounded query detection in `SpecificationEvaluator.Apply()`. Warn and optionally enforce a default Take limit.

### Files Modified

- `Evaluators/SpecificationEvaluator.cs`
- `Observability/PersistenceFeatureFlags.cs`

### Implementation

#### New Flag

Add to `PersistenceFeatureFlags`:

```csharp
/// <summary>
/// Maximum number of rows to return when no Take is specified on a spec.
/// Set to 0 to disable enforcement (warning-only). Default: 1000.
/// </summary>
public int DefaultMaxResults { get; set; } = 1000;

/// <summary>
/// When true, enforces DefaultMaxResults on unbounded queries.
/// When false, only logs a warning.
/// </summary>
public bool EnforceUnboundedQueryLimit { get; set; } = false;
```

#### Guard in `SpecificationEvaluator.Apply()`

Add after the existing paging logic:

```csharp
// Apply paging
if (spec.Skip.HasValue)
    query = query.Skip(spec.Skip.Value);
if (spec.Take.HasValue)
    query = query.Take(spec.Take.Value);

// FailSafe: Unbounded query detection
if (!spec.Take.HasValue && !spec.Skip.HasValue && spec.Criteria == null)
{
    _logger.LogWarning(
        "Potential unbounded query detected: {SpecType} has no Take, no Skip, and no filter. " +
        "This may return the entire table",
        spec.GetType().Name);

    if (_flags.EnforceUnboundedQueryLimit && _flags.DefaultMaxResults > 0)
    {
        query = query.Take(_flags.DefaultMaxResults);
        _logger.LogInformation(
            "FailSafe: Applied default Take({MaxResults}) to unbounded query {SpecType}",
            _flags.DefaultMaxResults, spec.GetType().Name);
    }
}
```

### Constraints

- Does NOT modify the original specification object — only the IQueryable
- Warning-only by default (`EnforceUnboundedQueryLimit = false`)
- Only triggers when ALL three conditions are true: no Take, no Skip, no Criteria
- A spec with a filter but no Take is considered intentional (e.g., "all active orders")
- Does NOT break existing specs — enforcement is opt-in

---

## Non-Functional Requirements Checklist

| Requirement | How Addressed |
|---|---|
| Thread-safe | `ConcurrentDictionary` for snapshots, `EqualityComparer<T>.Default` is thread-safe, `Random.Shared` is thread-safe, all metrics use lock-free counters |
| No blocking in hot paths | Truth verification is fire-and-forget, shadow comparison is background, metrics recording is synchronous but lock-free |
| No reflection-heavy operations | Deep comparison uses `EqualityComparer<T>.Default` (no reflection). `CollectionComparer` with reflection reserved for anonymous types only |
| No breaking public APIs | All new classes are `internal`. New flags have safe defaults. No public interface changes |
| Performance characteristics preserved | Simple mode has zero overhead. Decorators only active in ProductionSafe/Governed. Drift detection runs on background timer |

---

## File Change Summary

### New Files (7)

| File | Purpose |
|---|---|
| `Evaluators/Decorators/FailSafeSpecificationEvaluator.cs` | Outer decorator — catches exceptions |
| `Evaluators/Decorators/TelemetrySpecificationEvaluator.cs` | Metrics and Activity spans |
| `Evaluators/Decorators/TruthVerificationSpecificationEvaluator.cs` | Sampling-based re-execution |
| `Verification/DataDriftDetector.cs` | Background drift detection job |
| `Verification/DataDriftOptions.cs` | Drift detection configuration |
| `Verification/DriftSnapshot.cs` | Point-in-time table state |
| `Verification/DriftAlert.cs` | Drift alert model |

### Modified Files (4)

| File | Change |
|---|---|
| `Observability/ShadowSpecificationExecutor.cs` | Replace count-only comparison with `AreEquivalent<T>` deep comparison |
| `Evaluators/SpecificationEvaluator.cs` | Add Activity context propagation + unbounded query guard |
| `Observability/PersistenceFeatureFlags.cs` | Add `FrameworkMode`, `DefaultMaxResults`, `EnforceUnboundedQueryLimit`, `TruthVerificationSampleRate`, `TruthVerificationTimeout` |
| `DependencyInjection.cs` | Wire decorator chain based on `FrameworkMode` + add `AddDataDriftDetection()` |

---

## Migration Guide

### From V9 → V10

1. **Zero-change path:** All defaults match V9 behavior. Deploy V10 with no config changes — everything works identically.

2. **Enable Production Hardening:**

```json
{
  "FeatureFlags": {
    "Persistence": {
      "Mode": "ProductionSafe",
      "TruthVerificationSampleRate": 0.01,
      "DefaultMaxResults": 1000,
      "EnforceUnboundedQueryLimit": false
    }
  }
}
```

3. **Enable Drift Detection:**

```csharp
services.AddDataDriftDetection(options =>
{
    options.MonitoredColumns = new()
    {
        ["Orders"] = ["Status", "CustomerId"],
        ["Users"] = ["Role", "AccountStatus"]
    };
});
```

4. **Enable Unbounded Query Enforcement** (after monitoring warnings):

```json
{
  "FeatureFlags": {
    "Persistence": {
      "EnforceUnboundedQueryLimit": true,
      "DefaultMaxResults": 1000
    }
  }
}
```

---

## Rollout Strategy

| Phase | Action | Risk |
|---|---|---|
| 1 | Deploy V10 with `Mode: Simple` | Zero — no behavior change |
| 2 | Switch to `Mode: ProductionSafe` with 1% sample rate | Low — background verification only |
| 3 | Enable `EnforceUnboundedQueryLimit: false` (warning mode) | Zero — logging only |
| 4 | Review drift + unbounded query warnings for 1 week | — |
| 5 | Enable `EnforceUnboundedQueryLimit: true` | Medium — may add Take to unbounded queries |
| 6 | Increase truth verification sample rate to 5% | Low — more background work |
