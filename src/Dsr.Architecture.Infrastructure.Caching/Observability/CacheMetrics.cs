// Dsr.Architecture.Infrastructure.Caching/Observability/CacheMetrics.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Observability;

namespace Dsr.Architecture.Infrastructure.Caching.Observability;

/// <summary>
/// Thread-safe cache metrics implementation backed by OpenTelemetry counters
/// and in-memory counters for GetSnapshot().
/// </summary>
public class CacheMetrics : ICacheMetrics
{
    private long _l1Hits;
    private long _l2Hits;
    private long _l1Misses;
    private long _l2Misses;
    private long _circuitBreakerOpens;
    private long _fallbacks;
    private long _retries;
    private long _invalidationsSent;
    private long _invalidationsReceived;
    private long _warmingAttempts;
    private long _warmingSuccesses;
    private long _warmingFailures;

    public void RecordHit(string key, string? layer = null, TimeSpan duration = default)
    {
        if (layer == "L1") Interlocked.Increment(ref _l1Hits);
        else if (layer == "L2") Interlocked.Increment(ref _l2Hits);
        CacheTelemetry.RecordHit(key, layer, duration);
    }

    public void RecordMiss(string key, string? layer = null, TimeSpan duration = default)
    {
        if (layer == "L1") Interlocked.Increment(ref _l1Misses);
        else if (layer == "L2") Interlocked.Increment(ref _l2Misses);
        CacheTelemetry.RecordMiss(key, layer, duration);
    }

    public void RecordL1Hit(string key, TimeSpan duration = default)
    {
        Interlocked.Increment(ref _l1Hits);
        CacheTelemetry.RecordL1Hit(key);
        if (duration > TimeSpan.Zero) CacheTelemetry.RecordHit(key, "L1", duration);
    }

    public void RecordL2Hit(string key, TimeSpan duration = default)
    {
        Interlocked.Increment(ref _l2Hits);
        CacheTelemetry.RecordL2Hit(key);
        if (duration > TimeSpan.Zero) CacheTelemetry.RecordHit(key, "L2", duration);
    }

    public void RecordL1Miss(string key, TimeSpan duration = default)
    {
        Interlocked.Increment(ref _l1Misses);
        CacheTelemetry.RecordL1Miss(key);
        if (duration > TimeSpan.Zero) CacheTelemetry.RecordMiss(key, "L1", duration);
    }

    public void RecordL2Miss(string key, TimeSpan duration = default)
    {
        Interlocked.Increment(ref _l2Misses);
        CacheTelemetry.RecordL2Miss(key);
        if (duration > TimeSpan.Zero) CacheTelemetry.RecordMiss(key, "L2", duration);
    }

    public void RecordCircuitBreakerOpen()
    {
        Interlocked.Increment(ref _circuitBreakerOpens);
        CacheTelemetry.RecordCircuitBreakerOpen();
        CacheTelemetry.SetCircuitBreakerGauge(CircuitState.Open);
    }

    public void RecordCircuitBreakerClose()
    {
        CacheTelemetry.RecordCircuitBreakerClose();
        CacheTelemetry.SetCircuitBreakerGauge(CircuitState.Closed);
    }

    public void RecordFallback(string reason)
    {
        Interlocked.Increment(ref _fallbacks);
        CacheTelemetry.RecordFallback(reason);
    }

    public void RecordRetry(int attempt, RetryOutcome outcome)
    {
        Interlocked.Increment(ref _retries);
        CacheTelemetry.RecordRetry(attempt, outcome);
    }

    public void RecordInvalidationBroadcast(string pattern)
    {
        Interlocked.Increment(ref _invalidationsSent);
        CacheTelemetry.RecordInvalidationBroadcast(pattern);
    }

    public void RecordInvalidationReceived(string sourceInstance)
    {
        Interlocked.Increment(ref _invalidationsReceived);
        CacheTelemetry.RecordInvalidationReceived(sourceInstance);
    }

    public void RecordWarmingStart(int entryCount)
    {
        Interlocked.Increment(ref _warmingAttempts);
        CacheTelemetry.RecordWarmingStart(entryCount);
    }

    public void RecordWarmingComplete(TimeSpan duration)
    {
        Interlocked.Increment(ref _warmingSuccesses);
        CacheTelemetry.RecordWarmingComplete(duration);
    }

    public void RecordWarmingFailure(string key, Exception exception)
    {
        Interlocked.Increment(ref _warmingFailures);
        CacheTelemetry.RecordWarmingFailure(key, exception);
    }

    public CacheMetricsSnapshot GetSnapshot() => new()
    {
        L1Hits = Interlocked.Read(ref _l1Hits),
        L2Hits = Interlocked.Read(ref _l2Hits),
        L1Misses = Interlocked.Read(ref _l1Misses),
        L2Misses = Interlocked.Read(ref _l2Misses),
        CircuitBreakerOpenCount = Interlocked.Read(ref _circuitBreakerOpens),
        FallbackCount = Interlocked.Read(ref _fallbacks),
        RetryCount = Interlocked.Read(ref _retries),
        InvalidationsSent = Interlocked.Read(ref _invalidationsSent),
        InvalidationsReceived = Interlocked.Read(ref _invalidationsReceived),
        WarmingAttempts = Interlocked.Read(ref _warmingAttempts),
        WarmingSuccesses = Interlocked.Read(ref _warmingSuccesses),
        WarmingFailures = Interlocked.Read(ref _warmingFailures),
    };
}
