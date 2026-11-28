namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.Queries;

/// <summary>
/// Regression tests for query translation bugs:
///   BUG-07 — C# PascalCase field names used in BSON queries (must be camelCase)
///   BUG-10 — Closure-captured variables throw NotSupportedException
///   ISSUE-B3 — Nullable property filters throw (UnaryExpression not handled)
/// </summary>
[Trait("Category", "Integration")]
public class FilterTranslationTests : IClassFixture<MongoTestFixture>
{
    private readonly MongoTestFixture _fixture;

    public FilterTranslationTests(MongoTestFixture fixture) => _fixture = fixture;

    // ── BUG-07: camelCase BSON field names must be used in queries ────────────

    [Fact]
    public async Task Query_ShouldMatchDocuments_WhenFilteringByStringProperty()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            await writeRepo.AddAsync(TestOrder.Create("CamelCase-Alice", 100m));
            await writeRepo.AddAsync(TestOrder.Create("CamelCase-Bob", 200m));

            var spec = new OrderByCustomerSpec("CamelCase-Alice");
            var result = await readRepo.ListAsync(spec);

            result.IsSuccess.Should().BeTrue();
            result.Value.Should().HaveCount(1,
                "query must use camelCase field name 'customerName', not PascalCase 'CustomerName' (BUG-07)");
            result.Value.First().CustomerName.Should().Be("CamelCase-Alice");
        }
    }

    [Fact]
    public async Task Query_ShouldMatchDocuments_WhenFilteringByDecimalProperty()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            await writeRepo.AddAsync(TestOrder.Create("Decimal-Alice", 250m));
            await writeRepo.AddAsync(TestOrder.Create("Decimal-Bob", 100m));

            var spec = new Specification<ObjectId, TestOrder>();
            spec.Where(o => o.TotalAmount == 250m);
            var result = await readRepo.ListAsync(spec);

            result.IsSuccess.Should().BeTrue();
            result.Value.Should().HaveCount(1,
                "decimal filter must translate to camelCase 'totalAmount' (BUG-07)");
        }
    }

    // ── BUG-10: Closure-captured variables must work ──────────────────────────

    [Fact]
    public async Task Query_ShouldWork_WhenFilterUsesClosureCapturedVariable()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            await writeRepo.AddAsync(TestOrder.Create("Closure-Alice", 100m));
            await writeRepo.AddAsync(TestOrder.Create("Closure-Bob", 200m));

            // The most common LINQ pattern — local variable captured by closure
            // This used to throw NotSupportedException (BUG-10)
            var targetName = "Closure-Alice";
            var spec = new Specification<ObjectId, TestOrder>();
            spec.Where(o => o.CustomerName == targetName);

            var result = await readRepo.ListAsync(spec);

            result.IsSuccess.Should().BeTrue(
                "closure-captured variables must be extracted correctly (BUG-10)");
            result.Value.Should().HaveCount(1);
            result.Value.First().CustomerName.Should().Be("Closure-Alice");
        }
    }

    [Fact]
    public async Task Query_ShouldWork_WhenFilterUsesVariableFromMethod()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            await writeRepo.AddAsync(TestOrder.Create("MethodCapture-Alice", 100m));

            // Variable obtained from a method call — another common closure pattern
            var names = new List<string> { "MethodCapture-Alice", "Other" };
            var targetName = names.First();

            var spec = new Specification<ObjectId, TestOrder>();
            spec.Where(o => o.CustomerName == targetName);

            var result = await readRepo.ListAsync(spec);

            result.IsSuccess.Should().BeTrue("method-result closure must be handled (BUG-10)");
            result.Value.Should().HaveCount(1);
        }
    }

    [Fact]
    public async Task Query_ShouldWork_WhenFilterUsesClosureWithNumericVariable()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            await writeRepo.AddAsync(TestOrder.Create("NumClosure-Alice", 500m));
            await writeRepo.AddAsync(TestOrder.Create("NumClosure-Bob", 100m));

            var minAmount = 400m;
            var spec = new Specification<ObjectId, TestOrder>();
            spec.Where(o => o.TotalAmount >= minAmount);

            var result = await readRepo.ListAsync(spec);

            result.IsSuccess.Should().BeTrue("closure-captured decimal must work (BUG-10)");
            result.Value.Should().HaveCount(1);
            result.Value.First().CustomerName.Should().Be("NumClosure-Alice");
        }
    }

    // ── ISSUE-B3: Nullable property filters must not throw ───────────────────

    [Fact]
    public async Task Query_ShouldWork_WhenFilteringByNullableIntWithValue()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var orderWithPriority = TestOrder.Create("Nullable-Alice", 100m);
            orderWithPriority.Priority = 5;
            await writeRepo.AddAsync(orderWithPriority);

            var orderNoPriority = TestOrder.Create("Nullable-Bob", 200m);
            orderNoPriority.Priority = null;
            await writeRepo.AddAsync(orderNoPriority);

            // Nullable int filter — used to throw NotSupportedException (ISSUE-B3)
            var spec = new OrderByPrioritySpec(5);
            var result = await readRepo.ListAsync(spec);

            result.IsSuccess.Should().BeTrue(
                "nullable int filter must not throw (ISSUE-B3)");
            result.Value.Should().HaveCount(1);
            result.Value.First().CustomerName.Should().Be("Nullable-Alice");
        }
    }

    [Fact]
    public async Task Query_ShouldWork_WhenFilteringByNullableIntForNull()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var orderWithPriority = TestOrder.Create("NullFilter-Alice", 100m);
            orderWithPriority.Priority = 3;
            await writeRepo.AddAsync(orderWithPriority);

            var orderNoPriority = TestOrder.Create("NullFilter-Bob", 200m);
            orderNoPriority.Priority = null;
            await writeRepo.AddAsync(orderNoPriority);

            // Filter for null nullable — must also work
            var spec = new OrderByPrioritySpec(null);
            var result = await readRepo.ListAsync(spec);

            result.IsSuccess.Should().BeTrue("nullable-null filter must work (ISSUE-B3)");
            result.Value.Should().HaveCount(1);
            result.Value.First().CustomerName.Should().Be("NullFilter-Bob");
        }
    }

    // ── Ordering and paging ───────────────────────────────────────────────────

    [Fact]
    public async Task ListAsync_ShouldRespectOrderBy_WhenSpecificationHasOrderBy()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            // Insert in reverse order
            var baseTime = DateTime.UtcNow;
            var order2 = TestOrder.Create("Order-B", 200m);
            order2.OrderDate = baseTime.AddMinutes(1);
            var order1 = TestOrder.Create("Order-A", 100m);
            order1.OrderDate = baseTime;

            await writeRepo.AddAsync(order2);
            await writeRepo.AddAsync(order1);

            var spec = new OrderByStatusSpec("Pending");
            var result = await readRepo.ListAsync(spec);

            result.IsSuccess.Should().BeTrue();
            result.Value.Should().HaveCount(2);
            result.Value.First().CustomerName.Should().Be("Order-A",
                "OrderBy(OrderDate ASC) must sort correctly");
        }
    }
}
