using Dsr.Architecture.Infrastructure.Persistence.Mongo.Abstractions;
using MongoDB.Bson;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;

/// <summary>Uses the provider's own MongoEntity base (ObjectId) — the supported path per MongoDbConfigurator.</summary>
internal sealed class MongoOrder : MongoEntity
{
    public MongoOrder() { }
    public MongoOrder(string customerId, int qty, bool flag, decimal? discount = null) : base(ObjectId.GenerateNewId())
    { CustomerId = customerId; Qty = qty; Flag = flag; Discount = discount; }
    public string CustomerId { get; set; } = string.Empty;
    public int Qty { get; set; }
    public bool Flag { get; set; }
    public decimal? Discount { get; set; }
}

/// <summary>Guid-keyed variant: records whether IRepository&lt;Guid, T&gt; is usable on Mongo.</summary>
internal sealed class GuidMongoOrder : MongoEntity<Guid>
{
    public GuidMongoOrder() { }
    public GuidMongoOrder(Guid id) : base(id) { }
    public string CustomerId { get; set; } = string.Empty;
}
