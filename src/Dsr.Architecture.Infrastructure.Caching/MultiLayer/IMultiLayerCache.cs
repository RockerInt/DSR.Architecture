// Dsr.Architecture.Infrastructure.Caching/MultiLayer/IMultiLayerCache.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;

namespace Dsr.Architecture.Infrastructure.Caching.MultiLayer;

/// <summary>
/// Interface for multi-layer cache coordination.
/// Manages L1 (Memory) and L2 (Redis) cache layers with synchronization.
/// </summary>
public interface IMultiLayerCache
{
    /// <summary>
    /// Gets a value from the multi-layer cache, checking L1 first, then L2.
    /// </summary>
    /// <typeparam name="T">The type of the cached value.</typeparam>
    /// <param name="key">The cache key.</param>
    /// <param name="policy">The cache policy.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The cached value or default if not found.</returns>
    Task<T?> GetAsync<T>(
        string key,
        CachePolicy? policy = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets a value in both cache layers.
    /// </summary>
    /// <typeparam name="T">The type of the value to cache.</typeparam>
    /// <param name="key">The cache key.</param>
    /// <param name="value">The value to cache.</param>
    /// <param name="policy">The cache policy.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task SetAsync<T>(
        string key,
        T value,
        CachePolicy? policy = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a value from both cache layers.
    /// </summary>
    /// <param name="key">The cache key to remove.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task RemoveAsync(
        string key,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets or sets a value using the cache-aside pattern.
    /// </summary>
    /// <typeparam name="T">The type of the cached value.</typeparam>
    /// <param name="key">The cache key.</param>
    /// <param name="factory">The factory function to generate the value if not cached.</param>
    /// <param name="policy">The cache policy.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The cached or newly generated value.</returns>
    Task<T?> GetOrSetAsync<T>(
        string key,
        Func<Task<T>> factory,
        CachePolicy? policy = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks if a key exists in any cache layer.
    /// </summary>
    /// <param name="key">The cache key to check.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>True if the key exists in any layer; otherwise, false.</returns>
    Task<bool> ExistsAsync(
        string key,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a value only from L1 cache (memory).
    /// </summary>
    /// <param name="key">The cache key to remove.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task RemoveFromL1Async(
        string key,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a value only from L2 cache (Redis).
    /// </summary>
    /// <param name="key">The cache key to remove.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task RemoveFromL2Async(
        string key,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the cache statistics.
    /// </summary>
    /// <returns>Multi-layer cache statistics.</returns>
    MultiLayerCacheStats GetStats();
}

/// <summary>
/// Statistics for multi-layer cache operations.
/// </summary>
public class MultiLayerCacheStats
{
    /// <summary>
    /// The number of L1 hits.
    /// </summary>
    public long L1Hits;

    /// <summary>
    /// The number of L1 misses.
    /// </summary>
    public long L1Misses;

    /// <summary>
    /// The number of L2 hits.
    /// </summary>
    public long L2Hits;

    /// <summary>
    /// The number of L2 misses.
    /// </summary>
    public long L2Misses;

    /// <summary>
    /// The number of L1 repopulations from L2.
    /// </summary>
    public long L1Repopulations;

    /// <summary>
    /// The total number of requests.
    /// </summary>
    public long TotalRequests;

    /// <summary>
    /// Gets the L1 hit rate as a percentage.
    /// </summary>
    public double L1HitRate => TotalRequests > 0 ? (double)L1Hits / TotalRequests * 100 : 0;

    /// <summary>
    /// Gets the L2 hit rate as a percentage.
    /// </summary>
    public double L2HitRate => TotalRequests > 0 ? (double)L2Hits / TotalRequests * 100 : 0;

    /// <summary>
    /// Gets the overall cache hit rate as a percentage.
    /// </summary>
    public double OverallHitRate => TotalRequests > 0 ? (double)(L1Hits + L2Hits) / TotalRequests * 100 : 0;
}
