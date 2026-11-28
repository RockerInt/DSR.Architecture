using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.SpecFuzzer;

/// <summary>
/// Specification fuzzer integration tests (K.3.7, Section 5.4).
///
/// Generates random specifications using <see cref="SpecificationGenerator"/> and validates
/// expression translation correctness by comparing EF Core (SQL Server via Testcontainers)
/// results against an in-memory oracle.
///
/// <b>Cross-provider design:</b> The in-memory oracle serves as the truth source. When
/// Mongo and Dapper providers are added, they plug in as additional providers — each must
/// match the oracle for the same generated specification.
///
/// <b>On mismatch:</b> The seed, spec description, and both result sets are logged
/// to <see cref="ITestOutputHelper"/> for deterministic reproduction.
///
/// <b>Determinism:</b> All randomness originates from <see cref="DeterministicRandom"/>
/// (K.2.1). Reproduce any failure with: <c>new DeterministicRandom(seed: &lt;logged_seed&gt;)</c>.
/// </summary>
public sealed class SpecFuzzerTests : IClassFixture<SqlServerTestFixture>
{
    private const int DefaultSeed = 42;
    private const int FuzzIterations = 100;
    private const int SeedDataCount = 50;

    private readonly SqlServerTestFixture _fixture;
    private readonly ITestOutputHelper _output;

    public SpecFuzzerTests(SqlServerTestFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    // ── Main fuzz test ───────────────────────────────────────────────────

    /// <summary>
    /// Generates <see cref="FuzzIterations"/> random specifications and verifies that
    /// EF Core (SQL Server) produces identical results to the in-memory oracle.
    ///
    /// Validates:
    /// - Identical result sets (unordered comparison when no ordering specified)
    /// - Identical ordering (ordered comparison when spec includes ORDER BY)
    /// - No provider throws while the oracle succeeds
    ///
    /// Covers: all composition operators (And, Or, nested), all pagination modes
    /// (Skip, Take, Skip+Take), 15 predicate types including nullable comparisons.
    /// </summary>
    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "Fuzz")]
    public async Task Fuzz_GeneratedSpecs_MatchInMemoryOracle()
    {
        var rng = new DeterministicRandom(DefaultSeed);
        rng.LogSeed(_output);

        var seedData = SpecificationGenerator.GenerateSeedData(rng, SeedDataCount);
        var (uow, readRepo, _) = await RepositoryFactory.CreateAsync<TestProduct>(_fixture);

        using (uow)
        {
            // Seed database
            uow.Context.Products.AddRange(seedData);
            await uow.SaveChangesAsync();

            var generator = new SpecificationGenerator(rng, seedData);
            var mismatches = new List<string>();

            for (var i = 0; i < FuzzIterations; i++)
            {
                var fuzzed = generator.Generate();

                // EF Core execution (SQL Server)
                var efResult = await readRepo.ListAsync(fuzzed.Spec);
                efResult.IsSuccess.Should().BeTrue(
                    $"Spec #{i} EF execution failed: {fuzzed.Description}");
                var efIds = efResult.Value!.Select(p => p.Id!).ToList();

                // In-memory oracle
                var oracleIds = EvaluateInMemory(fuzzed.Spec, seedData);

                // Compare: ordered if spec has ordering, unordered otherwise
                var hasOrdering = fuzzed.Spec.OrderByExpression != null
                    || fuzzed.Spec.OrderByDescendingExpression != null;

                if (hasOrdering)
                {
                    if (!efIds.SequenceEqual(oracleIds))
                        mismatches.Add(FormatMismatch(i, fuzzed, efIds, oracleIds, ordered: true));
                }
                else
                {
                    var efSorted = efIds.OrderBy(x => x).ToList();
                    var oracleSorted = oracleIds.OrderBy(x => x).ToList();
                    if (!efSorted.SequenceEqual(oracleSorted))
                        mismatches.Add(FormatMismatch(i, fuzzed, efIds, oracleIds, ordered: false));
                }
            }

            // Log all mismatches before asserting
            foreach (var mismatch in mismatches)
                _output.WriteLine(mismatch);

            mismatches.Should().BeEmpty(
                $"Seed: {rng.Seed}. {mismatches.Count}/{FuzzIterations} specs produced mismatches.");
        }
    }

    // ── Shared helpers ──────────────────────────────────────────────────

    internal static List<int> EvaluateInMemory(
        ISpecification<int, TestProduct> spec,
        IReadOnlyList<TestProduct> data)
    {
        IEnumerable<TestProduct> query = data;

        if (spec.Criteria != null)
            query = query.Where(spec.Criteria.Compile());

        if (spec.OrderByExpression != null)
            query = query.OrderBy(spec.OrderByExpression.Compile());
        else if (spec.OrderByDescendingExpression != null)
            query = query.OrderByDescending(spec.OrderByDescendingExpression.Compile());

        if (spec.Skip.HasValue)
            query = query.Skip(spec.Skip.Value);
        if (spec.Take.HasValue)
            query = query.Take(spec.Take.Value);

        return query.Select(p => p.Id!).ToList();
    }

    private static string FormatMismatch(
        int index, FuzzedSpec fuzzed, List<int> efIds, List<int> oracleIds, bool ordered)
    {
        var ef = efIds.Count > 20
            ? $"[{string.Join(",", efIds.Take(20))}... ({efIds.Count} total)]"
            : $"[{string.Join(",", efIds)}]";
        var oracle = oracleIds.Count > 20
            ? $"[{string.Join(",", oracleIds.Take(20))}... ({oracleIds.Count} total)]"
            : $"[{string.Join(",", oracleIds)}]";

        return $"""
            MISMATCH Spec #{index}: {fuzzed.Description}
              EF (SQL Server): {ef}
              In-Memory Oracle: {oracle}
              Ordered comparison: {ordered}
              EF count: {efIds.Count}, Oracle count: {oracleIds.Count}
            """;
    }
}

/// <summary>
/// Unit tests for the specification fuzzer generator (no Docker/database required).
/// Validates determinism, composition coverage, and ordering/pagination coverage.
/// </summary>
public sealed class SpecFuzzerGeneratorTests
{
    private const int DefaultSeed = 42;

    // ── Determinism verification ─────────────────────────────────────────

    /// <summary>
    /// Verifies that the same seed produces identical specification sequences.
    /// Two independent runs with the same seed must generate specs with identical
    /// descriptions and identical in-memory evaluation results.
    /// </summary>
    [Theory]
    [InlineData(42)]
    [InlineData(12345)]
    [InlineData(99999)]
    [Trait("Category", "Unit")]
    [Trait("Category", "Fuzz")]
    public void Fuzz_WithFixedSeed_ProducesDeterministicResults(int seed)
    {
        const int iterations = 20;
        const int dataCount = 10;

        // Run 1
        var rng1 = new DeterministicRandom(seed);
        var data1 = SpecificationGenerator.GenerateSeedData(rng1, dataCount);
        var gen1 = new SpecificationGenerator(rng1, data1);
        var specs1 = Enumerable.Range(0, iterations).Select(_ => gen1.Generate()).ToList();

        // Run 2
        var rng2 = new DeterministicRandom(seed);
        var data2 = SpecificationGenerator.GenerateSeedData(rng2, dataCount);
        var gen2 = new SpecificationGenerator(rng2, data2);
        var specs2 = Enumerable.Range(0, iterations).Select(_ => gen2.Generate()).ToList();

        for (var i = 0; i < iterations; i++)
        {
            // Descriptions must match (encodes all generation decisions)
            specs1[i].Description.Should().Be(specs2[i].Description,
                $"Spec #{i} description differs for seed {seed}");

            // In-memory results must match (validates expression tree equivalence)
            var ids1 = SpecFuzzerTests.EvaluateInMemory(specs1[i].Spec, data1);
            var ids2 = SpecFuzzerTests.EvaluateInMemory(specs2[i].Spec, data2);
            ids1.Should().Equal(ids2,
                $"Spec #{i} produced different results for seed {seed}: {specs1[i].Description}");
        }
    }

    // ── Composition coverage ─────────────────────────────────────────────

    /// <summary>
    /// Verifies that the generator exercises all composition modes (single, And, Or, nested)
    /// over a statistically sufficient number of iterations with a known seed.
    /// </summary>
    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Category", "Fuzz")]
    public void Fuzz_Generator_ExercisesAllCompositionModes()
    {
        var rng = new DeterministicRandom(DefaultSeed);
        var data = SpecificationGenerator.GenerateSeedData(rng, 20);
        var gen = new SpecificationGenerator(rng, data);

        var hasSingle = false;
        var hasAnd = false;
        var hasOr = false;
        var hasNested = false;

        for (var i = 0; i < 200; i++)
        {
            var desc = gen.Generate().Description;
            if (desc.Contains(") AND (") && desc.Contains(") OR ("))
                hasNested = true;
            else if (desc.Contains(") AND ("))
                hasAnd = true;
            else if (desc.Contains(") OR ("))
                hasOr = true;
            else
                hasSingle = true;
        }

        hasSingle.Should().BeTrue("single-predicate specs should be generated");
        hasAnd.Should().BeTrue("And-composed specs should be generated");
        hasOr.Should().BeTrue("Or-composed specs should be generated");
        hasNested.Should().BeTrue("nested-composed specs should be generated");
    }

    // ── Ordering and pagination coverage ─────────────────────────────────

    /// <summary>
    /// Verifies that the generator exercises all ordering directions and pagination
    /// modes over a sufficient number of iterations.
    /// </summary>
    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Category", "Fuzz")]
    public void Fuzz_Generator_ExercisesAllOrderingAndPaginationModes()
    {
        var rng = new DeterministicRandom(DefaultSeed);
        var data = SpecificationGenerator.GenerateSeedData(rng, 20);
        var gen = new SpecificationGenerator(rng, data);

        var hasNoOrder = false;
        var hasAsc = false;
        var hasDesc = false;
        var hasNoPaging = false;
        var hasSkip = false;
        var hasTake = false;
        var hasSkipTake = false;

        for (var i = 0; i < 300; i++)
        {
            var desc = gen.Generate().Description;
            if (!desc.Contains("ORDER BY"))
                hasNoOrder = true;
            else if (desc.Contains("DESC"))
                hasDesc = true;
            else
                hasAsc = true;

            if (desc.Contains("SKIP") && desc.Contains("TAKE"))
                hasSkipTake = true;
            else if (desc.Contains("SKIP"))
                hasSkip = true;
            else if (desc.Contains("TAKE"))
                hasTake = true;
            else if (!desc.Contains("SKIP") && !desc.Contains("TAKE"))
                hasNoPaging = true;
        }

        hasNoOrder.Should().BeTrue("unordered specs should be generated");
        hasAsc.Should().BeTrue("ascending-ordered specs should be generated");
        hasDesc.Should().BeTrue("descending-ordered specs should be generated");
        hasNoPaging.Should().BeTrue("unpaginated specs should be generated");
        hasSkip.Should().BeTrue("skip-only specs should be generated");
        hasTake.Should().BeTrue("take-only specs should be generated");
        hasSkipTake.Should().BeTrue("skip+take specs should be generated");
    }
}
