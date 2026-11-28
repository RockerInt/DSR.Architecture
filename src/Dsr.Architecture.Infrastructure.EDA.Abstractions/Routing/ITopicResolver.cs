using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Routing;

/// <summary>
/// Resolves the destination topic for an integration event. Default
/// implementation derives from the <c>MessageType</c> URN (e.g.
/// <c>urn:dsr:orders:order-placed</c> → <c>dsr.orders.order-placed</c>);
/// per-type overrides flow through <see cref="TopicAttribute"/> or the
/// fluent <c>MapEvent</c> registration.
/// </summary>
public interface ITopicResolver
{
    /// <summary>Resolves the topic from an event CLR type (registration-time path).</summary>
    string Resolve(Type eventType);

    /// <summary>Resolves the topic from an event instance (publish-time path).</summary>
    string Resolve(IIntegrationEvent integrationEvent);
}
