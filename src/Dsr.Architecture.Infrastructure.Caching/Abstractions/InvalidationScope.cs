// Dsr.Architecture.Infrastructure.Caching/Abstractions/InvalidationScope.cs
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Controls the scope of cache invalidation operations.
/// Replaces boolean broadcast parameter for call-site clarity.
/// </summary>
public enum InvalidationScope
{
    /// <summary>
    /// Invalidates only the local instance's cache layers.
    /// </summary>
    Local = 0,

    /// <summary>
    /// Invalidates local cache and broadcasts to all connected instances via the invalidation bus.
    /// </summary>
    Broadcast = 1
}
