namespace Dsr.Architecture.Eda.Tests.Infrastructure;

internal sealed record OrderPlacedEvent : DomainEvent
{
    public Guid OrderId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public int Quantity { get; init; }

    public OrderPlacedEvent(Guid orderId, string productName, int quantity, EventMetadata metadata)
        : base(metadata)
    {
        OrderId = orderId;
        ProductName = productName;
        Quantity = quantity;
    }
}

internal sealed record OrderCancelledEvent : DomainEvent
{
    public Guid OrderId { get; init; }
    public string Reason { get; init; } = string.Empty;

    public OrderCancelledEvent(Guid orderId, string reason, EventMetadata metadata)
        : base(metadata)
    {
        OrderId = orderId;
        Reason = reason;
    }
}

internal sealed record InventoryAdjustedEvent : DomainEvent
{
    public Guid ProductId { get; init; }
    public int Delta { get; init; }

    public InventoryAdjustedEvent(Guid productId, int delta, EventMetadata metadata)
        : base(metadata)
    {
        ProductId = productId;
        Delta = delta;
    }
}
