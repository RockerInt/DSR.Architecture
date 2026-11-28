namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.Queries;

/// <summary>
/// Regression tests for analytics pipeline validation:
///   BUG-11 — Having without GroupBy must not silently succeed (must return Result.Error)
///   ISSUE-A1 — Skip/Take without OrderBy in analytics pipeline must return Result.Error
/// </summary>
[Trait("Category", "Integration")]
public class PipelineValidationTests : IClassFixture<MongoTestFixture>
{
    private readonly MongoTestFixture _fixture;

    public PipelineValidationTests(MongoTestFixture fixture) => _fixture = fixture;

    // ── BUG-11: Having without GroupBy must be rejected ────────────────────────

    [Fact]
    public async Task ListDynamicAsync_ShouldReturnError_WhenHavingUsedWithoutGroupBy()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            await writeRepo.AddAsync(TestOrder.Create("Pipeline-Alice", 100m));

            // HavingWithoutGroupSpec defines Having but no GroupBy — must be rejected (BUG-11)
            var spec = new HavingWithoutGroupSpec();
            var result = await readRepo.ListDynamicAsync(spec);

            result.IsSuccess.Should().BeFalse(
                "Having without GroupBy must be detected by PipelineBuilder and returned as Result.Error (BUG-11)");
        }
    }

    // ── ISSUE-A1: Skip/Take in analytics must require OrderBy ──────────────────

    [Fact]
    public async Task ListDynamicAsync_ShouldReturnError_WhenSkipTakeUsedWithoutOrderBy()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            await writeRepo.AddAsync(TestOrder.Create("Pipeline-Bob", 200m));

            // AnalyticsSkipWithoutOrderSpec has Paging without OrderBy — must be rejected (ISSUE-A1)
            var spec = new AnalyticsSkipWithoutOrderSpec();
            var result = await readRepo.ListDynamicAsync(spec);

            result.IsSuccess.Should().BeFalse(
                "Skip/Take without OrderBy in analytics pipeline must be rejected as Result.Error (ISSUE-A1)");
        }
    }

    // ── Valid analytics pipeline ───────────────────────────────────────────────

    [Fact]
    public async Task GetScalarAsync_ShouldCountDocuments_WithValidCountSpec()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            await writeRepo.AddAsync(TestOrder.Create("Count-Alice", 100m));
            await writeRepo.AddAsync(TestOrder.Create("Count-Bob", 200m));
            await writeRepo.AddAsync(TestOrder.Create("Count-Carol", 300m));

            // OrderCountSpec: AddAggregation<int>(Count, o => 1, "Total") — valid scalar pipeline
            var spec = new OrderCountSpec();
            var result = await readRepo.GetScalarAsync<int>(spec);

            result.IsSuccess.Should().BeTrue("valid count spec must execute without error");
            result.Value.Should().Be(3, "three documents were inserted");
        }
    }

    [Fact]
    public async Task GetScalarAsync_ShouldFilterBeforeCount_WhenCriteriaIsSet()
    {
        var (uow, writeRepo, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            var order1 = TestOrder.Create("Filtered-Alice", 100m);
            order1.Status = "Active";
            var order2 = TestOrder.Create("Filtered-Bob", 200m);
            order2.Status = "Completed";
            var order3 = TestOrder.Create("Filtered-Carol", 300m);
            order3.Status = "Active";

            await writeRepo.AddAsync(order1);
            await writeRepo.AddAsync(order2);
            await writeRepo.AddAsync(order3);

            // OrderCountSpec with "Active" filter: $match → $group (count) pipeline (ISSUE-A1 fix)
            var spec = new OrderCountSpec("Active");
            var result = await readRepo.GetScalarAsync<int>(spec);

            result.IsSuccess.Should().BeTrue("filtered count spec must execute without error");
            result.Value.Should().Be(2, "only two documents have Status = Active");
        }
    }

    [Fact]
    public async Task GetScalarAsync_ShouldReturnZero_WhenNoDocumentsMatch()
    {
        var (uow, _, readRepo) = RepositoryFactory.Create<TestOrder>(_fixture);
        await using (uow)
        {
            // Empty collection — count must return 0, not throw or return error
            var spec = new OrderCountSpec();
            var result = await readRepo.GetScalarAsync<int>(spec);

            result.IsSuccess.Should().BeTrue("count on empty collection must succeed");
            result.Value.Should().Be(0);
        }
    }
}
