using System.Diagnostics;
using Confluent.Kafka;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Telemetry;

/// <summary>
/// Adds <c>messaging.*</c> / <c>messaging.kafka.*</c> tags to the current
/// Activity per §8.1. Pure helper — operates on the Activity supplied by the
/// caller; no DI, no side effects beyond span tag mutation.
/// </summary>
internal static class KafkaActivityEnrichment
{
    internal const string MessagingSystem = "messaging.system";
    internal const string MessagingOperation = "messaging.operation";
    internal const string MessagingDestinationName = "messaging.destination.name";
    internal const string MessagingKafkaDestinationPartition = "messaging.kafka.destination.partition";
    internal const string MessagingKafkaSourcePartition = "messaging.kafka.source.partition";
    internal const string MessagingKafkaMessageOffset = "messaging.kafka.message.offset";
    internal const string MessagingKafkaClientId = "messaging.kafka.client_id";
    internal const string MessagingKafkaConsumerGroup = "messaging.kafka.consumer.group";
    internal const string MessagingMessageId = "messaging.message.id";

    internal const string KafkaSystem = "kafka";
    internal const string PublishOperation = "publish";
    internal const string ReceiveOperation = "receive";

    public static void EnrichProducer(
        Activity? activity,
        string topic,
        int partition,
        long offset,
        string? clientId)
    {
        if (activity is null) return;
        activity.SetTag(MessagingSystem, KafkaSystem);
        activity.SetTag(MessagingOperation, PublishOperation);
        activity.SetTag(MessagingDestinationName, topic);
        activity.SetTag(MessagingKafkaDestinationPartition, partition);
        activity.SetTag(MessagingKafkaMessageOffset, offset);
        if (!string.IsNullOrEmpty(clientId))
            activity.SetTag(MessagingKafkaClientId, clientId);
    }

    public static void EnrichConsumer(
        Activity? activity,
        string topic,
        int partition,
        long offset,
        string consumerGroup,
        Guid messageId)
    {
        if (activity is null) return;
        activity.SetTag(MessagingSystem, KafkaSystem);
        activity.SetTag(MessagingOperation, ReceiveOperation);
        activity.SetTag(MessagingDestinationName, topic);
        activity.SetTag(MessagingKafkaSourcePartition, partition);
        activity.SetTag(MessagingKafkaMessageOffset, offset);
        activity.SetTag(MessagingKafkaConsumerGroup, consumerGroup);
        activity.SetTag(MessagingMessageId, messageId.ToString("D"));
    }
}
