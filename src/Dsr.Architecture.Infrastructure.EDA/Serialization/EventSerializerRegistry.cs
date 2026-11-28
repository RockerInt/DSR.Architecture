using Dsr.Architecture.Infrastructure.EDA.Abstractions.Serialization;

namespace Dsr.Architecture.Infrastructure.EDA.Serialization;

/// <summary>
/// Default <see cref="IEventSerializerRegistry"/>. Holds a content-type-
/// keyed map of registered serializers plus an explicit default for the
/// publish path. Lookup is case-insensitive on content type.
/// </summary>
internal sealed class EventSerializerRegistry : IEventSerializerRegistry
{
    private readonly Dictionary<string, IEventSerializer> _byContentType;

    public EventSerializerRegistry(
        IEnumerable<IEventSerializer> serializers,
        IEventSerializer defaultSerializer)
    {
        ArgumentNullException.ThrowIfNull(serializers);
        ArgumentNullException.ThrowIfNull(defaultSerializer);

        DefaultSerializer = defaultSerializer;
        _byContentType = new Dictionary<string, IEventSerializer>(StringComparer.OrdinalIgnoreCase);

        foreach (var serializer in serializers)
        {
            // Last-wins on duplicate content type — last registration overrides.
            _byContentType[serializer.ContentType] = serializer;
        }

        // Ensure default is reachable via lookup.
        _byContentType.TryAdd(defaultSerializer.ContentType, defaultSerializer);
    }

    public IEventSerializer DefaultSerializer { get; }

    public IEventSerializer ForContentType(string contentType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        return _byContentType.TryGetValue(contentType, out var serializer)
            ? serializer
            : throw new InvalidOperationException(
                $"No serializer registered for content type '{contentType}'.");
    }
}
