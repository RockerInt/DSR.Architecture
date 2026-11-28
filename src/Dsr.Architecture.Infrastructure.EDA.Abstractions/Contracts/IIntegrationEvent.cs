namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

/// <summary>
/// Marker for events crossing a bounded-context boundary. Implementers MUST be
/// immutable records and SHOULD live in a dedicated *.Contracts package shared
/// with consumers.
/// </summary>
public interface IIntegrationEvent
{
    /// <summary>Globally unique message identifier; UUIDv7 preferred for outbox ordering.</summary>
    Guid MessageId { get; }

    /// <summary>Stable URN identifying the event type (e.g. "urn:dsr:orders:order-placed").</summary>
    string MessageType { get; }

    /// <summary>Monotonically increasing schema version of the event payload shape.</summary>
    int SchemaVersion { get; }

    /// <summary>UTC timestamp at which the event occurred in the source system.</summary>
    DateTime OccurredAtUtc { get; }
}
