// Dsr.Architecture.Infrastructure.Caching/Abstractions/CacheProfile.cs
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;

namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Named cache profile with all configuration options.
/// Profiles allow reusable cache configurations across the application.
/// </summary>
public class CacheProfile
{
    /// <summary>
    /// Profile name for reference.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Absolute expiration time.
    /// </summary>
    public TimeSpan? AbsoluteExpiration { get; init; }

    /// <summary>
    /// Sliding expiration time.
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
    /// Cache priority.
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
    /// Repopulate L1 on L2 hit.
    /// </summary>
    public bool RepopulateL1OnL2Hit { get; init; } = true;

    /// <summary>
    /// Broadcast invalidation across instances.
    /// </summary>
    public bool BroadcastInvalidation { get; init; } = true;

    /// <summary>
    /// Enable metrics collection.
    /// </summary>
    public bool EnableMetrics { get; init; } = true;

    /// <summary>
    /// Enable tracing.
    /// </summary>
    public bool EnableTracing { get; init; } = true;

    /// <summary>
    /// Converts this profile to a <see cref="CachePolicy"/> for specific operations.
    /// </summary>
    /// <returns>A new <see cref="CachePolicy"/> instance based on this profile.</returns>
    public CachePolicy ToPolicy()
    {
        return new CachePolicy
        {
            AbsoluteExpiration = AbsoluteExpiration ?? L2Expiration,
            SlidingExpiration = SlidingExpiration,
            Priority = Priority,
            EnableRefreshAhead = EnableRefreshAhead,
            EnableL1 = EnableL1,
            EnableL2 = EnableL2,
            L1Expiration = L1Expiration,
            L2Expiration = L2Expiration,
            RepopulateL1OnL2Hit = RepopulateL1OnL2Hit,
            BroadcastInvalidation = BroadcastInvalidation,
            EnableMetrics = EnableMetrics,
            EnableTracing = EnableTracing
        };
    }
}

/// <summary>
/// Built-in cache profiles for common scenarios.
/// </summary>
public static class CacheProfiles
{
    /// <summary>
    /// Short-lived cache (1-5 minutes).
    /// Ideal for frequently changing data like user sessions or real-time stats.
    /// </summary>
    public static CacheProfile ShortLived => new()
    {
        Name = nameof(ShortLived),
        AbsoluteExpiration = TimeSpan.FromMinutes(5),
        L1Expiration = TimeSpan.FromMinutes(1),
        L2Expiration = TimeSpan.FromMinutes(5),
        EnableL1 = true,
        EnableL2 = true,
        Priority = CachePriority.Normal
    };

    /// <summary>
    /// Aggressive caching (30+ minutes).
    /// Ideal for reference data that rarely changes.
    /// </summary>
    public static CacheProfile Aggressive => new()
    {
        Name = nameof(Aggressive),
        AbsoluteExpiration = TimeSpan.FromHours(1),
        L1Expiration = TimeSpan.FromMinutes(10),
        L2Expiration = TimeSpan.FromHours(1),
        EnableRefreshAhead = true,
        EnableL1 = true,
        EnableL2 = true,
        Priority = CachePriority.High
    };

    /// <summary>
    /// Analytics profile (long-lived, refresh-ahead).
    /// Ideal for analytics data that can be stale for a while.
    /// </summary>
    public static CacheProfile Analytics => new()
    {
        Name = nameof(Analytics),
        AbsoluteExpiration = TimeSpan.FromHours(2),
        L1Expiration = TimeSpan.FromMinutes(30),
        L2Expiration = TimeSpan.FromHours(2),
        EnableRefreshAhead = true,
        EnableL1 = true,
        EnableL2 = true,
        Priority = CachePriority.High
    };

    /// <summary>
    /// No caching profile.
    /// Use when you want to bypass caching entirely.
    /// </summary>
    public static CacheProfile NoCache => new()
    {
        Name = nameof(NoCache),
        EnableL1 = false,
        EnableL2 = false
    };

    /// <summary>
    /// Memory-only profile.
    /// Ideal for data that should not be shared across instances.
    /// </summary>
    public static CacheProfile MemoryOnly => new()
    {
        Name = nameof(MemoryOnly),
        AbsoluteExpiration = TimeSpan.FromMinutes(10),
        L1Expiration = TimeSpan.FromMinutes(10),
        EnableL1 = true,
        EnableL2 = false
    };

    /// <summary>
    /// Distributed-only profile.
    /// Ideal for data that must be shared across instances.
    /// </summary>
    public static CacheProfile DistributedOnly => new()
    {
        Name = nameof(DistributedOnly),
        AbsoluteExpiration = TimeSpan.FromMinutes(30),
        L2Expiration = TimeSpan.FromMinutes(30),
        EnableL1 = false,
        EnableL2 = true
    };
}
