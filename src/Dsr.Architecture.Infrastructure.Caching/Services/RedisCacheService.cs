// Dsr.Architecture.Infrastructure.Caching/Services/RedisCacheService.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using Dsr.Architecture.Infrastructure.Caching.Distributed;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dsr.Architecture.Infrastructure.Caching.Services;

/// <summary>
/// Implementation of the <see cref="ICacheService"/> interface using Redis distributed cache.
/// Provides multi-layer caching support with distributed invalidation capabilities.
/// </summary>
public class RedisCacheService : ICacheService
{
    private readonly IDistributedCache _distributedCache;
    private readonly ICacheVersionProvider _versionProvider;
    private readonly ICacheInvalidationBus? _invalidationBus;
    private readonly string _instanceId;
    private readonly ILogger<RedisCacheService>? _logger;
    private readonly JsonSerializerOptions _jsonOptions;

    public RedisCacheService(
        IDistributedCache distributedCache,
        ICacheVersionProvider versionProvider,
        ICacheInvalidationBus? invalidationBus = null,
        string? instanceId = null,
        ILogger<RedisCacheService>? logger = null)
    {
        _distributedCache = distributedCache;
        _versionProvider = versionProvider;
        _invalidationBus = invalidationBus;
        _instanceId = instanceId ?? "DsrInstance_Default";
        _logger = logger;
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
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
        var cachedValue = await GetAsync<T>(key, cancellationToken).ConfigureAwait(false);
        if (cachedValue != null)
        {
            _logger?.LogDebug("Cache hit for key '{Key}'", key);
            return cachedValue;
        }

        // Cache miss - generate value using factory
        _logger?.LogDebug("Cache miss for key '{Key}', invoking factory", key);
        var value = await factory().ConfigureAwait(false);

        // Set in cache
        if (value != null)
        {
            await SetAsync(key, value, policy, cancellationToken).ConfigureAwait(false);
        }

        return value;
    }

    /// <inheritdoc />
    public async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        var versionedKey = _versionProvider.VersionKey(key);
        var cachedData = await _distributedCache.GetStringAsync(versionedKey, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrEmpty(cachedData))
        {
            return default;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(cachedData, _jsonOptions);
        }
        catch (JsonException ex)
        {
            _logger?.LogWarning(ex, "Failed to deserialize cached value for key '{Key}'", key);
            return default;
        }
    }

    /// <inheritdoc />
    public async Task SetAsync<T>(string key, T value, CachePolicy? policy = null, CancellationToken cancellationToken = default)
    {
        if (value == null)
        {
            _logger?.LogWarning("Attempted to cache null value for key '{Key}'", key);
            return;
        }

        policy ??= CachePolicy.Default();

        // Skip caching if both layers are disabled
        if (!policy.EnableL1 && !policy.EnableL2)
        {
            _logger?.LogDebug("Caching disabled for key '{Key}'", key);
            return;
        }

        var versionedKey = _versionProvider.VersionKey(key);
        var jsonData = JsonSerializer.Serialize(value, _jsonOptions);

        var options = new DistributedCacheEntryOptions();

        // Set expiration based on policy
        if (policy.AbsoluteExpiration.HasValue)
        {
            options.AbsoluteExpirationRelativeToNow = policy.AbsoluteExpiration;
        }
        else if (policy.SlidingExpiration.HasValue)
        {
            options.SlidingExpiration = policy.SlidingExpiration;
        }
        else if (policy.L2Expiration.HasValue)
        {
            options.AbsoluteExpirationRelativeToNow = policy.L2Expiration;
        }
        else
        {
            // Default expiration
            options.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
        }

        try
        {
            await _distributedCache.SetStringAsync(versionedKey, jsonData, options, cancellationToken).ConfigureAwait(false);
            _logger?.LogDebug("Cached value for key '{Key}' with expiration {Expiration}",
                key, options.AbsoluteExpirationRelativeToNow ?? options.SlidingExpiration);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to cache value for key '{Key}'", key);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        var versionedKey = _versionProvider.VersionKey(key);
        await _distributedCache.RemoveAsync(versionedKey, cancellationToken).ConfigureAwait(false);
        _logger?.LogDebug("Removed cached value for key '{Key}'", key);
    }

    /// <inheritdoc />
    public async Task<int> RemoveByPatternAsync(string pattern, CancellationToken cancellationToken = default)
    {
        var versionedPattern = _versionProvider.VersionPattern(pattern);

        // Pattern-based removal via IDistributedCache is not directly supported.
        // The caller must provide a known set of keys, or use distributed invalidation
        // (Redis Pub/Sub) instead of pattern scanning.
        // When a Redis IConnectionMultiplexer is registered, SCAN + DEL can be used here.

        _logger?.LogInformation(
            "Removing keys matching pattern '{Pattern}' - bumping version as fallback",
            pattern);

        // Since IDistributedCache doesn't expose SCAN, we rely on cache versioning
        // to effectively invalidate all current keys: bumping the version makes old keys unreachable.
        await _versionProvider.BumpVersionAsync(cancellationToken).ConfigureAwait(false);

        _logger?.LogInformation("Bumped cache version to invalidate pattern '{Pattern}'", pattern);
        return 0; // actual count unknown without SCAN access
    }

    /// <inheritdoc />
    public async Task<bool> ExistsAsync(string key, CancellationToken cancellationToken = default)
    {
        var versionedKey = _versionProvider.VersionKey(key);
        var cachedData = await _distributedCache.GetAsync(versionedKey, cancellationToken).ConfigureAwait(false);
        return cachedData != null;
    }

    /// <inheritdoc />
    public async Task InvalidateAsync(string key, InvalidationScope scope = InvalidationScope.Broadcast, CancellationToken cancellationToken = default)
    {
        await RemoveAsync(key, cancellationToken).ConfigureAwait(false);

        if (scope == InvalidationScope.Broadcast && _invalidationBus != null)
        {
            var message = InvalidationMessage.ForKey(key, _instanceId);
            await _invalidationBus.PublishAsync(message, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<int> InvalidateByPatternAsync(string pattern, InvalidationScope scope = InvalidationScope.Broadcast, CancellationToken cancellationToken = default)
    {
        var removedCount = await RemoveByPatternAsync(pattern, cancellationToken).ConfigureAwait(false);

        if (scope == InvalidationScope.Broadcast && _invalidationBus != null)
        {
            var message = InvalidationMessage.ForPattern(pattern, _instanceId);
            await _invalidationBus.PublishAsync(message, cancellationToken).ConfigureAwait(false);
        }

        return removedCount;
    }
}
