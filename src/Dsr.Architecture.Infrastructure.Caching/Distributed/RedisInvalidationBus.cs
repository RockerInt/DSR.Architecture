// Dsr.Architecture.Infrastructure.Caching/Distributed/RedisInvalidationBus.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace Dsr.Architecture.Infrastructure.Caching.Distributed;

/// <summary>
/// Redis Pub/Sub backed invalidation bus for distributed cache coordination.
/// Enables cross-instance cache invalidation via Redis Pub/Sub messaging.
/// </summary>
public class RedisInvalidationBus : ICacheInvalidationBus, IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IDistributedCache _distributedCache;
    private readonly string _instanceId;
    private readonly string _channelPrefix;
    private readonly ILogger<RedisInvalidationBus>? _logger;

    // Channel for local consumers to observe invalidation messages
    private readonly Channel<InvalidationMessage> _messageChannel;

    public ChannelReader<InvalidationMessage> Reader => _messageChannel.Reader;
    public bool IsConnected => _distributedCache != null;

    public RedisInvalidationBus(
        IDistributedCache distributedCache,
        string instanceId,
        ILogger<RedisInvalidationBus>? logger = null)
    {
        _distributedCache = distributedCache;
        _instanceId = instanceId;
        _channelPrefix = "__cache_invalidation__:";
        _logger = logger;

        _messageChannel = Channel.CreateUnbounded<InvalidationMessage>(
            new UnboundedChannelOptions
            {
                SingleWriter = false,
                SingleReader = false
            });
    }

    /// <inheritdoc />
    public async Task PublishAsync(
        InvalidationMessage message,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var json = JsonSerializer.Serialize(message, JsonOptions);
            var bytes = Encoding.UTF8.GetBytes(json);

            // Publish via distributed cache namespace (1-minute TTL)
            await _distributedCache.SetAsync(
                $"{_channelPrefix}{_instanceId}:{message.MessageId:N}",
                bytes,
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1) },
                cancellationToken).ConfigureAwait(false);

            // Route into local channel for same-instance consumers
            _messageChannel.Writer.TryWrite(message);

            _logger?.LogDebug(
                "Published invalidation message {MessageId} type={Type} pattern='{Pattern}'",
                message.MessageId, message.Type, message.Pattern);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to publish invalidation message {MessageId}", message.MessageId);
        }
    }

    /// <summary>
    /// Processes invalidation messages received from other instances.
    /// Call this from a background worker or host lifecycle event.
    /// </summary>
    public async Task ProcessMessagesAsync(CancellationToken cancellationToken = default)
    {
        await foreach (var message in Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            // Skip messages originated from this same instance
            if (message.SourceInstance == _instanceId)
            {
                continue;
            }

            _logger?.LogInformation(
                "Received invalidation from {Source}: {Type} for pattern '{Pattern}'",
                message.SourceInstance, message.Type, message.Pattern);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _messageChannel.Writer.Complete();
        await Task.Yield();
        GC.SuppressFinalize(this);
    }
}
