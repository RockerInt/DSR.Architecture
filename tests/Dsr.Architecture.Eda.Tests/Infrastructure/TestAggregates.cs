namespace Dsr.Architecture.Eda.Tests.Infrastructure;

internal sealed class TestOrder : AggregateRoot<Guid>
{
    public string ProductName { get; private set; } = string.Empty;
    public int Quantity { get; private set; }
    public bool IsCancelled { get; private set; }

    private TestOrder(Guid id) : base(id) { }

    public static TestOrder Create(Guid id, string productName, int quantity, EventMetadata metadata)
    {
        var order = new TestOrder(id)
        {
            ProductName = productName,
            Quantity = quantity
        };

        order.AddDomainEvent(new OrderPlacedEvent(id, productName, quantity, metadata)
        {
            EventId = Guid.Parse("00000000-0000-0000-0000-000000000001"),
            OccurredOnUtc = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        });

        return order;
    }

    public void Cancel(string reason, EventMetadata metadata)
    {
        if (IsCancelled) return;
        IsCancelled = true;
        AddDomainEvent(new OrderCancelledEvent(Id, reason, metadata));
    }

    public void Apply(OrderPlacedEvent e)
    {
        ProductName = e.ProductName;
        Quantity = e.Quantity;
        IncrementVersion();
    }

    public void Apply(OrderCancelledEvent _)
    {
        IsCancelled = true;
        IncrementVersion();
    }
}
