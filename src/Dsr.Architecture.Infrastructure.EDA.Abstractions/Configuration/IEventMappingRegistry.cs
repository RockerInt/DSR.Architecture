namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;

/// <summary>
/// Read-only lookup of per-event mapping overrides registered via
/// <c>IEdaBuilder.MapEvent&lt;TEvent&gt;</c>. Resolved at runtime by
/// <c>ITopicResolver</c> and the publish path; an empty registry means
/// "no overrides — fall through to attributes / convention".
/// </summary>
public interface IEventMappingRegistry
{
    /// <summary>
    /// Attempts to resolve the registered mapping for
    /// <paramref name="eventType"/>. Returns <c>true</c> with the mapping
    /// when a registration exists, <c>false</c> otherwise.
    /// </summary>
    bool TryGet(Type eventType, out EventMapping mapping);
}
