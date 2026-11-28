using Confluent.Kafka;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Configuration;

/// <summary>
/// Kafka transport provider options. Configures the Confluent.Kafka producer
/// and consumer created by <c>KafkaTransportBuilder</c>. This is the ONLY
/// public type that exposes <c>Confluent.Kafka</c> enum symbols; the
/// exposure is intentional and allow-listed by the abstraction-leakage
/// detector (§12.1).
/// </summary>
/// <remarks>
/// Forced invariants (enforced by <c>KafkaOptionsValidator</c> — §2.5):
/// <list type="bullet">
///   <item><description><c>enable.auto.commit = false</c> — disposition-driven commits only.</description></item>
///   <item><description><c>enable.auto.offset.store = false</c> — only <c>Ack</c> stores offsets.</description></item>
///   <item><description><c>allow.auto.create.topics = false</c> — topic schema is operational.</description></item>
///   <item><description><c>enable.idempotence = true</c> — driver-level dedupe.</description></item>
///   <item><description><c>acks = all</c> — durability under idempotent producer.</description></item>
/// </list>
/// Any attempt to override these via <see cref="AdditionalProperties"/> is
/// rejected at <c>ValidateOnStart</c>.
/// </remarks>
public sealed class KafkaOptions
{
    /// <summary>
    /// Logical bus this provider serves. Overwritten by
    /// <c>KafkaTransportBuilder.Build</c> from <c>IEdaBuilder.BusName</c>.
    /// </summary>
    public string BusName { get; set; } = "default";

    /// <summary>
    /// Comma-separated Kafka bootstrap servers (e.g. "broker-1:9092,broker-2:9092").
    /// Required.
    /// </summary>
    public string BootstrapServers { get; set; } = "";

    /// <summary>
    /// Consumer group id prefix; final group id is <c>$"{GroupIdPrefix}.{BusName}"</c>.
    /// </summary>
    public string GroupIdPrefix { get; set; } = "dsr.eda";

    /// <summary>
    /// Optional Confluent <c>client.id</c> surfaced in broker audit logs and
    /// in the <c>messaging.kafka.client_id</c> span tag.
    /// </summary>
    public string? ClientId { get; set; }

    /// <summary>
    /// Offset reset policy when no committed offset exists. Default
    /// <see cref="AutoOffsetReset.Earliest"/>: outbox-driven publishers
    /// ⇒ consume backlog on new join.
    /// </summary>
    public AutoOffsetReset AutoOffsetReset { get; set; } = AutoOffsetReset.Earliest;

    // ── Consumer ─────────────────────────────────────────────────────────

    /// <summary>Session timeout in ms (default 30s). Must be &gt; SessionTimeoutMs and satisfy <c>MaxPollIntervalMs &gt;= 2 × SessionTimeoutMs</c>.</summary>
    public int SessionTimeoutMs { get; set; } = 30_000;

    /// <summary>Maximum interval between polls in ms (default 5 min).</summary>
    public int MaxPollIntervalMs { get; set; } = 300_000;

    /// <summary>Consumer poll timeout per iteration. Controls host responsiveness to shutdown.</summary>
    public TimeSpan PollTimeout { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Disposition commit mode: <see cref="CommitMode.Periodic"/> for throughput, <see cref="CommitMode.PerMessage"/> for strict at-least-once.</summary>
    public CommitMode CommitMode { get; set; } = CommitMode.Periodic;

    /// <summary>Commit interval when <see cref="CommitMode"/> is <see cref="CommitMode.Periodic"/>.</summary>
    public TimeSpan PeriodicCommitInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Optional backoff applied after a <c>Retry</c> disposition before returning to the poll loop.</summary>
    public TimeSpan RetryBackoff { get; set; } = TimeSpan.FromMilliseconds(100);

    // ── Producer ─────────────────────────────────────────────────────────

    /// <summary>Producer ACK semantics. <see cref="Acks.All"/> is forced and the validator rejects overrides.</summary>
    public Acks Acks { get; set; } = Acks.All;

    /// <summary>Driver-level idempotent producer. NOT business idempotency (owned by <c>IInboxStore</c>).</summary>
    public bool EnableIdempotence { get; set; } = true;

    /// <summary>Producer linger time in ms; amortises syscalls when the dispatcher flushes batches.</summary>
    public int LingerMs { get; set; } = 5;

    /// <summary>Wire compression; <see cref="CompressionType.Zstd"/> yields 3–5× reduction for JSON envelopes.</summary>
    public CompressionType Compression { get; set; } = CompressionType.Zstd;

    /// <summary>Flush timeout used at <c>KafkaProducerFactory.Dispose</c>.</summary>
    public TimeSpan ProducerFlushTimeout { get; set; } = TimeSpan.FromSeconds(10);

    // ── DLQ ──────────────────────────────────────────────────────────────

    /// <summary>Dead-letter topic; null → <c>"{originalTopic}.dlq"</c>.</summary>
    public string? DeadLetterTopic { get; set; }

    // ── Partitioning ─────────────────────────────────────────────────────

    /// <summary>Partitioning mode; drives hashing vs sticky behavior of the driver. The provider selects the key via <c>KafkaPartitionStrategy</c>.</summary>
    public PartitioningMode Partitioning { get; set; } = PartitioningMode.KeyHash;

    // ── Security ─────────────────────────────────────────────────────────

    /// <summary>Transport security configuration.</summary>
    public KafkaSecurity Security { get; set; } = new();

    // ── Escape hatch ─────────────────────────────────────────────────────

    /// <summary>
    /// Raw librdkafka properties merged LAST into the producer/consumer
    /// config. Forbidden keys (rejected by the validator):
    /// <c>enable.auto.commit</c>, <c>enable.auto.offset.store</c>,
    /// <c>allow.auto.create.topics</c>, <c>enable.idempotence</c>, <c>acks</c>.
    /// </summary>
    public IDictionary<string, string> AdditionalProperties { get; set; }
        = new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>
/// Transport security configuration for the Kafka provider. All fields are
/// optional. Credentials are redacted by <c>KafkaConfigRedactor</c> before
/// any log emission.
/// </summary>
public sealed class KafkaSecurity
{
    /// <summary>Broker transport protocol; default <see cref="SecurityProtocol.Plaintext"/> only allowed against loopback hosts.</summary>
    public SecurityProtocol Protocol { get; set; } = SecurityProtocol.Plaintext;

    /// <summary>SASL mechanism; required when <see cref="Protocol"/> is <see cref="SecurityProtocol.SaslPlaintext"/> or <see cref="SecurityProtocol.SaslSsl"/>.</summary>
    public SaslMechanism? SaslMechanism { get; set; }

    /// <summary>SASL user name.</summary>
    public string? SaslUsername { get; set; }

    /// <summary>SASL password; never logged.</summary>
    public string? SaslPassword { get; set; }

    /// <summary>CA certificate file path for SSL.</summary>
    public string? SslCaLocation { get; set; }

    /// <summary>Client certificate file path for SSL.</summary>
    public string? SslCertificateLocation { get; set; }

    /// <summary>Client private key file path for SSL.</summary>
    public string? SslKeyLocation { get; set; }

    /// <summary>Optional private key password; never logged.</summary>
    public string? SslKeyPassword { get; set; }
}

/// <summary>Disposition-driven offset commit mode.</summary>
public enum CommitMode
{
    /// <summary>Commit synchronously after every <c>Ack</c> or <c>DeadLetter</c>. Strict at-least-once window.</summary>
    PerMessage,

    /// <summary>Commit on a timer (<c>PeriodicCommitInterval</c>). Throughput-friendly; rebalance-safe thanks to sync commit on revoke.</summary>
    Periodic,
}

/// <summary>Partitioning mode surfaced on the driver config. The partition key itself is chosen by <c>KafkaPartitionStrategy</c>.</summary>
public enum PartitioningMode
{
    /// <summary>Drive partition selection from the <c>Message.Key</c> hash.</summary>
    KeyHash,

    /// <summary>Use the driver sticky partitioner when no key is supplied.</summary>
    Sticky,
}
