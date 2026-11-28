namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;

/// <summary>
/// Bidirectional lookup between integration-event CLR types and their wire
/// <c>MessageType</c> URNs. Populated at composition time by
/// <c>IEdaBuilder.MapEvent&lt;TEvent&gt;</c> directly from the event's own
/// <c>IIntegrationEvent.MessageType</c> value — callers do not duplicate the
/// URN at the registration site.
/// </summary>
/// <remarks>
/// <para>
/// Read at runtime by the consumer terminal to resolve an incoming
/// envelope's <c>Headers.MessageType</c> back to the typed deserialization
/// target, and at startup validation to assert every <c>MapConsumer</c>
/// targets a declared event.
/// </para>
/// <para>
/// Collision policy: a single CLR type may bind to exactly one MessageType,
/// and a single MessageType may bind to exactly one CLR type. Re-registering
/// the same pair is idempotent; conflicting registrations throw at
/// composition time so misconfigurations fail fast at boot, never at runtime.
/// </para>
/// </remarks>
public interface IEventTypeRegistry
{
    /// <summary>
    /// Resolves the CLR type registered for the wire <paramref name="messageType"/>
    /// URN. Returns <c>false</c> when no event has been declared for this URN.
    /// </summary>
    bool TryResolveType(string messageType, out Type eventType);

    /// <summary>
    /// Resolves the wire <c>MessageType</c> URN registered for the
    /// <paramref name="eventType"/>. Returns <c>false</c> when the type has
    /// not been declared via <c>IEdaBuilder.MapEvent&lt;TEvent&gt;</c>.
    /// </summary>
    bool TryResolveMessageType(Type eventType, out string messageType);

    /// <summary>Snapshot of all registered event CLR types (defensive copy).</summary>
    IReadOnlyCollection<Type> RegisteredTypes { get; }
}
