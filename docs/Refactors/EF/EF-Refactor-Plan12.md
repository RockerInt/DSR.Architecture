# EF-Refactor-Plan12 — Deep Production Hardening Patch (V12)

**Status:** Draft
**Parent:** EF-Refactor-Plan11.md
**Type:** Production hardening — NOT a redesign
**Compatibility:** Fully backward-compatible with V11 public API

---

## Executive Summary

Fourteen surgical fixes targeting issues that only manifest under production load, distributed deployment, or adversarial data conditions. Every issue identified here survived V10 and V11 reviews. These are the kind of problems that cause 3AM pages — silent data corruption, thread pool starvation, memory pressure spikes, and misleading observability that points you in the wrong direction while the real problem compounds.

---

## 1. Fire-and-Forget Shadow Tasks Swallow Exceptions and Starve the Thread Pool (CRITICAL)

### Problem

`ShadowSpecificationExecutor` uses the discard pattern (`_ = ExecuteShadowListAsync(...)`) for all shadow executions. This creates unobserved `Task` objects. While the inner `try/catch` prevents `UnobservedTaskException` from crashing the process, the pattern has two critical production issues:

1. **Thread pool starvation under load**: Every sampled request spawns a background task that acquires a new `DbContext` from DI (creating a new scope), opens a new database connection, and executes a full query. At 10% sample rate with 1,000 RPS, that is 100 additional database connections per second with zero backpressure. The thread pool has no way to signal "I'm overloaded" — it just queues more work items until connections are exhausted or the pool degrades.

2. **CancellationToken passed to fire-and-forget**: The `cancellationToken` from the original request is passed into the shadow task. When the HTTP request completes and the token is cancelled, the shadow task's `DbContext` scope is disposed concurrently with an in-flight query, causing `ObjectDisposedException` that is silently caught — but the database connection may not be cleanly returned to the pool.

### Real-World Failure Scenario

During a traffic spike, shadow execution doubles the effective database connection count. Connection pool exhaustion causes primary queries to time out. The circuit breaker opens. All queries fail. Monitoring shows "circuit breaker open" but the root cause (shadow execution amplification) is invisible because shadow errors are logged at `Error` level with no dedicated metric — they blend into the noise.

### Root Cause

V11 addressed deterministic sampling but did not add concurrency limits or connection pool awareness to shadow execution. The fire-and-forget pattern has no backpressure mechanism.

### Solution

1. Use a bounded `Channel<T>` to queue shadow work with a fixed concurrency limit.
2. Create a dedicated `CancellationTokenSource` for shadow tasks (not tied to the request).
3. Add a metric for shadow queue depth and dropped shadow executions.

### Implementation

```csharp
// Observability/ShadowExecutionChannel.cs
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;

/// <summary>
/// Bounded work queue for shadow execution. Provides backpressure when shadow
/// work exceeds capacity — excess items are dropped (not blocked), preserving
/// primary query latency.
/// </summary>
internal sealed class ShadowExecutionChannel : BackgroundService
{
    private readonly Channel<Func<CancellationToken, Task>> _channel;
    private readonly ILogger<ShadowExecutionChannel> _logger;
    private readonly int _maxConcurrency;
    private long _droppedCount;

    public ShadowExecutionChannel(
        ILogger<ShadowExecutionChannel> logger,
        int capacity = 64,
        int maxConcurrency = 4)
    {
        _logger = logger;
        _maxConcurrency = maxConcurrency;
        _channel = Channel.CreateBounded<Func<CancellationToken, Task>>(
            new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = false,
                SingleWriter = false
            });
    }

    public bool TryEnqueue(Func<CancellationToken, Task> work)
    {
        if (_channel.Writer.TryWrite(work))
            return true;

        Interlocked.Increment(ref _droppedCount);
        return false;
    }

    public long DroppedCount => Interlocked.Read(ref _droppedCount);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var semaphore = new SemaphoreSlim(_maxConcurrency);
        await foreach (var work in _channel.Reader.ReadAllAsync(stoppingToken))
        {
            await semaphore.WaitAsync(stoppingToken);
            _ = Task.Run(async () =>
            {
                try
                {
                    await work(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    // Host shutting down — expected
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Shadow execution failed");
                }
                finally
                {
                    semaphore.Release();
                }
            }, stoppingToken);
        }
    }
}
```

**Changes to `ShadowSpecificationExecutor`:**

```csharp
// Replace: _ = ExecuteShadowListAsync(context, spec, primaryResult, ...cancellationToken);
// With:
_shadowChannel.TryEnqueue(async shadowCt =>
{
    await using var scope = _serviceProvider.CreateAsyncScope();
    await using var shadowContext = scope.ServiceProvider.GetRequiredService<DbContext>();
    // ... execute and compare using shadowCt, NOT the request cancellationToken
});
```

### Constraints
- No public API changes
- Shadow channel registered as `IHostedService` only when `ShadowModeEnabled` is true
- Drop-oldest strategy ensures primary path is never blocked

---

## 2. DbContext Resolved as Base Type in Shadow Execution Breaks Multi-Context (CRITICAL)

### Problem

In every shadow execution method, the `DbContext` is resolved as the abstract base type:

```csharp
await using var shadowContext = scope.ServiceProvider.GetRequiredService<DbContext>();
```

If the application registers multiple `DbContext` types (e.g., `OrdersDbContext`, `InventoryDbContext`), this resolves whichever was registered last (or throws `InvalidOperationException` if none is registered as the base `DbContext`). The shadow query runs against the **wrong database** or fails entirely.

### Real-World Failure Scenario

Application has `CatalogContext` and `OrdersContext`. Shadow verification for an `Order` query accidentally runs against `CatalogContext`. The query succeeds (EF generates SQL for the `Order` table which may not exist) and logs "SHADOW MISMATCH" — a false positive. The team investigates phantom mismatches for days before realizing the shadow was querying the wrong database.

### Root Cause

V11 §3 fixed multi-context resolution for the primary path but the shadow execution methods were not updated. The `_originalContext` parameter is received but unused (it's even named with an underscore prefix indicating intentional non-use).

### Solution

Capture the runtime type of the original `DbContext` and resolve the same type in the shadow scope.

### Implementation

```csharp
// In each shadow execution method, replace:
await using var shadowContext = scope.ServiceProvider.GetRequiredService<DbContext>();

// With:
var contextType = _originalContext.GetType(); // was: _originalContext (unused parameter)
await using var shadowContext = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
```

**Parameter rename** (all shadow methods): `DbContext _originalContext` → `DbContext originalContext` (remove the discard prefix since it's now used).

### Constraints
- No public API changes
- Purely internal parameter usage change
- Same DI scope pattern preserved

---

## 3. Reflection-Based Aggregation Methods Leak Task Results and Lack Caching (HIGH)

### Problem

`SpecificationEvaluator` and `AutoCompiledSpecificationExecutor` both use reflection to invoke EF Core's `SumAsync`, `AverageAsync`, `MaxAsync`, `MinAsync`. The pattern:

```csharp
var task = (Task)typedMethod.Invoke(null, args)!;
await task.ConfigureAwait(false);
return task.GetType().GetProperty("Result")!.GetValue(task);
```

Has three issues:

1. **`GetProperty("Result")` on a completed Task**: Accessing `.Result` on a faulted or cancelled task through reflection does not throw `AggregateException` — it returns `null` or the default. Silent null result for a failed aggregation.

2. **Reflection on every call**: `GetMethods().Where().First()` scans all `EntityFrameworkQueryableExtensions` methods (100+) on every aggregation call. No caching of `MethodInfo`.

3. **Duplicate logic**: The same reflection aggregation exists in both `SpecificationEvaluator` and `AutoCompiledSpecificationExecutor` — a correctness fix in one will be missed in the other.

### Real-World Failure Scenario

A `SumAsync` call on an empty set with a non-nullable selector returns `0`. But if the underlying query is cancelled mid-flight, the reflection-based `.Result` access returns `null`, which is boxed and cast to `T` (a value type) — throwing `NullReferenceException`. The exception message gives no indication it was a cancelled aggregation, making it extremely hard to diagnose.

### Root Cause

Reflection-based task unwrapping bypasses the normal `async/await` exception propagation. V11 did not address the aggregation helper duplication or the reflection performance overhead.

### Solution

1. Extract a shared `ReflectionAggregationHelper` with cached `MethodInfo` lookups.
2. Use `((dynamic)task)` or compile a delegate for proper async unwrapping.
3. Single source of truth for aggregation execution.

### Implementation

```csharp
// Evaluators/ReflectionAggregationHelper.cs
using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.EntityFrameworkCore;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;

/// <summary>
/// Cached reflection-based invocation of EF Core aggregation methods.
/// Single source of truth — used by both SpecificationEvaluator and
/// AutoCompiledSpecificationExecutor.
/// </summary>
internal static class ReflectionAggregationHelper
{
    private static readonly ConcurrentDictionary<(string method, int genericArgCount), MethodInfo> _methodCache = new();

    public static async Task<object> ExecuteAggregationAsync(
        IQueryable query,
        string methodName,
        Type sourceType,
        Type selectorReturnType,
        LambdaExpression selector,
        CancellationToken ct,
        bool isTwoGenericArgs = false)
    {
        var key = (methodName, isTwoGenericArgs ? 2 : 1);
        var method = _methodCache.GetOrAdd(key, k =>
            typeof(EntityFrameworkQueryableExtensions)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == k.method && m.IsGenericMethodDefinition)
                .First(m => m.GetGenericArguments().Length == k.genericArgCount));

        var genericArgs = isTwoGenericArgs
            ? new[] { sourceType, selectorReturnType }
            : new[] { sourceType };

        var typedMethod = method.MakeGenericMethod(genericArgs);
        var task = (Task)typedMethod.Invoke(null, new object[] { query, selector, ct })!;

        // Proper async unwrapping — propagates cancellation and faults correctly
        await task.ConfigureAwait(false);

        if (task.IsFaulted)
            throw task.Exception!.InnerException ?? task.Exception;
        if (task.IsCanceled)
            throw new OperationCanceledException(ct);

        return task.GetType().GetProperty("Result")!.GetValue(task)!;
    }
}
```

### Constraints
- Internal only, no public API change
- Both `SpecificationEvaluator` and `AutoCompiledSpecificationExecutor` delegate to this helper
- `MethodInfo` cached per (methodName, genericArgCount) — bounded and small

---

## 4. CollectionComparer Reflection Causes LOH Pressure on Large Result Sets (HIGH)

### Problem

`CollectionComparer.StructurallyEqual` uses `GetProperties(BindingFlags.Public | BindingFlags.Instance)` for every element in the comparison. For a result set of 10,000 entities with 20 properties each, this performs 200,000 `PropertyInfo` lookups and 200,000 `GetValue` calls (each boxing value types).

Additionally, `CollectionsEqual` calls `.Cast<object>().ToList()` on both collections — materializing two new `List<object>` copies. For collections with >85,000 bytes, these land on the Large Object Heap (LOH), causing Gen2 GC pauses.

### Real-World Failure Scenario

Shadow verification samples a query returning 50,000 rows. The comparison allocates two 50K `List<object>` copies (LOH), then performs 50K × N reflection calls. GC Gen2 collection spikes, causing p99 latency to jump across all requests (GC is process-wide). The latency spike triggers the circuit breaker. All queries fail for 30 seconds.

### Root Cause

V11 added `CollectionComparer` but did not optimize for large collections. Reflection-based property comparison has no caching.

### Solution

1. Cache `PropertyInfo[]` per type using a `ConcurrentDictionary`.
2. Add a configurable max comparison size — skip deep comparison for very large result sets and fall back to count-only comparison.
3. Remove the `.Cast<object>().ToList()` double-materialization.

### Implementation

```csharp
// Changes to Observability/CollectionComparer.cs

internal static class CollectionComparer
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> _propertyCache = new();

    /// <summary>
    /// Maximum elements to deep-compare. Beyond this, only count is compared
    /// to avoid LOH pressure and GC pauses.
    /// </summary>
    internal static int MaxDeepCompareElements { get; set; } = 5_000;

    public static bool AreEqual<T>(IReadOnlyList<T> a, IReadOnlyList<T> b, double tolerance = 0.0001)
    {
        if (a.Count != b.Count) return false;
        if (a.Count == 0) return true;

        // Guard: skip deep comparison for very large sets to prevent LOH pressure
        if (a.Count > MaxDeepCompareElements) return true; // count match is sufficient

        for (int i = 0; i < a.Count; i++)
        {
            if (!StructurallyEqual(a[i], b[i], tolerance))
                return false;
        }
        return true;
    }

    // In StructurallyEqual, replace GetProperties calls with:
    // var propsA = _propertyCache.GetOrAdd(a.GetType(),
    //     t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance));
}
```

### Constraints
- Internal only
- `MaxDeepCompareElements` configurable for testing
- Count-match fallback is an acceptable trade-off for verification (not business logic)

---

## 5. Circuit Breaker Uses `DateTime.UtcNow` — Vulnerable to Clock Adjustments (HIGH)

### Problem

`QueryCircuitBreaker` uses `DateTime.UtcNow` for all time comparisons: window start, opened-at timestamp, and duration checks. `DateTime.UtcNow` is subject to NTP adjustments (can jump forward or backward), and has ~15ms granularity on Windows.

In containerized environments (Kubernetes), time sync events after pod migration can cause clock jumps of seconds.

### Real-World Failure Scenario

Circuit opens at `T`. NTP adjustment pushes system clock back 2 minutes. `GetCurrentState()` computes `DateTime.UtcNow - _openedAt` as negative — the circuit **never transitions to HalfOpen**. All queries are rejected permanently until the process is restarted. No alert fires because the state gauge still reports `1` (Open), which is "expected" during degradation.

### Root Cause

V11 did not change the timing implementation. `DateTime.UtcNow` is appropriate for wall-clock timestamps but not for measuring elapsed intervals.

### Solution

Replace `DateTime.UtcNow` with `Stopwatch.GetTimestamp()` / `Stopwatch.GetElapsedTime()` (or `Environment.TickCount64`) for interval measurements. These use monotonic clocks immune to NTP adjustments.

### Implementation

```csharp
// Changes to Resilience/QueryCircuitBreaker.cs

// Replace fields:
// private DateTime _windowStart = DateTime.UtcNow;
// private DateTime _openedAt;
// With:
private long _windowStartTicks = Stopwatch.GetTimestamp();
private long _openedAtTicks;

// In RecordFailure:
// Replace: if (DateTime.UtcNow - _windowStart > _windowDuration)
// With:    if (Stopwatch.GetElapsedTime(_windowStartTicks) > _windowDuration)

// Replace: _windowStart = DateTime.UtcNow;
// With:    _windowStartTicks = Stopwatch.GetTimestamp();

// Replace: _openedAt = DateTime.UtcNow;
// With:    _openedAtTicks = Stopwatch.GetTimestamp();

// In GetCurrentState:
// Replace: DateTime.UtcNow - _openedAt >= _openDuration
// With:    Stopwatch.GetElapsedTime(_openedAtTicks) >= _openDuration
```

### Constraints
- No public API changes
- `Stopwatch.GetElapsedTime` is available in .NET 7+ (verify target framework)
- Fallback: `Environment.TickCount64` for older runtimes

---

## 6. CompiledQueryCache `GetOrAdd` Hit/Miss Counting is Racey (HIGH)

### Problem

`CompiledQueryCache.GetOrAdd` determines hit vs. miss by comparing `_dictionary.Count` before and after `GetOrAdd`:

```csharp
var preCount = _dictionary!.Count;
var result = _dictionary.GetOrAdd(key, _ => factory());
var postCount = _dictionary.Count;
if (postCount == preCount) Interlocked.Increment(ref _hits);
else Interlocked.Increment(ref _misses);
```

This is racy: if another thread adds a different key between `preCount` and `postCount`, the count increases even though the current key was a hit. Conversely, if another thread removes a key (eviction callback in bounded mode), the count stays the same for a miss.

### Real-World Failure Scenario

Under high concurrency, cache hit ratio metrics report ~70% when actual hit ratio is ~95%. The `CacheEfficiencyVerifier` fires alerts about low hit ratio. The team increases cache size or investigates "cache thrashing" that doesn't actually exist. Meanwhile, the real issue — a single pathological specification generating unique keys — goes unnoticed because the noisy false metrics mask it.

### Root Cause

`ConcurrentDictionary.Count` is a point-in-time snapshot, not an atomic operation relative to `GetOrAdd`. V11 did not address this.

### Solution

Use a flag inside the factory delegate to determine whether the factory was invoked (miss) or not (hit).

### Implementation

```csharp
// Changes to CompiledQueryCache.GetOrAdd

public Delegate GetOrAdd(string key, Func<Delegate> factory)
{
    if (_getOrAddFn != null)
        return _getOrAddFn(key, factory);

    bool factoryInvoked = false;
    var result = _dictionary!.GetOrAdd(key, _ =>
    {
        factoryInvoked = true;
        return factory();
    });

    if (factoryInvoked)
        Interlocked.Increment(ref _misses);
    else
        Interlocked.Increment(ref _hits);

    return result;
}
```

### Constraints
- No public API changes
- The factory lambda closure is negligible overhead compared to the factory itself
- Accurate metrics are critical for the verification pipeline

---

## 7. Shadow Scalar Comparison Uses Hardcoded Tolerance Without Type Awareness (MEDIUM)

### Problem

`ShadowSpecificationExecutor.ExecuteShadowScalarAsync` compares scalar results with:

```csharp
var match = Math.Abs(Convert.ToDouble(primaryResult) - Convert.ToDouble(candidateResult)) < 0.0001;
```

Issues:

1. **`Convert.ToDouble` on `long`/`int` Count**: A count of `100,000` converted to `double` is exact, but the tolerance of `0.0001` means counts of `100,000` and `100,001` would be considered matching (they're off by 0.00001, which is < 0.0001). Wait — actually for integers the difference would be 1.0, which is > 0.0001. But for very large `long` values (> 2^53), `double` loses precision and the comparison becomes meaningless.

2. **`Convert.ToDouble` on non-numeric `T`**: `T` is constrained as `struct` but could be `DateTime`, `Guid`, `bool`, or any user-defined struct. `Convert.ToDouble` throws `InvalidCastException` for these, silently caught by the outer `catch`.

3. **Hardcoded tolerance**: `0.0001` is meaningless for monetary amounts (where 0.01 matters) and too strict for floating-point aggregations on large datasets where rounding differences are expected.

### Real-World Failure Scenario

Specification returns `DateTime` scalar (e.g., `MaxAsync` on a `CreatedAt` column). `Convert.ToDouble(DateTime)` throws. Shadow catches exception, logs "SHADOW ERROR: Candidate scalar pipeline failed". Team investigates what they think is a candidate pipeline bug, but it's a comparison bug. Months of shadow validation data for date aggregations is silently discarded.

### Root Cause

V11 did not address scalar comparison type safety. The tolerance and conversion strategy assume all scalars are numeric.

### Solution

Type-aware comparison with appropriate tolerance strategy per type.

### Implementation

```csharp
// Replace the scalar comparison in ExecuteShadowScalarAsync:

private static bool ScalarValuesMatch<T>(T primary, T candidate) where T : struct
{
    if (primary.Equals(candidate)) return true;

    // Floating point: relative tolerance
    if (primary is double dp && candidate is double dc)
        return Math.Abs(dp - dc) <= Math.Max(Math.Abs(dp), Math.Abs(dc)) * 1e-9;

    if (primary is float fp && candidate is float fc)
        return Math.Abs(fp - fc) <= Math.Max(Math.Abs(fp), Math.Abs(fc)) * 1e-6f;

    if (primary is decimal mp && candidate is decimal mc)
        return mp == mc; // Exact for money

    // All other structs (int, long, DateTime, Guid, etc.): exact equality
    return false;
}
```

### Constraints
- Internal only
- Relative tolerance (epsilon × magnitude) is standard for floating-point comparison
- Exact match for integers, dates, GUIDs — no false positives

---

## 8. `PersistenceVerificationHostedService` Has No Timeout Per Job Execution (MEDIUM)

### Problem

`RunJobLoopAsync` calls `await job.ExecuteAsync(ct)` with only the host stopping token. If a verification job hangs (e.g., a cache query that blocks on a dead Redis connection), it blocks that job's loop indefinitely. Since all jobs run in `Task.WhenAll`, the `ExecuteAsync` method never completes — the hosted service cannot be stopped gracefully during shutdown.

### Real-World Failure Scenario

Redis is unreachable. `CacheEfficiencyVerifier` tries to read cache stats, which blocks. The application receives SIGTERM. `StopAsync` sets the `CancellationToken`, but the Redis client has its own internal timeout (default: often 60s or more). The pod kill timeout (30s default in k8s) expires. Kubernetes sends SIGKILL. The process is hard-killed, potentially losing in-flight write operations.

### Root Cause

V11 added the verification service but did not add per-job execution timeouts.

### Solution

Wrap each job execution in a `CancellationTokenSource` with a configurable timeout.

### Implementation

```csharp
// Changes to PersistenceVerificationHostedService.RunJobLoopAsync

private async Task RunJobLoopAsync(IPersistenceVerificationJob job, CancellationToken ct)
{
    var stagger = TimeSpan.FromSeconds(Random.Shared.Next(0, 30));
    await Task.Delay(stagger, ct).ConfigureAwait(false);

    while (!ct.IsCancellationRequested)
    {
        try
        {
            // Per-job timeout: 2× the interval or 60s, whichever is smaller
            var timeout = TimeSpan.FromMilliseconds(
                Math.Min(job.Interval.TotalMilliseconds * 2, 60_000));
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);

            await job.ExecuteAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            break;
        }
        catch (OperationCanceledException)
        {
            // Job timed out — log and continue
            _logger.LogWarning(
                "PersistenceVerificationHostedService: job '{Job}' timed out and was cancelled.",
                job.Name);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "PersistenceVerificationHostedService: job '{Job}' threw an unhandled exception.",
                job.Name);
        }

        try
        {
            await Task.Delay(job.Interval, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            break;
        }
    }
}
```

### Constraints
- No public API changes
- Timeout is generous (2× interval) to avoid premature cancellation
- Linked token ensures host shutdown still stops jobs immediately

---

## 9. `SpecificationEvaluator.Apply` Applies Ordering Before Includes — Query Plan Regression (MEDIUM)

### Problem

In `SpecificationEvaluator.Apply`, the method applies `Include()` calls, then `OrderBy()`, then `Skip()`/`Take()`. However, EF Core's query plan generation is sensitive to the order of `Include` vs `OrderBy`. When `AsSplitQuery()` is also applied, EF Core generates separate SQL statements for each Include — and the ordering must be applied to the principal query **before** the split, otherwise the split queries may not correlate correctly with the paged principal results.

More critically, if `OrderByExpression` is null but `OrderByDescendingExpression` is also null, and the spec has `Skip`/`Take` (pagination), the query has **no deterministic ordering for pagination**. SQL Server and PostgreSQL are not required to return rows in any particular order without `ORDER BY`, so paginated results can return duplicates or skip rows.

### Real-World Failure Scenario

User pages through a list (page 1, page 2, page 3). Between page requests, the database optimizer changes its plan. Page 2 returns 3 rows that were already on page 1. Page 3 skips 3 rows entirely. No error is thrown — the user just sees duplicate and missing data.

### Root Cause

V11 did not add guard rails for pagination without ordering.

### Solution

Add a runtime check: if `Skip` or `Take` is specified but no ordering is set, log a warning and apply a fallback ordering by primary key to ensure deterministic pagination.

### Implementation

```csharp
// Changes to SpecificationEvaluator.Apply

// After applying ordering, before applying paging:
if ((spec.Skip.HasValue || spec.Take.HasValue)
    && spec.OrderByExpression == null
    && spec.OrderByDescendingExpression == null)
{
    _logger.LogWarning(
        "Specification {SpecType} for {AggregateType} uses Skip/Take without OrderBy. " +
        "Results may be non-deterministic across pages. Applying fallback Id ordering.",
        spec.GetType().Name, typeof(TAggregate).Name);

    // Fallback: order by Id (entity convention) for deterministic pagination
    var idProperty = typeof(TAggregate).GetProperty("Id");
    if (idProperty != null)
    {
        var param = Expression.Parameter(typeof(TAggregate), "e");
        var access = Expression.Property(param, idProperty);
        var lambda = Expression.Lambda(access, param);

        // Use dynamic ordering since we don't know TId at compile time
        query = query.OrderBy(
            (dynamic)lambda);
    }
}
```

### Constraints
- Warning log only — does not throw, does not break existing behavior
- Fallback ordering is a safety net, not a replacement for proper spec design
- Only triggers when both Skip/Take are present AND no ordering is defined

---

## 10. Observable Gauge in Circuit Breaker Captures `this` — Memory Leak on Disposal (MEDIUM)

### Problem

`QueryCircuitBreaker` constructor creates an `ObservableGauge` that captures `this`:

```csharp
_meter.CreateObservableGauge(
    "persistence.circuit_breaker.state",
    () => (int)_state,
    ...);
```

The `Meter` is static, so the gauge callback holds a strong reference to the `QueryCircuitBreaker` instance forever. Even if the breaker is registered as singleton (current behavior), this pattern is dangerous if the registration is ever changed to scoped/transient — each resolved instance would leak, and the gauge callback would reference disposed instances.

Additionally, the static `Meter` and `Counter` fields are created via `new Meter(...)` but never disposed. This is technically a resource leak — though in practice, meters are long-lived and the .NET runtime handles it.

### Real-World Failure Scenario

In integration tests or multi-tenant scenarios where a breaker-per-tenant is created, each instance registers a new gauge callback but none are ever unregistered. After 1,000 tenants, the metrics collector iterates 1,000 callbacks per scrape interval, most pointing to stale instances. Metrics show random state values from dead breakers.

### Root Cause

`ObservableGauge` callbacks are not unregistered when the instrument source goes out of scope. The .NET Metrics API does not have a built-in "unregister callback" mechanism. V11 added the gauge but did not consider lifecycle.

### Solution

Make `QueryCircuitBreaker` implement `IDisposable` and use the `MeterListener` pattern, or simpler: use a static-scoped gauge that reads from a static field (since the breaker is singleton).

### Implementation

```csharp
// Changes to QueryCircuitBreaker

// Replace instance-captured gauge with static singleton pattern:
private static int _currentState; // written by instance, read by gauge

// In constructor (called once since singleton):
static QueryCircuitBreaker()
{
    _meter.CreateObservableGauge(
        "persistence.circuit_breaker.state",
        () => _currentState,
        description: "Current circuit breaker state: 0=Closed, 1=Open, 2=HalfOpen.");
}

// In every state transition:
_state = CircuitBreakerState.Open;
_currentState = (int)_state; // keep static field in sync
```

### Constraints
- Only valid while breaker is singleton (document this constraint)
- Static gauge callback avoids instance capture
- Thread-safe: int writes are atomic on all .NET platforms

---

## 11. Feature Flag Parsing Uses String Comparison Instead of `bool.TryParse` (MEDIUM)

### Problem

`DependencyInjection.ReadFeatureFlags` parses boolean flags with:

```csharp
flags.UseBoundedCache = child.Value == "true";
```

This is case-sensitive and does not handle standard .NET configuration values like `"True"`, `"TRUE"`, `"1"`, `"yes"`. Environment variable overrides (common in containers) often use `"True"` or `"1"`.

### Real-World Failure Scenario

DevOps sets `PERSISTENCE_FF__SHADOWMODEENABLED=True` in the Kubernetes deployment. The flag is read as `false` because `"True" != "true"`. Shadow mode is silently disabled in production. The team believes shadow validation is running but it isn't. They proceed to enable canary mode based on absent shadow data. Canary mode hits an unvalidated bug.

### Root Cause

Simple string comparison instead of robust boolean parsing.

### Solution

Use `bool.TryParse` which handles `"true"`, `"True"`, `"TRUE"`, `"false"`, etc.

### Implementation

```csharp
// Changes to DependencyInjection.ReadFeatureFlags

// Replace all boolean flag parsing:
// flags.UseBoundedCache = child.Value == "true";
// With:
case "UseBoundedCache":
    if (bool.TryParse(child.Value, out var useBoundedCache))
        flags.UseBoundedCache = useBoundedCache;
    break;

// Apply same pattern to all boolean flags:
// EnableCanonicalCacheKeys, UseNewSpecificationEvaluator,
// EnforceSpecCardinality, ShadowModeEnabled
```

### Constraints
- No public API changes
- `bool.TryParse` is null-safe (returns false for null input)
- Backward compatible: `"true"` still parses correctly

---

## 12. Shadow Projected Comparison Compares Count Instead of Content (MEDIUM)

### Problem

`ShadowSpecificationExecutor.ExecuteShadowProjectedAsync` has a critical comparison bug:

```csharp
var candidateCount = candidateResult != null ? 1 : 0;
LogComparison(primaryResult.Count, candidateCount, ...);
```

`candidateResult` is the return from `ExecuteProjectedAsync`, which returns `TProjected?` (a single item, not a list). But `primaryResult` is `List<TProjected>` (a full list). The comparison is between `primaryResult.Count` (e.g., 50) and `candidateCount` (always 0 or 1). This will **always report a mismatch** for projected list queries returning more than 1 result.

### Real-World Failure Scenario

Every projected list query that returns 2+ results logs "SHADOW MISMATCH". The team sees thousands of mismatch warnings per hour. They either (a) disable shadow mode entirely ("it's broken"), losing all validation coverage, or (b) investigate each mismatch, wasting engineering time on false positives.

### Root Cause

API mismatch: the shadow calls `ExecuteProjectedAsync` (single-result) when it should call the list variant matching the primary path. The primary path is `ExecuteAsync<TId, TAggregate, TProjected>` which returns `List<TProjected>`, but the shadow comparison path treats the candidate result as a single item.

### Solution

Call the list-returning variant of the candidate evaluator, or compare correctly based on the operation semantics.

### Implementation

```csharp
// Fix ExecuteShadowProjectedAsync to use the correct candidate method:

private async Task ExecuteShadowProjectedAsync<TId, TAggregate, TProjected>(
    DbContext originalContext,
    ISpecification<TId, TAggregate> spec,
    Expression<Func<TAggregate, TProjected>> projection,
    List<TProjected> primaryResult,
    string aggregateType,
    string specType,
    SpecificationResultCardinality cardinality,
    CancellationToken ct)
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    try
    {
        await using var scope = _serviceProvider.CreateAsyncScope();
        var contextType = originalContext.GetType();
        await using var shadowContext = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);

        var sw = Stopwatch.StartNew();
        // Fix: Use Apply + ToList to get a list result matching the primary path
        var query = _candidate.Apply(shadowContext.Set<TAggregate>(), spec);
        var candidateResult = await query.Select(projection).ToListAsync(ct);
        sw.Stop();

        LogComparison(primaryResult.Count, candidateResult.Count,
            aggregateType, specType, cardinality, sw.ElapsedMilliseconds);
    }
    catch (Exception ex)
    {
        _logger.LogError(ex,
            "SHADOW ERROR: Candidate projected pipeline failed for {AggregateType}/{SpecType}",
            aggregateType, specType);
    }
}
```

### Constraints
- No public API changes
- Fixes silent false-positive mismatches
- Shadow projected comparison now matches primary path semantics

---

## 13. Metric Cardinality Explosion From Unbounded Spec Type Names (MEDIUM)

### Problem

Multiple components emit metrics with `aggregateType` and `specType` as tag values (derived from `typeof(TAggregate).Name` and `spec.GetType().Name`). In structured logging this is acceptable, but if these flow into OpenTelemetry metrics as attributes/tags, each unique combination creates a new time series.

With generics, specification types can produce names like `OrdersByDateSpec`, `OrdersByCustomerSpec`, `OrdersByStatusAndDateSpec` — each a new cardinality dimension. In systems with 50 aggregate types × 20 specifications each = 1,000 time series just for the mismatch counter. If per-method variants are also tagged, this multiplies further.

Metric backends (Prometheus, Datadog) charge per time series or degrade beyond ~10K active series.

### Real-World Failure Scenario

New team adds 100 specification types for a reporting feature. Metric cardinality jumps to 5,000+ series. Prometheus OOM-kills. All monitoring for the entire service is down — not just persistence metrics.

### Root Cause

No cardinality budget enforcement on metric tag values. V11 centralized metric emission but did not cap tag cardinality.

### Solution

Normalize specification names to a bounded set for metrics (keep full names for logs).

### Implementation

```csharp
// Observability/MetricTagNormalizer.cs
namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;

/// <summary>
/// Normalizes high-cardinality metric tag values to prevent cardinality explosion.
/// Full names are preserved in structured logs for debugging.
/// </summary>
internal static class MetricTagNormalizer
{
    private static readonly HashSet<string> _knownSpecs = new(StringComparer.Ordinal);
    private const int MaxUniqueSpecs = 200;

    /// <summary>
    /// Returns the spec name if within cardinality budget, otherwise "__overflow__".
    /// </summary>
    public static string NormalizeSpecType(string specTypeName)
    {
        if (_knownSpecs.Count < MaxUniqueSpecs)
        {
            _knownSpecs.Add(specTypeName);
            return specTypeName;
        }

        return _knownSpecs.Contains(specTypeName) ? specTypeName : "__overflow__";
    }
}
```

Apply `NormalizeSpecType` to all metric tag emissions. Structured log messages retain the full specification name.

### Constraints
- No public API changes
- Overflow bucket alerts the team to investigate spec proliferation
- 200 is generous — most systems have far fewer specification types

---

## 14. `SpecificationEvaluator` Tracking State Differs Between Compiled and Dynamic Paths (MEDIUM)

### Problem

In `SpecificationEvaluator.ExecuteListAsync`, the compiled path and dynamic path may have different tracking behavior:

- **Dynamic path**: `context.BuildQuery(spec)` applies `AsNoTracking()` based on `spec.NoTracking` inside the builder, then `.ToListAsync()`.
- **Compiled path**: The compiled delegate was created at a point in time when `spec.NoTracking` may have had a specific value. If the specification is reused with a different tracking configuration (e.g., a shared spec definition where `NoTracking` is set per-request), the compiled query uses the **original** tracking state baked into the delegate.

This means the same specification may return tracked entities on one code path and untracked on another — depending on whether the cache hits or misses.

### Real-World Failure Scenario

Spec is first used in a read-only endpoint with `NoTracking = true`. Compiled delegate is cached with no-tracking behavior. Later, a write endpoint reuses the same spec shape with `NoTracking = false` (needing tracked entities for `SaveChanges`). Cache hits. Entities are returned untracked. `SaveChanges` does nothing. Data is silently not persisted.

### Root Cause

Compiled query delegates capture the tracking state at creation time. The cache key (`spec.GenerateKey()`) may not include tracking state, causing the same key to return a delegate with wrong tracking behavior.

### Solution

Include `NoTracking` and `SplitQuery` flags in the cache key generation.

### Implementation

```csharp
// Ensure spec.GenerateKey() includes tracking state.
// If GenerateKey is not modifiable (external contract), add a wrapper:

// In SpecificationEvaluator.ExecuteListAsync:
private static string BuildCacheKey<TId, TAggregate>(
    ISpecification<TId, TAggregate> spec, string baseKey)
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    // Append tracking state to ensure cache separation
    var suffix = spec.NoTracking ? ":nt" : ":t";
    if (spec.SplitQuery) suffix += ":sq";
    return baseKey + suffix;
}

// Replace: var key = spec.GenerateKey();
// With:    var key = BuildCacheKey(spec, spec.GenerateKey());
```

### Constraints
- No public API changes to `ISpecification`
- Cache key suffix approach is backward compatible
- Existing cached entries naturally expire/evict — no migration needed

---

## Summary Table

| # | Issue | Severity | Category | Risk |
|---|-------|----------|----------|------|
| 1 | Fire-and-forget shadow tasks — no backpressure | CRITICAL | Concurrency | Thread pool starvation, connection exhaustion |
| 2 | Shadow resolves wrong DbContext type | CRITICAL | EF Core | Silent wrong-database queries |
| 3 | Reflection aggregation — silent failures, no caching | HIGH | Memory/Correctness | Silent null results, reflection overhead |
| 4 | CollectionComparer LOH pressure on large sets | HIGH | Memory | Gen2 GC pauses, cascade failures |
| 5 | Circuit breaker DateTime.UtcNow clock drift | HIGH | Distributed | Permanent open circuit after NTP sync |
| 6 | Cache hit/miss counting race condition | HIGH | Concurrency | Misleading metrics, false alerts |
| 7 | Scalar comparison type-unsafe, hardcoded tolerance | MEDIUM | Correctness | Silent shadow data loss for non-numeric types |
| 8 | Verification jobs no timeout — blocks shutdown | MEDIUM | Safety | Pod hard-kill, lost writes |
| 9 | Pagination without ordering — non-deterministic | MEDIUM | EF Core | Duplicate/missing rows in pages |
| 10 | Observable gauge captures instance — potential leak | MEDIUM | Memory | Stale metrics in multi-instance |
| 11 | Feature flag case-sensitive boolean parsing | MEDIUM | Safety | Silent feature disable in containers |
| 12 | Shadow projected comparison always mismatches | MEDIUM | Correctness | False positives disable shadow validation |
| 13 | Metric cardinality explosion from spec names | MEDIUM | Observability | Monitoring system OOM |
| 14 | Compiled vs dynamic path tracking state mismatch | MEDIUM | EF Core | Silent data loss on SaveChanges |

---

## Implementation Order

**Phase 1 — Immediate (prevent data loss and resource exhaustion):**
1. Issue #2 (wrong DbContext — 5 min fix, maximum impact)
2. Issue #12 (shadow projected comparison — 10 min fix)
3. Issue #1 (shadow backpressure channel)
4. Issue #14 (tracking state in cache key)

**Phase 2 — Short-term (prevent misleading observability):**
5. Issue #6 (cache hit/miss accuracy)
6. Issue #11 (boolean flag parsing)
7. Issue #7 (scalar comparison type safety)
8. Issue #5 (monotonic clock for circuit breaker)

**Phase 3 — Hardening (prevent scale-related incidents):**
9. Issue #4 (LOH pressure guard)
10. Issue #8 (verification job timeout)
11. Issue #3 (reflection helper consolidation)
12. Issue #9 (pagination ordering guard)
13. Issue #13 (metric cardinality cap)
14. Issue #10 (gauge lifecycle)

---

## Validation Criteria

Each fix must pass:
- **Unit test**: Reproduces the exact failure scenario described
- **Integration test**: Validates fix under concurrent load (where applicable)
- **Metric verification**: Confirms observability signals are accurate post-fix
- **Backward compatibility**: Existing tests pass without modification
