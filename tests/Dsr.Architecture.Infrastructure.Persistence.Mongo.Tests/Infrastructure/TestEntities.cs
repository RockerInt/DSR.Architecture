using MongoDB.Bson.Serialization.Attributes;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.Infrastructure;

// ── Domain entity ────────────────────────────────────────────────────────────

/// <summary>
/// Test aggregate with multiple domain fields used to verify that partial updates
/// persist ALL fields (regression for BUG-02 data loss).
/// Also provides nullable fields for ISSUE-B2/B3 nullable-filter tests.
/// </summary>
[BsonCollection("orders")]
internal class TestOrder : MongoEntity
{
    public string CustomerName { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTime OrderDate { get; set; } = DateTime.UtcNow;
    public List<string> Items { get; set; } = [];
    public int? Priority { get; set; }       // nullable int — ISSUE-B3
    public decimal? Discount { get; set; }   // nullable decimal — ISSUE-B2/B4

    public static TestOrder Create(string customer, decimal amount, params string[] items)
        => new()
        {
            CustomerName = customer,
            TotalAmount = amount,
            Items = [.. items],
            OrderDate = DateTime.UtcNow
        };
}

// ── Specifications ───────────────────────────────────────────────────────────

internal class OrderByCustomerSpec : Specification<ObjectId, TestOrder>
{
    public OrderByCustomerSpec(string customerName)
        => Where(o => o.CustomerName == customerName);
}

internal class OrderByStatusSpec : Specification<ObjectId, TestOrder>
{
    public OrderByStatusSpec(string status)
    {
        Where(o => o.Status == status);
        OrderBy(o => o.OrderDate);
    }
}

internal class OrderByPrioritySpec : Specification<ObjectId, TestOrder>
{
    public OrderByPrioritySpec(int? priority)
        => Where(o => o.Priority == priority);
}

internal class SingleOrderByIdSpec : Specification<ObjectId, TestOrder>
{
    public SingleOrderByIdSpec(ObjectId id)
    {
        Where(o => o.Id == id);
        Cardinality(SpecificationResultCardinality.Single);
    }
}

internal class FirstOrderByStatusSpec : Specification<ObjectId, TestOrder>
{
    public FirstOrderByStatusSpec(string status)
    {
        Where(o => o.Status == status);
        OrderBy(o => o.OrderDate);
        Cardinality(SpecificationResultCardinality.First);
    }
}

internal class MultipleMatchSingleSpec : Specification<ObjectId, TestOrder>
{
    public MultipleMatchSingleSpec(string status)
    {
        Where(o => o.Status == status);
        Cardinality(SpecificationResultCardinality.Single);
    }
}

internal class PagedOrderSpec : Specification<ObjectId, TestOrder>
{
    public PagedOrderSpec(int skip, int take)
    {
        OrderBy(o => o.OrderDate);
        Paging(skip, take);
    }
}

internal class AllOrdersSpec : Specification<ObjectId, TestOrder> { }

// ── Analytics specifications ─────────────────────────────────────────────────

/// <summary>Counts orders, optionally filtered by status.</summary>
internal class OrderCountSpec : AnalyticsSpecification<ObjectId, TestOrder>
{
    public OrderCountSpec(string? status = null)
    {
        if (status is not null)
            Where(o => o.Status == status);

        AddAggregation<int>(AggregationType.Count, o => 1, "Total");
    }
}

/// <summary>Groups by Status and sums TotalAmount per group.</summary>
internal class OrderSumByStatusSpec : AnalyticsSpecification<ObjectId, TestOrder>
{
    public OrderSumByStatusSpec()
    {
        GroupBy<string>(o => o.Status);
        AddAggregation<decimal>(AggregationType.Sum, o => o.TotalAmount, "TotalRevenue");
    }
}

/// <summary>
/// Invalid spec: Having without GroupBy.
/// PipelineBuilder.BuildAnalyticsPipeline must guard against this (BUG-11).
/// </summary>
internal class HavingWithoutGroupSpec : AnalyticsSpecification<ObjectId, TestOrder>
{
    public HavingWithoutGroupSpec()
    {
        AddAggregation<int>(AggregationType.Count, o => 1, "Total");
        // Having is set but GroupBy is NOT — this must produce Result.Error
        Having<string>(g => g.Key != null);
    }
}

/// <summary>
/// Invalid spec: Skip/Take on analytics pipeline without OrderBy.
/// PipelineBuilder.BuildAnalyticsPipeline must guard against this (BUG-11).
/// </summary>
internal class AnalyticsSkipWithoutOrderSpec : AnalyticsSpecification<ObjectId, TestOrder>
{
    public AnalyticsSkipWithoutOrderSpec()
    {
        GroupBy<string>(o => o.Status);
        AddAggregation<int>(AggregationType.Count, o => 1, "Total");
        // Paging without OrderBy in analytics context — must produce Result.Error
        Paging(0, 10);
    }
}

/// <summary>
/// Analytics spec for testing scalar sum precision (ISSUE-B4).
/// </summary>
internal class OrderTotalSumSpec : AnalyticsSpecification<ObjectId, TestOrder>
{
    public OrderTotalSumSpec()
        => AddAggregation<decimal>(AggregationType.Sum, o => o.TotalAmount, "Sum");
}
