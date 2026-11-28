// Dsr.Architecture.Infrastructure.Caching/Providers/Memory/KeyTrackingMemoryCache.cs
using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Caching.Providers.Memory;

/// <summary>
/// Memory cache service that tracks registered keys by prefix/segment,
/// enabling efficient pattern-based invalidation without scanning all entries.
/// </summary>
public class KeyTrackingMemoryCache : IMemoryCacheService
{
    private readonly IMemoryCache _cache;
    private readonly MemoryCacheOptions _options;
    private readonly TimeSpan _defaultExpiration;
    private readonly ILogger? _logger;

    // key -> normalized prefix used for grouping
    private readonly ConcurrentDictionary<string, string> _keyToGroup = new();
    // group -> set of keys in that group
    private readonly ConcurrentDictionary<string, HashSet<string>> _groupToKeys = new();
    private readonly object _groupLock = new();

    public int Count => _keyToGroup.Count;

    public KeyTrackingMemoryCache(
        IMemoryCache cache,
        Microsoft.Extensions.Options.IOptions<MemoryCacheOptions> options,
        TimeSpan? defaultExpiration = null,
        ILogger<KeyTrackingMemoryCache>? logger = null)
    {
        _cache = cache;
        _options = options.Value;
        _defaultExpiration = defaultExpiration ?? TimeSpan.FromMinutes(10);
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        if (_cache.TryGetValue(key, out var value))
        {
            _logger?.LogTrace("Memory cache hit for key '{Key}'", key);
            return Task.FromResult((T?)value);
        }

        _logger?.LogTrace("Memory cache miss for key '{Key}'", key);
        return Task.FromResult<T?>(default);
    }

    /// <inheritdoc />
    public Task SetAsync<T>(string key, T value, TimeSpan expiration, CancellationToken cancellationToken = default)
    {
        try
        {
            var entryOptions = new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = expiration,
                Size = 1
            };

            entryOptions.RegisterPostEvictionCallback(OnEviction);
            _cache.Set(key, value, entryOptions);

            // Track key group: extract prefix before last colon as group
            var group = ExtractGroup(key);
            TrackKey(key, group);

            _logger?.LogTrace("Set memory cache for key '{Key}', group '{Group}'", key, group);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to set memory cache for key '{Key}'", key);
            throw;
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        UntrackKey(key);
        _cache.Remove(key);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> ExistsAsync(string key, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_cache.TryGetValue(key, out _));
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (_groupLock)
        {
            _groupToKeys.Clear();
            _keyToGroup.Clear();
        }

        if (_cache is IDisposable disposableCache)
        {
            disposableCache.Dispose();
        }

        _logger?.LogInformation("Cleared all memory cache entries");
    }

    /// <summary>
    /// Removes all tracked keys matching a pattern (glob: "*" matches any chars, "?" matches one).
    /// </summary>
    public int RemoveByPattern(string pattern)
    {
        var regexPattern = WildcardToRegex(pattern);
        var regex = new System.Text.RegularExpressions.Regex(regexPattern,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        var matchedKeys = _keyToGroup.Keys.Where(k => regex.IsMatch(k)).ToArray();
        foreach (var key in matchedKeys)
        {
            UntrackKey(key);
            _cache.Remove(key);
        }

        _logger?.LogInformation("Pattern '{Pattern}' removed {Count} keys", pattern, matchedKeys.Length);
        return matchedKeys.Length;
    }

    /// <summary>
    /// Removes all keys in a group (prefix).
    /// </summary>
    public int RemoveByGroup(string group)
    {
        string[] snapshot;
        lock (_groupLock)
        {
            if (!_groupToKeys.TryGetValue(group, out var keys)) return 0;
            snapshot = keys.ToArray();
        }

        var count = 0;
        foreach (var key in snapshot)
        {
            UntrackKey(key);
            _cache.Remove(key);
            count++;
        }

        _logger?.LogInformation("Group '{Group}' removed {Count} keys", group, count);
        return count;
    }

    // ---- Private helpers ----

    private void TrackKey(string key, string group)
    {
        _keyToGroup[key] = group;
        lock (_groupLock)
        {
            if (!_groupToKeys.TryGetValue(group, out var groupKeys))
            {
                groupKeys = new HashSet<string>();
                _groupToKeys[group] = groupKeys;
            }
            groupKeys.Add(key);
        }
    }

    private void UntrackKey(string key)
    {
        if (_keyToGroup.TryRemove(key, out var group))
        {
            lock (_groupLock)
            {
                if (_groupToKeys.TryGetValue(group, out var groupKeys))
                {
                    groupKeys.Remove(key);
                    if (groupKeys.Count == 0)
                    {
                        _groupToKeys.TryRemove(group, out _);
                    }
                }
            }
        }
    }

    private void OnEviction(object key, object? value, EvictionReason reason, object? state)
    {
        if (key is string keyStr)
        {
            _logger?.LogDebug("Key '{Key}' evicted: reason={Reason}", keyStr, reason);
            UntrackKey(keyStr);
        }
    }

    private static string ExtractGroup(string key)
    {
        // Group = everything before the last colon
        var lastColon = key.LastIndexOf(':');
        return lastColon >= 0 ? key.Substring(0, lastColon) : key;
    }

    private static string WildcardToRegex(string wildcard)
    {
        return "^" + System.Text.RegularExpressions.Regex.Escape(wildcard)
            .Replace(@"\*", ".*")
            .Replace(@"\?", ".")
            + "$";
    }
}
