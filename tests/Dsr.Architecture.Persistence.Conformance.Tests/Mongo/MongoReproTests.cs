using System.Linq.Expressions;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Infrastructure.Persistence.Mongo;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Repositories;
using Dsr.Architecture.Persistence.Abstractions;
using FluentAssertions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;
using Xunit.Abstractions;
using MongoUow = Dsr.Architecture.Infrastructure.Persistence.Mongo.UnitOfWork.IMongoUnitOfWork;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Mongo;

/// <summary>
/// Uses AddUnifiedMongoPersistence for every registration; only the two open-generic repository
/// descriptors (REL-001) are replaced by closed ones. Replica set (transactions available).
/// </summary>
public sealed class MongoReproTests(MongoFixture mongo, ITestOutputHelper output) : IClassFixture<MongoFixture>
{
    private (ServiceProvider sp, string db) Build()
    {
        var db = $"h_{Guid.NewGuid():N}";
        var services = new ServiceCollection().AddLogging();
        services.AddUnifiedMongoPersistence<HarnessMongoContext>(o => { o.ConnectionString = mongo.ConnectionString; o.Database = db; });
        // WORKAROUND REL-001 (removed by FS-REL-02-COMPOSITION): open-generic repository descriptors replaced by closed ones.
        // Used by the quarantined Mongo repros and the Mongo Control (Mongo_Criteria_ReturnCorrectRows) only.
        services.RemoveAll(typeof(IReadRepository<,>)); services.RemoveAll(typeof(IWriteRepository<,>));
        services.AddScoped<IWriteRepository<Guid, GuidMongoOrder>, MongoWriteRepository<HarnessMongoContext, Guid, GuidMongoOrder>>();
        services.AddScoped<IReadRepository<ObjectId, MongoOrder>, MongoReadRepository<HarnessMongoContext, ObjectId, MongoOrder>>();
        services.AddScoped<IWriteRepository<ObjectId, MongoOrder>, MongoWriteRepository<HarnessMongoContext, ObjectId, MongoOrder>>();
        return (services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }), db);
    }

    private async Task<long> CountAsync(string db)
    {
        var client = new MongoClient(mongo.ConnectionString);
        var database = client.GetDatabase(db);
        var names = await (await database.ListCollectionNamesAsync()).ToListAsync();
        long total = 0;
        foreach (var n in names) total += await database.GetCollection<MongoDB.Bson.BsonDocument>(n).CountDocumentsAsync(FilterDefinition<MongoDB.Bson.BsonDocument>.Empty);
        output.WriteLine($"[observed] collections=[{string.Join(",", names)}] documents={total}");
        return total;
    }

    private async Task SeedAsync(ServiceProvider sp)
    {
        using var scope = sp.CreateScope();
        var w = scope.ServiceProvider.GetRequiredService<IWriteRepository<ObjectId, MongoOrder>>();
        foreach (var o in EfHarness.StandardSeed().Select(x => new MongoOrder(x.CustomerId, x.Qty, x.Flag, x.Discount)))
        {
            var r = await w.AddAsync(o);
            if (!r.IsSuccess) output.WriteLine($"[observed] seed AddAsync={OutcomeText.Describe(r)}");
            r.IsSuccess.Should().BeTrue("seeding via the framework's own AddAsync");
        }
    }

    private static Specification<ObjectId, MongoOrder> Spec(Expression<Func<MongoOrder, bool>>? c) => new(c);

    [Fact, Trait("KnownDefect", "REL-007")]
    public async Task Mongo_RemoveRangeAsync_NullCriteria_DoesNotEmptyCollection()
    {
        var (sp, db) = Build();
        await SeedAsync(sp);
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IWriteRepository<ObjectId, MongoOrder>>().RemoveRangeAsync(Spec(null));
        output.WriteLine($"[observed] RemoveRangeAsync(null)={OutcomeText.Describe(r)}");
        (await CountAsync(db)).Should().Be(4, "Contract: null criteria never becomes an unrestricted delete");
    }

    [Fact, Trait("KnownDefect", "REL-007")]
    public async Task Mongo_RemoveAsync_NullCriteria_DeletesNothing()
    {
        var (sp, db) = Build();
        await SeedAsync(sp);
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IWriteRepository<ObjectId, MongoOrder>>().RemoveAsync(Spec(null));
        output.WriteLine($"[observed] RemoveAsync(null)={OutcomeText.Describe(r)}");
        (await CountAsync(db)).Should().Be(4);
    }

    // REL-017 (UNIFICATION-001): IUnitOfWork.SaveChangesAsync inside a transaction must commit.
    [Fact, Trait("KnownDefect", "REL-017")]
    public async Task Mongo_SaveChangesAsync_InTransaction_Commits()
    {
        var (sp, db) = Build();
        using (var scope = sp.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<MongoUow>();
            await uow.BeginTransactionAsync();
            var add = await scope.ServiceProvider.GetRequiredService<IWriteRepository<ObjectId, MongoOrder>>().AddAsync(new MongoOrder("A", 1, true));
            var saved = await uow.SaveChangesAsync();
            output.WriteLine($"[observed] AddAsync={OutcomeText.Describe(add)} SaveChangesAsync returned {saved}");
        }
        (await CountAsync(db)).Should().Be(1, "Contract (IUnitOfWork): SaveChangesAsync persists the unit of work");
    }

    [Fact, Trait("KnownDefect", "REL-018")]
    public async Task Mongo_GuidKeyedAggregate_AddAsync_Persists()
    {
        var (sp, db) = Build();
        using var scope = sp.CreateScope();
        Exception? ex = null; Dsr.Architecture.Result.Outcome<GuidMongoOrder> r = default;
        try { r = await scope.ServiceProvider.GetRequiredService<IWriteRepository<Guid, GuidMongoOrder>>().AddAsync(new GuidMongoOrder(Guid.NewGuid()) { CustomerId = "A" }); }
        catch (Exception e) { ex = e; output.WriteLine($"[observed] threw {e.GetType().Name}: {e.Message}"); }
        if (ex is null) output.WriteLine($"[observed] AddAsync={OutcomeText.Describe(r)}");
        ex.Should().BeNull("Contract: IWriteRepository<TId,T> is generic over TId");
        r.IsSuccess.Should().BeTrue();
        (await CountAsync(db)).Should().Be(1);
    }

    public static TheoryData<string> Cases => new() { "Qty>15", "Flag==true", "!Flag", "Discount!=null", "captured" };

    [Theory, MemberData(nameof(Cases)), Trait("Control", "Mongo-criteria"), Trait("Category", "Contract")]
    public async Task Mongo_Criteria_ReturnCorrectRows(string c)
    {
        var (sp, _) = Build();
        await SeedAsync(sp);
        var cap = "B";
        (Expression<Func<MongoOrder, bool>> e, int n) = c switch
        {
            "Qty>15" => ((Expression<Func<MongoOrder, bool>>)(x => x.Qty > 15), 2),
            "Flag==true" => (x => x.Flag == true, 2),
            "!Flag" => (x => !x.Flag, 2),
            "Discount!=null" => (x => x.Discount != null, 2),
            "captured" => (x => x.CustomerId == cap, 2),
            _ => throw new ArgumentOutOfRangeException(nameof(c)),
        };
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IReadRepository<ObjectId, MongoOrder>>().ListAsync(Spec(e));
        output.WriteLine($"[observed] {c} {OutcomeText.Describe(r)} n={(r.IsSuccess ? r.Value!.Count() : -1)}");
        r.IsSuccess.Should().BeTrue(); r.Value!.Should().HaveCount(n);
    }
}
