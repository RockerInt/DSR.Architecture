using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;

/// <summary>
/// Fluent configuration for a single integration event registered via
/// <c>IEdaBuilder.MapEvent&lt;TEvent&gt;</c>. Captured values are read at
/// composition time and applied to the bus's runtime registries.
/// </summary>
/// <typeparam name="TEvent">The integration event type.</typeparam>
public sealed class EventMappingBuilder<TEvent>
    where TEvent : IIntegrationEvent
{
    /// <summary>Topic override; falls back to the convention from the URN if null.</summary>
    public string? Topic { get; private set; }

    /// <summary>Explicit schema version; falls back to the event's <c>SchemaVersion</c> if null.</summary>
    public int? SchemaVersion { get; private set; }

    /// <summary>Overrides the topic resolved from the event's <c>MessageType</c> URN.</summary>
    public EventMappingBuilder<TEvent> WithTopic(string topic)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topic);
        Topic = topic;
        return this;
    }

    /// <summary>Pins an explicit schema version (use when introducing breaking changes).</summary>
    public EventMappingBuilder<TEvent> WithSchemaVersion(int version)
    {
        if (version < 1)
            throw new ArgumentOutOfRangeException(nameof(version), "Schema version must be ≥ 1.");
        SchemaVersion = version;
        return this;
    }
}
