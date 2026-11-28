namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

/// <summary>
/// Transport (wire) envelope. Canonical representation used by the outbox,
/// dispatcher, publisher, and consumer host. Carries the serialized payload
/// as opaque bytes plus the wire metadata required for delivery, tracing,
/// retry, and replay. Immutable; safe to share across threads.
/// </summary>
/// <remarks>
/// Type discipline (RULE 2 — NO TYPE AMBIGUITY):
/// at any point in the pipeline an event MUST be either strongly typed
/// (<see cref="EventEnvelope{TEvent}"/>, used only at publish-time inside
/// the bus) OR a binary payload (this type, used everywhere downstream of
/// the outbox). The two NEVER coexist in the same value.
/// </remarks>
/// <param name="Headers">Wire metadata (identity, causality, routing, tracing).</param>
/// <param name="Body">Serialized payload bytes; opaque to the framework.</param>
public sealed record EventEnvelope(
    EnvelopeHeaders Headers,
    ReadOnlyMemory<byte> Body)
{
    /// <summary>
    /// Wire content type of <see cref="Body"/> (e.g. "application/json").
    /// Mirrored from <c>Headers.ContentType</c> so transport code can read
    /// it without dereferencing the header bag.
    /// </summary>
    public string ContentType => Headers.ContentType;
}

/// <summary>
/// Publish-time typed envelope. Used ONLY inside the EventBus while the
/// payload is still strongly typed; serialized into the non-generic
/// <see cref="EventEnvelope"/> before crossing any boundary (outbox,
/// dispatcher, publisher, transport, consumer host). NEVER persisted.
/// </summary>
/// <typeparam name="TEvent">The integration event type.</typeparam>
/// <param name="Body">The typed event payload.</param>
/// <param name="Headers">Wire metadata (identity, causality, routing, tracing).</param>
public sealed record EventEnvelope<TEvent>(
    TEvent Body,
    EnvelopeHeaders Headers)
    where TEvent : IIntegrationEvent;
