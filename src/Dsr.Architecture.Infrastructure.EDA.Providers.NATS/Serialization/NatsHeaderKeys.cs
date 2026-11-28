namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Serialization;

/// <summary>
/// Reserved NATS header keys carrying <c>EnvelopeHeaders</c> fields across
/// the wire. The envelope key namespace is provider-agnostic and intentionally
/// matches <c>KafkaHeaderKeys</c> verbatim for every non-transport concern so
/// consumers can process messages identically regardless of transport.
/// Provider-specific DLQ augmentation keys use NATS terminology
/// (subject/stream/sequence) in place of Kafka's topic/partition/offset, but
/// preserve the overall DLQ contract shape.
/// </summary>
/// <remarks>
/// Any rename of these constants is a T3 break of the wire protocol and
/// requires the deprecation pipeline per CLAUDE.md §E.1 + E.3.
/// </remarks>
internal static class NatsHeaderKeys
{
    // Identity — identical to Kafka provider
    public const string MessageId = "dsr.eda.message.id";
    public const string MessageType = "dsr.eda.message.type";
    public const string SchemaVersion = "dsr.eda.schema.version";

    // Causality — identical to Kafka provider
    public const string CorrelationId = "dsr.eda.correlation.id";
    public const string CausationId = "dsr.eda.causation.id";
    public const string UserId = "dsr.eda.user.id";
    public const string TenantId = "dsr.eda.tenant.id";
    public const string Source = "dsr.eda.source";

    // Tracing — W3C standard header names, verbatim
    public const string TraceParent = "traceparent";
    public const string TraceState = "tracestate";
    public const string Baggage = "baggage";

    // Routing — envelope-level; <c>Topic</c> preserved for cross-provider compatibility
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

    // Dead-letter augmentation — NATS terminology, parity-shaped with Kafka
    public const string DeadLetterReason = "dsr.eda.deadletter.reason";
    public const string DeadLetterOriginalSubject = "dsr.eda.deadletter.original.subject";
    public const string DeadLetterOriginalStream = "dsr.eda.deadletter.original.stream";
    public const string DeadLetterOriginalSequence = "dsr.eda.deadletter.original.sequence";
    public const string DeadLetterOriginalConsumer = "dsr.eda.deadletter.original.consumer";
    public const string DeadLetterDeliveryCount = "dsr.eda.deadletter.delivery.count";
    public const string DeadLetterTimestamp = "dsr.eda.deadletter.timestamp";
    public const string DeadLetterConsumer = "dsr.eda.deadletter.consumer";

    /// <summary>
    /// Full set of reserved canonical keys consumed from <c>EnvelopeHeaders</c>
    /// during the wire-round-trip. Keys appearing in <c>EnvelopeHeaders.Extensions</c>
    /// that collide with any entry here are dropped on round-trip by the
    /// mapper — the canonical header is authoritative. DLQ augmentation keys
    /// are intentionally excluded: they are emitted by the DLQ writer, not
    /// carried on normal envelopes.
    /// </summary>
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
