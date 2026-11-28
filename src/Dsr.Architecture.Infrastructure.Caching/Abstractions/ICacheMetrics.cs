// Dsr.Architecture.Infrastructure.Caching/Abstractions/ICacheMetrics.cs
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Interface for cache metrics and observability.
/// Records hits, misses, failures, warming, invalidation, and resilience events.
/// </summary>
public interface ICacheMetrics
{
    // Basic metrics
    void RecordHit(string key, string? layer = null, TimeSpan duration = default);
    void RecordMiss(string key, string? layer = null, TimeSpan duration = default);

    // Layer-specific metrics
    void RecordL1Hit(string key, TimeSpan duration = default);
    void RecordL2Hit(string key, TimeSpan duration = default);
    void RecordL1Miss(string key, TimeSpan duration = default);
    void RecordL2Miss(string key, TimeSpan duration = default);

    // Resilience metrics
    void RecordCircuitBreakerOpen();
    void RecordCircuitBreakerClose();
    void RecordFallback(string reason);
    void RecordRetry(int attempt, RetryOutcome outcome);

    // Distributed metrics
    void RecordInvalidationBroadcast(string pattern);
    void RecordInvalidationReceived(string sourceInstance);

    // Warming metrics
    void RecordWarmingStart(int entryCount);
    void RecordWarmingComplete(TimeSpan duration);
    void RecordWarmingFailure(string key, Exception exception);

    /// <summary>
    /// Gets a snapshot of current metrics.
    /// </summary>
    CacheMetricsSnapshot GetSnapshot();
}

/// <summary>
/// Immutable snapshot of current cache metrics.
/// </summary>
public class CacheMetricsSnapshot
{
    public long L1Hits { get; init; }
    public long L2Hits { get; init; }
    public long L1Misses { get; init; }
    public long L2Misses { get; init; }
    public long TotalHits => L1Hits + L2Hits;
    public long TotalMisses => L1Misses + L2Misses;
    public double L1HitRate => (L1Hits + L1Misses) > 0 ? (double)L1Hits / (L1Hits + L1Misses) * 100 : 0;
    public double L2HitRate => (L2Hits + L2Misses) > 0 ? (double)L2Hits / (L2Hits + L2Misses) * 100 : 0;
    public long CircuitBreakerOpenCount { get; init; }
    public long FallbackCount { get; init; }
    public long RetryCount { get; init; }
    public long InvalidationsSent { get; init; }
    public long InvalidationsReceived { get; init; }
    public long WarmingAttempts { get; init; }
    public long WarmingSuccesses { get; init; }
    public long WarmingFailures { get; init; }
}
