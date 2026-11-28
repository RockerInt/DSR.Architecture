using Confluent.Kafka;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Configuration;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Internal;

/// <summary>
/// Builds a bus-scoped <see cref="IConsumer{TKey,TValue}"/> and wires the
/// rebalance callbacks to the <see cref="KafkaRebalanceCoordinator"/>. Forces
/// <c>EnableAutoCommit = false</c>, <c>EnableAutoOffsetStore = false</c>,
/// <c>AllowAutoCreateTopics = false</c> on the underlying <see cref="ConsumerConfig"/>
/// (belt-and-braces to the validator).
/// </summary>
internal sealed class KafkaConsumerFactory
{
    private readonly IOptionsMonitor<KafkaOptions> _optionsMonitor;

    public KafkaConsumerFactory(IOptionsMonitor<KafkaOptions> optionsMonitor)
    {
        ArgumentNullException.ThrowIfNull(optionsMonitor);
        _optionsMonitor = optionsMonitor;
    }

    /// <summary>
    /// Creates a new consumer subscribed to nothing; the caller is
    /// responsible for <c>Subscribe(topics)</c>. Rebalance callbacks are
    /// pre-wired to <paramref name="coordinator"/>.
    /// </summary>
    public IConsumer<byte[], byte[]> CreateFor(
        string busName,
        IEnumerable<string> topics,
        KafkaRebalanceCoordinator coordinator)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(busName);
        ArgumentNullException.ThrowIfNull(topics);
        ArgumentNullException.ThrowIfNull(coordinator);

        var options = _optionsMonitor.Get(busName);
        var groupId = $"{options.GroupIdPrefix}.{busName}";
        var config = KafkaConfigBuilder.BuildConsumerConfig(options, groupId);

        var builder = new ConsumerBuilder<byte[], byte[]>(config);
        builder.SetPartitionsAssignedHandler((c, assignment) =>
            coordinator.OnAssigned(c, assignment, busName));
        builder.SetPartitionsRevokedHandler((c, revoked) =>
            coordinator.OnRevoked(c, revoked, busName));
        builder.SetPartitionsLostHandler((c, lost) =>
            coordinator.OnLost(c, lost, busName));

        return builder.Build();
    }
}
