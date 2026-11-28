namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Configuration;

/// <summary>
/// Named-options support. The Kafka builder holds a mutable <c>KafkaOptions</c>
/// instance populated by the caller configurator; <see cref="CopyInto"/> deep-
/// copies that instance into the per-bus named-options instance produced by
/// <c>IOptionsMonitor&lt;KafkaOptions&gt;</c>. Using direct assignment would
/// alias the configurator's instance across buses.
/// </summary>
internal static class KafkaOptionsCloner
{
    /// <summary>Copies every field of <paramref name="src"/> into <paramref name="dst"/>; deep-copies <c>Security</c> and <c>AdditionalProperties</c>.</summary>
    internal static void CopyInto(KafkaOptions src, KafkaOptions dst)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(dst);

        dst.BusName = src.BusName;
        dst.BootstrapServers = src.BootstrapServers;
        dst.GroupIdPrefix = src.GroupIdPrefix;
        dst.ClientId = src.ClientId;
        dst.AutoOffsetReset = src.AutoOffsetReset;

        dst.SessionTimeoutMs = src.SessionTimeoutMs;
        dst.MaxPollIntervalMs = src.MaxPollIntervalMs;
        dst.PollTimeout = src.PollTimeout;
        dst.CommitMode = src.CommitMode;
        dst.PeriodicCommitInterval = src.PeriodicCommitInterval;
        dst.RetryBackoff = src.RetryBackoff;

        dst.Acks = src.Acks;
        dst.EnableIdempotence = src.EnableIdempotence;
        dst.LingerMs = src.LingerMs;
        dst.Compression = src.Compression;
        dst.ProducerFlushTimeout = src.ProducerFlushTimeout;

        dst.DeadLetterTopic = src.DeadLetterTopic;
        dst.Partitioning = src.Partitioning;

        dst.Security = new KafkaSecurity
        {
            Protocol = src.Security.Protocol,
            SaslMechanism = src.Security.SaslMechanism,
            SaslUsername = src.Security.SaslUsername,
            SaslPassword = src.Security.SaslPassword,
            SslCaLocation = src.Security.SslCaLocation,
            SslCertificateLocation = src.Security.SslCertificateLocation,
            SslKeyLocation = src.Security.SslKeyLocation,
            SslKeyPassword = src.Security.SslKeyPassword,
        };

        var cloned = new Dictionary<string, string>(src.AdditionalProperties, StringComparer.Ordinal);
        dst.AdditionalProperties = cloned;
    }
}
