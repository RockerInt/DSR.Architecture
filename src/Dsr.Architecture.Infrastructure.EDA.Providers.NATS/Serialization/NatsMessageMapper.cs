using System.Collections.ObjectModel;
using System.Globalization;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using NATS.Client.Core;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Serialization;

/// <summary>
/// Bidirectional adapter between the canonical binary
/// <see cref="EventEnvelope"/> and the NATS wire shape. Pure functions; no DI;
/// no I/O; no clocks. Codifies Macro Plan vNext+3 §1.Message contract
/// translation under stricter NATS header rules.
/// </summary>
/// <remarks>
/// <para>
/// Reversibility invariant: for any well-formed envelope,
/// <c>FromNatsMessage(subject, ToNatsMessage(envelope).Headers, envelope.Body)</c>
/// equals the original envelope over <c>(Headers, Body)</c> modulo
/// <c>PartitionKey</c> — NATS has no native partition primitive, so
/// <c>PartitionKey</c> is not preserved on the wire and decodes to
/// <c>null</c>. This is an intentional transport-limitation of the NATS
/// provider, documented in Micro Plan vNext+6 Step 7.
/// </para>
/// <para>
/// Header-value constraint: NATS forbids <c>\r</c> and <c>\n</c> in header
/// values. The encoder raises <see cref="InvalidOperationException"/> at the
/// offending header rather than silently truncating, per CLAUDE.md fail-fast
/// posture.
/// </para>
/// <para>
/// NATS-reserved headers (those with the <c>Nats-</c> prefix) are dropped on
/// both encode and decode so that transport metadata never leaks into
/// <see cref="EnvelopeHeaders.Extensions"/> and so that consumer-supplied
/// extensions cannot shadow server headers.
/// </para>
/// </remarks>
internal static class NatsMessageMapper
{
    private const string Iso8601Round = "O";
    private const string NatsReservedPrefix = "Nats-";

    /// <summary>Serializes <paramref name="envelope"/> to a NATS header+body pair ready for the transport.</summary>
    /// <exception cref="InvalidOperationException">A header value contains <c>\r</c> or <c>\n</c>.</exception>
    public static (NatsHeaders Headers, byte[] Body) ToNatsMessage(EventEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var h = envelope.Headers;

        var nh = new NatsHeaders();
        Add(nh, NatsHeaderKeys.MessageId, h.MessageId.ToString("D", CultureInfo.InvariantCulture));
        Add(nh, NatsHeaderKeys.MessageType, h.MessageType);
        Add(nh, NatsHeaderKeys.SchemaVersion, h.SchemaVersion.ToString(CultureInfo.InvariantCulture));
        Add(nh, NatsHeaderKeys.CorrelationId, h.CorrelationId.ToString("D", CultureInfo.InvariantCulture));

        if (h.CausationId.HasValue)
        {
            Add(nh, NatsHeaderKeys.CausationId, h.CausationId.Value.ToString("D", CultureInfo.InvariantCulture));
        }

        if (h.UserId is not null) Add(nh, NatsHeaderKeys.UserId, h.UserId);
        if (h.TenantId is not null) Add(nh, NatsHeaderKeys.TenantId, h.TenantId);
        if (h.Source is not null) Add(nh, NatsHeaderKeys.Source, h.Source);
        if (h.TraceParent is not null) Add(nh, NatsHeaderKeys.TraceParent, h.TraceParent);
        if (h.TraceState is not null) Add(nh, NatsHeaderKeys.TraceState, h.TraceState);
        if (h.Baggage is not null) Add(nh, NatsHeaderKeys.Baggage, h.Baggage);

        Add(nh, NatsHeaderKeys.Topic, h.Topic);
        if (h.Subject is not null) Add(nh, NatsHeaderKeys.Subject, h.Subject);

        Add(nh, NatsHeaderKeys.ContentType, h.ContentType);
        if (h.ContentEncoding is not null) Add(nh, NatsHeaderKeys.ContentEncoding, h.ContentEncoding);

        Add(nh, NatsHeaderKeys.OccurredAt, h.OccurredAtUtc.ToString(Iso8601Round, CultureInfo.InvariantCulture));
        if (h.EnqueuedAtUtc.HasValue)
        {
            Add(nh, NatsHeaderKeys.EnqueuedAt, h.EnqueuedAtUtc.Value.ToString(Iso8601Round, CultureInfo.InvariantCulture));
        }
        if (h.ExpiresAtUtc.HasValue)
        {
            Add(nh, NatsHeaderKeys.ExpiresAt, h.ExpiresAtUtc.Value.ToString(Iso8601Round, CultureInfo.InvariantCulture));
        }

        Add(nh, NatsHeaderKeys.DeliveryAttempt, h.DeliveryAttempt.ToString(CultureInfo.InvariantCulture));
        if (h.IdempotencyKey is not null) Add(nh, NatsHeaderKeys.IdempotencyKey, h.IdempotencyKey);

        // Extensions: only non-reserved keys flow through. Reserved-key collisions are
        // dropped (canonical fields win). NATS-reserved prefix is also dropped so
        // transport metadata cannot be spoofed via envelope extensions.
        foreach (var kvp in h.Extensions)
        {
            if (NatsHeaderKeys.ReservedKeys.Contains(kvp.Key)) continue;
            if (kvp.Key.StartsWith(NatsReservedPrefix, StringComparison.OrdinalIgnoreCase)) continue;
            Add(nh, kvp.Key, kvp.Value);
        }

        return (nh, envelope.Body.ToArray());
    }

    /// <summary>Rehydrates an <see cref="EventEnvelope"/> from a NATS subject + headers + body.</summary>
    /// <exception cref="InvalidOperationException">A required canonical header is missing or malformed.</exception>
    public static EventEnvelope FromNatsMessage(string subject, NatsHeaders? headers, ReadOnlyMemory<byte> body)
    {
        ArgumentException.ThrowIfNullOrEmpty(subject);

        var parsed = ParseCanonicalHeaders(headers);

        if (!parsed.MessageId.HasValue)
        {
            throw new InvalidOperationException(
                $"envelope missing required header {NatsHeaderKeys.MessageId}");
        }

        var messageType = parsed.MessageType
            ?? throw new InvalidOperationException(
                $"envelope missing required header {NatsHeaderKeys.MessageType}");

        var schemaVersion = parsed.SchemaVersion
            ?? throw new InvalidOperationException(
                $"envelope missing required header {NatsHeaderKeys.SchemaVersion}");

        var correlationId = parsed.CorrelationId
            ?? throw new InvalidOperationException(
                $"envelope missing required header {NatsHeaderKeys.CorrelationId}");

        var contentType = parsed.ContentType
            ?? throw new InvalidOperationException(
                $"envelope missing required header {NatsHeaderKeys.ContentType}");

        var occurredAt = parsed.OccurredAtUtc
            ?? throw new InvalidOperationException(
                $"envelope missing required header {NatsHeaderKeys.OccurredAt}");

        var topic = parsed.Topic ?? subject;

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
            // PartitionKey is not preserved on the NATS wire — see remarks on this type.
            PartitionKey = null,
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

        return new EventEnvelope(envelopeHeaders, body);
    }

    // ── helpers ──────────────────────────────────────────────────────────

    private static void Add(NatsHeaders headers, string key, string value)
    {
        if (ContainsCrOrLf(value))
        {
            throw new InvalidOperationException(
                $"NATS header '{key}' value contains CR/LF which is forbidden by the NATS wire rules.");
        }

        headers.Add(key, value);
    }

    private static bool ContainsCrOrLf(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '\r' || c == '\n') return true;
        }
        return false;
    }

    private static ParsedHeaders ParseCanonicalHeaders(NatsHeaders? headers)
    {
        var extensions = new Dictionary<string, string>(StringComparer.Ordinal);
        var parsed = new ParsedHeaders();

        if (headers is null)
        {
            parsed.Extensions = ReadOnlyDictionary<string, string>.Empty;
            return parsed;
        }

        foreach (var kvp in headers)
        {
            var name = kvp.Key;
            var value = kvp.Value.ToString();

            switch (name)
            {
                case NatsHeaderKeys.MessageId: parsed.MessageId = ParseGuid(value); break;
                case NatsHeaderKeys.MessageType: parsed.MessageType = value; break;
                case NatsHeaderKeys.SchemaVersion: parsed.SchemaVersion = ParseInt(value); break;
                case NatsHeaderKeys.CorrelationId: parsed.CorrelationId = ParseGuid(value); break;
                case NatsHeaderKeys.CausationId: parsed.CausationId = ParseGuid(value); break;
                case NatsHeaderKeys.UserId: parsed.UserId = value; break;
                case NatsHeaderKeys.TenantId: parsed.TenantId = value; break;
                case NatsHeaderKeys.Source: parsed.Source = value; break;
                case NatsHeaderKeys.TraceParent: parsed.TraceParent = value; break;
                case NatsHeaderKeys.TraceState: parsed.TraceState = value; break;
                case NatsHeaderKeys.Baggage: parsed.Baggage = value; break;
                case NatsHeaderKeys.Topic: parsed.Topic = value; break;
                case NatsHeaderKeys.Subject: parsed.Subject = value; break;
                case NatsHeaderKeys.ContentType: parsed.ContentType = value; break;
                case NatsHeaderKeys.ContentEncoding: parsed.ContentEncoding = value; break;
                case NatsHeaderKeys.OccurredAt: parsed.OccurredAtUtc = ParseUtc(value); break;
                case NatsHeaderKeys.EnqueuedAt: parsed.EnqueuedAtUtc = ParseUtc(value); break;
                case NatsHeaderKeys.ExpiresAt: parsed.ExpiresAtUtc = ParseUtc(value); break;
                case NatsHeaderKeys.DeliveryAttempt: parsed.DeliveryAttempt = ParseInt(value); break;
                case NatsHeaderKeys.IdempotencyKey: parsed.IdempotencyKey = value; break;
                default:
                    // NATS transport-reserved headers never flow into Extensions.
                    if (name.StartsWith(NatsReservedPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    // Duplicate non-reserved keys: last-write wins (matches Kafka semantics).
                    extensions[name] = value;
                    break;
            }
        }

        parsed.Extensions = extensions.Count == 0
            ? ReadOnlyDictionary<string, string>.Empty
            : new ReadOnlyDictionary<string, string>(extensions);
        return parsed;
    }

    private static Guid? ParseGuid(string value) =>
        Guid.TryParseExact(value, "D", out var g) ? g :
        Guid.TryParse(value, out var g2) ? g2 :
        null;

    private static int? ParseInt(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;

    private static DateTime? ParseUtc(string value)
    {
        // The "O" format embeds the kind (Z or offset), so RoundtripKind alone is sufficient
        // and avoids the .NET 10 ValidateStyles conflict between RoundtripKind and AssumeUniversal.
        if (DateTime.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var dt))
        {
            return dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime();
        }
        return null;
    }

#pragma warning disable CA1051 // local DTO; public fields are ergonomic here and unreachable outside the parser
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
#pragma warning restore CA1051
}
