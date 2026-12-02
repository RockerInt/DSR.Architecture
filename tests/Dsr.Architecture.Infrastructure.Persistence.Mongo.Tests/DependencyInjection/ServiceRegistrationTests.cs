using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.DependencyInjection;

/// <summary>
/// Regression tests for DI registration through the public <c>AddMongoPersistence</c> entry point and its builder:
///   ISSUE-A2 — every mode (read, write, unified) must register IUnitOfWork
///              (MongoReadRepository and MongoWriteRepository constructors require it)
///   WEAK-01  — the entry point must register a Polly IAsyncPolicy singleton
///
/// NOTE: the builder registers closed scoped repositories, so the container can validate them at build time
/// (the open-generic arity mismatch that previously forced these tests to build only part of the container is gone).
/// The outbox path (<c>AddMongoPersistenceWithOutbox</c>) is unchanged and still registers open generics.
/// </summary>
[Trait("Category", "Unit")]
public class ServiceRegistrationTests
{
    // Placeholder — MongoClient is lazy; no actual TCP connection is made during DI resolution.
    private const string FakeConnectionString = "mongodb://localhost:27017";

    private static readonly ServiceProviderOptions Strict = new() { ValidateOnBuild = true, ValidateScopes = true };

    private static MongoPersistenceBuilder<DITestMongoDbContext> Register(IServiceCollection services, string database) =>
        services.AddMongoPersistence<DITestMongoDbContext>(opts =>
        {
            opts.ConnectionString = FakeConnectionString;
            opts.Database = database;
        });

    // ── ISSUE-A2: every mode must include IUnitOfWork ───────────────────────────

    [Fact]
    public void AddMongoPersistence_ReadMode_ShouldRegisterIUnitOfWork()
    {
        var services = new ServiceCollection();
        Register(services, "di_test_readonly").AddReadRepository<ObjectId, TestOrder>();

        // ISSUE-A2 FIX: IUnitOfWork<TContext> must be in the service collection.
        services.Should().Contain(
            sd => sd.ServiceType == typeof(IUnitOfWork<DITestMongoDbContext>),
            "AddMongoPersistence in read mode must register IUnitOfWork<TContext> (ISSUE-A2)");
    }

    [Fact]
    public void AddMongoPersistence_WriteMode_ShouldRegisterIUnitOfWork()
    {
        var services = new ServiceCollection();
        Register(services, "di_test_writeonly").AddWriteRepository<ObjectId, TestOrder>();

        // ISSUE-A2 FIX: IUnitOfWork<TContext> must be in the service collection.
        services.Should().Contain(
            sd => sd.ServiceType == typeof(IUnitOfWork<DITestMongoDbContext>),
            "AddMongoPersistence in write mode must register IUnitOfWork<TContext> (ISSUE-A2)");
    }

    [Fact]
    public void AddMongoPersistence_UnifiedMode_ShouldRegisterIUnitOfWork()
    {
        var services = new ServiceCollection();
        Register(services, "di_test_unified_uow").AddRepository<ObjectId, TestOrder>();

        services.Should().Contain(
            sd => sd.ServiceType == typeof(IUnitOfWork<DITestMongoDbContext>),
            "AddMongoPersistence in unified mode must register IUnitOfWork<TContext>");
    }

    // ── WEAK-01: IAsyncPolicy singleton must be registered ───────────────────

    [Fact]
    public void AddMongoPersistence_UnifiedMode_ShouldRegisterIAsyncPolicySingleton()
    {
        var services = new ServiceCollection();
        Register(services, "di_test_unified").AddRepository<ObjectId, TestOrder>();

        // Verify descriptor registered as singleton
        var descriptor = services.FirstOrDefault(sd => sd.ServiceType == typeof(IAsyncPolicy));
        descriptor.Should().NotBeNull("AddMongoPersistence in unified mode must register IAsyncPolicy (WEAK-01)");
        descriptor!.Lifetime.Should().Be(ServiceLifetime.Singleton,
            "the Polly composite policy must be a singleton");
    }

    [Fact]
    public void AddMongoPersistence_ReadMode_ShouldRegisterIAsyncPolicy()
    {
        var services = new ServiceCollection();
        Register(services, "di_test_readonly_policy").AddReadRepository<ObjectId, TestOrder>();

        services.Should().Contain(
            sd => sd.ServiceType == typeof(IAsyncPolicy) && sd.Lifetime == ServiceLifetime.Singleton,
            "AddMongoPersistence in read mode must register a singleton IAsyncPolicy");
    }

    // ── IUnitOfWork resolves through the real builder registration ──────────────

    [Fact]
    public void AddMongoPersistence_ReadMode_IUnitOfWork_ShouldResolve()
    {
        // Strengthened: previously the framework types were registered by hand to avoid the open-generic arity mismatch,
        // which masked REL-001. This builds the real builder registration with ValidateOnBuild and ValidateScopes.
        var services = new ServiceCollection().AddLogging();
        Register(services, "di_test_uow_resolve").AddReadRepository<ObjectId, TestOrder>();

        using var provider = services.BuildServiceProvider(Strict);
        using var scope = provider.CreateScope();

        var act = () => scope.ServiceProvider.GetRequiredService<IUnitOfWork<DITestMongoDbContext>>();
        act.Should().NotThrow("IUnitOfWork<TContext> must resolve correctly");
    }

    // ── IAsyncPolicy singleton resolves ───────────────────────────────────────

    [Fact]
    public void IAsyncPolicy_ShouldResolveAsSingleton_WhenRegisteredViaMongoResiliencePolicy()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAsyncPolicy>(_ => MongoResiliencePolicy.CreateCompositePolicy());
        var provider = services.BuildServiceProvider();

        var policy1 = provider.GetRequiredService<IAsyncPolicy>();
        var policy2 = provider.GetRequiredService<IAsyncPolicy>();

        policy1.Should().NotBeNull();
        policy1.Should().BeSameAs(policy2, "singleton must return the same instance on each resolution");
    }

    // ── IConcurrencyStrategy ──────────────────────────────────────────────────

    [Fact]
    public void AddMongoPersistence_UnifiedMode_ShouldRegisterFailFastConcurrencyStrategy()
    {
        var services = new ServiceCollection();
        Register(services, "di_test_concurrency").AddRepository<ObjectId, TestOrder>();

        services.Should().Contain(
            sd => sd.ServiceType == typeof(IConcurrencyStrategy)
               && sd.ImplementationType == typeof(FailFastConcurrencyStrategy),
            "AddMongoPersistence in unified mode must register FailFastConcurrencyStrategy as IConcurrencyStrategy");
    }

    // ── Outbox registration ───────────────────────────────────────────────────

    [Fact]
    public void AddMongoPersistenceWithOutbox_ShouldRegisterIOutboxRepository()
    {
        var services = new ServiceCollection();
        services.AddMongoPersistenceWithOutbox<DITestMongoDbContext>(opts =>
        {
            opts.ConnectionString = FakeConnectionString;
            opts.Database = "di_test_outbox";
        });

        services.Should().Contain(
            sd => sd.ServiceType == typeof(IOutboxRepository),
            "AddMongoPersistenceWithOutbox must register IOutboxRepository");
    }
}

/// <summary>
/// MongoDbContext subclass compatible with the DI container's IOptions pattern.
/// The DI extension methods register <c>IOptions&lt;MongoDbContextOptions&gt;</c>
/// and expect the context to accept it in its constructor.
/// </summary>
public sealed class DITestMongoDbContext : MongoDbContext
{
    public DITestMongoDbContext(IOptions<MongoDbContextOptions> options)
        : base(opts =>
        {
            opts.ConnectionString = options.Value.ConnectionString;
            opts.Database         = options.Value.Database;
        })
    {
    }
}
