using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;
using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Unit;

/// <summary>
/// Validates <see cref="DeterministicRandom"/> invariants and serves as
/// usage documentation for the deterministic seed pattern (K.2.1).
///
/// Pattern summary:
/// <code>
/// var rng = new DeterministicRandom();       // auto seed
/// rng.LogSeed(_output);                      // always log first
/// var value = rng.Next(1, 100);              // generate data
///
/// // On failure, reproduce with the logged seed:
/// var rng2 = new DeterministicRandom(seed: 42);
/// </code>
/// </summary>
[Trait("Category", "Unit")]
public sealed class DeterministicRandomTests
{
    private readonly ITestOutputHelper _output;

    public DeterministicRandomTests(ITestOutputHelper output)
    {
        _output = output;
    }

    // ── Reproducibility ────────────────────────────────────────────────

    [Fact]
    public void SameSeed_ShouldProduceIdenticalSequence()
    {
        // Arrange — two instances with the same explicit seed
        const int seed = 12345;
        var rng1 = new DeterministicRandom(seed: seed);
        var rng2 = new DeterministicRandom(seed: seed);
        rng1.LogSeed(_output);

        // Act — draw the same number of values from each
        var sequence1 = Enumerable.Range(0, 50).Select(_ => rng1.Next(0, 1000)).ToList();
        var sequence2 = Enumerable.Range(0, 50).Select(_ => rng2.Next(0, 1000)).ToList();

        // Assert — sequences must be identical
        sequence1.Should().Equal(sequence2,
            "identical seeds must produce identical sequences for reproducible failures");
    }

    [Fact]
    public void DifferentSeeds_ShouldProduceDifferentSequences()
    {
        var rng1 = new DeterministicRandom(seed: 111);
        var rng2 = new DeterministicRandom(seed: 222);
        rng1.LogSeed(_output);
        rng2.LogSeed(_output);

        var seq1 = Enumerable.Range(0, 20).Select(_ => rng1.Next(0, 10000)).ToList();
        var seq2 = Enumerable.Range(0, 20).Select(_ => rng2.Next(0, 10000)).ToList();

        seq1.Should().NotEqual(seq2);
    }

    // ── Seed capture ───────────────────────────────────────────────────

    [Fact]
    public void AutoSeed_ShouldCaptureNonZeroSeed()
    {
        var rng = new DeterministicRandom();
        rng.LogSeed(_output);

        rng.Seed.Should().NotBe(0, "Environment.TickCount should produce a non-zero seed");
    }

    [Fact]
    public void ExplicitSeed_ShouldBePreserved()
    {
        const int seed = 42;
        var rng = new DeterministicRandom(seed: seed);
        rng.LogSeed(_output);

        rng.Seed.Should().Be(seed);
    }

    // ── Value generation methods ───────────────────────────────────────

    [Fact]
    public void NextString_ShouldReturnRequestedLength()
    {
        var rng = new DeterministicRandom(seed: 99);
        rng.LogSeed(_output);

        var s = rng.NextString(16);

        s.Should().HaveLength(16);
        s.Should().MatchRegex("^[a-z0-9]+$",
            "NextString produces lowercase alphanumeric characters only");
    }

    [Fact]
    public void NextDecimal_ShouldStayWithinRange()
    {
        var rng = new DeterministicRandom(seed: 77);
        rng.LogSeed(_output);

        var values = Enumerable.Range(0, 100)
            .Select(_ => rng.NextDecimal(5.00m, 50.00m))
            .ToList();

        values.Should().AllSatisfy(v =>
        {
            v.Should().BeGreaterThanOrEqualTo(5.00m);
            v.Should().BeLessThan(50.00m);
        });
    }

    [Fact]
    public void Pick_ShouldReturnElementFromList()
    {
        var rng = new DeterministicRandom(seed: 55);
        rng.LogSeed(_output);
        var categories = new[] { "Electronics", "Clothing", "Food", "Books" };

        var picked = Enumerable.Range(0, 20)
            .Select(_ => rng.Pick(categories))
            .ToList();

        picked.Should().AllSatisfy(p => categories.Should().Contain(p));
        picked.Distinct().Should().HaveCountGreaterThan(1,
            "over 20 picks from 4 items, we expect variety");
    }

    [Fact]
    public void NextBool_ShouldProduceBothValues()
    {
        var rng = new DeterministicRandom(seed: 33);
        rng.LogSeed(_output);

        var bools = Enumerable.Range(0, 50).Select(_ => rng.NextBool()).ToList();

        bools.Should().Contain(true).And.Contain(false,
            "over 50 draws, both true and false should appear");
    }

    // ── Thread safety ──────────────────────────────────────────────────

    [Fact]
    public async Task ConcurrentAccess_ShouldNotCorruptState()
    {
        var rng = new DeterministicRandom(seed: 7777);
        rng.LogSeed(_output);

        // Hammer the instance from multiple threads
        var tasks = Enumerable.Range(0, 10)
            .Select(_ => Task.Run(() =>
            {
                for (var i = 0; i < 1000; i++)
                {
                    rng.Next(0, int.MaxValue);
                    rng.NextString(8);
                    rng.NextDecimal(0m, 100m);
                    rng.NextBool();
                }
            }))
            .ToArray();

        // Should complete without exceptions (no corrupted Random state)
        await Task.WhenAll(tasks);
    }

    // ── Usage pattern: data generation for integration tests ───────────

    [Fact]
    public void UsagePattern_GenerateTestProducts()
    {
        // This demonstrates the recommended pattern for generating
        // test data with DeterministicRandom + TestProductBuilder.
        var rng = new DeterministicRandom(seed: 2024);
        rng.LogSeed(_output);

        var categories = new[] { "Electronics", "Clothing", "Food" };

        var products = Enumerable.Range(1, 10)
            .Select(id => new TestProductBuilder()
                .WithId(id)
                .WithName($"Product-{rng.NextString(6)}")
                .WithPrice(rng.NextDecimal(1.00m, 500.00m))
                .WithCategory(rng.Pick(categories))
                .WithStock(rng.Next(0, 200))
                .WithDiscount(rng.NextBool() ? rng.NextDecimal(1.00m, 50.00m) : null)
                .Build())
            .ToList();

        products.Should().HaveCount(10);
        products.Select(p => p.Name).Distinct().Should().HaveCount(10,
            "deterministic names should be unique with seeded random strings");

        _output.WriteLine("Generated products:");
        foreach (var p in products)
            _output.WriteLine($"  [{p.Id}] {p.Name} | {p.Category} | ${p.Price:F2} | stock={p.StockQuantity}");
    }
}
