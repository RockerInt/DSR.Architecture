using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Serialization;

/// <summary>
/// Serializes and deserializes integration event payloads. CPU-bound;
/// intentionally synchronous so call sites do not pay for ceremony async.
/// One serializer per content type; registered via <see cref="IEventSerializerRegistry"/>.
/// </summary>
public interface IEventSerializer
{
    /// <summary>The content type this serializer produces and consumes (e.g. "application/json").</summary>
    string ContentType { get; }

    /// <summary>Serializes a typed event body to wire bytes.</summary>
    ReadOnlyMemory<byte> Serialize<TEvent>(TEvent body)
        where TEvent : IIntegrationEvent;

    /// <summary>Deserializes wire bytes to a typed event body.</summary>
    TEvent Deserialize<TEvent>(ReadOnlySpan<byte> data)
        where TEvent : IIntegrationEvent;

    /// <summary>
    /// Deserializes wire bytes when the CLR type is only known dynamically
    /// (e.g. resolved from <c>EnvelopeHeaders.MessageType</c> at the consumer
    /// host). Caller is responsible for the cast to the typed event.
    /// </summary>
    object Deserialize(ReadOnlySpan<byte> data, Type eventType);
}
