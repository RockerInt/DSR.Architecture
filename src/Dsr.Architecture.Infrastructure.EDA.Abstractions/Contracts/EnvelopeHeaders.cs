using System.Collections.ObjectModel;
using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

/// <summary>
/// Wire-format header bag for an integration event. Carries identity, causality,
/// W3C trace context, routing, content-type, time, and delivery metadata.
/// Field changes are wire-protocol breaking and require the deprecation pipeline.
/// </summary>
public sealed record EnvelopeHeaders
{
    // ── Identity (mirrors IIntegrationEvent so headers can be routed without payload deserialization) ──

    /// <summary>Globally unique message identifier (UUIDv7 preferred).</summary>
    public required Guid MessageId { get; init; }

    /// <summary>Stable URN identifying the event type.</summary>
    public required string MessageType { get; init; }

    /// <summary>Monotonically increasing schema version of the payload shape.</summary>
    public required int SchemaVersion { get; init; }

    // ── Causality (extends Domain.Events.EventMetadata) ──

    /// <summary>Correlates a chain of related events and operations.</summary>
    public required Guid CorrelationId { get; init; }

    /// <summary>Identifier of the command or event that caused this one (if any).</summary>
    public Guid? CausationId { get; init; }

    /// <summary>Identifier of the user who initiated the originating action (if any).</summary>
    public string? UserId { get; init; }

    /// <summary>Tenant identifier for multi-tenant deployments (if any).</summary>
    public string? TenantId { get; init; }

    /// <summary>URN identifying the originating bounded context (e.g. "urn:dsr:orders").</summary>
    public string? Source { get; init; }

    // ── Tracing (W3C Trace Context) ──

    /// <summary>W3C "traceparent" header value (00-{traceid}-{spanid}-{flags}).</summary>
    public string? TraceParent { get; init; }

    /// <summary>W3C "tracestate" header value (vendor-specific trace context).</summary>
    public string? TraceState { get; init; }

    /// <summary>W3C "baggage" header value (cross-cutting context propagation).</summary>
    public string? Baggage { get; init; }

    // ── Routing ──

    /// <summary>Destination topic / exchange / queue resolved from message type.</summary>
    public required string Topic { get; init; }

    /// <summary>Ordering hint mapped to the broker's native partition primitive.</summary>
    public string? PartitionKey { get; init; }

    /// <summary>Optional sub-topic or aggregate identifier.</summary>
    public string? Subject { get; init; }

    // ── Wire protocol ──

    /// <summary>Content type of the serialized payload (e.g. "application/json").</summary>
    public required string ContentType { get; init; }

    /// <summary>Optional content encoding (e.g. "gzip", "br"); null when uncompressed.</summary>
    public string? ContentEncoding { get; init; }

    // ── Time ──

    /// <summary>UTC timestamp at which the event occurred in the source system.</summary>
    public required DateTime OccurredAtUtc { get; init; }

    /// <summary>UTC timestamp at which the envelope was enqueued in the outbox (set by <c>EventBus</c> immediately before <c>IOutboxStore.EnqueueAsync</c>).</summary>
    public DateTime? EnqueuedAtUtc { get; init; }

    /// <summary>UTC timestamp after which the message should be considered expired.</summary>
    public DateTime? ExpiresAtUtc { get; init; }

    // ── Delivery ──

    /// <summary>Current delivery attempt number (1-based).</summary>
    public int DeliveryAttempt { get; init; } = 1;

    /// <summary>Caller-supplied idempotency key for end-to-end deduplication.</summary>
    public string? IdempotencyKey { get; init; }

    // ── Provider-controlled metadata (opaque pass-through) ──

    /// <summary>Provider-specific extension headers; never deserialized by the EDA core.</summary>
    public IReadOnlyDictionary<string, string> Extensions { get; init; }
        = ReadOnlyDictionary<string, string>.Empty;

    /// <summary>
    /// Maps an existing <see cref="EventMetadata"/> into the causality fields and
    /// fills in identity, routing, content-type, and time. Caller may override any
    /// other field with a "with" expression.
    /// </summary>
    public static EnvelopeHeaders FromMetadata(
        EventMetadata metadata,
        Guid messageId,
        string messageType,
        int schemaVersion,
        string topic,
        string contentType,
        DateTime occurredAtUtc)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageType);
        ArgumentException.ThrowIfNullOrWhiteSpace(topic);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        return new EnvelopeHeaders
        {
            MessageId = messageId,
            MessageType = messageType,
            SchemaVersion = schemaVersion,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
            UserId = metadata.UserId,
            Source = metadata.Source,
            Topic = topic,
            ContentType = contentType,
            OccurredAtUtc = occurredAtUtc,
        };
    }
}
