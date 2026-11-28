using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests;

[Trait("Category", "Unit")]
public class SpecificationEvaluatorTests
{
    private readonly DbContextOptions<TestDbContext> _options;

    public SpecificationEvaluatorTests()
    {
        var dbName = $"test_{Guid.NewGuid()}";
        _options = new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
    }

    private static ISpecificationEvaluator CreateEvaluator()
        => CreateEvaluatorInternal(false);

    private static ISpecificationEvaluator CreateCardinalityEvaluator()
        => CreateEvaluatorInternal(true);

    private static ISpecificationEvaluator CreateEvaluatorInternal(bool enforceCardinality)
    {
        var cache = new CompiledQueryCache();
        var analysisCache = new SpecificationAnalysisCache();
        var flags = new PersistenceFeatureFlags { EnforceSpecCardinality = enforceCardinality };
        var mockAnalyzer = new FakeComplexityAnalyzer();
        return new SpecificationEvaluator(cache, analysisCache, mockAnalyzer, flags, NullLogger<SpecificationEvaluator>.Instance);
    }

    private async Task SeedTestData()
    {
        await using var ctx = new TestDbContext(_options);
        ctx.AddRange(
            new TestAggregate(1, "One"),
            new TestAggregate(2, "Two"),
            new TestAggregate(3, "Three"));
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task ExecuteListAsync_ReturnsAllWhenNoCriteria()
    {
        await SeedTestData();
        var evaluator = CreateEvaluator();
        var spec = new TestSpecification();

        await using var ctx = new TestDbContext(_options);
        var result = await evaluator.ExecuteListAsync(ctx, spec);

        result.Should().HaveCount(3);
    }

    [Fact]
    public async Task ExecuteListAsync_FiltersByCriteria()
    {
        await SeedTestData();
        var evaluator = CreateEvaluator();
        var spec = new TestSpecification(name: "One");

        await using var ctx = new TestDbContext(_options);
        var result = await evaluator.ExecuteListAsync(ctx, spec);

        result.Should().ContainSingle();
        result[0].Name.Should().Be("One");
    }

    [Fact]
    public async Task ExecuteListAsync_AppliesPaging()
    {
        await SeedTestData();
        var evaluator = CreateEvaluator();
        var spec = new TestSpecification(skip: 1, take: 2);

        await using var ctx = new TestDbContext(_options);
        var result = await evaluator.ExecuteListAsync(ctx, spec);

        result.Should().HaveCount(2);
        result[0].Name.Should().Be("Two");
    }

    [Fact]
    public async Task ExecuteSingleAsync_ReturnsFirstOrDefault_WhenNoCardinalityEnforced()
    {
        await SeedTestData();
        var evaluator = CreateEvaluator();
        var spec = new TestSpecification(name: "One");

        await using var ctx = new TestDbContext(_options);
        var result = await evaluator.ExecuteSingleAsync(ctx, spec);

        result.Should().NotBeNull();
        result!.Name.Should().Be("One");
    }

    [Fact]
    public async Task ExecuteSingleAsync_EnforcesCardinality_First_ThrowsOnEmpty()
    {
        await SeedTestData();
        var evaluator = CreateCardinalityEvaluator();
        var spec = new TestSpecification(name: "NonExistent", cardinality: SpecificationResultCardinality.First);

        await using var ctx = new TestDbContext(_options);

        var act = () => evaluator.ExecuteSingleAsync(ctx, spec);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task ExecuteSingleAsync_EnforcesCardinality_Single_ThrowsOnMultiple()
    {
        await SeedTestData();
        var evaluator = CreateCardinalityEvaluator();
        var spec = new TestSpecification(cardinality: SpecificationResultCardinality.Single);

        await using var ctx = new TestDbContext(_options);

        var act = () => evaluator.ExecuteSingleAsync(ctx, spec);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task ExecuteSingleAsync_EnforcesCardinality_SingleOrDefault_ReturnsNullOnEmpty()
    {
        await SeedTestData();
        var evaluator = CreateCardinalityEvaluator();
        var spec = new TestSpecification(name: "NonExistent", cardinality: SpecificationResultCardinality.SingleOrDefault);

        await using var ctx = new TestDbContext(_options);
        var result = await evaluator.ExecuteSingleAsync(ctx, spec);

        result.Should().BeNull();
    }

    [Fact]
    public async Task ExecuteScalarAsync_ReturnsCount()
    {
        await SeedTestData();
        var evaluator = CreateEvaluator();
        var param = Expression.Parameter(typeof(TestAggregate));
        var spec = new TestAnalyticsSpec();

        await using var ctx = new TestDbContext(_options);
        var result = await evaluator.ExecuteScalarAsync<int, int, TestAggregate>(ctx, spec);

        result.Should().Be(3);
    }

    [Fact]
    public async Task CanaryExecuteAsync_ReturnsMatchingResults()
    {
        await SeedTestData();
        var canaryExecutor = CreateCanaryExecutor();
        var spec = new TestSpecification(name: "One");

        await using var ctx = new TestDbContext(_options);
        var result = await canaryExecutor.ExecuteAsync<int, TestAggregate>(ctx, spec, CancellationToken.None);

        result.Should().ContainSingle();
        result[0].Name.Should().Be("One");
    }

    [Fact]
    public async Task CanaryExecuteScalarAsync_ReturnsCorrectCount()
    {
        await SeedTestData();
        var canaryExecutor = CreateCanaryExecutor();
        var spec = new TestAnalyticsSpec();

        await using var ctx = new TestDbContext(_options);
        var result = await canaryExecutor.ExecuteScalarAsync<int, int, TestAggregate>(ctx, spec, CancellationToken.None);

        result.Should().Be(3);
    }

    private CanarySpecificationExecutor CreateCanaryExecutor()
    {
        var evaluator = CreateEvaluator();
        var cache = new CompiledQueryCache();
        var analysisCache = new SpecificationAnalysisCache();
        var analyzer = new FakeComplexityAnalyzer();
        return new CanarySpecificationExecutor(evaluator, cache, analysisCache, analyzer);
    }
}
