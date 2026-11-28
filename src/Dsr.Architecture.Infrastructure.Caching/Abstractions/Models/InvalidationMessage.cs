// Dsr.Architecture.Infrastructure.Caching/Abstractions/Models/InvalidationMessage.cs
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;

/// <summary>
/// Distributed cache invalidation message exchanged between instances via Pub/Sub.
/// </summary>
public record InvalidationMessage
{
    /// <summary>
    /// Unique message identifier.
    /// </summary>
    public required Guid MessageId { get; init; }

    /// <summary>
    /// Source instance identifier.
    /// </summary>
    public required string SourceInstance { get; init; }

    /// <summary>
    /// Timestamp of the invalidation.
    /// </summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>
    /// Type of invalidation.
    /// </summary>
    public required InvalidationType Type { get; init; }

    /// <summary>
    /// Key or pattern to invalidate.
    /// </summary>
    public required string Pattern { get; init; }

    /// <summary>
    /// Aggregate type for context.
    /// </summary>
    public string? AggregateType { get; init; }

    /// <summary>
    /// Reason for invalidation.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>
    /// Creates a new invalidation message for a single key.
    /// </summary>
    public static InvalidationMessage ForKey(string key, string sourceInstance, string? reason = null) =>
        new()
        {
            MessageId = Guid.NewGuid(),
            SourceInstance = sourceInstance,
            Timestamp = DateTimeOffset.UtcNow,
            Type = InvalidationType.Key,
            Pattern = key,
            Reason = reason
        };

    /// <summary>
    /// Creates a new invalidation message for a pattern.
    /// </summary>
    public static InvalidationMessage ForPattern(string pattern, string sourceInstance, string? reason = null) =>
        new()
        {
            MessageId = Guid.NewGuid(),
            SourceInstance = sourceInstance,
            Timestamp = DateTimeOffset.UtcNow,
            Type = InvalidationType.Pattern,
            Pattern = pattern,
            Reason = reason
        };

    /// <summary>
    /// Creates a new invalidation message to clear all cache.
    /// </summary>
    public static InvalidationMessage ForAll(string sourceInstance, string? reason = null) =>
        new()
        {
            MessageId = Guid.NewGuid(),
            SourceInstance = sourceInstance,
            Timestamp = DateTimeOffset.UtcNow,
            Type = InvalidationType.All,
            Pattern = "*",
            Reason = reason
        };
}

/// <summary>
/// Specifies the scope of a cache invalidation operation.
/// </summary>
public enum InvalidationType
{
    /// <summary>
    /// Invalidate a single cache key.
    /// </summary>
    Key,

    /// <summary>
    /// Invalidate all keys matching a pattern.
    /// </summary>
    Pattern,

    /// <summary>
    /// Invalidate all cache entries for a specific aggregate type.
    /// </summary>
    AggregateType,

    /// <summary>
    /// Invalidate all cache entries.
    /// </summary>
    All,

    /// <summary>
    /// Invalidate all entries for a specific cache profile.
    /// </summary>
    Profile
}
