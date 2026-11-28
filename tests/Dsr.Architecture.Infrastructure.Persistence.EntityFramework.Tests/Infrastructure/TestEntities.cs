namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

// ── Domain entities ─────────────────────────────────────────────────────────

/// <summary>
/// Minimal test aggregate used by specification evaluator unit tests.
/// Kept simple — int key + single string property — to test query mechanics
/// without domain noise.
/// </summary>
internal class TestAggregate : AggregateRoot<int>
{
    public string Name { get; private set; } = string.Empty;

    public TestAggregate() : base(0) { }
    public TestAggregate(int id, string name) : base(id) => Name = name;
}

/// <summary>
/// Rich test aggregate for repository integration tests. Multiple data types
/// and nullable fields enable data-loss regression testing, nullable-filter
/// tests, and specification composition coverage.
/// </summary>
internal class TestProduct : AggregateRoot<int>
{
    public string Name { get; private set; } = string.Empty;
    public decimal Price { get; private set; }
    public string Category { get; private set; } = string.Empty;
    public int StockQuantity { get; private set; }
    public decimal? Discount { get; private set; }
    public int? Priority { get; private set; }

    public TestProduct() : base(0) { }

    public TestProduct(int id, string name, decimal price, string category,
        int stockQuantity, decimal? discount = null, int? priority = null)
        : base(id)
    {
        Name = name;
        Price = price;
        Category = category;
        StockQuantity = stockQuantity;
        Discount = discount;
        Priority = priority;
    }
}

// ── Builder ─────────────────────────────────────────────────────────────────

/// <summary>
/// Deterministic builder for <see cref="TestProduct"/>.
/// Produces complete, valid aggregates (K.3.2). All defaults are explicit
/// constants — no randomness, no DateTime.Now.
/// </summary>
internal sealed class TestProductBuilder
{
    private int _id = 1;
    private string _name = "Default Product";
    private decimal _price = 9.99m;
    private string _category = "General";
    private int _stockQuantity = 100;
    private decimal? _discount;
    private int? _priority;

    public TestProductBuilder WithId(int id) { _id = id; return this; }
    public TestProductBuilder WithName(string name) { _name = name; return this; }
    public TestProductBuilder WithPrice(decimal price) { _price = price; return this; }
    public TestProductBuilder WithCategory(string category) { _category = category; return this; }
    public TestProductBuilder WithStock(int qty) { _stockQuantity = qty; return this; }
    public TestProductBuilder WithDiscount(decimal? discount) { _discount = discount; return this; }
    public TestProductBuilder WithPriority(int? priority) { _priority = priority; return this; }

    public TestProduct Build()
        => new(_id, _name, _price, _category, _stockQuantity, _discount, _priority);

    /// <summary>
    /// Builds a batch of products with sequential IDs starting from <paramref name="startId"/>.
    /// Useful for seeding integration tests that need multiple distinct entities.
    /// </summary>
    public static IReadOnlyList<TestProduct> BuildBatch(int count, int startId = 1)
    {
        var products = new List<TestProduct>(count);
        for (var i = 0; i < count; i++)
        {
            var id = startId + i;
            products.Add(new TestProduct(
                id,
                $"Product-{id}",
                10.00m + i,
                i % 2 == 0 ? "Electronics" : "Clothing",
                50 + i,
                i % 3 == 0 ? 5.00m + i : null,
                i % 4 == 0 ? i : null));
        }

        return products;
    }
}

// ── Specifications ──────────────────────────────────────────────────────────

/// <summary>
/// Flexible specification for <see cref="TestAggregate"/>. Supports optional
/// criteria, paging, ordering, and cardinality — all set via constructor params.
/// </summary>
internal class TestSpecification : Specification<int, TestAggregate>
{
    public TestSpecification(
        string? name = null,
        int? skip = null,
        int? take = null,
        Expression<Func<TestAggregate, object>>? orderBy = null,
        SpecificationResultCardinality cardinality = SpecificationResultCardinality.List)
        : base(null)
    {
        if (name != null)
            Criteria = x => x.Name == name;

        if (orderBy != null)
            ApplyOrder(orderBy);

        if (skip.HasValue)
            ApplyPaging(skip.Value, take ?? int.MaxValue);

        if (cardinality != SpecificationResultCardinality.List)
            ApplyCardinality(cardinality);
    }
}

/// <summary>
/// Analytics specification for <see cref="TestAggregate"/> used by specification
/// evaluator scalar/aggregation tests.
/// </summary>
internal class TestAnalyticsSpec : Specification<int, TestAggregate>, IAnalyticsSpecification<int, TestAggregate>
{
    private readonly List<AggregationDefinition> _aggregations = [];

    public List<AggregationDefinition> Aggregations => _aggregations;
    public LambdaExpression? GroupByExpression { get; private set; }
    public LambdaExpression? HavingExpression { get; }
    public LambdaExpression? Projection { get; private set; }

    public TestAnalyticsSpec() : base(null)
    {
        var param = Expression.Parameter(typeof(TestAggregate), "x");
        var lambda = Expression.Lambda<Func<TestAggregate, int>>(Expression.Constant(1), param);
        _aggregations.Add(new AggregationDefinition(AggregationType.Count, lambda, "TotalCount"));
    }

    public IAnalyticsSpecification<int, TestAggregate> GroupBy<TKey>(Expression<Func<TestAggregate, TKey>> groupBy)
    {
        GroupByExpression = groupBy;
        return this;
    }

    public IAnalyticsSpecification<int, TestAggregate> AddAggregation<TValue>(AggregationType type, Expression<Func<TestAggregate, TValue>> selector, string alias)
    {
        _aggregations.Add(new AggregationDefinition(type, selector, alias));
        return this;
    }

    public IAnalyticsSpecification<int, TestAggregate> Having<TKey>(Expression<Func<IGrouping<TKey, TestAggregate>, bool>> having)
    {
        return this;
    }

    public IAnalyticsSpecification<int, TestAggregate> Select<TResult>(Expression<Func<object, TResult>> projection)
    {
        Projection = projection;
        return this;
    }
}

// ── Product specifications ──────────────────────────────────────────────────

internal class ProductByCategorySpec : Specification<int, TestProduct>
{
    public ProductByCategorySpec(string category)
        => Where(p => p.Category == category);
}

internal class ProductByPriceRangeSpec : Specification<int, TestProduct>
{
    public ProductByPriceRangeSpec(decimal min, decimal max)
        => Where(p => p.Price >= min && p.Price <= max);
}

internal class ProductByPrioritySpec : Specification<int, TestProduct>
{
    public ProductByPrioritySpec(int? priority)
        => Where(p => p.Priority == priority);
}

internal class SingleProductByIdSpec : Specification<int, TestProduct>
{
    public SingleProductByIdSpec(int id)
    {
        Where(p => p.Id == id);
        Cardinality(SpecificationResultCardinality.Single);
    }
}

internal class PagedProductSpec : Specification<int, TestProduct>
{
    public PagedProductSpec(int skip, int take)
    {
        OrderBy(p => p.Name);
        Paging(skip, take);
    }
}

internal class AllProductsSpec : Specification<int, TestProduct> { }

// ── Fakes ───────────────────────────────────────────────────────────────────

/// <summary>
/// Complexity analyzer that always returns ShouldUseCompiledQuery = false.
/// Forces the non-compiled query path — sufficient for repository integration tests.
/// </summary>
internal class FakeComplexityAnalyzer : ISpecificationComplexityAnalyzer
{
    public SpecificationComplexityResult Analyze<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => new() { ShouldUseCompiledQuery = false, Score = 1 };
}
