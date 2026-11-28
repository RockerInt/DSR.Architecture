// CachedReadRepositoryTests.cs
using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Result;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using Dsr.Architecture.Infrastructure.Caching.Core;
using Dsr.Architecture.Infrastructure.Caching.Integration;
using Dsr.Architecture.Persistence.Abstractions;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using Options = Microsoft.Extensions.Options.Options;

namespace Dsr.Architecture.Infrastructure.Caching.Tests.Integration;

#region Cacheable specification tests

[Trait("Category", "Unit")]
public class CacheableSpecTests
{
    [Fact]
    public void ICacheableSpec_EnableCacheTrueByDefault()
    {
        var spec = new BasicCachableSpec();
        spec.EnableCache.Should().BeTrue();
        spec.ProfileName.Should().BeNull();
        spec.CacheKeyPrefix.Should().BeNull();
        spec.CachePolicy.Should().NotBeNull();
    }

    [Fact]
    public void CanCustomizeCacheSettings()
    {
        var spec = new DisabledCachableSpec();
        spec.EnableCache.Should().BeFalse(); // overridden property
        spec.ProfileName.Should().Be("Analytics");
        spec.CacheKeyPrefix.Should().Be("custom:prefix");
        spec.CachePolicy.L1Expiration.Should().Be(TimeSpan.FromMinutes(1));
    }
}

public class BasicCachableSpec : CacheableSpecification<Guid, TestAggregate>
{
    public BasicCachableSpec() { }
}

public class DisabledCachableSpec : CacheableSpecification<Guid, TestAggregate>
{
    public override bool EnableCache => false;
    public override string? ProfileName => "Analytics";
    public override string? CacheKeyPrefix => "custom:prefix";
    public override CachePolicy CachePolicy => new CachePolicy { L1Expiration = TimeSpan.FromMinutes(1) };
}

public class PrefixCachableSpec : CacheableSpecification<Guid, TestAggregate>
{
    public PrefixCachableSpec()
    {
        CacheKeyPrefix = "my-prefix";
    }
}

#endregion

#region Test aggregate using domain base class

public class TestAggregate : AggregateRoot<Guid>
{
    public TestAggregate() : base(Guid.NewGuid()) { }
}

#endregion

#region Fake read repository for testing

public class TestFakeReadRepository : IReadRepository<Guid, TestAggregate>
{
    private readonly List<TestAggregate> _data = new();
    public int ListAsyncCalls { get; private set; }
    public int GetAsyncCalls { get; private set; }
    public int CountAsyncCalls { get; private set; }
    public int AnyAsyncCalls { get; private set; }
    public int ListDynamicAsyncCalls { get; private set; }
    public int GetByIdCalls { get; private set; }
    public void Add(TestAggregate a) => _data.Add(a);

    public Task<Outcome<IEnumerable<TestAggregate>>> ListAsync(
        ISpecification<Guid, TestAggregate> spec, CancellationToken ct = default)
    {
        ListAsyncCalls++;
        return Task.FromResult(Outcome<IEnumerable<TestAggregate>>.Success(_data.AsEnumerable()));
    }

    public Task<Outcome<IEnumerable<T>>> ListAsync<T>(ISpecification<Guid, TestAggregate> spec,
        Expression<Func<TestAggregate, T>> projection, CancellationToken ct = default)
    {
        ListAsyncCalls++;
        return Task.FromResult(Outcome<IEnumerable<T>>.Success(Enumerable.Empty<T>()));
    }

    public Task<Outcome<TestAggregate>> GetAsync(ISpecification<Guid, TestAggregate> spec, CancellationToken ct = default)
    {
        GetAsyncCalls++;
        var first = _data.FirstOrDefault();
        return first != null
            ? Task.FromResult(Outcome<TestAggregate>.Success(first))
            : Task.FromResult(Outcome<TestAggregate>.Failure(new Error(ErrorCatalog.ResourceNotFound, ErrorCategory.NotFound, "not found")));
    }

    public Task<Outcome<IEnumerable<dynamic>>> ListDynamicAsync(ISpecification<Guid, TestAggregate> spec,
        CancellationToken ct = default)
    {
        ListDynamicAsyncCalls++;
        return Task.FromResult(Outcome<IEnumerable<dynamic>>.Success(Enumerable.Empty<dynamic>()));
    }

    public Task<Outcome<int>> CountAsync(ISpecification<Guid, TestAggregate> spec, CancellationToken ct = default)
    {
        CountAsyncCalls++;
        return Task.FromResult(Outcome<int>.Success(_data.Count));
    }

    public Task<Outcome<bool>> AnyAsync(ISpecification<Guid, TestAggregate> spec, CancellationToken ct = default)
    {
        AnyAsyncCalls++;
        return Task.FromResult(Outcome<bool>.Success(_data.Any()));
    }

    public Task<Outcome<T>> GetScalarAsync<T>(ISpecification<Guid, TestAggregate> spec,
        CancellationToken ct = default) where T : struct
    {
        return Task.FromResult(Outcome<T>.Success((T)(object)_data.Count));
    }

    public Task<Outcome<TestAggregate>> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        GetByIdCalls++;
        var found = _data.FirstOrDefault(x => x.Id.Equals(id));
        return found != null
            ? Task.FromResult(Outcome<TestAggregate>.Success(found))
            : Task.FromResult(Outcome<TestAggregate>.Failure(new Error(ErrorCatalog.ResourceNotFound, ErrorCategory.NotFound, "not found")));
    }

}

#endregion

#region Cached decorator tests

[Trait("Category", "Unit")]
public class CachedReadRepositoryDecoratorTests
{
    private readonly TestFakeReadRepository _inner;
    private readonly ICacheKeyStrategy _keyStrategy;
    private readonly ICacheProfileManager _profileManager;
    private readonly CachedReadRepositoryDecorator<Guid, TestAggregate> _decorator;

    public CachedReadRepositoryDecoratorTests()
    {
        _inner = new TestFakeReadRepository();
        var cache = CreateMockCache();
        _keyStrategy = Substitute.For<ICacheKeyStrategy>();
        _keyStrategy.GenerateKey(Arg.Any<ISpecification<Guid, TestAggregate>>(), Arg.Any<string>()).Returns("test-key");
        _keyStrategy.GenerateKey<Guid, TestAggregate>(Arg.Any<Guid>(), Arg.Any<string>()).Returns("test-key-by-id");
        _profileManager = new CacheProfileManager();
        _decorator = new CachedReadRepositoryDecorator<Guid, TestAggregate>(
            _inner, cache, _keyStrategy, _profileManager);
    }

    private static ICacheService CreateMockCache()
    {
        var cache = Substitute.For<ICacheService>();

        cache.GetOrSetAsync<IEnumerable<TestAggregate>>(
                Arg.Any<string>(), Arg.Any<Func<Task<IEnumerable<TestAggregate>>>>(),
                Arg.Any<CachePolicy?>(), Arg.Any<CancellationToken>())
            .Returns(async ci => (IEnumerable<TestAggregate>?)await ci.ArgAt<Func<Task<IEnumerable<TestAggregate>>>>(1)());
        cache.GetOrSetAsync<int>(
                Arg.Any<string>(), Arg.Any<Func<Task<int>>>(),
                Arg.Any<CachePolicy?>(), Arg.Any<CancellationToken>())
            .Returns(async ci => await ci.ArgAt<Func<Task<int>>>(1)());
        cache.GetOrSetAsync<bool>(
                Arg.Any<string>(), Arg.Any<Func<Task<bool>>>(),
                Arg.Any<CachePolicy?>(), Arg.Any<CancellationToken>())
            .Returns(async ci => await ci.ArgAt<Func<Task<bool>>>(1)());
        cache.GetOrSetAsync<TestAggregate>(
                Arg.Any<string>(), Arg.Any<Func<Task<TestAggregate>>>(),
                Arg.Any<CachePolicy?>(), Arg.Any<CancellationToken>())
            .Returns(async ci => (TestAggregate?)await ci.ArgAt<Func<Task<TestAggregate>>>(1)());
        cache.GetOrSetAsync<IEnumerable<dynamic>>(
                Arg.Any<string>(), Arg.Any<Func<Task<IEnumerable<dynamic>>>>(),
                Arg.Any<CachePolicy?>(), Arg.Any<CancellationToken>())
            .Returns(async ci => (IEnumerable<dynamic>?)await ci.ArgAt<Func<Task<IEnumerable<dynamic>>>>(1)());

        cache.GetAsync<IEnumerable<TestAggregate>>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<TestAggregate>?>(null));
        cache.GetAsync<TestAggregate>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<TestAggregate?>(null));
        cache.GetAsync<int>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(default(int)));
        cache.GetAsync<bool>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(default(bool)));

        cache.SetAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<CachePolicy?>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        return cache;
    }

    [Fact]
    public async Task ListAsync_ShouldCallInner_WhenSpecIsNotCacheable()
    {
        var spec = new NonCacheableSpec();
        var result = await _decorator.ListAsync(spec);
        result.IsSuccess.Should().BeTrue();
        _inner.ListAsyncCalls.Should().Be(1);
    }

    [Fact]
    public async Task ListAsync_ShouldUseCache_WhenSpecIsCacheable()
    {
        var spec = new BasicCachableSpec();
        var result = await _decorator.ListAsync(spec);
        result.IsSuccess.Should().BeTrue();
        _inner.ListAsyncCalls.Should().Be(1);
    }

    [Fact]
    public async Task CountAsync_ShouldUseCache_WhenSpecIsCacheable()
    {
        var spec = new BasicCachableSpec();
        var result = await _decorator.CountAsync(spec);
        result.IsSuccess.Should().BeTrue();
        _inner.CountAsyncCalls.Should().Be(1);
    }

    [Fact]
    public async Task AnyAsync_ShouldUseCache_WhenSpecIsCacheable()
    {
        var spec = new BasicCachableSpec();
        var result = await _decorator.AnyAsync(spec);
        result.IsSuccess.Should().BeTrue();
        _inner.AnyAsyncCalls.Should().Be(1);
    }

    [Fact]
    public async Task ListDynamicAsync_ShouldUseCache_WhenSpecIsCacheable()
    {
        var spec = new BasicCachableSpec();
        var result = await _decorator.ListDynamicAsync(spec);
        result.IsSuccess.Should().BeTrue();
        _inner.ListDynamicAsyncCalls.Should().Be(1);
    }

    [Fact]
    public async Task GetAsync_ShouldUseCache_WhenSpecIsCacheable()
    {
        _inner.Add(new TestAggregate());
        var spec = new BasicCachableSpec();
        var result = await _decorator.GetAsync(spec);
        result.IsSuccess.Should().BeTrue();
        _inner.GetAsyncCalls.Should().Be(1);
    }

    [Fact]
    public async Task ListAsync_DisabledSpec_PassesThrough()
    {
        var spec = new DisabledCachableSpec();
        var result = await _decorator.ListAsync(spec);
        result.IsSuccess.Should().BeTrue();
        _inner.ListAsyncCalls.Should().Be(1);
    }

    [Fact]
    public async Task GetByIdAsync_ShouldQueryInner_WhenNotCached()
    {
        var result = await _decorator.GetByIdAsync(Guid.NewGuid());
        // For uncached items, should query inner and return NotFound
        result.Value.Should().BeNull();
        _inner.GetByIdCalls.Should().Be(1);
    }
}

// Non-cacheable specification (does not implement ICacheableSpecification)
public class NonCacheableSpec : Specification<Guid, TestAggregate>
{
}

#endregion

#region Dependency Injection tests

[Trait("Category", "Unit")]
public class DependencyInjectionTests
{
    [Fact]
    public void AddCachedReadRepository_ThrowsWhenNoInnerRegistered()
    {
        var services = new ServiceCollection();
        services.AddCachingInfrastructure(o =>
        {
            o.VersionOptions.Source = VersionSource.Manual;
            o.VersionOptions.ManualVersion = "1.0";
        });

        services.Invoking(s => s.AddCachedReadRepository<Guid, TestAggregate>())
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*IReadRepository*registered*");
    }

    [Fact]
    public void AddCachedReadRepository_SucceedsWithInner()
    {
        var services = new ServiceCollection();
        services.AddCachingInfrastructure(o =>
        {
            o.VersionOptions.Source = VersionSource.Manual;
            o.VersionOptions.ManualVersion = "1.0";
        });

        services.AddScoped<IReadRepository<Guid, TestAggregate>, TestFakeReadRepository>();
        services.AddCachedReadRepository<Guid, TestAggregate>();

        var sp = services.BuildServiceProvider();
        var repo = sp.GetService<IReadRepository<Guid, TestAggregate>>();
        repo.Should().BeOfType<CachedReadRepositoryDecorator<Guid, TestAggregate>>();
    }
}

#endregion
