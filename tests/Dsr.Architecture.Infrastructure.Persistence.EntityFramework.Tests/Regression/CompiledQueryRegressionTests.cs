using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Regression;

/// <summary>
/// V14 Regression tests for the compiled query cache and warmup infrastructure.
/// </summary>
[Trait("Category", "Regression")]
public class CompiledQueryRegressionTests
{
    [Fact]
    public void CompiledQueryCache_ReportsCorrectHitRate()
    {
        var cache = new CompiledQueryCache();
        var key = "test-key";

        // First call = miss
        cache.GetOrAdd(key, () => (Delegate)(Func<DbContext, int>)(ctx => 42));
        // Second call = hit
        cache.GetOrAdd(key, () => throw new Exception("Should not be called"));

        var stats = cache.GetStats();
        stats.TotalHits.Should().Be(1);
        stats.TotalMisses.Should().Be(1);
    }

    [Fact]
    public async Task CompiledQueryCache_ThreadSafe_Under1000ConcurrentCalls()
    {
        var cache = new CompiledQueryCache();
        var compilations = 0;

        var tasks = Enumerable.Range(0, 1000).Select(_ => Task.Run(() =>
        {
            cache.GetOrAdd("shared-key", () =>
            {
                Interlocked.Increment(ref compilations);
                return (Delegate)(Func<DbContext, int>)(ctx => 42);
            });
        }));

        await Task.WhenAll(tasks);

        var stats = cache.GetStats();
        // ConcurrentDictionary.GetOrAdd may invoke factory more than once in a race,
        // but only one value is stored. Allow small race window.
        compilations.Should().BeLessThanOrEqualTo(5, $"Expected at most ~5 compilations (race window) but got {compilations}");
        (stats.TotalHits + stats.TotalMisses).Should().Be(1000);
    }

    [Fact]
    public void CompiledQueryCache_TypedOverload_ReturnCorrectType()
    {
        var cache = new CompiledQueryCache();
        var key = "typed-test";

        var result = cache.GetOrAdd<int>(key, () => ctx => 42);

        result.Should().NotBeNull();
        result.Should().BeOfType<Func<DbContext, int>>();
    }

    [Fact]
    public void CompiledQueryCache_TryGet_TracksHitsAndMisses()
    {
        var cache = new CompiledQueryCache();

        // Miss
        var found = cache.TryGet("nonexistent", out _);
        found.Should().BeFalse();

        // Add entry
        cache.GetOrAdd("exists", () => (Delegate)(Func<DbContext, int>)(ctx => 1));

        // Hit
        found = cache.TryGet("exists", out var compiled);
        found.Should().BeTrue();
        compiled.Should().NotBeNull();

        var stats = cache.GetStats();
        stats.TotalHits.Should().BeGreaterThanOrEqualTo(1);
        stats.TotalMisses.Should().BeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public void WarmupOptions_DefaultsEnabled()
    {
        var options = new CompiledQueryWarmupOptions();
        options.Enabled.Should().BeTrue();
        options.SpecificationFactories.Should().BeEmpty();
    }

    [Fact]
    public void WarmupOptions_AcceptsFactories()
    {
        var options = new CompiledQueryWarmupOptions();
        var invoked = false;

        options.SpecificationFactories.Add(cache =>
        {
            invoked = true;
            cache.GetOrAdd("warmup-test", () => (Delegate)(Func<DbContext, int>)(ctx => 99));
        });

        options.SpecificationFactories.Should().ContainSingle();

        // Simulate warmup
        var testCache = new CompiledQueryCache();
        options.SpecificationFactories[0].Invoke(testCache);

        invoked.Should().BeTrue();
        var stats = testCache.GetStats();
        stats.TotalMisses.Should().Be(1); // First call is a miss (factory invoked)
    }
}
