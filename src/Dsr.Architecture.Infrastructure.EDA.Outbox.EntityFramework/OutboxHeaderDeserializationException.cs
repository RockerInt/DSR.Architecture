namespace Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;

/// <summary>
/// Thrown by <see cref="EfOutboxStore"/> when a persisted outbox row's
/// <c>HeadersJson</c> cannot be projected into a well-formed
/// <see cref="Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts.EnvelopeHeaders"/>.
/// </summary>
/// <remarks>
/// Distinct from a generic <see cref="InvalidOperationException"/> so that the
/// dispatcher-side lease loop can handle a single poisoned row deterministically
/// — skip + alarm — without aborting the rest of the leased batch.
/// </remarks>
public sealed class OutboxHeaderDeserializationException : Exception
{
    /// <summary>Identifier of the outbox row whose headers failed to deserialize.</summary>
    public Guid MessageId { get; }

    public OutboxHeaderDeserializationException(Guid messageId, string message, Exception? inner)
        : base(message, inner)
    {
        MessageId = messageId;
    }
}
