using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Confluent.Kafka;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Routing;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Serialization;

/// <summary>
/// Byte-for-byte bidirectional adapter between the canonical binary
/// <see cref="EventEnvelope"/> and the Confluent <see cref="Message{TKey,TValue}"/>
/// shape. Pure functions; no DI. Codifies §4 of <c>KafkaPlan2.md</c>.
/// <para>
/// Reversibility invariant (R6): for any well-formed envelope
/// <c>FromKafkaMessage(ToKafkaMessage(envelope))</c> equals the original
/// envelope over <c>(Headers, Body)</c>.
/// </para>
/// </summary>
internal static class KafkaMessageMapper
{
    private static readonly KafkaPartitionStrategy PartitionStrategy = new();
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    private const string Iso8601Round = "O";

    /// <summary>Serializes <paramref name="envelope"/> to a wire-ready Kafka message.</summary>
    public static Message<byte[], byte[]> ToKafkaMessage(EventEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var headers = envelope.Headers ?? throw new ArgumentNullException(nameof(envelope), "EventEnvelope.Headers is null.");

        var message = new Message<byte[], byte[]>
        {
            Key = PartitionStrategy.Resolve(headers) ?? Array.Empty<byte>(),
            Value = envelope.Body.ToArray(),
            Headers = BuildKafkaHeaders(headers),
            Timestamp = new Timestamp(headers.OccurredAtUtc, TimestampType.CreateTime),
        };

        return message;
    }

    /// <summary>Rehydrates a binary <see cref="EventEnvelope"/> from a Kafka consume result.</summary>
    public static EventEnvelope FromKafkaMessage(ConsumeResult<byte[], byte[]> cr)
    {
        ArgumentNullException.ThrowIfNull(cr);
        var kafkaMsg = cr.Message ?? throw new ArgumentNullException(nameof(cr), "ConsumeResult.Message is null.");

        var parsed = ParseCanonicalHeaders(kafkaMsg.Headers);

        if (!parsed.MessageId.HasValue)
        {
            throw new InvalidOperationException(
                $"envelope missing required header {KafkaHeaderKeys.MessageId}");
        }

        var topic = parsed.Topic ?? cr.Topic;
        var messageType = parsed.MessageType
            ?? throw new InvalidOperationException(
                $"envelope missing required header {KafkaHeaderKeys.MessageType}");
        var schemaVersion = parsed.SchemaVersion
            ?? throw new InvalidOperationException(
                $"envelope missing required header {KafkaHeaderKeys.SchemaVersion}");
        var correlationId = parsed.CorrelationId
            ?? throw new InvalidOperationException(
                $"envelope missing required header {KafkaHeaderKeys.CorrelationId}");
        var contentType = parsed.ContentType
            ?? throw new InvalidOperationException(
                $"envelope missing required header {KafkaHeaderKeys.ContentType}");
        var occurredAt = parsed.OccurredAtUtc ?? kafkaMsg.Timestamp.UtcDateTime;

        var partitionKey = DecodeUtf8OrNull(kafkaMsg.Key);

        var envelopeHeaders = new EnvelopeHeaders
        {
            MessageId = parsed.MessageId.Value,
            MessageType = messageType,
            SchemaVersion = schemaVersion,
            CorrelationId = correlationId,
            CausationId = parsed.CausationId,
            UserId = parsed.UserId,
            TenantId = parsed.TenantId,
            Source = parsed.Source,
            TraceParent = parsed.TraceParent,
            TraceState = parsed.TraceState,
            Baggage = parsed.Baggage,
            Topic = topic,
            PartitionKey = partitionKey,
            Subject = parsed.Subject,
            ContentType = contentType,
            ContentEncoding = parsed.ContentEncoding,
            OccurredAtUtc = occurredAt,
            EnqueuedAtUtc = parsed.EnqueuedAtUtc,
            ExpiresAtUtc = parsed.ExpiresAtUtc,
            DeliveryAttempt = parsed.DeliveryAttempt ?? 1,
            IdempotencyKey = parsed.IdempotencyKey,
            Extensions = parsed.Extensions,
        };

        var body = new ReadOnlyMemory<byte>(kafkaMsg.Value ?? Array.Empty<byte>());
        return new EventEnvelope(envelopeHeaders, body);
    }

    // ── helpers ──────────────────────────────────────────────────────────

    private static Headers BuildKafkaHeaders(EnvelopeHeaders h)
    {
        var headers = new Headers();

        Add(headers, KafkaHeaderKeys.MessageId, h.MessageId.ToString("D", CultureInfo.InvariantCulture));
        Add(headers, KafkaHeaderKeys.MessageType, h.MessageType);
        Add(headers, KafkaHeaderKeys.SchemaVersion, h.SchemaVersion.ToString(CultureInfo.InvariantCulture));
        Add(headers, KafkaHeaderKeys.CorrelationId, h.CorrelationId.ToString("D", CultureInfo.InvariantCulture));
        if (h.CausationId.HasValue)
            Add(headers, KafkaHeaderKeys.CausationId, h.CausationId.Value.ToString("D", CultureInfo.InvariantCulture));
        if (h.UserId is not null) Add(headers, KafkaHeaderKeys.UserId, h.UserId);
        if (h.TenantId is not null) Add(headers, KafkaHeaderKeys.TenantId, h.TenantId);
        if (h.Source is not null) Add(headers, KafkaHeaderKeys.Source, h.Source);
        if (h.TraceParent is not null) Add(headers, KafkaHeaderKeys.TraceParent, h.TraceParent);
        if (h.TraceState is not null) Add(headers, KafkaHeaderKeys.TraceState, h.TraceState);
        if (h.Baggage is not null) Add(headers, KafkaHeaderKeys.Baggage, h.Baggage);

        Add(headers, KafkaHeaderKeys.Topic, h.Topic);
        if (h.Subject is not null) Add(headers, KafkaHeaderKeys.Subject, h.Subject);

        Add(headers, KafkaHeaderKeys.ContentType, h.ContentType);
        if (h.ContentEncoding is not null) Add(headers, KafkaHeaderKeys.ContentEncoding, h.ContentEncoding);

        Add(headers, KafkaHeaderKeys.OccurredAt, h.OccurredAtUtc.ToString(Iso8601Round, CultureInfo.InvariantCulture));
        if (h.EnqueuedAtUtc.HasValue)
            Add(headers, KafkaHeaderKeys.EnqueuedAt, h.EnqueuedAtUtc.Value.ToString(Iso8601Round, CultureInfo.InvariantCulture));
        if (h.ExpiresAtUtc.HasValue)
            Add(headers, KafkaHeaderKeys.ExpiresAt, h.ExpiresAtUtc.Value.ToString(Iso8601Round, CultureInfo.InvariantCulture));

        Add(headers, KafkaHeaderKeys.DeliveryAttempt, h.DeliveryAttempt.ToString(CultureInfo.InvariantCulture));
        if (h.IdempotencyKey is not null) Add(headers, KafkaHeaderKeys.IdempotencyKey, h.IdempotencyKey);

        // Extensions: only non-reserved keys flow through verbatim. Reserved-key
        // collisions inside Extensions are dropped (canonical fields win).
        foreach (var kvp in h.Extensions)
        {
            if (KafkaHeaderKeys.ReservedKeys.Contains(kvp.Key)) continue;
            Add(headers, kvp.Key, kvp.Value);
        }

        return headers;
    }

    private static void Add(Headers headers, string key, string value)
    {
        headers.Add(key, Utf8.GetBytes(value));
    }

    private static ParsedHeaders ParseCanonicalHeaders(Headers? kafkaHeaders)
    {
        var extensions = new Dictionary<string, string>(StringComparer.Ordinal);
        var parsed = new ParsedHeaders();

        if (kafkaHeaders is null)
        {
            parsed.Extensions = ReadOnlyDictionary<string, string>.Empty;
            return parsed;
        }

        foreach (var header in kafkaHeaders)
        {
            var name = header.Key;
            var value = DecodeUtf8OrNull(header.GetValueBytes()) ?? string.Empty;

            switch (name)
            {
                case KafkaHeaderKeys.MessageId:
                    parsed.MessageId = ParseGuid(value);
                    break;
                case KafkaHeaderKeys.MessageType:
                    parsed.MessageType = value;
                    break;
                case KafkaHeaderKeys.SchemaVersion:
                    parsed.SchemaVersion = ParseInt(value);
                    break;
                case KafkaHeaderKeys.CorrelationId:
                    parsed.CorrelationId = ParseGuid(value);
                    break;
                case KafkaHeaderKeys.CausationId:
                    parsed.CausationId = ParseGuid(value);
                    break;
                case KafkaHeaderKeys.UserId:
                    parsed.UserId = value;
                    break;
                case KafkaHeaderKeys.TenantId:
                    parsed.TenantId = value;
                    break;
                case KafkaHeaderKeys.Source:
                    parsed.Source = value;
                    break;
                case KafkaHeaderKeys.TraceParent:
                    parsed.TraceParent = value;
                    break;
                case KafkaHeaderKeys.TraceState:
                    parsed.TraceState = value;
                    break;
                case KafkaHeaderKeys.Baggage:
                    parsed.Baggage = value;
                    break;
                case KafkaHeaderKeys.Topic:
                    parsed.Topic = value;
                    break;
                case KafkaHeaderKeys.Subject:
                    parsed.Subject = value;
                    break;
                case KafkaHeaderKeys.ContentType:
                    parsed.ContentType = value;
                    break;
                case KafkaHeaderKeys.ContentEncoding:
                    parsed.ContentEncoding = value;
                    break;
                case KafkaHeaderKeys.OccurredAt:
                    parsed.OccurredAtUtc = ParseUtc(value);
                    break;
                case KafkaHeaderKeys.EnqueuedAt:
                    parsed.EnqueuedAtUtc = ParseUtc(value);
                    break;
                case KafkaHeaderKeys.ExpiresAt:
                    parsed.ExpiresAtUtc = ParseUtc(value);
                    break;
                case KafkaHeaderKeys.DeliveryAttempt:
                    parsed.DeliveryAttempt = ParseInt(value);
                    break;
                case KafkaHeaderKeys.IdempotencyKey:
                    parsed.IdempotencyKey = value;
                    break;
                default:
                    // Non-reserved header → Extensions. If the same custom key
                    // appears multiple times, last-write wins (matches Kafka's
                    // array-of-bytes semantics at read time).
                    extensions[name] = value;
                    break;
            }
        }

        parsed.Extensions = extensions.Count == 0
            ? ReadOnlyDictionary<string, string>.Empty
            : new ReadOnlyDictionary<string, string>(extensions);
        return parsed;
    }

    private static string? DecodeUtf8OrNull(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) return null;
        return Utf8.GetString(bytes);
    }

    private static Guid? ParseGuid(string value) =>
        Guid.TryParseExact(value, "D", out var g) ? g :
        Guid.TryParse(value, out var g2) ? g2 :
        null;

    private static int? ParseInt(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;

    private static DateTime? ParseUtc(string value)
    {
        if (DateTime.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal, out var dt))
        {
            return dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime();
        }
        return null;
    }

    private sealed class ParsedHeaders
    {
        public Guid? MessageId;
        public string? MessageType;
        public int? SchemaVersion;
        public Guid? CorrelationId;
        public Guid? CausationId;
        public string? UserId;
        public string? TenantId;
        public string? Source;
        public string? TraceParent;
        public string? TraceState;
        public string? Baggage;
        public string? Topic;
        public string? Subject;
        public string? ContentType;
        public string? ContentEncoding;
        public DateTime? OccurredAtUtc;
        public DateTime? EnqueuedAtUtc;
        public DateTime? ExpiresAtUtc;
        public int? DeliveryAttempt;
        public string? IdempotencyKey;
        public IReadOnlyDictionary<string, string> Extensions = ReadOnlyDictionary<string, string>.Empty;
    }
}
