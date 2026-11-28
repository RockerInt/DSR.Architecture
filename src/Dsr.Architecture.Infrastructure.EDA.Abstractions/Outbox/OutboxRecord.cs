using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;

/// <summary>
/// A leased outbox row returned from <see cref="IOutboxStore.LeasePendingAsync"/>.
/// Carries the canonical transport <see cref="EventEnvelope"/> (binary body
/// + headers) plus dispatcher metadata. Internal storage shape is
/// provider-specific; this projection is the public contract.
/// </summary>
/// <param name="MessageId">Unique identifier matching <c>Envelope.Headers.MessageId</c>.</param>
/// <param name="Envelope">The transport envelope to send (bytes + headers).</param>
/// <param name="DeliveryAttempt">Number of dispatch attempts so far (1-based).</param>
/// <param name="CreatedAtUtc">UTC timestamp when the row was enqueued by the producer.</param>
/// <param name="LastAttemptAtUtc">UTC timestamp of the most recent failed attempt; null on first lease.</param>
/// <param name="LastError">Error message from the most recent failed attempt; null on first lease.</param>
public sealed record OutboxRecord(
    Guid MessageId,
    EventEnvelope Envelope,
    int DeliveryAttempt,
    DateTime CreatedAtUtc,
    DateTime? LastAttemptAtUtc,
    string? LastError);
