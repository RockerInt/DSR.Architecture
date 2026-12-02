using Dsr.Architecture.Domain.Aggregates;

namespace Dsr.Architecture.Conformance.Core.Tests.Infrastructure;

internal sealed class CoreCustomer
{
    public string Name { get; set; } = "";
}

/// <summary>Test aggregate for the specification repros. Ids are constants (K.2.1).</summary>
internal sealed class CoreOrder(Guid id, string name, int amount) : AggregateRoot<Guid>(id)
{
    public static readonly Guid SmallOrderId = new("00000000-0000-0000-0000-000000000001");
    public static readonly Guid LargeOrderId = new("00000000-0000-0000-0000-000000000002");

    public string Name { get; set; } = name;
    public int Amount { get; set; } = amount;
    public List<string> Lines { get; set; } = [];
    public CoreCustomer? Customer { get; set; } = new() { Name = "customer" };

    public static CoreOrder Small() => new(SmallOrderId, "small", 5);
    public static CoreOrder Large() => new(LargeOrderId, "large", 500);
}
