// Dsr.Architecture.Infrastructure.Caching/Warming/WarmEntry.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;

namespace Dsr.Architecture.Infrastructure.Caching.Warming;

/// <summary>
/// Entry definition for cache warming operations.
/// </summary>
public record WarmEntry
{
    /// <summary>
    /// Unique identifier for the warm entry (used for tracking and logging).
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Cache key to populate.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>
    /// Factory function that produces the value to cache.
    /// </summary>
    public required Func<Task<object?>> Factory { get; init; }

    /// <summary>
    /// Cache policy controlling expiration and layer settings.
    /// </summary>
    public CachePolicy? Policy { get; init; }

    /// <summary>
    /// Priority level for scheduling warm operations.
    /// Critical entries are warmed first.
    /// </summary>
    public WarmPriority Priority { get; init; } = WarmPriority.Normal;
}

/// <summary>
/// Priority levels for cache warming to control execution order.
/// </summary>
public enum WarmPriority
{
    /// <summary>
    /// Must be warmed first (e.g., lookups, configuration data).
    /// </summary>
    Critical = 0,

    /// <summary>
    /// High priority (e.g., featured content, top-level aggregations).
    /// </summary>
    High = 1,

    /// <summary>
    /// Normal priority (e.g., paginated list results).
    /// </summary>
    Normal = 2,

    /// <summary>
    /// Low priority (e.g., secondary analytics data).
    /// </summary>
    Low = 3
}

/// <summary>
/// Represents a scheduled warming entry that repeats on a configurable interval.
/// </summary>
public record ScheduledWarmEntry
{
    /// <summary>
    /// Unique identifier for the scheduled entry.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The underlying warm entry to execute periodically.
    /// </summary>
    public required WarmEntry Entry { get; init; }

    /// <summary>
    /// Interval between consecutive warming executions.
    /// </summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromMinutes(30);
}

/// <summary>
/// Snapshot of the cache warming status.
/// </summary>
public class WarmingStatus
{
    /// <summary>
    /// Whether warming is currently in progress.
    /// </summary>
    public bool IsRunning { get; init; }

    /// <summary>
    /// Total number of entries scheduled for this warming cycle.
    /// </summary>
    public int TotalEntries { get; init; }

    /// <summary>
    /// Number of entries successfully warmed.
    /// </summary>
    public int WarmedEntries { get; init; }

    /// <summary>
    /// Number of entries that failed to warm.
    /// </summary>
    public int FailedEntries { get; init; }

    /// <summary>
    /// When the current warming cycle started.
    /// </summary>
    public DateTimeOffset? StartTime { get; init; }

    /// <summary>
    /// Estimated completion time based on entry count and average duration.
    /// </summary>
    public DateTimeOffset? EstimatedCompletion { get; init; }

    /// <summary>
    /// Error messages from entries that failed.
    /// </summary>
    public IReadOnlyList<string> Errors { get; init; } = [];
}
