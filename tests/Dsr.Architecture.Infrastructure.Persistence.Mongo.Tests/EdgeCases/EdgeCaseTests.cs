namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.EdgeCases;

/// <summary>
/// Edge-case and happy-path tests:
///   - Empty results on no-match queries
///   - RemoveByIdAsync and RemoveAsync
///   - Pagination (Skip/Take) with OrderBy
///   - GetByIdAsync returns null value (not error) for missing ID
///   - First cardinality on multiple matches returns one document
///   - ListAsync with projection
/// </summary>
[Trait("Category", "Integration")]
public class EdgeCaseTests : IClassFixture<MongoTestFixture>
{
    private readonly MongoTestFixture _fixture;

    public EdgeCaseTests(MongoTestFixture fixture) => _fixture = fixture;

    // ── Empty results ──────────────────────────────────────────────────────────

    [Fact]
    public async Task ListAsync_ShouldReturnEmptyList_WhenNoDocumentsMatch()
    {
        var (uow, _, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var spec = new OrderByCustomerSpec("NoSuchCustomer");
            var result = await readRepo.ListAsync(spec);

            result.IsSuccess.Should().BeTrue("query on empty / non-matching collection must succeed");
            result.Value.Should().BeEmpty("no documents match the filter");
        }
    }

    [Fact]
    public async Task GetByIdAsync_ShouldReturnNullValue_WhenIdDoesNotExist()
    {
        var (uow, _, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var missingId = ObjectId.GenerateNewId();
            var result = await readRepo.GetByIdAsync(missingId);

            result.IsSuccess.Should().BeFalse("GetByIdAsync now surfaces missing IDs as a NotFound outcome");
            result.PrimaryCategory.Should().Be(ErrorCategory.NotFound);
        }
    }

    // ── Delete operations ──────────────────────────────────────────────────────

    [Fact]
    public async Task RemoveByIdAsync_ShouldDeleteDocument_WhenIdExists()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var order = TestOrder.Create("Delete-Alice", 100m);
            await writeRepo.AddAsync(order);

            var removeResult = await writeRepo.RemoveByIdAsync(order.Id);

            removeResult.IsSuccess.Should().BeTrue("RemoveByIdAsync must succeed for an existing ID");

            var afterDelete = await readRepo.GetByIdAsync(order.Id);
            afterDelete.Value.Should().BeNull("document must no longer exist after RemoveByIdAsync");
        }
    }

    [Fact]
    public async Task RemoveAsync_ShouldDeleteFirstMatch_WhenSpecificationMatches()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            await writeRepo.AddAsync(TestOrder.Create("RemoveSpec-Alice", 100m));

            var spec = new OrderByCustomerSpec("RemoveSpec-Alice");
            var removeResult = await writeRepo.RemoveAsync(spec);

            removeResult.IsSuccess.Should().BeTrue("RemoveAsync must succeed when a document matches");

            var remaining = await readRepo.ListAsync(spec);
            remaining.Value.Should().BeEmpty("the matching document must have been deleted");
        }
    }

    [Fact]
    public async Task RemoveByIdAsync_ShouldSucceed_EvenWhenIdDoesNotExist()
    {
        var (uow, writeRepo, _) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var missingId = ObjectId.GenerateNewId();
            var result = await writeRepo.RemoveByIdAsync(missingId);

            result.IsSuccess.Should().BeTrue(
                "DeleteOneAsync on a non-existent ID is a no-op in MongoDB and must not fail");
        }
    }

    // ── Pagination ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task ListAsync_ShouldRespectSkipAndTake_WhenPaginationIsApplied()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var baseTime = DateTime.UtcNow;
            for (int i = 0; i < 5; i++)
            {
                var o = TestOrder.Create($"Page-{i:D2}", (i + 1) * 100m);
                o.OrderDate = baseTime.AddSeconds(i);
                await writeRepo.AddAsync(o);
            }

            // Skip first 2, take next 2 → documents at index 2 and 3 (0-based)
            var spec = new PagedOrderSpec(skip: 2, take: 2);
            var result = await readRepo.ListAsync(spec);

            result.IsSuccess.Should().BeTrue("pagination must work correctly");
            result.Value.Should().HaveCount(2, "Take=2 must limit the result to 2 documents");
            result.Value.First().CustomerName.Should().Be("Page-02",
                "Skip=2 skips the first 2 documents ordered by OrderDate ASC");
            result.Value.Last().CustomerName.Should().Be("Page-03");
        }
    }

    [Fact]
    public async Task ListAsync_ShouldReturnEmptyList_WhenSkipExceedsCollectionSize()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            await writeRepo.AddAsync(TestOrder.Create("Skip-Alice", 100m));

            var spec = new PagedOrderSpec(skip: 100, take: 10);
            var result = await readRepo.ListAsync(spec);

            result.IsSuccess.Should().BeTrue();
            result.Value.Should().BeEmpty("skipping past all documents must return an empty list");
        }
    }

    // ── First cardinality ──────────────────────────────────────────────────────

    [Fact]
    public async Task GetAsync_ShouldReturnFirstDocument_WhenFirstSpecMatchesMultiple()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var baseTime = DateTime.UtcNow;
            var early = TestOrder.Create("First-Early", 100m);
            early.OrderDate = baseTime;
            var late = TestOrder.Create("First-Late", 200m);
            late.OrderDate = baseTime.AddMinutes(1);

            await writeRepo.AddAsync(early);
            await writeRepo.AddAsync(late);

            // FirstOrderByStatusSpec: Where(Status=="Pending"), OrderBy(OrderDate), Cardinality(First)
            var spec = new FirstOrderByStatusSpec("Pending");
            var result = await readRepo.GetAsync(spec);

            result.IsSuccess.Should().BeTrue("First cardinality on multiple documents must succeed");
            result.Value.Should().NotBeNull();
            result.Value!.CustomerName.Should().Be("First-Early",
                "OrderBy(OrderDate ASC) + First must return the earliest document");
        }
    }

    // ── Projection ────────────────────────────────────────────────────────────

    [Fact]
    public async Task ListAsync_WithProjection_ShouldReturnProjectedValues()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            await writeRepo.AddAsync(TestOrder.Create("Proj-Alice", 150m));
            await writeRepo.AddAsync(TestOrder.Create("Proj-Bob", 250m));

            var spec = new AllOrdersSpec();
            var result = await readRepo.ListAsync(spec, o => o.CustomerName);

            result.IsSuccess.Should().BeTrue("projection query must succeed");
            result.Value.Should().HaveCount(2);
            result.Value.Should().Contain("Proj-Alice");
            result.Value.Should().Contain("Proj-Bob");
        }
    }

    // ── GetById happy path ─────────────────────────────────────────────────────

    [Fact]
    public async Task GetByIdAsync_ShouldReturnDocument_WhenIdExists()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var order = TestOrder.Create("ById-Alice", 300m);
            await writeRepo.AddAsync(order);

            var result = await readRepo.GetByIdAsync(order.Id);

            result.IsSuccess.Should().BeTrue();
            result.Value.Should().NotBeNull();
            result.Value!.CustomerName.Should().Be("ById-Alice");
            result.Value.TotalAmount.Should().Be(300m);
        }
    }
}
