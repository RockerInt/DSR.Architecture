namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

/// <summary>
/// Convenience base record for <see cref="IIntegrationEvent"/> implementers.
/// Provides defaults for <see cref="MessageId"/> (UUIDv7) and
/// <see cref="OccurredAtUtc"/> (UTC now). Concrete records MUST override
/// <see cref="MessageType"/>.
/// </summary>
public abstract record IntegrationEvent : IIntegrationEvent
{
    /// <inheritdoc />
    public Guid MessageId { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public abstract string MessageType { get; }

    /// <inheritdoc />
    public virtual int SchemaVersion => 1;

    /// <inheritdoc />
    public DateTime OccurredAtUtc { get; init; } = DateTime.UtcNow;
}
