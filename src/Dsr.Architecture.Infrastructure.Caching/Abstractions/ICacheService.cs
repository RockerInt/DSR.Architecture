// Dsr.Architecture.Infrastructure.Caching/Abstractions/ICacheService.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;

namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Core caching service interface with multi-layer and resilience support.
/// Provides cache-aside pattern operations with distributed coordination.
/// </summary>
public interface ICacheService
{
    /// <summary>
    /// Gets a cached value or sets it using the factory if not present.
    /// Implements cache-aside pattern with multi-layer coordination.
    /// </summary>
    /// <typeparam name="T">The type of the cached value.</typeparam>
    /// <param name="key">The cache key.</param>
    /// <param name="factory">The factory function to generate the value if not cached.</param>
    /// <param name="policy">The cache policy. If null, uses default policy.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task containing the cached or newly generated value.</returns>
    Task<T?> GetOrSetAsync<T>(
        string key,
        Func<Task<T>> factory,
        CachePolicy? policy = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets a cached value by key, checking all configured layers.
    /// </summary>
    /// <typeparam name="T">The type of the cached value.</typeparam>
    /// <param name="key">The cache key.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task containing the cached value or default if not found.</returns>
    Task<T?> GetAsync<T>(
        string key,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets a value in the cache across all configured layers.
    /// </summary>
    /// <typeparam name="T">The type of the value to cache.</typeparam>
    /// <param name="key">The cache key.</param>
    /// <param name="value">The value to cache.</param>
    /// <param name="policy">The cache policy. If null, uses default policy.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task SetAsync<T>(
        string key,
        T value,
        CachePolicy? policy = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a cached value by key from all layers.
    /// </summary>
    /// <param name="key">The cache key to remove.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task RemoveAsync(
        string key,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes all keys matching a pattern from all layers.
    /// </summary>
    /// <param name="pattern">The pattern to match keys against (e.g., "user:*").</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task containing the number of keys removed.</returns>
    Task<int> RemoveByPatternAsync(
        string pattern,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks if a key exists in any cache layer.
    /// </summary>
    /// <param name="key">The cache key to check.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task containing true if the key exists, false otherwise.</returns>
    Task<bool> ExistsAsync(
        string key,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Invalidates a key with the specified scope.
    /// </summary>
    /// <param name="key">The cache key to invalidate.</param>
    /// <param name="scope">Controls whether invalidation is local-only or broadcast to all instances.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task InvalidateAsync(
        string key,
        InvalidationScope scope = InvalidationScope.Broadcast,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Invalidates by pattern with the specified scope.
    /// </summary>
    /// <param name="pattern">The pattern to match keys against (e.g., "user:*").</param>
    /// <param name="scope">Controls whether invalidation is local-only or broadcast to all instances.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task containing the number of keys invalidated.</returns>
    Task<int> InvalidateByPatternAsync(
        string pattern,
        InvalidationScope scope = InvalidationScope.Broadcast,
        CancellationToken cancellationToken = default);
}
