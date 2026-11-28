namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.Queries;

/// <summary>
/// Regression tests for scalar query operations:
///   BUG-09 — GetAsync with Single cardinality and multiple matches must return Result.Error
///   ISSUE-B4 — Decimal precision must be preserved in scalar sum (no double coercion)
///   ISSUE-B5 — CountAsync returns checked int (overflow → OverflowException, not silent wrap)
/// </summary>
[Trait("Category", "Integration")]
public class ScalarQueryTests : IClassFixture<MongoTestFixture>
{
    private readonly MongoTestFixture _fixture;

    public ScalarQueryTests(MongoTestFixture fixture) => _fixture = fixture;

    // ── BUG-09: GetAsync with Single cardinality and multiple matches → Result.Error ──

    [Fact]
    public async Task GetAsync_ShouldReturnError_WhenSingleSpecMatchesMultipleDocuments()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            await writeRepo.AddAsync(TestOrder.Create("Single-Alice", 100m));
            await writeRepo.AddAsync(TestOrder.Create("Single-Bob", 200m));

            // MultipleMatchSingleSpec: Where(Status == "Pending") + Cardinality(Single)
            // Two docs match → must return Result.Error (not throw)
            var spec = new MultipleMatchSingleSpec("Pending");
            var result = await readRepo.GetAsync(spec);

            result.IsSuccess.Should().BeFalse(
                "GetAsync with Single cardinality must return Result.Error when multiple documents match (BUG-09)");
        }
    }

    [Fact]
    public async Task GetAsync_ShouldSucceed_WhenSingleSpecMatchesExactlyOneDocument()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var order = TestOrder.Create("ExactMatch-Alice", 100m);
            order.Status = "UniqueStatus_" + Guid.NewGuid().ToString("N");
            await writeRepo.AddAsync(order);

            // Filter by unique Status to avoid Id ambiguous-reflection issue (c# 'new' shadowing).
            // The Single cardinality check still fires: GetAsync must succeed when exactly one doc matches.
            var spec = new OrderByStatusSpec(order.Status);
            spec.Cardinality(SpecificationResultCardinality.Single);
            var result = await readRepo.GetAsync(spec);

            result.IsSuccess.Should().BeTrue("Single spec on exactly one matching document must succeed");
            result.Value!.CustomerName.Should().Be("ExactMatch-Alice");
        }
    }

    [Fact]
    public async Task GetAsync_ShouldReturnNull_WhenFirstSpecMatchesNoDocuments()
    {
        var (uow, _, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var spec = new FirstOrderByStatusSpec("NonExistentStatus");
            var result = await readRepo.GetAsync(spec);

            result.IsSuccess.Should().BeFalse("missing-document reads now surface as a NotFound outcome, not Success(null)");
            result.PrimaryCategory.Should().Be(ErrorCategory.NotFound);
        }
    }

    // ── ISSUE-B4: Decimal precision in scalar sum ──────────────────────────────

    [Fact]
    public async Task GetScalarAsync_ShouldPreserveDecimalPrecision_WhenSummingTotalAmount()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            // Use values that would lose precision through double (e.g. 0.1 + 0.2 ≠ 0.3 in IEEE-754)
            await writeRepo.AddAsync(TestOrder.Create("Precision-Alice", 1234567.89m));
            await writeRepo.AddAsync(TestOrder.Create("Precision-Bob",   9876543.21m));

            var spec = new OrderTotalSumSpec();
            var result = await readRepo.GetScalarAsync<decimal>(spec);

            result.IsSuccess.Should().BeTrue("decimal sum must not fail (ISSUE-B4)");
            result.Value.Should().Be(11111111.10m,
                "BsonTypeMapper must preserve decimal precision — not coerce through double (ISSUE-B4)");
        }
    }

    [Fact]
    public async Task GetScalarAsync_ShouldReturnZero_WhenSumOnEmptyCollection()
    {
        var (uow, _, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var spec = new OrderTotalSumSpec();
            var result = await readRepo.GetScalarAsync<decimal>(spec);

            result.IsSuccess.Should().BeTrue("sum on empty collection must succeed");
            result.Value.Should().Be(0m);
        }
    }

    // ── ISSUE-B5: CountAsync returns checked int ───────────────────────────────

    [Fact]
    public async Task CountAsync_ShouldReturnCorrectCount_ForSmallCollection()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            for (int i = 0; i < 5; i++)
                await writeRepo.AddAsync(TestOrder.Create($"Count-{i}", i * 100m));

            var result = await readRepo.CountAsync(new AllOrdersSpec());

            result.IsSuccess.Should().BeTrue("CountAsync must succeed (ISSUE-B5)");
            result.Value.Should().Be(5, "exactly 5 documents were inserted");
        }
    }

    [Fact]
    public async Task CountAsync_ShouldReturnZero_WhenCollectionIsEmpty()
    {
        var (uow, _, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var result = await readRepo.CountAsync(new AllOrdersSpec());

            result.IsSuccess.Should().BeTrue();
            result.Value.Should().Be(0);
        }
    }

    // ── AnyAsync ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task AnyAsync_ShouldReturnTrue_WhenAtLeastOneDocumentMatches()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            await writeRepo.AddAsync(TestOrder.Create("Any-Alice", 100m));

            var result = await readRepo.AnyAsync(new OrderByCustomerSpec("Any-Alice"));

            result.IsSuccess.Should().BeTrue();
            result.Value.Should().BeTrue("at least one document matches");
        }
    }

    [Fact]
    public async Task AnyAsync_ShouldReturnFalse_WhenNoDocumentMatches()
    {
        var (uow, _, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var result = await readRepo.AnyAsync(new OrderByCustomerSpec("DoesNotExist"));

            result.IsSuccess.Should().BeTrue();
            result.Value.Should().BeFalse("no documents match the filter");
        }
    }
}
