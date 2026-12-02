using Dsr.Architecture.Infrastructure.Persistence.EntityFramework;
using Dsr.Architecture.Infrastructure.Persistence.Mongo;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Concurrency;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Repositories;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Specifications;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.UnitOfWork;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using Polly;
using Xunit;
using MongoUnitOfWork = Dsr.Architecture.Infrastructure.Persistence.Mongo.IUnitOfWork<Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure.HarnessMongoContext>;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Composition;

/// <summary>
/// FS-REL-02a: composition of <c>AddMongoPersistence</c> through the real Microsoft.Extensions.DependencyInjection container
/// (ValidateOnBuild + ValidateScopes) and a real IHost against the Mongo replica-set Testcontainer (§R.5). Baseline:
/// <c>AddLogging()</c>. The outbox path (AddMongoPersistenceWithOutbox) is not covered here (FS-REL-02d).
/// </summary>
public sealed class MongoPersistenceCompositionTests(MongoFixture mongo) : IClassFixture<MongoFixture>
{
    public static TheoryData<string> Modes => new() { "unified", "read", "write" };

    // K.2.5: a unique database name per call.
    private static string NewDatabase() => $"h_{Guid.NewGuid():N}";

    private static void AddByMode(MongoPersistenceBuilder<HarnessMongoContext> builder, string mode)
    {
        switch (mode)
        {
            case "unified": builder.AddRepository<ObjectId, MongoOrder>(); break;
            case "read": builder.AddReadRepository<ObjectId, MongoOrder>(); break;
            case "write": builder.AddWriteRepository<ObjectId, MongoOrder>(); break;
            default: throw new ArgumentOutOfRangeException(nameof(mode), mode, "unknown mode");
        }
    }

    private static List<Type> RepositoryTypes(string mode) => mode switch
    {
        "unified" => [typeof(IRepository<ObjectId, MongoOrder>), typeof(IReadRepository<ObjectId, MongoOrder>), typeof(IWriteRepository<ObjectId, MongoOrder>)],
        "read" => [typeof(IReadRepository<ObjectId, MongoOrder>)],
        "write" => [typeof(IWriteRepository<ObjectId, MongoOrder>)],
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "unknown mode"),
    };

    private static List<Type> DocumentedSet(string mode) =>
    [
        typeof(IConfigureOptions<MongoDbContextOptions>),
        typeof(IValidateOptions<MongoDbContextOptions>),
        typeof(IStartupValidator),
        CompositionAssertions.StartupValidatorConfigure,
        typeof(HarnessMongoContext),
        typeof(MongoUnitOfWork),
        typeof(IMongoUnitOfWork),
        typeof(IConcurrencyStrategy),
        typeof(IAsyncPolicy),
        typeof(IMongoSpecificationEvaluator),
        .. RepositoryTypes(mode),
    ];

    private static List<Type> ResolvableSet(string mode) =>
    [
        typeof(HarnessMongoContext),
        typeof(MongoUnitOfWork),
        typeof(IMongoUnitOfWork),
        typeof(IConcurrencyStrategy),
        typeof(IAsyncPolicy),
        typeof(IMongoSpecificationEvaluator),
        .. RepositoryTypes(mode),
    ];

    private MongoPersistenceBuilder<HarnessMongoContext> Register(IServiceCollection services) =>
        services.AddMongoPersistence<HarnessMongoContext>(o => { o.ConnectionString = mongo.ConnectionString; o.Database = NewDatabase(); });

    [Theory, MemberData(nameof(Modes))]
    public void Mongo_AddMongoPersistence_PerMode_AddsDocumentedSetAndExactlyOneIndex(string mode)
    {
        var services = new ServiceCollection().AddLogging();
        var baseline = CompositionAssertions.Snapshot(services);

        AddByMode(Register(services), mode);

        CompositionAssertions.AssertDocumentedSetPlusOneIndex(CompositionAssertions.Added(services, baseline), DocumentedSet(mode));
    }

    [Theory, MemberData(nameof(Modes))]
    public void Mongo_AddMongoPersistence_PerMode_BuildsValidatedAndResolvesEveryDocumentedService(string mode)
    {
        var services = new ServiceCollection().AddLogging();
        AddByMode(Register(services), mode);

        using var provider = CompositionAssertions.BuildAndResolveAll(services, ResolvableSet(mode));

        provider.Should().NotBeNull();
    }

    [Fact]
    public void Mongo_AddRepository_Unified_ResolvesTheSameMongoRepositoryForAllThreeServicesInAScope()
    {
        var services = new ServiceCollection().AddLogging();
        Register(services).AddRepository<ObjectId, MongoOrder>();

        using var provider = services.BuildServiceProvider(CompositionAssertions.Strict);
        using var scope = provider.CreateScope();
        var unified = scope.ServiceProvider.GetRequiredService<IRepository<ObjectId, MongoOrder>>();

        scope.ServiceProvider.GetRequiredService<IReadRepository<ObjectId, MongoOrder>>().Should().BeSameAs(unified);
        scope.ServiceProvider.GetRequiredService<IWriteRepository<ObjectId, MongoOrder>>().Should().BeSameAs(unified);
        unified.Should().BeOfType<MongoRepository<HarnessMongoContext, ObjectId, MongoOrder>>();
    }

    [Fact]
    public void Mongo_ResolvingAnUnregisteredRepository_ThrowsTheStandardContainerError()
    {
        var services = new ServiceCollection().AddLogging();
        Register(services).AddRepository<ObjectId, MongoOrder>();

        using var provider = services.BuildServiceProvider(CompositionAssertions.Strict);
        using var scope = provider.CreateScope();
        var act = () => scope.ServiceProvider.GetRequiredService<IRepository<Guid, GuidMongoOrder>>();

        act.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("No service for type");
    }

    [Fact]
    public void Mongo_Builder_RegistersNoHostedServiceAndNoIndexInitializer()
    {
        var services = new ServiceCollection().AddLogging();
        var baseline = CompositionAssertions.Snapshot(services);
        Register(services).AddRepository<ObjectId, MongoOrder>();

        var added = CompositionAssertions.Added(services, baseline);

        added.Should().NotContain(d => d.ServiceType == typeof(IHostedService));
        added.Should().NotContain(d => (d.ImplementationType != null && d.ImplementationType.Name.StartsWith("IndexInitializer", StringComparison.Ordinal))
                                      || d.ServiceType.Name.StartsWith("IndexInitializer", StringComparison.Ordinal));
    }

    [Fact]
    public void Mongo_OneOwnerRule_SameBuilderOtherMode_Throws()
    {
        var services = new ServiceCollection().AddLogging();
        var builder = Register(services);
        builder.AddReadRepository<ObjectId, MongoOrder>();

        var act = () => builder.AddWriteRepository<ObjectId, MongoOrder>();

        act.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(nameof(HarnessMongoContext));
    }

    [Fact]
    public void Mongo_OneOwnerRule_MongoThenEf_ThrowsNamingBothContexts()
    {
        var services = new ServiceCollection().AddLogging();
        Register(services).AddRepository<ObjectId, MongoOrder>();
        var ef = services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer("Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true"));

        var act = () => ef.AddRepository<ObjectId, MongoOrder>();

        act.Should().Throw<InvalidOperationException>().Which.Message
            .Should().Contain(nameof(HarnessMongoContext)).And.Contain(nameof(HarnessEfContext));
    }

    [Fact]
    public void Mongo_OneOwnerRule_EfThenMongo_ThrowsNamingBothContexts()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer("Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true"))
            .AddRepository<ObjectId, MongoOrder>();
        var mongoBuilder = Register(services);

        var act = () => mongoBuilder.AddRepository<ObjectId, MongoOrder>();

        act.Should().Throw<InvalidOperationException>().Which.Message
            .Should().Contain(nameof(HarnessMongoContext)).And.Contain(nameof(HarnessEfContext));
    }

    [Fact]
    public async Task Mongo_MissingConnectionString_FailsAtHostStartNamingTheOption()
    {
        var act = () => CompositionAssertions.RunHostAsync(services =>
            services.AddMongoPersistence<HarnessMongoContext>(o => o.Database = NewDatabase()).AddRepository<ObjectId, MongoOrder>());

        var failure = await act.Should().ThrowAsync<OptionsValidationException>();
        failure.Which.Message.Should().Contain("ConnectionString");
    }

    [Fact]
    public async Task Mongo_MissingDatabase_FailsAtHostStartNamingTheOption()
    {
        var cs = mongo.ConnectionString;
        var act = () => CompositionAssertions.RunHostAsync(services =>
            services.AddMongoPersistence<HarnessMongoContext>(o => o.ConnectionString = cs).AddRepository<ObjectId, MongoOrder>());

        var failure = await act.Should().ThrowAsync<OptionsValidationException>();
        failure.Which.Message.Should().Contain("Database");
    }

    [Fact]
    public async Task Mongo_Host_StartsStopsAndDisposes_AgainstTheReplicaSetContainer()
    {
        await CompositionAssertions.RunHostAsync(
            services => Register(services).AddRepository<ObjectId, MongoOrder>(),
            async provider =>
            {
                await using var scope = provider.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<IRepository<ObjectId, MongoOrder>>().Should().NotBeNull();
                var context = scope.ServiceProvider.GetRequiredService<HarnessMongoContext>();
                var reply = await context.Database.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1));
                reply["ok"].ToDouble().Should().Be(1d);
            });
    }
}
