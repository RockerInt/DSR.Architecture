// ResilienceTests.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using Dsr.Architecture.Infrastructure.Caching.Resilience;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;
using Options = Microsoft.Extensions.Options.Options;

namespace Dsr.Architecture.Infrastructure.Caching.Tests.Resilience;

[Trait("Category", "Unit")]
public class CircuitBreakerTests
{
    [Fact]
    public void StartsClosed()
    {
        var cb = new CircuitBreakerPolicy(3, TimeSpan.FromMinutes(1));
        cb.State.Should().Be(CircuitState.Closed);
        cb.IsOpen.Should().BeFalse();
    }

    [Fact]
    public void ShouldOpenAfterThresholdFailures()
    {
        var cb = new CircuitBreakerPolicy(3, TimeSpan.FromMinutes(1));
        cb.RecordFailure();
        cb.RecordFailure();
        cb.RecordFailure();
        cb.State.Should().Be(CircuitState.Open);
        cb.IsOpen.Should().BeTrue();
    }

    [Fact]
    public void ShouldNotOpenBelowThreshold()
    {
        var cb = new CircuitBreakerPolicy(3, TimeSpan.FromMinutes(1));
        cb.RecordFailure();
        cb.RecordFailure();
        cb.IsOpen.Should().BeFalse();
    }

    [Fact]
    public void SuccessResetsFailureCountInClosedState()
    {
        var cb = new CircuitBreakerPolicy(3, TimeSpan.FromMinutes(1));
        cb.RecordFailure();
        cb.RecordFailure();
        cb.RecordSuccess(); // resets
        cb.RecordFailure();
        cb.RecordFailure();
        cb.IsOpen.Should().BeFalse();
    }

    [Fact]
    public void ShouldTransitionToHalfOpenAfterDuration()
    {
        var duration = TimeSpan.FromMinutes(1);
        var fakeTime = new FakeTimeProvider();
        var cb = new CircuitBreakerPolicy(2, duration, timeProvider: fakeTime);
        cb.RecordFailure();
        cb.RecordFailure();
        cb.State.Should().Be(CircuitState.Open);

        fakeTime.Advance(duration);
        cb.State.Should().Be(CircuitState.HalfOpen);
    }

    [Fact]
    public void HalfOpenSuccess_RecoveryThreshold_ResetsToClosed()
    {
        var duration = TimeSpan.FromMinutes(1);
        var fakeTime = new FakeTimeProvider();
        var cb = new CircuitBreakerPolicy(2, duration, recoveryThreshold: 2, timeProvider: fakeTime);
        cb.RecordFailure();
        cb.RecordFailure();
        fakeTime.Advance(duration);
        cb.State.Should().Be(CircuitState.HalfOpen);

        cb.RecordSuccess();
        cb.RecordSuccess();
        cb.State.Should().Be(CircuitState.Closed);
    }

    [Fact]
    public void HalfOpenFailure_ReopensCircuit()
    {
        var duration = TimeSpan.FromMinutes(1);
        var fakeTime = new FakeTimeProvider();
        var cb = new CircuitBreakerPolicy(2, duration, timeProvider: fakeTime);
        cb.RecordFailure();
        cb.RecordFailure();
        fakeTime.Advance(duration);
        cb.State.Should().Be(CircuitState.HalfOpen);
        cb.RecordFailure();
        cb.State.Should().Be(CircuitState.Open);
    }
}

[Trait("Category", "Unit")]
public class RetryPolicyTests
{
    [Fact]
    public async Task SucceedsOnFirstAttempt()
    {
        var policy = new RetryPolicy(3, TimeSpan.FromMilliseconds(1));
        var attempts = 0;
        var result = await policy.ExecuteAsync(() => { attempts++; return Task.FromResult("ok"); });
        result.Should().Be("ok");
        attempts.Should().Be(1);
    }

    [Fact]
    public async Task RetriesUntilSuccess()
    {
        var policy = new RetryPolicy(3, TimeSpan.FromMilliseconds(1));
        var attempts = 0;
        var result = await policy.ExecuteAsync<string>(() =>
        {
            attempts++;
            if (attempts < 3) throw new InvalidOperationException("fail");
            return Task.FromResult("recovered");
        });
        result.Should().Be("recovered");
        attempts.Should().Be(3);
    }

    [Fact]
    public async Task ThrowsAfterMaxAttempts()
    {
        var policy = new RetryPolicy(2, TimeSpan.FromMilliseconds(1));
        var attempts = 0;
        await Assert.ThrowsAnyAsync<InvalidOperationException>(async () =>
            await policy.ExecuteAsync<string>(() =>
            {
                attempts++;
                throw new InvalidOperationException("always fails");
            }));
        attempts.Should().Be(2);
    }
}

[Trait("Category", "Unit")]
public class FallbackPolicyTests
{
    private static IMemoryCache CreateCache() => new MemoryCache(Options.Create(new MemoryCacheOptions()));

    [Fact]
    public void TryFallback_ReturnsCachedValue()
    {
        var cache = CreateCache();
        cache.Set("key1", "cached-value");
        var policy = new FallbackPolicy(cache);
        policy.TryFallback<string>("key1").Should().Be("cached-value");
    }

    [Fact]
    public void TryFallback_ReturnsDefaultWhenNotInCache()
    {
        var cache = CreateCache();
        var policy = new FallbackPolicy(cache);
        policy.TryFallback<string>("missing").Should().BeNull();
    }

    [Fact]
    public void TryFallback_ReturnsDefaultWhenNoCache()
    {
        var policy = new FallbackPolicy();
        policy.TryFallback<string>("any").Should().BeNull();
    }

    [Fact]
    public async Task TryFactoryFallback_ExecutesAndCaches()
    {
        var cache = CreateCache();
        var policy = new FallbackPolicy(cache);
        var result = await policy.TryFactoryFallbackAsync<string>("key1", () => Task.FromResult("factory-result"), TimeSpan.FromMinutes(5));
        result.Should().Be("factory-result");
        policy.TryFallback<string>("key1").Should().Be("factory-result");
    }

    [Fact]
    public async Task TryFactoryFallback_ReturnsDefaultOnError()
    {
        var cache = CreateCache();
        var policy = new FallbackPolicy(cache);
        var result = await policy.TryFactoryFallbackAsync<string>("key1", () => throw new Exception("factory error"), TimeSpan.FromMinutes(5));
        result.Should().BeNull();
    }
}

[Trait("Category", "Unit")]
public class CompositeResiliencePolicyTests
{
    private static Microsoft.Extensions.Options.IOptions<CacheResilienceOptions> CreateOptions(Action<CacheResilienceOptions>? configure = null)
    {
        var opts = Substitute.For<Microsoft.Extensions.Options.IOptions<CacheResilienceOptions>>();
        var v = new CacheResilienceOptions
        {
            EnableCircuitBreaker = true,
            EnableRetry = true,
            EnableMemoryFallback = true,
            FailureThreshold = 3
        };
        configure?.Invoke(v);
        opts.Value.Returns(v);
        return opts;
    }

    [Fact]
    public async Task ExecuteAsync_PassesThroughOnSuccess()
    {
        var policy = new CompositeResiliencePolicy(CreateOptions(), CreateCache());
        (await policy.ExecuteAsync(() => Task.FromResult(42), "key1")).Should().Be(42);
    }

    [Fact]
    public async Task ExecuteAsync_ReturnsFallbackWhenCircuitOpen()
    {
        var cache = CreateCache();
        cache.Set("mykey", "stale-data");
        var opts = CreateOptions(o => o.FailureThreshold = 2);
        var policy = new CompositeResiliencePolicy(opts, cache);
        policy.RecordFailure(new Exception());
        policy.RecordFailure(new Exception());
        var result = await policy.ExecuteAsync<string>(() => Task.FromResult("should-not-run"), "mykey");
        result.Should().Be("stale-data");
    }

    [Fact]
    public async Task ExecuteAsync_NonGeneric_CallsOperation()
    {
        var called = false;
        var policy = new CompositeResiliencePolicy(CreateOptions(), CreateCache());
        await policy.ExecuteAsync(() => { called = true; return Task.CompletedTask; });
        called.Should().BeTrue();
    }

    [Fact]
    public void GetCircuitState_ReturnsState()
    {
        var policy = new CompositeResiliencePolicy(CreateOptions(), CreateCache());
        policy.GetCircuitState().Should().Be(CircuitState.Closed);
    }

    private static IMemoryCache CreateCache() => new MemoryCache(Options.Create(new MemoryCacheOptions()));
}
