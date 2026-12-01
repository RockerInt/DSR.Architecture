using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Infrastructure.Persistence.Dapper;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;

/// <summary>Test aggregate with the literal shapes the seed findings use (int, bool, string, nullable).</summary>
internal sealed class Order : AggregateRoot<Guid>
{
    public Order() : base(Guid.Empty) { }
    public Order(Guid id, string customerId, int qty, bool flag, decimal? discount = null) : base(id)
    {
        CustomerId = customerId;
        Qty = qty;
        Flag = flag;
        Discount = discount;
    }

    public string CustomerId { get; set; } = string.Empty;
    public int Qty { get; set; }
    public bool Flag { get; set; }
    public decimal? Discount { get; set; }
}

/// <summary>Int-keyed aggregate for identity-column scenarios.</summary>
internal sealed class Counter : AggregateRoot<int>
{
    public Counter() : base(0) { }
    public Counter(int id, string name) : base(id) => Name = name;
    public string Name { get; set; } = string.Empty;
}

/// <summary>String-keyed aggregate for the SQLite Dapper repros.</summary>
[Table("Order")]
internal sealed class SqliteOrder : AggregateRoot<string>
{
    public SqliteOrder() : base("") { }
    public SqliteOrder(string id) : base(id) { }
    public string CustomerId { get; set; } = "";
    public int Qty { get; set; }
    public bool Flag { get; set; }
    public decimal? Discount { get; set; }
}
