// Dsr.Architecture.Infrastructure.Caching/Observability/CacheTelemetry.cs
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Dsr.Architecture.Infrastructure.Caching.Abstractions;

namespace Dsr.Architecture.Infrastructure.Caching.Observability;

/// <summary>
/// OpenTelemetry integration for cache operations.
/// Provides metrics (counters/gauges) and activity source for distributed tracing.
/// </summary>
public static class CacheTelemetry
{
    public const string ServiceName = "Dsr.Architecture.Caching";
    public const string Version = "1.0.0";

    private static readonly ActivitySource _activitySource;
    private static readonly Meter _meter;

    // Counters
    private static readonly Counter<long> _hitCounter;
    private static readonly Counter<long> _missCounter;
    private static readonly Counter<long> _l1HitCounter;
    private static readonly Counter<long> _l2HitCounter;
    private static readonly Counter<long> _l1MissCounter;
    private static readonly Counter<long> _l2MissCounter;
    private static readonly Counter<long> _invalidationSentCounter;
    private static readonly Counter<long> _invalidationReceivedCounter;
    private static readonly Counter<long> _circuitBreakerCounter;
    private static readonly Counter<long> _fallbackCounter;
    private static readonly Counter<long> _retryCounter;
    private static readonly Counter<long> _warmingCounter;
    private static readonly Histogram<double> _durationHist;

    // Gauges (current state)
    private static readonly Gauge<int> _circuitBreakerOpenGauge;

    static CacheTelemetry()
    {
        _activitySource = new ActivitySource(ServiceName, Version);
        _meter = new Meter(ServiceName, Version);

        _hitCounter = _meter.CreateCounter<long>("cache.hits", description: "Total cache hits");
        _missCounter = _meter.CreateCounter<long>("cache.misses", description: "Total cache misses");
        _l1HitCounter = _meter.CreateCounter<long>("cache.l1.hits", description: "L1 (memory) cache hits");
        _l2HitCounter = _meter.CreateCounter<long>("cache.l2.hits", description: "L2 (distributed) cache hits");
        _l1MissCounter = _meter.CreateCounter<long>("cache.l1.misses", description: "L1 (memory) cache misses");
        _l2MissCounter = _meter.CreateCounter<long>("cache.l2.misses", description: "L2 (distributed) cache misses");
        _invalidationSentCounter = _meter.CreateCounter<long>("cache.invalidation.sent", description: "Invalidation messages sent");
        _invalidationReceivedCounter = _meter.CreateCounter<long>("cache.invalidation.received", description: "Invalidation messages received");
        _circuitBreakerCounter = _meter.CreateCounter<long>("cache.circuit_breaker.opened", description: "Circuit breaker state changes");
        _fallbackCounter = _meter.CreateCounter<long>("cache.fallback.used", description: "Fallback activations");
        _retryCounter = _meter.CreateCounter<long>("cache.retry.attempts", description: "Retry attempts");
        _warmingCounter = _meter.CreateCounter<long>("cache.warming.operations", description: "Cache warming operations");
        _durationHist = _meter.CreateHistogram<double>("cache.operation.duration.ms", description: "Cache operation duration in milliseconds");

        _circuitBreakerOpenGauge = _meter.CreateGauge<int>("cache.circuit_breaker.open", description: "Whether circuit breaker is currently open (1=open, 0=closed)");
    }

    public static ActivitySource ActivitySource => _activitySource;
    public static Meter Meter => _meter;

    // ---- Methods called by ICacheMetrics implementation ----

    public static void RecordHit(string key, string? layer = null, TimeSpan duration = default)
    {
        var tags = new KeyValuePair<string, object?>[] { new("key", key), new("layer", layer ?? "unknown") };
        _hitCounter.Add(1, tags);
        if (duration > TimeSpan.Zero) _durationHist.Record(duration.TotalMilliseconds, tags);
    }

    public static void RecordMiss(string key, string? layer = null, TimeSpan duration = default)
    {
        var tags = new KeyValuePair<string, object?>[] { new("key", key), new("layer", layer ?? "unknown") };
        _missCounter.Add(1, tags);
        if (duration > TimeSpan.Zero) _durationHist.Record(duration.TotalMilliseconds, tags);
    }

    public static void RecordL1Hit(string key) =>
        _l1HitCounter.Add(1, new[] { new KeyValuePair<string, object?>("key", key) });

    public static void RecordL2Hit(string key) =>
        _l2HitCounter.Add(1, new[] { new KeyValuePair<string, object?>("key", key) });

    public static void RecordL1Miss(string key) =>
        _l1MissCounter.Add(1, new[] { new KeyValuePair<string, object?>("key", key) });

    public static void RecordL2Miss(string key) =>
        _l2MissCounter.Add(1, new[] { new KeyValuePair<string, object?>("key", key) });

    public static void RecordCircuitBreakerOpen() =>
        _circuitBreakerCounter.Add(1, new[] { new KeyValuePair<string, object?>("state", "open") });

    public static void RecordCircuitBreakerClose() =>
        _circuitBreakerCounter.Add(1, new[] { new KeyValuePair<string, object?>("state", "closed") });

    public static void RecordFallback(string reason) =>
        _fallbackCounter.Add(1, new[] { new KeyValuePair<string, object?>("reason", reason) });

    public static void RecordRetry(int attempt, RetryOutcome outcome) =>
        _retryCounter.Add(1, new[] { new KeyValuePair<string, object?>("attempt", attempt), new KeyValuePair<string, object?>("outcome", outcome.ToString()) });

    public static void RecordInvalidationBroadcast(string pattern) =>
        _invalidationSentCounter.Add(1, new[] { new KeyValuePair<string, object?>("pattern", pattern) });

    public static void RecordInvalidationReceived(string sourceInstance) =>
        _invalidationReceivedCounter.Add(1, new[] { new KeyValuePair<string, object?>("source", sourceInstance) });

    public static void RecordWarmingStart(int entryCount) =>
        _warmingCounter.Add(1, new[] { new KeyValuePair<string, object?>("type", "start"), new KeyValuePair<string, object?>("entries", entryCount) });

    public static void RecordWarmingComplete(TimeSpan duration)
    {
        _warmingCounter.Add(1, new[] { new KeyValuePair<string, object?>("type", "complete") });
        _durationHist.Record(duration.TotalMilliseconds, new[] { new KeyValuePair<string, object?>("operation", "warming") });
    }

    public static void RecordWarmingFailure(string key, Exception exception) =>
        _warmingCounter.Add(1, new[] { new KeyValuePair<string, object?>("type", "failure"), new KeyValuePair<string, object?>("key", key) });

    public static void SetCircuitBreakerGauge(CircuitState state) =>
        _circuitBreakerOpenGauge.Record(state == CircuitState.Open ? 1 : 0);

    /// <summary>
    /// Starts a cache operation activity for distributed tracing.
    /// Returns null if no listeners are active.
    /// </summary>
    public static Activity? StartOperationActivity(string operation, string key) =>
        _activitySource.HasListeners()
            ? _activitySource.StartActivity($"cache.{operation}", ActivityKind.Internal,
                Activity.Current?.Context ?? default,
                new ActivityTagsCollection
                {
                    ["cache.key"] = key,
                    ["cache.operation"] = operation
                })
            : null;
}
