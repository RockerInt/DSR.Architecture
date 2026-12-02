using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using Dsr.Architecture.Domain.Specifications.Aggregations;
using Dsr.Architecture.Infrastructure.Persistence.Mongo;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Mongo;

/// <summary>
/// REL-071 (Mongo part): the typed aggregation specifications (the replacements of the obsolete analytics API) must work
/// through the Mongo read repository. Imported from the deep-review harness XCHK-B B11 (commit 8149ea4).
/// </summary>
public sealed class MongoAnalyticsReproTests(MongoFixture mongo, ITestOutputHelper output) : IClassFixture<MongoFixture>
{
    private sealed class CountMongoOrders : CountSpecification<ObjectId, MongoOrder>;

    private sealed class SumMongoOrderQty : SumSpecification<ObjectId, MongoOrder, int>
    {
        protected override Expression<Func<MongoOrder, int>> Selector => o => o.Qty;
    }

    // K.2.5 with K.2.1: unique database per test method, named deterministically from the test name.
    private static string DatabaseName(string test) =>
        "h_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(test)))[..24].ToLowerInvariant();

    private async Task<ServiceProvider> BuildSeededAsync(string test)
    {
        var database = DatabaseName(test);
        var services = new ServiceCollection().AddLogging();
        services.AddMongoPersistence<HarnessMongoContext>(o => { o.ConnectionString = mongo.ConnectionString; o.Database = database; })
            .AddRepository<ObjectId, MongoOrder>();
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        using var scope = provider.CreateScope();
        var writer = scope.ServiceProvider.GetRequiredService<IWriteRepository<ObjectId, MongoOrder>>();
        foreach (var seed in EfHarness.StandardSeed())
        {
            var added = await writer.AddAsync(new MongoOrder(seed.CustomerId, seed.Qty, seed.Flag, seed.Discount));
            added.IsSuccess.Should().BeTrue("seeding via the framework's own AddAsync");
        }

        return provider;
    }

    // REL-071 (inverse of Observed: no Validation error asking for the obsolete interface; the correct aggregate comes back).
    [Fact, Trait("KnownDefect", "REL-071")]
    public async Task Mongo_CountSpecification_ReturnsCount()
    {
        using var provider = await BuildSeededAsync(nameof(Mongo_CountSpecification_ReturnsCount));
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IReadRepository<ObjectId, MongoOrder>>().GetScalarAsync<int>(new CountMongoOrders());

        output.WriteLine($"[observed] {OutcomeText.Describe(result)}");
        result.IsSuccess.Should().BeTrue("Contract: the typed Count specification works on every provider");
        result.Value.Should().Be(4);
    }

    [Fact, Trait("KnownDefect", "REL-071")]
    public async Task Mongo_SumSpecification_ReturnsSum()
    {
        using var provider = await BuildSeededAsync(nameof(Mongo_SumSpecification_ReturnsSum));
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IReadRepository<ObjectId, MongoOrder>>().GetScalarAsync<int>(new SumMongoOrderQty());

        output.WriteLine($"[observed] {OutcomeText.Describe(result)}");
        result.IsSuccess.Should().BeTrue("Contract: the typed Sum specification works on every provider");
        result.Value.Should().Be(65);
    }
}
