using System.Diagnostics;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Routing;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Serialization;

namespace Dsr.Architecture.Infrastructure.EDA.Bus;

/// <summary>
/// Pure mapping helper that builds an envelope from an integration event
/// plus the ambient inputs (event metadata, current W3C activity, publish
/// options, registered serializer, mapping overrides). No I/O, no logging,
/// no telemetry — just the wire mapping.
/// </summary>
internal static class EnvelopeFactory
{
    /// <summary>
    /// Builds the typed publish-time envelope (still strongly typed —
    /// crosses no boundary). Deterministic for a fixed
    /// <see cref="Activity.Current"/> + inputs; the only non-pure dependency
    /// is <paramref name="timeProvider"/> (for <c>ExpiresAtUtc</c>).
    /// </summary>
    public static EventEnvelope<IIntegrationEvent> BuildTyped<TEvent>(
        TEvent integrationEvent,
        EventMetadata metadata,
        ITopicResolver topicResolver,
        IEventSerializerRegistry serializerRegistry,
        IEventMappingRegistry mappingRegistry,
        TimeProvider timeProvider,
        PublishOptions? options)
        where TEvent : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(topicResolver);
        ArgumentNullException.ThrowIfNull(serializerRegistry);
        ArgumentNullException.ThrowIfNull(mappingRegistry);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var hasMapping = mappingRegistry.TryGet(integrationEvent.GetType(), out var mapping);

        var topic = options?.Topic
            ?? (hasMapping ? mapping.TopicOverride : null)
            ?? topicResolver.Resolve(integrationEvent);

        var schemaVersion = (hasMapping ? mapping.SchemaVersionOverride : null)
            ?? integrationEvent.SchemaVersion;

        var serializer = serializerRegistry.DefaultSerializer;
        var (traceParent, traceState, baggage) = ReadTraceContext();
        var expiresAt = options?.TimeToLive is { } ttl
            ? timeProvider.GetUtcNow().UtcDateTime + ttl
            : (DateTime?)null;

        var headers = EnvelopeHeaders.FromMetadata(
            metadata,
            integrationEvent.MessageId,
            integrationEvent.MessageType,
            schemaVersion,
            topic,
            serializer.ContentType,
            integrationEvent.OccurredAtUtc) with
        {
            PartitionKey = options?.PartitionKey,
            IdempotencyKey = options?.IdempotencyKey,
            ExpiresAtUtc = expiresAt,
            TraceParent = traceParent,
            TraceState = traceState,
            Baggage = baggage,
        };

        return new EventEnvelope<IIntegrationEvent>(integrationEvent, headers);
    }

    /// <summary>
    /// Serializes a typed publish-time envelope into the canonical
    /// non-generic transport <see cref="EventEnvelope"/> (binary body +
    /// headers). The boundary at which the typed payload becomes opaque
    /// bytes for the outbox / dispatcher / publisher / transport.
    /// </summary>
    public static EventEnvelope ToTransport(
        EventEnvelope<IIntegrationEvent> typed,
        IEventSerializerRegistry serializerRegistry)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(serializerRegistry);

        var serializer = serializerRegistry.ForContentType(typed.Headers.ContentType);
        var body = serializer.Serialize(typed.Body);
        return new EventEnvelope(typed.Headers, body);
    }

    /// <summary>
    /// Reads <see cref="Activity.Current"/> and projects its W3C trace context
    /// into envelope headers. Returns nulls when no W3C activity is on the
    /// stack so downstream consumers can detect "untraced" producers.
    /// </summary>
    private static (string? TraceParent, string? TraceState, string? Baggage) ReadTraceContext()
    {
        var current = Activity.Current;
        if (current is null || current.IdFormat != ActivityIdFormat.W3C)
        {
            return (null, null, null);
        }

        var baggage = FormatBaggage(current.Baggage);
        return (current.Id, current.TraceStateString, baggage);
    }

    private static string? FormatBaggage(IEnumerable<KeyValuePair<string, string?>> baggage)
    {
        // W3C baggage: "key1=value1,key2=value2"; nulls and empty omitted.
        string? result = null;
        foreach (var pair in baggage)
        {
            if (string.IsNullOrEmpty(pair.Key) || pair.Value is null) continue;
            result = result is null
                ? $"{pair.Key}={pair.Value}"
                : $"{result},{pair.Key}={pair.Value}";
        }
        return result;
    }
}
