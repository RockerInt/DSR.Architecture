// Dsr.Architecture.Infrastructure.Caching/MultiLayer/MultiLayerCacheCoordinator.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using Dsr.Architecture.Infrastructure.Caching.Providers.Memory;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;

namespace Dsr.Architecture.Infrastructure.Caching.MultiLayer;

/// <summary>
/// Coordinates L1 (Memory) and L2 (Redis) cache layers.
/// Implements cache-aside pattern with multi-layer coordination and repopulate-on-hit logic.
/// </summary>
public class MultiLayerCacheCoordinator : IMultiLayerCache
{
    private readonly IMemoryCacheService _l1Cache;
    private readonly IDistributedCache _l2Cache;
    private readonly ICacheVersionProvider _versionProvider;
    private readonly MultiLayerConfiguration _config;
    private readonly ILogger<MultiLayerCacheCoordinator>? _logger;
    private readonly MultiLayerCacheStats _stats;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _lockMap = new();

    public MultiLayerCacheCoordinator(
        IMemoryCacheService l1Cache,
        IDistributedCache l2Cache,
        ICacheVersionProvider versionProvider,
        IOptions<MultiLayerConfiguration> config,
        ILogger<MultiLayerCacheCoordinator>? logger = null)
    {
        _l1Cache = l1Cache;
        _l2Cache = l2Cache;
        _versionProvider = versionProvider;
        _config = config.Value;
        _logger = logger;
        _stats = new MultiLayerCacheStats();
    }

    /// <inheritdoc />
    public async Task<T?> GetAsync<T>(
        string key,
        CachePolicy? policy = null,
        CancellationToken cancellationToken = default)
    {
        policy ??= CachePolicy.Default();
        var versionedKey = _versionProvider.VersionKey(key);

        Interlocked.Increment(ref _stats.TotalRequests);

        // Try L1 first
        if (_config.EnableL1 && policy.EnableL1)
        {
            var l1Result = await _l1Cache.GetAsync<T>(versionedKey, cancellationToken).ConfigureAwait(false);
            if (l1Result != null)
            {
                Interlocked.Increment(ref _stats.L1Hits);
                _logger?.LogDebug("L1 cache hit for key '{Key}'", key);
                return l1Result;
            }

            Interlocked.Increment(ref _stats.L1Misses);
            _logger?.LogDebug("L1 cache miss for key '{Key}'", key);
        }

        // Try L2
        if (_config.EnableL2 && policy.EnableL2)
        {
            try
            {
                var l2Result = await GetFromL2Async<T>(versionedKey, cancellationToken).ConfigureAwait(false);
                if (l2Result != null)
                {
                    Interlocked.Increment(ref _stats.L2Hits);
                    _logger?.LogDebug("L2 cache hit for key '{Key}'", key);

                    // Repopulate L1 on L2 hit
                    if (_config.RepopulateL1OnL2Hit && policy.EnableL1 && policy.RepopulateL1OnL2Hit)
                    {
                        await RepopulateL1Async(versionedKey, l2Result, policy, cancellationToken).ConfigureAwait(false);
                    }

                    return l2Result;
                }

                Interlocked.Increment(ref _stats.L2Misses);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "L2 cache error for key '{Key}'", key);

                if (!_config.ContinueOnL2Failure)
                {
                    throw;
                }
            }
        }

        return default;
    }

    /// <inheritdoc />
    public async Task<T?> GetOrSetAsync<T>(
        string key,
        Func<Task<T>> factory,
        CachePolicy? policy = null,
        CancellationToken cancellationToken = default)
    {
        policy ??= CachePolicy.Default();

        // Try to get from cache first
        var cachedValue = await GetAsync<T>(key, policy, cancellationToken).ConfigureAwait(false);
        if (cachedValue != null)
        {
            return cachedValue;
        }

        // Cache miss - generate value using factory
        _logger?.LogDebug("Cache miss for key '{Key}', invoking factory", key);

        // Use lock to prevent cache stampede
        var lockKey = $"lock:{key}";
        var semaphore = _lockMap.GetOrAdd(lockKey, _ => new SemaphoreSlim(1, 1));

        await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Double-check after acquiring lock
            cachedValue = await GetAsync<T>(key, policy, cancellationToken).ConfigureAwait(false);
            if (cachedValue != null)
            {
                return cachedValue;
            }

            var value = await factory().ConfigureAwait(false);

            if (value != null)
            {
                await SetAsync(key, value, policy, cancellationToken).ConfigureAwait(false);
            }

            return value;
        }
        finally
        {
            semaphore.Release();

            // Clean up lock map periodically
            if (_lockMap.Count > 1000)
            {
                _lockMap.Clear();
            }
        }
    }

    /// <inheritdoc />
    public async Task SetAsync<T>(
        string key,
        T value,
        CachePolicy? policy = null,
        CancellationToken cancellationToken = default)
    {
        if (value == null)
        {
            _logger?.LogWarning("Attempted to cache null value for key '{Key}'", key);
            return;
        }

        policy ??= CachePolicy.Default();
        var versionedKey = _versionProvider.VersionKey(key);

        var tasks = new List<Task>();

        // Write to L1
        if (_config.EnableL1 && policy.EnableL1)
        {
            tasks.Add(SetL1Async(versionedKey, value, policy, cancellationToken));
        }

        // Write to L2
        if (_config.EnableL2 && policy.EnableL2)
        {
            if (_config.WriteThrough)
            {
                tasks.Add(SetL2Async(versionedKey, value, policy, cancellationToken));
            }
            else
            {
                // Write-behind: fire and forget
                _ = SetL2Async(versionedKey, value, policy, cancellationToken)
                    .ContinueWith(t =>
                    {
                        if (t.Exception != null)
                        {
                            _logger?.LogWarning(t.Exception, "Write-behind L2 failed for key '{Key}'", key);
                        }
                    }, cancellationToken);
            }
        }

        if (_config.SynchronousReplication)
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        else
        {
            await Task.WhenAny(tasks).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task RemoveAsync(
        string key,
        CancellationToken cancellationToken = default)
    {
        var versionedKey = _versionProvider.VersionKey(key);

        var tasks = new List<Task>
        {
            RemoveFromL1Async(versionedKey, cancellationToken),
            RemoveFromL2Async(versionedKey, cancellationToken)
        };

        await Task.WhenAll(tasks).ConfigureAwait(false);
        _logger?.LogDebug("Removed key '{Key}' from all cache layers", key);
    }

    /// <inheritdoc />
    public async Task<bool> ExistsAsync(
        string key,
        CancellationToken cancellationToken = default)
    {
        var versionedKey = _versionProvider.VersionKey(key);

        // Check L1 first
        if (_config.EnableL1 && await _l1Cache.ExistsAsync(versionedKey, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        // Check L2
        if (_config.EnableL2)
        {
            try
            {
                return await _l2Cache.GetAsync(versionedKey, cancellationToken).ConfigureAwait(false) != null;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "L2 exists check failed for key '{Key}'", key);
                return false;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public async Task RemoveFromL1Async(
        string key,
        CancellationToken cancellationToken = default)
    {
        var versionedKey = _versionProvider.VersionKey(key);
        await _l1Cache.RemoveAsync(versionedKey, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task RemoveFromL2Async(
        string key,
        CancellationToken cancellationToken = default)
    {
        var versionedKey = _versionProvider.VersionKey(key);
        await _l2Cache.RemoveAsync(versionedKey, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public MultiLayerCacheStats GetStats()
    {
        return new MultiLayerCacheStats
        {
            L1Hits = _stats.L1Hits,
            L1Misses = _stats.L1Misses,
            L2Hits = _stats.L2Hits,
            L2Misses = _stats.L2Misses,
            L1Repopulations = _stats.L1Repopulations,
            TotalRequests = _stats.TotalRequests
        };
    }


    private async Task<T?> GetFromL2Async<T>(string key, CancellationToken cancellationToken)
    {
        var bytes = await _l2Cache.GetAsync(key, cancellationToken).ConfigureAwait(false);
        if (bytes == null || bytes.Length == 0)
        {
            return default;
        }

        var json = System.Text.Encoding.UTF8.GetString(bytes);
        return System.Text.Json.JsonSerializer.Deserialize<T>(json);
    }

    private async Task SetL1Async<T>(string key, T value, CachePolicy policy, CancellationToken cancellationToken)
    {
        var expiration = policy.L1Expiration ?? _config.DefaultL1Expiration;
        await _l1Cache.SetAsync(key, value, expiration, cancellationToken).ConfigureAwait(false);
        _logger?.LogTrace("Set L1 cache for key '{Key}' with expiration {Expiration}", key, expiration);
    }

    private async Task SetL2Async<T>(string key, T value, CachePolicy policy, CancellationToken cancellationToken)
    {
        var expiration = policy.L2Expiration ?? policy.AbsoluteExpiration ?? _config.DefaultL2Expiration;
        var options = new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = expiration
        };

        var json = System.Text.Json.JsonSerializer.Serialize(value);
        var bytes = System.Text.Encoding.UTF8.GetBytes(json);
        await _l2Cache.SetAsync(key, bytes, options, cancellationToken).ConfigureAwait(false);
        _logger?.LogTrace("Set L2 cache for key '{Key}' with expiration {Expiration}", key, expiration);
    }

    private async Task RepopulateL1Async<T>(string key, T value, CachePolicy policy, CancellationToken cancellationToken)
    {
        try
        {
            if (_config.L1RepopulationDelay > TimeSpan.Zero)
            {
                await Task.Delay(_config.L1RepopulationDelay, cancellationToken).ConfigureAwait(false);
            }

            var expiration = policy.L1Expiration ?? _config.DefaultL1Expiration;
            await _l1Cache.SetAsync(key, value, expiration, cancellationToken).ConfigureAwait(false);
            Interlocked.Increment(ref _stats.L1Repopulations);
            _logger?.LogDebug("Repopulated L1 cache for key '{Key}'", key);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to repopulate L1 for key '{Key}'", key);
        }
    }

}
