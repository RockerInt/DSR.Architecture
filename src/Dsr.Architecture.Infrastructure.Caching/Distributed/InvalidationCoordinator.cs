// Dsr.Architecture.Infrastructure.Caching/Distributed/InvalidationCoordinator.cs
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Caching.Distributed;

/// <summary>
/// Background service that coordinates distributed cache invalidation.
/// Listens to the invalidation bus and applies invalidation locally across all cache layers.
/// </summary>
public class InvalidationCoordinator : BackgroundService
{
    private readonly ICacheInvalidationBus _bus;
    private readonly IDistributedCache _distributedCache;
    private readonly string _instanceId;
    private readonly ILogger<InvalidationCoordinator>? _logger;
    private readonly Func<string, Task> _onInvalidate;

    public InvalidationCoordinator(
        ICacheInvalidationBus bus,
        IDistributedCache distributedCache,
        string instanceId,
        Func<string, Task>? onInvalidate = null,
        ILogger<InvalidationCoordinator>? logger = null)
    {
        _bus = bus;
        _distributedCache = distributedCache;
        _instanceId = instanceId;
        _onInvalidate = onInvalidate ?? (_ => Task.CompletedTask);
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger?.LogInformation("InvalidationCoordinator started on instance '{Instance}'", _instanceId);
        await ProcessMessagesAsync(stoppingToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Processes invalidation messages from the bus.
    /// </summary>
    private async Task ProcessMessagesAsync(CancellationToken cancellationToken)
    {
        await foreach (var message in _bus.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            // Skip messages originated by this instance (already invalidating locally)
            if (message.SourceInstance == _instanceId)
            {
                continue;
            }

            try
            {
                await ApplyInvalidationAsync(message, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to apply invalidation message {MessageId}", message.MessageId);
            }
        }
    }

    /// <summary>
    /// Publishes invalidation and broadcasts to other instances.
    /// </summary>
    public async Task BroadcastAsync(InvalidationMessage message, CancellationToken cancellationToken = default)
    {
        await _bus.PublishAsync(message, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Invalidates all cache entries for a specific aggregate type across all instances.
    /// </summary>
    public Task InvalidateAggregateAsync<TId, TAggregate>(CancellationToken cancellationToken = default)
        where TAggregate : IAggregateRoot<TId>
    {
        var pattern = $"*:{typeof(TAggregate).Name}:*";
        return BroadcastCacheInvalidationAsync(pattern, typeof(TAggregate).Name, cancellationToken);
    }

    /// <summary>
    /// Invalidates all cache entries for a specific aggregate type across all instances.
    /// </summary>
    public Task InvalidateAggregateAsync(string aggregateType, CancellationToken cancellationToken = default)
    {
        var pattern = $"*:{aggregateType}:*";
        return BroadcastCacheInvalidationAsync(pattern, aggregateType, cancellationToken);
    }

    private async Task BroadcastCacheInvalidationAsync(string pattern, string? aggregateType, CancellationToken cancellationToken)
    {
        var message = new InvalidationMessage
        {
            MessageId = Guid.NewGuid(),
            SourceInstance = _instanceId,
            Timestamp = DateTimeOffset.UtcNow,
            Type = InvalidationType.Pattern,
            Pattern = pattern,
            AggregateType = aggregateType,
            Reason = "Aggregate invalidation"
        };

        await _bus.PublishAsync(message, cancellationToken).ConfigureAwait(false);
        _logger?.LogDebug("Broadcast pattern invalidation for aggregate {AggregateType}: {Pattern}", aggregateType, pattern);
    }

    private async Task ApplyInvalidationAsync(InvalidationMessage message, CancellationToken cancellationToken)
    {
        _logger?.LogDebug(
            "Applying invalidation: type={Type}, pattern={Pattern}, source={Source}",
            message.Type, message.Pattern, message.SourceInstance);

        switch (message.Type)
        {
            case InvalidationType.Key:
                await _distributedCache.RemoveAsync(message.Pattern, cancellationToken).ConfigureAwait(false);
                await _onInvalidate(message.Pattern).ConfigureAwait(false);
                break;

            case InvalidationType.Pattern:
                await _onInvalidate(message.Pattern).ConfigureAwait(false);
                // Pattern-based removal in Redis would use SCAN + DEL;
                // for now, rely on key versioning increment for effective invalidation
                break;

            case InvalidationType.All:
                _logger?.LogInformation("Received flush-all invalidation from {Source}", message.SourceInstance);
                // In production: use cache versioning provider to bump version, effectively
                // invalidating all keys without touching individual entries.
                break;

            default:
                _logger?.LogWarning("Unhandled invalidation type {Type} for pattern '{Pattern}'",
                    message.Type, message.Pattern);
                break;
        }
    }
}
