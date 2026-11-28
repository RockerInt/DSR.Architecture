using System.Diagnostics.CodeAnalysis;
// Dsr.Architecture.Infrastructure.Caching/Providers/Memory/MemoryCacheService.cs
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;

namespace Dsr.Architecture.Infrastructure.Caching.Providers.Memory;

/// <summary>
/// In-memory cache service implementation (L1 layer).
/// Provides fast, local caching with configurable expiration.
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "Public surface: renaming or reshaping this member is an L3 break (CLAUDE.md §B, §C.3). Existing instance only; new code is still checked. Adding IDisposable changes the type's contract.")]
public class MemoryCacheService : IMemoryCacheService
{
    private readonly Microsoft.Extensions.Caching.Memory.MemoryCache _cache;
    private readonly MemoryCacheOptions _options;
    private readonly ILogger<MemoryCacheService>? _logger;
    private readonly ConcurrentDictionary<string, CacheEntryMetadata> _metadata;

    public MemoryCacheService(
        IOptions<MemoryCacheOptions> options,
        ILogger<MemoryCacheService>? logger = null)
    {
        _options = options.Value;
        _cache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions
        {
            SizeLimit = _options.SizeLimit,
            ExpirationScanFrequency = _options.ExpirationScanFrequency,
            CompactionPercentage = _options.CompactionPercentage
        });
        _logger = logger;
        _metadata = new ConcurrentDictionary<string, CacheEntryMetadata>();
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
        var entryOptions = new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = expiration,
            Priority = CacheItemPriority.Normal,
            Size = 1
        };

        if (_options.UseSizeLimit)
        {
            entryOptions.Size = value is not null ? CalculateSize(value) : 1;
        }

        _cache.Set(key, value, entryOptions);
        _metadata[key] = new CacheEntryMetadata
        {
            CreatedAt = DateTimeOffset.UtcNow,
            Expiration = expiration
        };

        _logger?.LogTrace("Set memory cache for key '{Key}' with expiration {Expiration}", key, expiration);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        _cache.Remove(key);
        _metadata.TryRemove(key, out _);
        _logger?.LogTrace("Removed memory cache key '{Key}'", key);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> ExistsAsync(string key, CancellationToken cancellationToken = default)
    {
        var exists = _cache.TryGetValue(key, out _);
        return Task.FromResult(exists);
    }

    /// <inheritdoc />
    public int Count => _metadata.Count;

    /// <inheritdoc />
    public void Clear()
    {
        _cache.Dispose();
        _metadata.Clear();
        _logger?.LogInformation("Cleared all memory cache entries");
    }

    private static int CalculateSize(object value)
    {
        // Simple size calculation - can be enhanced based on actual memory usage
        return value switch
        {
            string s => s.Length,
            Array a => a.Length,
            ICollection<object> c => c.Count,
            _ => 1
        };
    }
}

/// <summary>
/// Metadata for cache entries.
/// </summary>
public class CacheEntryMetadata
{
    /// <summary>
    /// Gets or sets when the entry was created.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets the expiration time.
    /// </summary>
    public TimeSpan Expiration { get; set; }
}

/// <summary>
/// Configuration options for memory cache.
/// </summary>
public class MemoryCacheOptions
{
    /// <summary>
    /// Gets or sets the maximum size of the cache.
    /// </summary>
    public long? SizeLimit { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to use size limit.
    /// </summary>
    public bool UseSizeLimit { get; set; }

    /// <summary>
    /// Gets or sets how frequently the cache scans for expired items.
    /// </summary>
    public TimeSpan ExpirationScanFrequency { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets or sets the percentage of cache to compact when size limit is reached.
    /// </summary>
    public double CompactionPercentage { get; set; } = 0.5;
}
