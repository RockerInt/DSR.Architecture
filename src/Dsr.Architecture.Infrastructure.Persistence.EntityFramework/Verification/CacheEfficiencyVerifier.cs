using System.Diagnostics.Metrics;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Verification;

/// <summary>
/// VERIFY-004: Cache Efficiency Verifier
///
/// Periodically inspects the compiled query cache's hit ratio, eviction pressure,
/// and shape count to detect:
///   - Cache key explosion (every request generates a unique shape → cache useless)
///   - Constant-value leak in fingerprinting (cache reuse destroyed)
///   - Abnormal eviction rate (cache too small or too many shapes)
///
/// Emits OpenTelemetry metrics and structured log warnings when thresholds are exceeded.
/// This job is read-only and has zero impact on query execution.
/// </summary>
internal sealed class CacheEfficiencyVerifier : IPersistenceVerificationJob
{
    private static readonly Meter _meter = new("Dsr.Architecture.Persistence.EF", "1.0");
    private static readonly Counter<long> _alertCounter =
        _meter.CreateCounter<long>(
            "persistence.verification.cache.alerts",
            description: "Number of times a cache efficiency threshold was violated.");

    private readonly CompiledQueryCache _cache;
    private readonly PersistenceVerificationOptions _options;
    private readonly ILogger<CacheEfficiencyVerifier> _logger;

    // Rolling counters snapshotted each run
    private long _lastHits;
    private long _lastMisses;
    private DateTime _lowHitRatioSince = DateTime.MaxValue;

    // Current hit ratio exposed to metrics via observable gauge
    private double _currentHitRatio = 1.0;

    public string Name => "CacheEfficiencyVerifier";
    public TimeSpan Interval => _options.CacheValidatorInterval;

    public CacheEfficiencyVerifier(
        CompiledQueryCache cache,
        PersistenceVerificationOptions options,
        ILogger<CacheEfficiencyVerifier> logger)
    {
        _cache = cache;
        _options = options;
        _logger = logger;

        _meter.CreateObservableGauge(
            "persistence.verification.cache.hit_ratio",
            () => _currentHitRatio,
            description: "Compiled query cache hit ratio (0.0–1.0). Target >0.80 after warm-up.");
    }

    public Task ExecuteAsync(CancellationToken ct)
    {
        var stats = _cache.GetStats();

        var deltHits = stats.TotalHits - _lastHits;
        var deltMisses = stats.TotalMisses - _lastMisses;
        _lastHits = stats.TotalHits;
        _lastMisses = stats.TotalMisses;

        var total = deltHits + deltMisses;
        _currentHitRatio = total > 0 ? (double)deltHits / total : 1.0;

        _logger.LogDebug(
            "[{Job}] Cache stats — Hits: {Hits}, Misses: {Misses}, HitRatio: {Ratio:P1}, Entries: {Entries}",
            Name, deltHits, deltMisses, _currentHitRatio, stats.EntryCount);

        // Alert: hit ratio below threshold
        if (_currentHitRatio < _options.MinimumCacheHitRatio)
        {
            if (_lowHitRatioSince == DateTime.MaxValue)
                _lowHitRatioSince = DateTime.UtcNow;

            var duration = DateTime.UtcNow - _lowHitRatioSince;
            if (duration >= _options.CacheHitRatioAlertWindow)
            {
                _alertCounter.Add(1);
                _logger.LogWarning(
                    "[{Job}] ALERT: Cache hit ratio {Ratio:P1} has been below {Threshold:P1} for {Duration:mm\\:ss}. " +
                    "Possible cause: constant-value leak in fingerprinting, shape explosion, or cache too small.",
                    Name, _currentHitRatio, _options.MinimumCacheHitRatio, duration);
            }
        }
        else
        {
            _lowHitRatioSince = DateTime.MaxValue;
        }

        // Alert: eviction rate too high (only meaningful for bounded cache)
        if (stats.EntryCount > 0 && stats.TotalEvictions > 0)
        {
            var evictionRate = (double)stats.TotalEvictions / stats.EntryCount;
            if (evictionRate > _options.MaxEvictionRatePerMinute)
            {
                _alertCounter.Add(1);
                _logger.LogWarning(
                    "[{Job}] ALERT: Eviction rate {Rate:P1}/min exceeds threshold {Threshold:P1}/min. " +
                    "Possible cause: cache size too small or high shape cardinality.",
                    Name, evictionRate, _options.MaxEvictionRatePerMinute);
            }
        }

        return Task.CompletedTask;
    }
}
