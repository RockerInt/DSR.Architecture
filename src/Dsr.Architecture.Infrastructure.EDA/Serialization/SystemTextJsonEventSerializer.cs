using System.Text.Json;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Serialization;

namespace Dsr.Architecture.Infrastructure.EDA.Serialization;

/// <summary>
/// Default <see cref="IEventSerializer"/>. Uses
/// <see cref="JsonSerializer"/> with the Web defaults (camelCase). For
/// high-throughput scenarios, callers should opt into source-generated
/// <c>JsonSerializerContext</c> via a custom <see cref="IEventSerializer"/>.
/// </summary>
internal sealed class SystemTextJsonEventSerializer : IEventSerializer
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public string ContentType => "application/json";

    public ReadOnlyMemory<byte> Serialize<TEvent>(TEvent body)
        where TEvent : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(body);
        return JsonSerializer.SerializeToUtf8Bytes(body, body.GetType(), Options);
    }

    public TEvent Deserialize<TEvent>(ReadOnlySpan<byte> data)
        where TEvent : IIntegrationEvent
    {
        return JsonSerializer.Deserialize<TEvent>(data, Options)
            ?? throw new InvalidOperationException(
                $"Deserialization of {typeof(TEvent).Name} returned null.");
    }

    public object Deserialize(ReadOnlySpan<byte> data, Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        return JsonSerializer.Deserialize(data, eventType, Options)
            ?? throw new InvalidOperationException(
                $"Deserialization of {eventType.Name} returned null.");
    }
}
