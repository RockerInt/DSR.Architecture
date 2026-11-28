// Dsr.Architecture.Infrastructure.Caching/Warming/CacheWarmer.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace Dsr.Architecture.Infrastructure.Caching.Warming;

/// <summary>
/// Default implementation of <see cref="ICacheWarmer"/>.
/// Executes warm entries in priority order, recording status for observability.
/// </summary>
public class CacheWarmer : ICacheWarmer
{
    private readonly ICacheService _cacheService;
    private readonly ILogger<CacheWarmer>? _logger;

    private readonly ConcurrentBag<string> _errors = new();
    private volatile int _totalEntries;
    private volatile int _warmedEntries;
    private volatile int _failedEntries;
    private DateTimeOffset? _startTime;

    public CacheWarmer(ICacheService cacheService, ILogger<CacheWarmer>? logger = null)
    {
        _cacheService = cacheService;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task WarmAsync(IEnumerable<WarmEntry> entries, CancellationToken cancellationToken = default)
    {
        var entriesList = entries.ToList();
        if (entriesList.Count == 0)
        {
            _logger?.LogInformation("No warm entries provided, skipping");
            return;
        }

        // Reset state
        _errors.Clear();
        _totalEntries = entriesList.Count;
        _warmedEntries = 0;
        _failedEntries = 0;
        _startTime = DateTimeOffset.UtcNow;

        _logger?.LogInformation(
            "Starting cache warming: {Count} entries (Critical: {Critical}, High: {High}, Normal: {Normal}, Low: {Low})",
            _totalEntries,
            entriesList.Count(e => e.Priority == WarmPriority.Critical),
            entriesList.Count(e => e.Priority == WarmPriority.High),
            entriesList.Count(e => e.Priority == WarmPriority.Normal),
            entriesList.Count(e => e.Priority == WarmPriority.Low));

        // Sort by priority so that Critical entries are warmed first
        var orderedEntries = entriesList.OrderBy(e => e.Priority).ToList();

        foreach (var entry in orderedEntries)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                _logger?.LogWarning("Cache warming cancelled after {Count} entries", _warmedEntries + _failedEntries);
                break;
            }

            await WarmSingleAsync(entry, cancellationToken).ConfigureAwait(false);
        }

        var elapsed = DateTimeOffset.UtcNow - _startTime.Value;
        _logger?.LogInformation(
            "Cache warming completed: {Total} entries in {Elapsed:g} — {Warmed} warmed, {Failed} failed",
            _totalEntries, elapsed, _warmedEntries, _failedEntries);
    }

    /// <inheritdoc />
    public async Task WarmAsync(WarmEntry entry, CancellationToken cancellationToken = default)
    {
        _totalEntries = 1;
        _errors.Clear();
        _warmedEntries = 0;
        _failedEntries = 0;
        _startTime = DateTimeOffset.UtcNow;

        await WarmSingleAsync(entry, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public WarmingStatus GetStatus()
    {
        var completed = _warmedEntries + _failedEntries;
        var start = _startTime;

        var avgDurationPerEntry = completed > 0 && start.HasValue
            ? (DateTimeOffset.UtcNow - start.Value).TotalSeconds / completed
            : 1.0;

        var remaining = _totalEntries - completed;
        var estimatedCompletion = remaining > 0 && start.HasValue
            ? start.Value.AddSeconds(remaining * avgDurationPerEntry)
            : (DateTimeOffset?)null;

        return new WarmingStatus
        {
            IsRunning = false,
            TotalEntries = _totalEntries,
            WarmedEntries = _warmedEntries,
            FailedEntries = _failedEntries,
            StartTime = _startTime,
            EstimatedCompletion = estimatedCompletion,
            Errors = _errors.ToList()
        };
    }

    private async Task WarmSingleAsync(WarmEntry entry, CancellationToken cancellationToken)
    {
        _logger?.LogDebug("Warming entry '{Id}' (key: {Key}, priority: {Priority})",
            entry.Id, entry.Key, entry.Priority);

        try
        {
            var factoryResult = await entry.Factory().ConfigureAwait(false);
            if (factoryResult == null)
            {
                _logger?.LogWarning("Factory returned null for warm entry '{Id}'", entry.Id);
                Interlocked.Increment(ref _failedEntries);
                return;
            }

            var policy = entry.Policy ?? CachePolicy.Default();

            // Use reflection to call SetAsync<T> with the correct type
            var setMethod = typeof(ICacheService).GetMethod(nameof(ICacheService.SetAsync));
            if (setMethod == null)
            {
                _logger?.LogError("SetAsync method not found on ICacheService");
                Interlocked.Increment(ref _failedEntries);
                _errors.Add($"[{entry.Id}] SetAsync not found");
                return;
            }

            var typedMethod = setMethod.MakeGenericMethod(factoryResult.GetType());
            await ((Task)typedMethod.Invoke(_cacheService, new object[] { entry.Key, factoryResult, policy, cancellationToken })!).ConfigureAwait(false);

            Interlocked.Increment(ref _warmedEntries);
            _logger?.LogDebug("Successfully warmed entry '{Id}'", entry.Id);
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _failedEntries);
            _errors.Add($"[{entry.Id}] {ex.Message}");
            _logger?.LogWarning(ex, "Failed to warm entry '{Id}'", entry.Id);
        }
    }
}
