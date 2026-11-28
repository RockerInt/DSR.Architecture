// MemoryCacheTests.cs
using FluentAssertions;
using KeyTrackingMemoryCache = Dsr.Architecture.Infrastructure.Caching.Providers.Memory.KeyTrackingMemoryCache;
using MemoryCacheService = Dsr.Architecture.Infrastructure.Caching.Providers.Memory.MemoryCacheService;
using MemoryCacheOpts = Dsr.Architecture.Infrastructure.Caching.Providers.Memory.MemoryCacheOptions;
using Microsoft.Extensions.Caching.Memory;
using Options = Microsoft.Extensions.Options.Options;
using Xunit;

namespace Dsr.Architecture.Infrastructure.Caching.Tests.Providers;

[Trait("Category", "Unit")]
public class MemoryCacheServiceTests
{
    private readonly MemoryCacheService _service;

    public MemoryCacheServiceTests()
    {
        var opts = Options.Create(new MemoryCacheOpts
        {
            SizeLimit = 1024,
            UseSizeLimit = true
        });
        _service = new MemoryCacheService(opts);
    }

    [Fact]
    public async Task SetAndGet_RoundTripsValue()
    {
        await _service.SetAsync("key1", "hello", TimeSpan.FromMinutes(5));
        var result = await _service.GetAsync<string>("key1");
        result.Should().Be("hello");
    }

    [Fact]
    public async Task Get_ReturnsNullForMissingKey()
    {
        var result = await _service.GetAsync<string>("does-not-exist");
        result.Should().BeNull();
    }

    [Fact]
    public async Task Exists_ReturnsTrueForExistingKey()
    {
        await _service.SetAsync("key1", "value", TimeSpan.FromMinutes(5));
        var exists = await _service.ExistsAsync("key1");
        exists.Should().BeTrue();
    }

    [Fact]
    public async Task Exists_ReturnsFalseForMissingKey()
    {
        var exists = await _service.ExistsAsync("does-not-exist");
        exists.Should().BeFalse();
    }

    [Fact]
    public async Task Remove_DeletesKey()
    {
        await _service.SetAsync("key1", "value", TimeSpan.FromMinutes(5));
        await _service.RemoveAsync("key1");
        var result = await _service.GetAsync<object>("key1");
        result.Should().BeNull();
    }

    [Fact]
    public async Task Count_ReflectsEntries()
    {
        await _service.SetAsync("a", 1, TimeSpan.FromMinutes(5));
        await _service.SetAsync("b", 2, TimeSpan.FromMinutes(5));
        _service.Count.Should().BeGreaterThanOrEqualTo(2);
    }

    [Fact]
    public async Task Clear_RemovesAllEntries()
    {
        await _service.SetAsync("a", 1, TimeSpan.FromMinutes(5));
        _service.Clear();
        _service.Count.Should().Be(0);
    }
}

[Trait("Category", "Unit")]
public class KeyTrackingMemoryCacheTests
{
    private readonly KeyTrackingMemoryCache _cache;

    public KeyTrackingMemoryCacheTests()
    {
        var innerCache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new MemoryCacheOptions());
        var opts = Options.Create(new MemoryCacheOpts
        {
            SizeLimit = 1024,
            UseSizeLimit = true
        });
        _cache = new KeyTrackingMemoryCache(innerCache, opts);
    }

    [Fact]
    public async Task SetAndGet_RoundTripsValue()
    {
        await _cache.SetAsync("dsr:User:1", "data", TimeSpan.FromMinutes(5));
        var result = await _cache.GetAsync<string>("dsr:User:1");
        result.Should().Be("data");
    }

    [Fact]
    public async Task RemoveByPattern_KeysMatchingPatternAreRemoved()
    {
        await _cache.SetAsync("dsr:User:1", "a", TimeSpan.FromMinutes(5));
        await _cache.SetAsync("dsr:User:2", "b", TimeSpan.FromMinutes(5));
        await _cache.SetAsync("dsr:Order:1", "c", TimeSpan.FromMinutes(5));

        _cache.RemoveByPattern("dsr:User:*");

        (await _cache.GetAsync<string>("dsr:User:1")).Should().BeNull();
        (await _cache.GetAsync<string>("dsr:User:2")).Should().BeNull();
        (await _cache.GetAsync<string>("dsr:Order:1")).Should().Be("c");
    }

    [Fact]
    public async Task RemoveByGroup_RemovesAllKeysInGroup()
    {
        await _cache.SetAsync("dsr:User:1", "a", TimeSpan.FromMinutes(5));
        await _cache.SetAsync("dsr:User:2", "b", TimeSpan.FromMinutes(5));

        var removed = _cache.RemoveByGroup("dsr:User");
        removed.Should().Be(2);
        (await _cache.GetAsync<string>("dsr:User:1")).Should().BeNull();
        (await _cache.GetAsync<string>("dsr:User:2")).Should().BeNull();
    }

    [Fact]
    public async Task Count_TracksKeys()
    {
        await _cache.SetAsync("k1", "v", TimeSpan.FromMinutes(5));
        await _cache.SetAsync("k2", "v", TimeSpan.FromMinutes(5));
        _cache.Count.Should().Be(2);
    }

    [Fact]
    public async Task Clear_RemovesAllEntries()
    {
        await _cache.SetAsync("x", "v", TimeSpan.FromMinutes(5));
        _cache.Clear();
        _cache.Count.Should().Be(0);
    }
}
