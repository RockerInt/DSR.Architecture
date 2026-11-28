namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Serialization;

/// <summary>
/// Resolves the serializer for a given wire content type. Holds at least one
/// entry — the bus default — and is consulted by both the publish path
/// (lookup by <c>EdaOptions.DefaultContentType</c>) and the consume path
/// (lookup by <c>EnvelopeHeaders.ContentType</c>).
/// </summary>
public interface IEventSerializerRegistry
{
    /// <summary>The default serializer used by the publish path (and by tests).</summary>
    IEventSerializer DefaultSerializer { get; }

    /// <summary>
    /// Returns the serializer registered for <paramref name="contentType"/>.
    /// Throws when none is registered — providers MUST classify deserialization
    /// failures as poison and DLQ the message.
    /// </summary>
    IEventSerializer ForContentType(string contentType);
}
