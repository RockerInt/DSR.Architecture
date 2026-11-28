using System.Diagnostics;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using Dsr.Architecture.Infrastructure.Caching.Core;
using Dsr.Architecture.Infrastructure.Caching.Integration;
using Dsr.Architecture.Infrastructure.Caching.Tests.Infrastructure;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Dsr.Architecture.Infrastructure.Caching.Tests.Observability;

/// <summary>
/// Validates that <see cref="CachedReadRepositoryDecorator{TId,TAggregate}"/> emits
/// correct OpenTelemetry spans for cacheable operations (K.3.4 compliance).
///
/// Uses <see cref="TestTelemetryCollector"/> (Testing-Governance-Plan §5.5) to capture
/// spans from the <c>Dsr.Architecture.Caching.Repository</c> ActivitySource.
///
/// Assertions verify:
///   - Span name follows <c>cache.repository.{operation}</c> convention
///   - Tags include <c>cache.operation</c>, <c>cache.entity_type</c>, <c>cache.duration_ms</c>
///   - Status is <see cref="ActivityStatusCode.Ok"/> on success
///   - No span emitted for non-cacheable specifications
/// </summary>
[Trait("Category", "Unit")]
public class CachedRepositoryTelemetryTests
{
    private const string ActivitySourceName = "Dsr.Architecture.Caching.Repository";

    private readonly CachedReadRepositoryDecorator<Guid, TelemetryTestAggregate> _decorator;
    private readonly TelemetryFakeReadRepository _inner;

    public CachedRepositoryTelemetryTests()
    {
        _inner = new TelemetryFakeReadRepository();
        var cache = CreatePassthroughCache();
        var keyStrategy = Substitute.For<ICacheKeyStrategy>();
        keyStrategy.GenerateKey(Arg.Any<ISpecification<Guid, TelemetryTestAggregate>>(), Arg.Any<string>())
            .Returns("telemetry-test-key");
        keyStrategy.GenerateKey<Guid, TelemetryTestAggregate>(Arg.Any<Guid>(), Arg.Any<string>())
            .Returns("telemetry-test-key-by-id");
        var profileManager = new CacheProfileManager();

        _decorator = new CachedReadRepositoryDecorator<Guid, TelemetryTestAggregate>(
            _inner, cache, keyStrategy, profileManager);
    }

    // ── Span emission per operation ───────────────────────────────────────────

    [Fact]
    public async Task ListAsync_Cacheable_ShouldEmitSpan_WithCorrectNameAndTags()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName);

        await _decorator.ListAsync(new CacheableTelemetrySpec());

        var span = collector.FindByName("cache.repository.List");
        span.Should().NotBeNull("ListAsync on cacheable spec must emit a span");
        span!.GetTagItem("cache.operation").Should().Be("List");
        span.GetTagItem("cache.entity_type").Should().Be(nameof(TelemetryTestAggregate));
        span.GetTagItem("cache.duration_ms").Should().NotBeNull();
        span.Status.Should().Be(ActivityStatusCode.Ok);
    }

    [Fact]
    public async Task GetAsync_Cacheable_ShouldEmitSpan()
    {
        _inner.SeedOne();
        using var collector = new TestTelemetryCollector(ActivitySourceName);

        await _decorator.GetAsync(new CacheableTelemetrySpec());

        var span = collector.FindByName("cache.repository.Get");
        span.Should().NotBeNull("GetAsync on cacheable spec must emit a span");
        span!.GetTagItem("cache.operation").Should().Be("Get");
        span.Status.Should().Be(ActivityStatusCode.Ok);
    }

    [Fact]
    public async Task CountAsync_Cacheable_ShouldEmitSpan()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName);

        await _decorator.CountAsync(new CacheableTelemetrySpec());

        var span = collector.FindByName("cache.repository.Count");
        span.Should().NotBeNull("CountAsync on cacheable spec must emit a span");
        span!.GetTagItem("cache.operation").Should().Be("Count");
        span.Status.Should().Be(ActivityStatusCode.Ok);
    }

    [Fact]
    public async Task AnyAsync_Cacheable_ShouldEmitSpan()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName);

        await _decorator.AnyAsync(new CacheableTelemetrySpec());

        var span = collector.FindByName("cache.repository.Any");
        span.Should().NotBeNull("AnyAsync on cacheable spec must emit a span");
        span!.GetTagItem("cache.operation").Should().Be("Any");
        span.Status.Should().Be(ActivityStatusCode.Ok);
    }

    [Fact]
    public async Task GetByIdAsync_ShouldEmitSpan()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName);

        await _decorator.GetByIdAsync(Guid.NewGuid());

        var span = collector.FindByName("cache.repository.GetById");
        span.Should().NotBeNull("GetByIdAsync must always emit a span (no cacheable check — always cached)");
        span!.GetTagItem("cache.entity_type").Should().Be(nameof(TelemetryTestAggregate));
        span.Status.Should().Be(ActivityStatusCode.Ok);
    }

    [Fact]
    public async Task ListDynamicAsync_Cacheable_ShouldEmitSpan()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName);

        await _decorator.ListDynamicAsync(new CacheableTelemetrySpec());

        var span = collector.FindByName("cache.repository.DynamicList");
        span.Should().NotBeNull("ListDynamicAsync on cacheable spec must emit a span");
        span!.GetTagItem("cache.operation").Should().Be("DynamicList");
        span.Status.Should().Be(ActivityStatusCode.Ok);
    }

    // ── Non-cacheable spec: no span expected ─────────────────────────────────

    [Fact]
    public async Task ListAsync_NonCacheable_ShouldNotEmitSpan()
    {
        using var collector = new TestTelemetryCollector(ActivitySourceName);

        await _decorator.ListAsync(new NonCacheableTelemetrySpec());

        collector.Activities.Should().BeEmpty(
            "non-cacheable operations bypass the decorator's telemetry path");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Creates a cache mock that passes through to the factory function (no actual caching).
    /// This ensures the decorator's full telemetry path executes including the inner repository call.
    /// </summary>
    private static ICacheService CreatePassthroughCache()
    {
        var cache = Substitute.For<ICacheService>();

        cache.GetOrSetAsync<IEnumerable<TelemetryTestAggregate>>(
                Arg.Any<string>(), Arg.Any<Func<Task<IEnumerable<TelemetryTestAggregate>>>>(),
                Arg.Any<CachePolicy?>(), Arg.Any<CancellationToken>())
            .Returns(async ci => (IEnumerable<TelemetryTestAggregate>?)await ci.ArgAt<Func<Task<IEnumerable<TelemetryTestAggregate>>>>(1)());

        cache.GetOrSetAsync<int>(
                Arg.Any<string>(), Arg.Any<Func<Task<int>>>(),
                Arg.Any<CachePolicy?>(), Arg.Any<CancellationToken>())
            .Returns(async ci => await ci.ArgAt<Func<Task<int>>>(1)());

        cache.GetOrSetAsync<bool>(
                Arg.Any<string>(), Arg.Any<Func<Task<bool>>>(),
                Arg.Any<CachePolicy?>(), Arg.Any<CancellationToken>())
            .Returns(async ci => await ci.ArgAt<Func<Task<bool>>>(1)());

        cache.GetOrSetAsync<TelemetryTestAggregate>(
                Arg.Any<string>(), Arg.Any<Func<Task<TelemetryTestAggregate>>>(),
                Arg.Any<CachePolicy?>(), Arg.Any<CancellationToken>())
            .Returns(async ci => (TelemetryTestAggregate?)await ci.ArgAt<Func<Task<TelemetryTestAggregate>>>(1)());

        cache.GetOrSetAsync<IEnumerable<dynamic>>(
                Arg.Any<string>(), Arg.Any<Func<Task<IEnumerable<dynamic>>>>(),
                Arg.Any<CachePolicy?>(), Arg.Any<CancellationToken>())
            .Returns(async ci => (IEnumerable<dynamic>?)await ci.ArgAt<Func<Task<IEnumerable<dynamic>>>>(1)());

        cache.GetAsync<TelemetryTestAggregate>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<TelemetryTestAggregate?>(null));

        return cache;
    }
}

// ── Test-only types (isolated from other test classes per K.7) ────────────────

public class TelemetryTestAggregate : AggregateRoot<Guid>
{
    public string Name { get; set; } = "TelemetryTest";
    public TelemetryTestAggregate() : base(Guid.NewGuid()) { }
}

public class CacheableTelemetrySpec : CacheableSpecification<Guid, TelemetryTestAggregate>
{
    public CacheableTelemetrySpec() => CacheKeyPrefix = "telemetry-test";
}

public class NonCacheableTelemetrySpec : Specification<Guid, TelemetryTestAggregate> { }

/// <summary>
/// Minimal fake read repository for telemetry tests. Returns empty/default results.
/// </summary>
public class TelemetryFakeReadRepository : IReadRepository<Guid, TelemetryTestAggregate>
{
    private TelemetryTestAggregate? _seeded;

    public void SeedOne() => _seeded = new TelemetryTestAggregate();

    public Task<Outcome<IEnumerable<TelemetryTestAggregate>>> ListAsync(
        ISpecification<Guid, TelemetryTestAggregate> specification,
        CancellationToken cancellationToken = default)
        => Task.FromResult(Outcome<IEnumerable<TelemetryTestAggregate>>.Success(
            Array.Empty<TelemetryTestAggregate>()));

    public Task<Outcome<IEnumerable<TProjected>>> ListAsync<TProjected>(
        ISpecification<Guid, TelemetryTestAggregate> specification,
        System.Linq.Expressions.Expression<Func<TelemetryTestAggregate, TProjected>> projection,
        CancellationToken cancellationToken = default)
        => Task.FromResult(Outcome<IEnumerable<TProjected>>.Success(
            Array.Empty<TProjected>()));

    public Task<Outcome<TelemetryTestAggregate>> GetAsync(
        ISpecification<Guid, TelemetryTestAggregate> specification,
        CancellationToken cancellationToken = default)
        => Task.FromResult(_seeded != null
            ? Outcome<TelemetryTestAggregate>.Success(_seeded)
            : Outcome<TelemetryTestAggregate>.Success(default!));

    public Task<Outcome<int>> CountAsync(
        ISpecification<Guid, TelemetryTestAggregate> specification,
        CancellationToken cancellationToken = default)
        => Task.FromResult(Outcome<int>.Success(0));

    public Task<Outcome<T>> GetScalarAsync<T>(
        ISpecification<Guid, TelemetryTestAggregate> specification,
        CancellationToken cancellationToken = default) where T : struct
        => Task.FromResult(Outcome<T>.Success(default));

    public Task<Outcome<bool>> AnyAsync(
        ISpecification<Guid, TelemetryTestAggregate> specification,
        CancellationToken cancellationToken = default)
        => Task.FromResult(Outcome<bool>.Success(false));

    public Task<Outcome<TelemetryTestAggregate>> GetByIdAsync(
        Guid id, CancellationToken cancellationToken = default)
        => Task.FromResult(Outcome<TelemetryTestAggregate>.Success(default!));

    public Task<Outcome<IEnumerable<dynamic>>> ListDynamicAsync(
        ISpecification<Guid, TelemetryTestAggregate> specification,
        CancellationToken cancellationToken = default)
        => Task.FromResult(Outcome<IEnumerable<dynamic>>.Success(
            Array.Empty<dynamic>()));
}
