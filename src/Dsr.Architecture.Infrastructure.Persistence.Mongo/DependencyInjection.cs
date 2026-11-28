using Dsr.Architecture.Infrastructure.Persistence.Mongo.Concurrency;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Indexing;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Outbox;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Repositories;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Resilience;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Specifications;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.UnitOfWork;
using Dsr.Architecture.Persistence.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Polly;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo;

/// <summary>
/// Extension methods for registering MongoDB persistence services.
/// <para>
/// BUG-03 FIX: OutboxDispatcher is now registered correctly.  OutboxDispatcherOptions are
/// registered via <c>services.Configure&lt;OutboxDispatcherOptions&gt;</c> (IOptions system),
/// and the dispatcher constructor now accepts <c>IOptions&lt;OutboxDispatcherOptions&gt;</c>.
/// </para>
/// <para>
/// BUG-13 FIX: A shared <see cref="IAsyncPolicy"/> (Polly composite policy) is registered as
/// a singleton and injected into both read and write repositories so all MongoDB driver calls
/// are wrapped with retry, timeout, and circuit-breaker protection.
/// </para>
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds MongoDB persistence services with the unified repository pattern.
    /// </summary>
    public static IServiceCollection AddUnifiedMongoPersistence<TContext>(
        this IServiceCollection services,
        Action<MongoDbContextOptions> options)
        where TContext : MongoDbContext
    {
        MongoDbConfigurator.EnsureConfigured();

        services.Configure<MongoDbContextOptions>(options);

        // Context — scoped (one per request / DI scope)
        services.AddScoped<TContext>();

        // Unit of Work — scoped
        services.AddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>();
        services.AddScoped<IMongoUnitOfWork, UnitOfWork<TContext>>();

        // Concurrency strategy — singleton (stateless)
        services.AddSingleton<IConcurrencyStrategy, FailFastConcurrencyStrategy>();

        // BUG-13 FIX: register a shared composite Polly policy as singleton.
        services.AddSingleton<IAsyncPolicy>(_ =>
            MongoResiliencePolicy.CreateCompositePolicy());

        // Repositories — scoped
        services.AddScoped(typeof(IReadRepository<,>), typeof(MongoReadRepository<,,>));
        services.AddScoped(typeof(IWriteRepository<,>), typeof(MongoWriteRepository<,,>));

        // Specification evaluator — singleton (stateless)
        services.AddSingleton<IMongoSpecificationEvaluator, MongoSpecificationEvaluator>();

        return services;
    }

    /// <summary>
    /// Adds read-only MongoDB persistence services (no write repository, no concurrency strategy).
    /// <para>
    /// ISSUE-A2 FIX: Added <see cref="IUnitOfWork{TContext}"/> and <see cref="IMongoUnitOfWork"/>
    /// registrations.  <see cref="MongoReadRepository{TContext,TId,TAggregate}"/> requires
    /// <c>IUnitOfWork&lt;TContext&gt;</c> in its constructor.  Without this registration the
    /// container throws <see cref="InvalidOperationException"/> at first repository resolution.
    /// </para>
    /// </summary>
    public static IServiceCollection AddReadOnlyMongoPersistence<TContext>(
        this IServiceCollection services,
        Action<MongoDbContextOptions> options)
        where TContext : MongoDbContext
    {
        MongoDbConfigurator.EnsureConfigured();

        services.Configure<MongoDbContextOptions>(options);
        services.AddScoped<TContext>();

        // ISSUE-A2 FIX: UnitOfWork is required by MongoReadRepository constructor.
        services.AddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>();
        services.AddScoped<IMongoUnitOfWork, UnitOfWork<TContext>>();

        services.AddSingleton<IAsyncPolicy>(_ =>
            MongoResiliencePolicy.CreateCompositePolicy());

        services.AddSingleton<IMongoSpecificationEvaluator, MongoSpecificationEvaluator>();
        services.AddScoped(typeof(IReadRepository<,>), typeof(MongoReadRepository<,,>));

        return services;
    }

    /// <summary>
    /// Adds write-only MongoDB persistence services (no read repository).
    /// <para>
    /// ISSUE-A2 FIX: Added <see cref="IUnitOfWork{TContext}"/> and <see cref="IMongoUnitOfWork"/>
    /// registrations.  <see cref="MongoWriteRepository{TContext,TId,TAggregate}"/> requires
    /// <c>IUnitOfWork&lt;TContext&gt;</c> in its constructor.  Without this registration the
    /// container throws <see cref="InvalidOperationException"/> at first repository resolution.
    /// </para>
    /// </summary>
    public static IServiceCollection AddWriteMongoPersistence<TContext>(
        this IServiceCollection services,
        Action<MongoDbContextOptions> options)
        where TContext : MongoDbContext
    {
        MongoDbConfigurator.EnsureConfigured();

        services.Configure<MongoDbContextOptions>(options);
        services.AddScoped<TContext>();

        // ISSUE-A2 FIX: UnitOfWork is required by MongoWriteRepository constructor.
        services.AddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>();
        services.AddScoped<IMongoUnitOfWork, UnitOfWork<TContext>>();

        services.AddSingleton<IConcurrencyStrategy, FailFastConcurrencyStrategy>();
        services.AddSingleton<IMongoSpecificationEvaluator, MongoSpecificationEvaluator>();

        services.AddSingleton<IAsyncPolicy>(_ =>
            MongoResiliencePolicy.CreateCompositePolicy());

        services.AddScoped(typeof(IWriteRepository<,>), typeof(MongoWriteRepository<,,>));

        return services;
    }

    /// <summary>
    /// Adds MongoDB persistence services with outbox pattern support.
    /// <para>
    /// BUG-03 FIX: Options are registered via <c>services.Configure&lt;&gt;</c> (IOptions system).
    /// The OutboxDispatcher constructor accepts <c>IOptions&lt;OutboxDispatcherOptions&gt;</c>
    /// so the container can resolve it correctly.  Previously the dispatcher took the concrete
    /// class which was not registered, causing an InvalidOperationException at startup.
    /// </para>
    /// </summary>
    public static IServiceCollection AddMongoPersistenceWithOutbox<TContext>(
        this IServiceCollection services,
        Action<MongoDbContextOptions> options,
        Action<OutboxDispatcherOptions>? configureOutbox = null)
        where TContext : MongoDbContext
    {
        AddUnifiedMongoPersistence<TContext>(services, options);

        // Outbox repository — scoped (one per request)
        services.AddScoped<IOutboxRepository, MongoOutboxRepository<TContext>>();

        // BUG-03 FIX: register via Configure so IOptions<OutboxDispatcherOptions> resolves.
        services.Configure<OutboxDispatcherOptions>(o => configureOutbox?.Invoke(o));

        // OutboxDispatcher is a BackgroundService singleton that creates a new DI scope per
        // batch (via IServiceScopeFactory) to avoid the captive-dependency problem.
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<OutboxDispatcher>());

        // Index initialization hosted service
        services.AddHostedService<IndexInitializer<TContext>>();

        return services;
    }

    /// <summary>
    /// Registers only the specification evaluator (useful when the rest of the stack is already configured).
    /// </summary>
    public static IServiceCollection AddMongoSpecificationEvaluator(this IServiceCollection services)
    {
        services.AddSingleton<IMongoSpecificationEvaluator, MongoSpecificationEvaluator>();
        return services;
    }
}

/// <summary>Marker interface for the outbox dispatcher service.</summary>
public interface IOutboxDispatcher { }
