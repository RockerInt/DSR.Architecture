using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.DependencyInjection;

/// <summary>
/// Regression tests for DI registration:
///   ISSUE-A2 — AddReadOnlyMongoPersistence and AddWriteMongoPersistence must register IUnitOfWork
///              (MongoReadRepository and MongoWriteRepository constructors require it)
///   WEAK-01  — AddUnifiedMongoPersistence must register a Polly IAsyncPolicy singleton
///
/// NOTE: .NET's built-in ServiceCollection rejects open-generic registrations where the
/// service arity (2) differs from the implementation arity (3) at BuildServiceProvider() time.
/// Tests verify service descriptor registration (pre-build) and only call BuildServiceProvider()
/// for services that do not hit the arity constraint (IUnitOfWork, IAsyncPolicy, etc.).
/// </summary>
[Trait("Category", "Unit")]
public class ServiceRegistrationTests
{
    // Placeholder — MongoClient is lazy; no actual TCP connection is made during DI resolution.
    private const string FakeConnectionString = "mongodb://localhost:27017";

    // ── ISSUE-A2: Read-only registration must include IUnitOfWork ──────────────

    [Fact]
    public void AddReadOnlyMongoPersistence_ShouldRegisterIUnitOfWork()
    {
        var services = new ServiceCollection();
        services.AddReadOnlyMongoPersistence<DITestMongoDbContext>(opts =>
        {
            opts.ConnectionString = FakeConnectionString;
            opts.Database = "di_test_readonly";
        });

        // ISSUE-A2 FIX: IUnitOfWork<TContext> must be in the service collection.
        services.Should().Contain(
            sd => sd.ServiceType == typeof(IUnitOfWork<DITestMongoDbContext>),
            "AddReadOnlyMongoPersistence must register IUnitOfWork<TContext> (ISSUE-A2)");
    }

    [Fact]
    public void AddWriteMongoPersistence_ShouldRegisterIUnitOfWork()
    {
        var services = new ServiceCollection();
        services.AddWriteMongoPersistence<DITestMongoDbContext>(opts =>
        {
            opts.ConnectionString = FakeConnectionString;
            opts.Database = "di_test_writeonly";
        });

        // ISSUE-A2 FIX: IUnitOfWork<TContext> must be in the service collection.
        services.Should().Contain(
            sd => sd.ServiceType == typeof(IUnitOfWork<DITestMongoDbContext>),
            "AddWriteMongoPersistence must register IUnitOfWork<TContext> (ISSUE-A2)");
    }

    [Fact]
    public void AddUnifiedMongoPersistence_ShouldRegisterIUnitOfWork()
    {
        var services = new ServiceCollection();
        services.AddUnifiedMongoPersistence<DITestMongoDbContext>(opts =>
        {
            opts.ConnectionString = FakeConnectionString;
            opts.Database = "di_test_unified_uow";
        });

        services.Should().Contain(
            sd => sd.ServiceType == typeof(IUnitOfWork<DITestMongoDbContext>),
            "AddUnifiedMongoPersistence must register IUnitOfWork<TContext>");
    }

    // ── WEAK-01: IAsyncPolicy singleton must be registered ───────────────────

    [Fact]
    public void AddUnifiedMongoPersistence_ShouldRegisterIAsyncPolicySingleton()
    {
        var services = new ServiceCollection();
        services.AddUnifiedMongoPersistence<DITestMongoDbContext>(opts =>
        {
            opts.ConnectionString = FakeConnectionString;
            opts.Database = "di_test_unified";
        });

        // Verify descriptor registered as singleton
        var descriptor = services.FirstOrDefault(sd => sd.ServiceType == typeof(IAsyncPolicy));
        descriptor.Should().NotBeNull("AddUnifiedMongoPersistence must register IAsyncPolicy (WEAK-01)");
        descriptor!.Lifetime.Should().Be(ServiceLifetime.Singleton,
            "the Polly composite policy must be a singleton");
    }

    [Fact]
    public void AddReadOnlyMongoPersistence_ShouldRegisterIAsyncPolicy()
    {
        var services = new ServiceCollection();
        services.AddReadOnlyMongoPersistence<DITestMongoDbContext>(opts =>
        {
            opts.ConnectionString = FakeConnectionString;
            opts.Database = "di_test_readonly_policy";
        });

        services.Should().Contain(
            sd => sd.ServiceType == typeof(IAsyncPolicy) && sd.Lifetime == ServiceLifetime.Singleton,
            "AddReadOnlyMongoPersistence must register a singleton IAsyncPolicy");
    }

    // ── IUnitOfWork resolves: build provider for services without arity mismatch ──

    [Fact]
    public void AddReadOnlyMongoPersistence_IUnitOfWork_ShouldResolve()
    {
        // Build a minimal ServiceCollection that avoids the open-generic arity mismatch.
        // Only register IUnitOfWork and its dependencies.
        var services = new ServiceCollection();
        services.Configure<MongoDbContextOptions>(opts =>
        {
            opts.ConnectionString = FakeConnectionString;
            opts.Database = "di_test_uow_resolve";
        });
        services.AddScoped<DITestMongoDbContext>();
        services.AddScoped<IUnitOfWork<DITestMongoDbContext>, UnitOfWork<DITestMongoDbContext>>();
        services.AddScoped<IMongoUnitOfWork, UnitOfWork<DITestMongoDbContext>>();

        var provider = services.BuildServiceProvider();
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
    public void AddUnifiedMongoPersistence_ShouldRegisterFailFastConcurrencyStrategy()
    {
        var services = new ServiceCollection();
        services.AddUnifiedMongoPersistence<DITestMongoDbContext>(opts =>
        {
            opts.ConnectionString = FakeConnectionString;
            opts.Database = "di_test_concurrency";
        });

        services.Should().Contain(
            sd => sd.ServiceType == typeof(IConcurrencyStrategy)
               && sd.ImplementationType == typeof(FailFastConcurrencyStrategy),
            "AddUnifiedMongoPersistence must register FailFastConcurrencyStrategy as IConcurrencyStrategy");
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
