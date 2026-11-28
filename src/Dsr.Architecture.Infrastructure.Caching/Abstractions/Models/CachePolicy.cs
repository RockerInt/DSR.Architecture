// Dsr.Architecture.Infrastructure.Caching/Abstractions/Models/CachePolicy.cs
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;

/// <summary>
/// Defines the cache policy for cache operations, including expiration settings and multi-layer configuration.
/// </summary>
public class CachePolicy
{
    /// <summary>
    /// Absolute expiration time for the cache entry.
    /// </summary>
    public TimeSpan? AbsoluteExpiration { get; init; }

    /// <summary>
    /// Sliding expiration time for the cache entry.
    /// </summary>
    public TimeSpan? SlidingExpiration { get; init; }

    /// <summary>
    /// L1 (Memory) expiration - usually shorter than L2.
    /// </summary>
    public TimeSpan? L1Expiration { get; init; }

    /// <summary>
    /// L2 (Redis) expiration - usually longer than L1.
    /// </summary>
    public TimeSpan? L2Expiration { get; init; }

    /// <summary>
    /// Cache priority for eviction policies.
    /// </summary>
    public CachePriority Priority { get; init; } = CachePriority.Normal;

    /// <summary>
    /// Enable refresh-ahead (pre-fetch before expiration).
    /// </summary>
    public bool EnableRefreshAhead { get; init; }

    /// <summary>
    /// Enable L1 (memory) caching.
    /// </summary>
    public bool EnableL1 { get; init; } = true;

    /// <summary>
    /// Enable L2 (distributed) caching.
    /// </summary>
    public bool EnableL2 { get; init; } = true;

    /// <summary>
    /// Repopulate L1 cache on L2 hit.
    /// </summary>
    public bool RepopulateL1OnL2Hit { get; init; } = true;

    /// <summary>
    /// Broadcast invalidation to other instances.
    /// </summary>
    public bool BroadcastInvalidation { get; init; } = true;

    /// <summary>
    /// Enable metrics collection for this cache entry.
    /// </summary>
    public bool EnableMetrics { get; init; } = true;

    /// <summary>
    /// Enable tracing for this cache entry.
    /// </summary>
    public bool EnableTracing { get; init; } = true;

    /// <summary>
    /// Creates a new <see cref="CachePolicy"/> with the default settings.
    /// </summary>
    /// <returns>A new <see cref="CachePolicy"/> instance with default values.</returns>
    public static CachePolicy Default() => new();

    /// <summary>
    /// Creates a new <see cref="CachePolicy"/> with the specified absolute expiration.
    /// </summary>
    /// <param name="expiration">The absolute expiration time.</param>
    /// <returns>A new <see cref="CachePolicy"/> instance.</returns>
    public static CachePolicy WithExpiration(TimeSpan expiration) => new()
    {
        AbsoluteExpiration = expiration,
        L2Expiration = expiration
    };

    /// <summary>
    /// Creates a new <see cref="CachePolicy"/> with separate L1 and L2 expiration times.
    /// </summary>
    /// <param name="l1Expiration">The L1 (memory) expiration time.</param>
    /// <param name="l2Expiration">The L2 (Redis) expiration time.</param>
    /// <returns>A new <see cref="CachePolicy"/> instance.</returns>
    public static CachePolicy WithLayeredExpiration(TimeSpan l1Expiration, TimeSpan l2Expiration) => new()
    {
        L1Expiration = l1Expiration,
        L2Expiration = l2Expiration,
        AbsoluteExpiration = l2Expiration
    };

    /// <summary>
    /// Creates a new <see cref="CachePolicy"/> with sliding expiration.
    /// </summary>
    /// <param name="slidingExpiration">The sliding expiration time.</param>
    /// <returns>A new <see cref="CachePolicy"/> instance.</returns>
    public static CachePolicy WithSlidingExpiration(TimeSpan slidingExpiration) => new()
    {
        SlidingExpiration = slidingExpiration
    };

    /// <summary>
    /// Creates a new <see cref="CachePolicy"/> with the specified priority.
    /// </summary>
    /// <param name="priority">The cache priority.</param>
    /// <returns>A new <see cref="CachePolicy"/> instance.</returns>
    public static CachePolicy WithPriority(CachePriority priority) => new()
    {
        Priority = priority
    };

    /// <summary>
    /// Creates a new <see cref="CachePolicy"/> with L1 caching disabled.
    /// </summary>
    /// <returns>A new <see cref="CachePolicy"/> instance with L1 disabled.</returns>
    public static CachePolicy L2Only() => new()
    {
        EnableL1 = false,
        EnableL2 = true
    };

    /// <summary>
    /// Creates a new <see cref="CachePolicy"/> with L2 caching disabled.
    /// </summary>
    /// <returns>A new <see cref="CachePolicy"/> instance with L2 disabled.</returns>
    public static CachePolicy L1Only() => new()
    {
        EnableL1 = true,
        EnableL2 = false
    };

    /// <summary>
    /// Creates a new <see cref="CachePolicy"/> with no caching (bypass).
    /// </summary>
    /// <returns>A new <see cref="CachePolicy"/> instance with caching disabled.</returns>
    public static CachePolicy NoCache() => new()
    {
        EnableL1 = false,
        EnableL2 = false
    };
}

/// <summary>
/// Defines the priority levels for cache entries, used for eviction policies.
/// </summary>
public enum CachePriority
{
    /// <summary>
    /// Low priority - evicted first under memory pressure.
    /// </summary>
    Low = 0,

    /// <summary>
    /// Normal priority - default eviction behavior.
    /// </summary>
    Normal = 1,

    /// <summary>
    /// High priority - evicted last under memory pressure.
    /// </summary>
    High = 2,

    /// <summary>
    /// Critical priority - never evicted automatically.
    /// </summary>
    Critical = 3
}
