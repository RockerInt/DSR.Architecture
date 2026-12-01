using Dsr.Architecture.Infrastructure.Caching;
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.Caching.Tests.Conformance;

/// <summary>
/// Passing control for the caching conformance tests (FS-REL-01a criteria b and b2). It uses the shared RedisFixture and
/// the public AddCachingInfrastructure registration (ValidateOnBuild and ValidateScopes on), and proves that Redis and the
/// distributed layer are healthy so that quarantined failures are evidence. It uses no CountingSource or other workaround.
/// </summary>
public sealed class CachingContractControlTests(RedisFixture redis, ITestOutputHelper output) : IClassFixture<RedisFixture>
{
    private ServiceProvider Build(string instance)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddCachingInfrastructure(o =>
        {
            o.RedisConnectionString = redis.ConnectionString;
            o.InstanceName = instance;
            o.VersionOptions.Source = VersionSource.Manual;
            o.VersionOptions.ManualVersion = "1.0";
        });
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    [Fact, Trait("Control", "Cache-redis-roundtrip"), Trait("Category", "Contract"), Trait("Category", "Conformance")]
    public async Task Cache_Redis_SetThenGet_ReturnsStoredValue()
    {
        var instance = $"c{Guid.NewGuid():N}_";
        await using var writer = Build(instance);
        await using var reader = Build(instance);

        await writer.GetRequiredService<ICacheService>().SetAsync("control:key", "stored-value");
        var fromWriter = await writer.GetRequiredService<ICacheService>().GetAsync<string>("control:key");
        // A second container has its own in-process layer, so a hit here can only come from the shared Redis.
        var fromOtherInstance = await reader.GetRequiredService<ICacheService>().GetAsync<string>("control:key");
        output.WriteLine($"[observed] writer={fromWriter ?? "<null>"} otherInstance={fromOtherInstance ?? "<null>"}");

        fromWriter.Should().Be("stored-value");
        fromOtherInstance.Should().Be("stored-value", "the value is stored in Redis, not only in the writer's memory layer");
    }
}
