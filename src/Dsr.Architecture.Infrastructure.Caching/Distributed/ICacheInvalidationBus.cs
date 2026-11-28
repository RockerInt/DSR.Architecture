// Dsr.Architecture.Infrastructure.Caching/Distributed/ICacheInvalidationBus.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using System.Threading.Channels;

namespace Dsr.Architecture.Infrastructure.Caching.Distributed;

/// <summary>
/// Abstraction for distributed cache invalidation across multiple instances.
/// Uses Pub/Sub pattern for multi-instance coordination.
/// </summary>
public interface ICacheInvalidationBus
{
    /// <summary>
    /// Publishes an invalidation message to all instances.
    /// </summary>
    Task PublishAsync(
        InvalidationMessage message,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets a channel to read incoming invalidation messages.
    /// </summary>
    ChannelReader<InvalidationMessage> Reader { get; }

    /// <summary>
    /// Gets whether the bus is connected.
    /// </summary>
    bool IsConnected { get; }
}
