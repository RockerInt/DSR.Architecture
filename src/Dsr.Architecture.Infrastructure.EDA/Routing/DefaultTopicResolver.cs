using System.Reflection;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Routing;

namespace Dsr.Architecture.Infrastructure.EDA.Routing;

/// <summary>
/// Default <see cref="ITopicResolver"/>. Resolution priority (highest first):
/// 1) <c>EventMappingBuilder.WithTopic(...)</c> override registered via
///    <c>IEdaBuilder.MapEvent&lt;TEvent&gt;</c>;
/// 2) <see cref="TopicAttribute"/> on the event CLR type;
/// 3) URN convention <c>urn:dsr:&lt;ctx&gt;:&lt;evt&gt;</c> →
///    <c>dsr.&lt;ctx&gt;.&lt;evt&gt;</c>. Type-only resolution requires
///    a mapping override or <see cref="TopicAttribute"/>; the instance
///    overload also handles the URN fallback because <c>MessageType</c>
///    is per-instance.
/// </summary>
internal sealed class DefaultTopicResolver(IEventMappingRegistry mappingRegistry) : ITopicResolver
{
    private readonly IEventMappingRegistry _mappingRegistry = mappingRegistry
        ?? throw new ArgumentNullException(nameof(mappingRegistry));

    public string Resolve(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);

        if (_mappingRegistry.TryGet(eventType, out var mapping)
            && mapping.TopicOverride is { Length: > 0 } topicOverride)
        {
            return topicOverride;
        }

        var attr = eventType.GetCustomAttribute<TopicAttribute>(inherit: false);
        if (attr is not null) return attr.Topic;

        throw new InvalidOperationException(
            $"Cannot resolve topic for type {eventType.FullName} without a MapEvent override or [Topic] attribute. " +
            "Either register the event via IEdaBuilder.MapEvent<TEvent>(b => b.WithTopic(\"...\")), " +
            "decorate the event with [Topic(\"...\")], or use the instance overload.");
    }

    public string Resolve(IIntegrationEvent integrationEvent)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);

        var eventType = integrationEvent.GetType();
        if (_mappingRegistry.TryGet(eventType, out var mapping)
            && mapping.TopicOverride is { Length: > 0 } topicOverride)
        {
            return topicOverride;
        }

        var attr = eventType.GetCustomAttribute<TopicAttribute>(inherit: false);
        if (attr is not null) return attr.Topic;

        return UrnToTopic(integrationEvent.MessageType);
    }

    private static string UrnToTopic(string messageType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageType);
        // urn:dsr:orders:order-placed → dsr.orders.order-placed
        return messageType.StartsWith("urn:", StringComparison.Ordinal)
            ? messageType[4..].Replace(':', '.')
            : messageType;
    }
}
