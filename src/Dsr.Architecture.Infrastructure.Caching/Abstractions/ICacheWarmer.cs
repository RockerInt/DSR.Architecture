// Dsr.Architecture.Infrastructure.Caching/Abstractions/ICacheWarmer.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using Dsr.Architecture.Infrastructure.Caching.Warming;

namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Interface for intelligent cache warming.
/// Pre-loads critical cache entries on startup or scheduled intervals.
/// </summary>
public interface ICacheWarmer
{
    /// <summary>
    /// Warms the cache with specified entries using priority-based scheduling.
    /// </summary>
    Task WarmAsync(
        IEnumerable<WarmEntry> entries,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Warms the cache with a single entry.
    /// </summary>
    Task WarmAsync(
        WarmEntry entry,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the current warming status.
    /// </summary>
    WarmingStatus GetStatus();
}
