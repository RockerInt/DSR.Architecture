using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Application.Tests.Samples;

public sealed record OrderPlaced(
    Guid     MessageId,
    DateTime OccurredAtUtc,
    Guid     OrderId,
    Guid     CustomerId,
    string   Sku,
    int      Quantity) : IIntegrationEvent
{
    public string MessageType   => "urn:dsr:orders:order-placed";
    public int    SchemaVersion => 1;
}
