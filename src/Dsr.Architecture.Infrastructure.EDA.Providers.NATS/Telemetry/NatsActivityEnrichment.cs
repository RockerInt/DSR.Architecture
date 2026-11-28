using System.Diagnostics;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Telemetry;

/// <summary>
/// Adds <c>messaging.*</c> / <c>messaging.nats.*</c> activity tags on hot-path
/// publish / consume / DLQ sites. Taxonomy aligns with the Kafka provider
/// (<c>KafkaActivityEnrichment</c>) per the cross-provider conformance
/// contract (§5.3); NATS-specific attributes are added only where no Kafka
/// equivalent applies.
/// </summary>
/// <remarks>
/// <para>
/// Hot-path discipline:
/// <list type="bullet">
///   <item><description>Direct <see cref="Activity.SetTag"/> calls only — no string concatenation, no LINQ, no boxing beyond the unavoidable object parameter on the tag value.</description></item>
///   <item><description>No branching on capability or configuration state.</description></item>
///   <item><description>No references to <c>NatsOptions</c>, <c>NatsCapabilitySet</c>, or <c>NatsTransportBindings</c>.</description></item>
///   <item><description>No side effects beyond activity tag mutation.</description></item>
/// </list>
/// </para>
/// <para>
/// Attribute-name parity with Kafka:
/// <list type="bullet">
///   <item><description><c>messaging.system</c> — value <c>"nats"</c>.</description></item>
///   <item><description><c>messaging.destination.name</c> — subject. Matches Kafka's <c>messaging.destination.name</c> for dashboard compatibility.</description></item>
///   <item><description><c>messaging.operation</c> — <c>"publish"</c> / <c>"receive"</c> / <c>"dlq"</c>. <c>"receive"</c> mirrors Kafka's consumer operation value.</description></item>
/// </list>
/// NATS-specific attributes (no Kafka equivalent):
/// <list type="bullet">
///   <item><description><c>messaging.nats.subject</c>, <c>messaging.nats.stream</c>, <c>messaging.nats.consumer</c>, <c>messaging.nats.dlq_reason</c>.</description></item>
/// </list>
/// </para>
/// </remarks>
internal static class NatsActivityEnrichment
{
    // ── Cross-provider (Kafka-parity) attribute keys ─────────────────────
    internal const string MessagingSystem = "messaging.system";
    internal const string MessagingDestinationName = "messaging.destination.name";
    internal const string MessagingOperation = "messaging.operation";

    // ── NATS-specific attribute keys ─────────────────────────────────────
    internal const string NatsSubject = "messaging.nats.subject";
    internal const string NatsStream = "messaging.nats.stream";
    internal const string NatsConsumer = "messaging.nats.consumer";
    internal const string NatsDeliveryCount = "messaging.nats.delivery_count";
    internal const string NatsDlqReason = "messaging.nats.dlq_reason";

    // ── Constant values ──────────────────────────────────────────────────
    internal const string SystemValue = "nats";
    internal const string OperationPublish = "publish";
    internal const string OperationConsume = "receive";
    internal const string OperationDlq = "dlq";

    /// <summary>
    /// Enriches the in-flight publish activity with the taxonomy required
    /// for cross-provider observability. <paramref name="stream"/> is tagged
    /// only when non-null (core NATS publishes have no stream).
    /// </summary>
    public static void EnrichPublish(Activity activity, string subject, string? stream)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(subject);

        activity.SetTag(MessagingSystem, SystemValue);
        activity.SetTag(MessagingDestinationName, subject);
        activity.SetTag(MessagingOperation, OperationPublish);
        activity.SetTag(NatsSubject, subject);
        if (stream is not null)
        {
            activity.SetTag(NatsStream, stream);
        }
    }

    /// <summary>
    /// Enriches the in-flight consume activity. <paramref name="consumer"/>
    /// is tagged only when non-null (core NATS queue-group subscriptions
    /// have no durable consumer name).
    /// </summary>
    public static void EnrichConsume(Activity activity, string subject, string? consumer)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(subject);

        activity.SetTag(MessagingSystem, SystemValue);
        activity.SetTag(MessagingDestinationName, subject);
        activity.SetTag(MessagingOperation, OperationConsume);
        activity.SetTag(NatsSubject, subject);
        if (consumer is not null)
        {
            activity.SetTag(NatsConsumer, consumer);
        }
    }

    /// <summary>
    /// Enriches the DLQ-publish activity with the taxonomy above plus the
    /// DLQ reason string (poison / terminal-disposition descriptor).
    /// </summary>
    public static void EnrichDlq(Activity activity, string subject, string reason)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(reason);

        activity.SetTag(MessagingSystem, SystemValue);
        activity.SetTag(MessagingDestinationName, subject);
        activity.SetTag(MessagingOperation, OperationDlq);
        activity.SetTag(NatsSubject, subject);
        activity.SetTag(NatsDlqReason, reason);
    }
}
