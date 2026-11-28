using Confluent.Kafka;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Configuration;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Internal;

/// <summary>
/// Translates <see cref="KafkaOptions"/> into librdkafka <see cref="ProducerConfig"/>
/// and <see cref="ConsumerConfig"/> with the forced invariants (§2.5) applied
/// AFTER <see cref="KafkaOptions.AdditionalProperties"/> merging — the
/// validator has already rejected overrides, so this order is belt-and-braces.
/// </summary>
internal static class KafkaConfigBuilder
{
    internal static ProducerConfig BuildProducerConfig(KafkaOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var cfg = new ProducerConfig
        {
            BootstrapServers = options.BootstrapServers,
            ClientId = options.ClientId,
            Acks = Acks.All,                 // forced
            EnableIdempotence = true,        // forced
            LingerMs = options.LingerMs,
            CompressionType = options.Compression,
            AllowAutoCreateTopics = false,   // forced
            Partitioner = options.Partitioning switch
            {
                PartitioningMode.Sticky => Partitioner.ConsistentRandom,
                _ => Partitioner.Murmur2Random,
            },
        };

        ApplySecurity(cfg, options.Security);
        MergeAdditionalProperties(cfg, options.AdditionalProperties);

        // Re-assert forced fields in case a non-validated path ever bypasses the validator.
        cfg.EnableIdempotence = true;
        cfg.Acks = Acks.All;
        cfg.AllowAutoCreateTopics = false;

        return cfg;
    }

    internal static ConsumerConfig BuildConsumerConfig(KafkaOptions options, string groupId)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);

        var cfg = new ConsumerConfig
        {
            BootstrapServers = options.BootstrapServers,
            ClientId = options.ClientId,
            GroupId = groupId,
            AutoOffsetReset = options.AutoOffsetReset,
            EnableAutoCommit = false,              // forced
            EnableAutoOffsetStore = false,         // forced
            AllowAutoCreateTopics = false,         // forced
            SessionTimeoutMs = options.SessionTimeoutMs,
            MaxPollIntervalMs = options.MaxPollIntervalMs,
        };

        ApplySecurity(cfg, options.Security);
        MergeAdditionalProperties(cfg, options.AdditionalProperties);

        // Re-assert forced fields post-merge.
        cfg.EnableAutoCommit = false;
        cfg.EnableAutoOffsetStore = false;
        cfg.AllowAutoCreateTopics = false;

        return cfg;
    }

    private static void ApplySecurity(ClientConfig cfg, KafkaSecurity s)
    {
        cfg.SecurityProtocol = s.Protocol;
        cfg.SaslMechanism = s.SaslMechanism;
        cfg.SaslUsername = s.SaslUsername;
        cfg.SaslPassword = s.SaslPassword;
        cfg.SslCaLocation = s.SslCaLocation;
        cfg.SslCertificateLocation = s.SslCertificateLocation;
        cfg.SslKeyLocation = s.SslKeyLocation;
        cfg.SslKeyPassword = s.SslKeyPassword;
    }

    private static void MergeAdditionalProperties(ClientConfig cfg, IDictionary<string, string> properties)
    {
        foreach (var kvp in properties)
        {
            cfg.Set(kvp.Key, kvp.Value);
        }
    }
}
