namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Serialization;

/// <summary>
/// Reserved Kafka header keys carrying <c>EnvelopeHeaders</c> fields across
/// the wire. Codifies §4 of <c>KafkaPlan2.md</c>. Any rename is a T3 break
/// of the wire protocol and requires the deprecation pipeline.
/// </summary>
internal static class KafkaHeaderKeys
{
    // Identity
    public const string MessageId = "dsr.eda.message.id";
    public const string MessageType = "dsr.eda.message.type";
    public const string SchemaVersion = "dsr.eda.schema.version";

    // Causality
    public const string CorrelationId = "dsr.eda.correlation.id";
    public const string CausationId = "dsr.eda.causation.id";
    public const string UserId = "dsr.eda.user.id";
    public const string TenantId = "dsr.eda.tenant.id";
    public const string Source = "dsr.eda.source";

    // Tracing (W3C standard header names, verbatim)
    public const string TraceParent = "traceparent";
    public const string TraceState = "tracestate";
    public const string Baggage = "baggage";

    // Routing
    public const string Topic = "dsr.eda.topic";
    public const string Subject = "dsr.eda.subject";

    // Wire protocol
    public const string ContentType = "content-type";
    public const string ContentEncoding = "content-encoding";

    // Time
    public const string OccurredAt = "dsr.eda.occurred.at";
    public const string EnqueuedAt = "dsr.eda.enqueued.at";
    public const string ExpiresAt = "dsr.eda.expires.at";

    // Delivery
    public const string DeliveryAttempt = "dsr.eda.delivery.attempt";
    public const string IdempotencyKey = "dsr.eda.idempotency.key";

    // Dead-letter augmentation
    public const string DeadLetterReason = "dsr.eda.deadletter.reason";
    public const string DeadLetterOriginalTopic = "dsr.eda.deadletter.original.topic";
    public const string DeadLetterOriginalPartition = "dsr.eda.deadletter.original.partition";
    public const string DeadLetterOriginalOffset = "dsr.eda.deadletter.original.offset";
    public const string DeadLetterTimestamp = "dsr.eda.deadletter.timestamp";
    public const string DeadLetterConsumer = "dsr.eda.deadletter.consumer";

    /// <summary>Full set of reserved canonical keys; collisions in <c>Extensions</c> are dropped on round-trip.</summary>
    internal static readonly IReadOnlySet<string> ReservedKeys =
        new HashSet<string>(StringComparer.Ordinal)
        {
            MessageId, MessageType, SchemaVersion,
            CorrelationId, CausationId, UserId, TenantId, Source,
            TraceParent, TraceState, Baggage,
            Topic, Subject,
            ContentType, ContentEncoding,
            OccurredAt, EnqueuedAt, ExpiresAt,
            DeliveryAttempt, IdempotencyKey,
        };
}
