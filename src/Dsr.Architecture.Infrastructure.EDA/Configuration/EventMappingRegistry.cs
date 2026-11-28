using System.Collections.Concurrent;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;

namespace Dsr.Architecture.Infrastructure.EDA.Configuration;

/// <summary>
/// Default <see cref="IEventMappingRegistry"/>. Mutable from composition
/// time (populated by <c>EdaBuilder.MapEvent&lt;TEvent&gt;</c>); read-only
/// after the host is built. Concurrent-dictionary backed so the read path
/// (<see cref="TryGet"/>) is lock-free on the hot path.
/// </summary>
internal sealed class EventMappingRegistry : IEventMappingRegistry
{
    private readonly ConcurrentDictionary<Type, EventMapping> _mappings = new();

    /// <summary>
    /// Composition-time registration. Last-wins on duplicate type keys —
    /// callers wiring multiple <c>MapEvent</c> for the same type are
    /// expressing an intentional override, mirroring DI replacement
    /// semantics.
    /// </summary>
    public void Register(Type eventType, EventMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        ArgumentNullException.ThrowIfNull(mapping);
        _mappings[eventType] = mapping;
    }

    /// <inheritdoc />
    public bool TryGet(Type eventType, out EventMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        if (_mappings.TryGetValue(eventType, out var found))
        {
            mapping = found;
            return true;
        }

        mapping = new EventMapping(TopicOverride: null, SchemaVersionOverride: null);
        return false;
    }
}
