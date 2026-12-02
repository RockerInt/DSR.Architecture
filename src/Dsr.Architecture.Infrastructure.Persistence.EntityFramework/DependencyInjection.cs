using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Resilience;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Verification;
using Dsr.Architecture.Persistence.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework;

/// <summary>
/// Static class for dependency injection of EntityFramework persistence services.
/// </summary>
public static class DependencyInjection
{
    private const string AddUnifiedPersistenceMigration =
        "Use services.AddEfPersistence<TContext>(o => …).AddRepository<TId, TAggregate>(); see the 2.0 release notes.";

    private const string AddReadOnlyPersistenceMigration =
        "Use services.AddEfPersistence<TContext>(o => …).AddReadRepository<TId, TAggregate>(); see the 2.0 release notes.";

    private const string AddWritePersistenceMigration =
        "Use services.AddEfPersistence<TContext>(o => …).AddWriteRepository<TId, TAggregate>(); see the 2.0 release notes.";

    private const string AddTrackedDbContextMigration =
        "Use services.AddEfPersistence<TContext>(o => …).EnlistInMultiContextUnitOfWork(); see the 2.0 release notes.";

    private const string AddMultiContextUnitOfWorkMigration =
        "Use .EnlistInMultiContextUnitOfWork() on each context: services.AddEfPersistence<TContext>(o => …).EnlistInMultiContextUnitOfWork(); see the 2.0 release notes.";

    /// <summary>
    /// Adds compiled query services to the specified IServiceCollection.
    /// Registers CompiledQueryCache, SpecificationAnalysisCache, SpecificationComplexityAnalyzer,
    /// and AutoCompiledSpecificationExecutor wrapped in a logging decorator for observability.
    /// Reads feature flags from configuration to enable optional features.
    /// </summary>
    /// <param name="services">The service collection to add services to.</param>
    /// <param name="configuration">Optional configuration for feature flags.
    /// Flags live under "FeatureFlags:Persistence" in config.
    /// Environment variable overrides: PERSISTENCE_FF__USEBOUNDEDCACHE, etc.</param>
    /// <returns>The modified service collection.</returns>
    public static IServiceCollection AddCompiledQueriesPersistence(
        this IServiceCollection services,
        IConfiguration? configuration = null)
    {
        var flags = ReadFeatureFlags(configuration);

        services.AddSingleton(flags);

        // V12 Fix #1: Register bounded shadow execution channel when shadow mode is enabled
        if (flags.ShadowModeEnabled)
        {
            services.AddSingleton<ShadowExecutionChannel>();
            services.AddHostedService(sp => sp.GetRequiredService<ShadowExecutionChannel>());
        }

        if (flags.UseBoundedCache)
        {
            services.AddMemoryCache(options => options.SizeLimit = 10_000);
            services.AddSingleton<CompiledQueryCache>(sp =>
            {
                var boundedCache = new BoundedCompiledQueryCache(
                    sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(),
                    sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<BoundedCompiledQueryCache>>());

                return new CompiledQueryCache(
                    getOrAdd: boundedCache.GetOrAdd,
                    tryGet: key =>
                    {
                        var found = boundedCache.TryGet(key, out var compiled);
                        return (found, compiled);
                    });
            });
        }
        else
        {
            services.AddSingleton<CompiledQueryCache>();
        }

        services.AddSingleton<SpecificationAnalysisCache>()
                .AddSingleton<ISpecificationComplexityAnalyzer, SpecificationComplexityAnalyzer>()
                // V14.4.3: QueryPlanBuilder — plan cache gated on UseNewSpecificationEvaluator
                .AddSingleton<QueryPlanBuilder>()
                // Register core evaluator under a stable key so AddQueryResiliency can wrap it
                .AddKeyedScoped<ISpecificationEvaluator, SpecificationEvaluator>("dsr.persistence.core")
                // Default (unkeyed) registration points to the same instance;
                // AddQueryResiliency() overrides this with the circuit-breaker decorator.
                .AddScoped<ISpecificationEvaluator>(sp =>
                    sp.GetRequiredKeyedService<ISpecificationEvaluator>("dsr.persistence.core"))
                // V14.4.3: Register legacy evaluator as keyed service for validation re-execution
                .AddKeyedScoped<ISpecificationEvaluator, SpecificationEvaluator>("dsr.persistence.legacy")
                .AddScoped<ICompiledSpecificationExecutor>(sp =>
                {
                    var inner = new AutoCompiledSpecificationExecutor(
                        sp.GetRequiredService<CompiledQueryCache>(),
                        sp.GetRequiredService<SpecificationAnalysisCache>(),
                        sp.GetRequiredService<ISpecificationComplexityAnalyzer>());
                    var log = sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<LoggingSpecificationExecutor>>();

                    // Phase 5: Canary — use new pipeline instead of old
                    if (flags.UseNewSpecificationEvaluator)
                    {
                        return new CanarySpecificationExecutor(
                            sp.GetRequiredService<ISpecificationEvaluator>(),
                            sp.GetRequiredService<CompiledQueryCache>(),
                            sp.GetRequiredService<SpecificationAnalysisCache>(),
                            sp.GetRequiredService<ISpecificationComplexityAnalyzer>());
                    }

                    // Phase 4: Shadow mode — old primary, new shadow for comparison
                    if (flags.ShadowModeEnabled)
                    {
                        return new ShadowSpecificationExecutor(
                            inner,
                            sp.GetRequiredService<ISpecificationEvaluator>(),
                            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ShadowSpecificationExecutor>>(),
                            flags,
                            sp,
                            sp.GetService<ShadowExecutionChannel>());
                    }

                    return new LoggingSpecificationExecutor(inner, log);
                });

        // V14.4.3: Register result comparison and validation infrastructure
        services.AddSingleton<IResultComparerFactory, ResultComparerFactory>();
        // REL-010: ValidationMode takes an optional IValidationStrategy, which the container cannot
        // satisfy by constructor selection; the factory passes it explicitly.
        services.AddSingleton<ValidationMode>(sp => new ValidationMode(
            sp.GetRequiredService<PersistenceFeatureFlags>(),
            sp.GetService<IValidationStrategy>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ValidationMode>>()));

        return services;
    }


    /// <summary>
    /// Adds validation mode infrastructure for migration validation (V14.4.3 Phase 3).
    /// Registers <see cref="IDbContextFactory{TContext}"/> (via TryAdd to avoid conflicts),
    /// <see cref="MigrationValidationStrategy{TContext}"/>, and <see cref="ValidationMode"/>.
    /// Must be called after <see cref="AddCompiledQueriesPersistence"/>.
    /// </summary>
    public static IServiceCollection AddValidationMode<TContext>(
        this IServiceCollection services,
        IConfiguration? configuration = null)
        where TContext : DbContext
    {
        // REL-010: read the flags from the registered instance; never build a provider at registration time.
        var flags = services
            .LastOrDefault(d => d.ServiceType == typeof(PersistenceFeatureFlags))
            ?.ImplementationInstance as PersistenceFeatureFlags
            ?? throw new InvalidOperationException(
                "PersistenceFeatureFlags is not registered. Call AddCompiledQueriesPersistence() before AddValidationMode<TContext>().");

        if (!flags.EnableValidationMode)
            return services;

        // V14.4.3 D7 Fix: TryAdd to prevent double registration if consumer already registers their factory.
        // Use AddDbContextFactory which registers IDbContextFactory<TContext> properly.
        // TryAdd ensures we don't override an existing registration (e.g., AddPooledDbContextFactory).
        if (!services.Any(d => d.ServiceType == typeof(IDbContextFactory<TContext>)))
        {
            services.AddDbContextFactory<TContext>();
        }

        services.AddSingleton<IValidationStrategy>(sp =>
            new MigrationValidationStrategy<TContext>(
                sp.GetRequiredService<IDbContextFactory<TContext>>(),
                sp.GetRequiredService<IResultComparerFactory>(),
                sp,
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<MigrationValidationStrategy<TContext>>>(),
                flags.FailOnValidationMismatch));

        return services;
    }

    /// <summary>
    /// Registers the EF Core context and its unit of work, and returns the builder that registers the
    /// repositories of this context. Query infrastructure stays a separate
    /// <see cref="AddCompiledQueriesPersistence"/> call.
    /// </summary>
    /// <typeparam name="TContext">The type of the database context.</typeparam>
    /// <param name="services">The service collection to add services to.</param>
    /// <param name="options">Configures the context; the connection string is checked when the host starts.</param>
    /// <returns>The builder for the repositories of <typeparamref name="TContext"/>.</returns>
    public static EfPersistenceBuilder<TContext> AddEfPersistence<TContext>(
        this IServiceCollection services,
        Action<DbContextOptionsBuilder> options)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        // REL-052: singleton options so that AddValidationMode's singleton IDbContextFactory<TContext>
        // composes in either registration order; the options action runs once and must not use scoped services.
        services.AddDbContext<TContext>(
            options,
            contextLifetime: ServiceLifetime.Scoped,
            optionsLifetime: ServiceLifetime.Singleton);
        services.TryAddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>();

        services.AddOptions<EfContextStartupCheck<TContext>>().ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                Microsoft.Extensions.Options.IValidateOptions<EfContextStartupCheck<TContext>>,
                EfContextStartupValidator<TContext>>());

        return new EfPersistenceBuilder<TContext>(services);
    }

    /// <summary>
    /// Adds EntityFramework persistence services to the specified IServiceCollection.
    /// This method registers the UnitOfWork and repository implementations for the specified DbContext type.
    /// </summary>
    /// <typeparam name="TContext">The type of the database context.</typeparam>
    /// <param name="services">The service collection to add services to.</param>
    /// <param name="options">Optional configuration for the database context.</param>
    /// <returns>The modified service collection.</returns>
    [Obsolete(AddUnifiedPersistenceMigration, error: true)]
    public static IServiceCollection AddUnifiedPersistence<TContext>(
        this IServiceCollection services,
        Action<DbContextOptionsBuilder>? options = null)
        where TContext : DbContext
    {
        if (options is not null)
            services.AddDbContext<TContext>(options);

        services.AddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>();
        services.AddScoped(typeof(IRepository<,>), typeof(EFRepository<,,>));

        return services;
    }

    /// <summary>
    /// Adds read-only EntityFramework persistence services to the specified IServiceCollection.
    /// This method registers the UnitOfWork and read-only repository implementations for the specified DbContext type.
    /// </summary>
    /// <typeparam name="TContext">The type of the DbContext.</typeparam>
    /// <param name="services">The IServiceCollection to add the services to.</param>
    /// <param name="options">Optional configuration for the DbContext.</param>
    /// <returns>The modified IServiceCollection.</returns>
    [Obsolete(AddReadOnlyPersistenceMigration, error: true)]
    public static IServiceCollection AddReadOnlyPersistence<TContext>(
        this IServiceCollection services,
        Action<DbContextOptionsBuilder>? options = null)
        where TContext : DbContext
    {
        if (options is not null)
            services.AddDbContext<TContext>(options);

        services.AddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>();
        services.AddScoped(typeof(IReadRepository<,>), typeof(ReadEFRepository<,,>));

        return services;
    }

    /// <summary>
    /// Adds write-only EntityFramework persistence services to the specified IServiceCollection.
    /// This method registers the UnitOfWork and write-only repository implementations for the specified DbContext type.
    /// </summary>
    /// <typeparam name="TContext">The type of the DbContext.</typeparam>
    /// <param name="services">The IServiceCollection to add the services to.</param>
    /// <param name="options">Optional configuration for the DbContext.</param>
    /// <returns>The modified IServiceCollection.</returns>
    [Obsolete(AddWritePersistenceMigration, error: true)]
    public static IServiceCollection AddWritePersistence<TContext>(
        this IServiceCollection services,
        Action<DbContextOptionsBuilder>? options = null)
        where TContext : DbContext
    {
        if (options is not null)
            services.AddDbContext<TContext>(options);

        services.AddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>();
        services.AddScoped(typeof(IWriteRepository<,>), typeof(WriteEFRepository<,,>));

        return services;
    }

    /// <summary>
    /// Adds a tracked DbContext to the specified IServiceCollection.
    /// This method registers the DbContext and ensures that it is tracked by the IDbContextAccessor
    /// for use in transactions and unit of work patterns.
    /// </summary>
    /// <typeparam name="TContext">The type of the database context.</typeparam>
    /// <param name="services">The service collection to add services to.</param>
    /// <param name="options">Configuration for the database context.</param>
    /// <returns>The modified service collection.</returns>
    [Obsolete(AddTrackedDbContextMigration, error: true)]
    public static IServiceCollection AddTrackedDbContext<TContext>(
        this IServiceCollection services,
        Action<DbContextOptionsBuilder> options)
        where TContext : DbContext
        => services.AddDbContext<TContext>(options)
                   .AddScoped(provider =>
                   {
                        var accessor = provider.GetRequiredService<IDbContextAccessor>();
                        return accessor.GetOrAdd<TContext>();
                   });

    /// <summary>
    /// Adds a multi-context unit of work implementation to the specified IServiceCollection.
    /// This method registers repositories and the MultiContextUnitOfWork, which allows for managing transactions across
    /// multiple DbContexts using the IDbContextAccessor to access the registered contexts.
    /// </summary>
    /// <param name="services">The service collection to add services to.</param>
    /// <returns>The modified service collection.</returns>
    [Obsolete(AddMultiContextUnitOfWorkMigration, error: true)]
    public static IServiceCollection AddMultiContextUnitOfWork(this IServiceCollection services)
        => services.AddScoped<ITransactionalEFUnitOfWork, MultiContextUnitOfWork>()
                   .AddScoped(typeof(IRepository<,>), typeof(EFRepository<,,>))
                   .AddScoped(typeof(IReadRepository<,>), typeof(ReadEFRepository<,,>))
                   .AddScoped(typeof(IWriteRepository<,>), typeof(WriteEFRepository<,,>));

    /// <summary>
    /// Adds the query circuit breaker to the evaluator pipeline.
    /// When the circuit is open, queries fail fast with <see cref="CircuitOpenException"/>
    /// instead of attempting a database call.
    ///
    /// Must be called after <see cref="AddCompiledQueriesPersistence"/> so that
    /// <see cref="ISpecificationEvaluator"/> is already registered.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="failureThreshold">Consecutive failures before the circuit opens. Default: 5.</param>
    /// <param name="openDuration">How long the circuit stays open. Default: 30 s.</param>
    /// <returns>The modified service collection.</returns>
    public static IServiceCollection AddQueryResiliency(
        this IServiceCollection services,
        int failureThreshold = 5,
        TimeSpan? openDuration = null)
    {
        services.AddSingleton<IQueryCircuitBreaker>(sp =>
            new QueryCircuitBreaker(
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<QueryCircuitBreaker>>(),
                failureThreshold,
                openDuration));

        // Override the unkeyed ISpecificationEvaluator with the circuit-breaker decorator.
        // The inner evaluator is resolved via the keyed registration set by AddCompiledQueriesPersistence.
        // In .NET DI, the LAST registration wins for unkeyed GetRequiredService<T> lookups.
        services.AddScoped<ISpecificationEvaluator>(sp =>
            new CircuitBreakerSpecificationEvaluator(
                sp.GetRequiredKeyedService<ISpecificationEvaluator>("dsr.persistence.core"),
                sp.GetRequiredService<IQueryCircuitBreaker>(),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<CircuitBreakerSpecificationEvaluator>>()));

        return services;
    }

    /// <summary>
    /// Adds continuous persistence verification background jobs (Plan v6, §1).
    /// Jobs run on independent timers and emit metrics and structured log events.
    /// All jobs are read-only and have zero impact on production write paths.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Optional callback to override verification options.</param>
    /// <returns>The modified service collection.</returns>
    public static IServiceCollection AddPersistenceVerification(
        this IServiceCollection services,
        Action<PersistenceVerificationOptions>? configure = null)
    {
        var options = new PersistenceVerificationOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);

        if (options.EnableCacheValidator)
            services.AddSingleton<IPersistenceVerificationJob, CacheEfficiencyVerifier>();

        services.AddHostedService<PersistenceVerificationHostedService>();

        return services;
    }

    /// <summary>
    /// Adds compiled query warmup service that preloads known specifications
    /// into the compiled query cache at application startup.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Optional callback to configure warmup options.</param>
    /// <returns>The modified service collection.</returns>
    public static IServiceCollection AddCompiledQueryWarmup(
        this IServiceCollection services,
        Action<CompiledQueryWarmupOptions>? configure = null)
    {
        var options = new CompiledQueryWarmupOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);
        services.AddHostedService<CompiledQueryWarmupService>();
        return services;
    }

    private static PersistenceFeatureFlags ReadFeatureFlags(IConfiguration? configuration)
    {
        var flags = new PersistenceFeatureFlags();
        if (configuration is null) return flags;

        var section = configuration.GetSection("FeatureFlags:Persistence");
        if (!section.Exists()) return flags;

        foreach (var child in section.GetChildren())
        {
            switch (child.Key)
            {
                case "UseBoundedCache":
                    if (bool.TryParse(child.Value, out var useBoundedCache))
                        flags.UseBoundedCache = useBoundedCache;
                    break;
                case "EnableCanonicalCacheKeys":
                    if (bool.TryParse(child.Value, out var enableCanonical))
                        flags.EnableCanonicalCacheKeys = enableCanonical;
                    break;
                case "UseNewSpecificationEvaluator":
                    if (bool.TryParse(child.Value, out var useNewEval))
                        flags.UseNewSpecificationEvaluator = useNewEval;
                    break;
                case "EnforceSpecCardinality":
                    if (bool.TryParse(child.Value, out var enforceCard))
                        flags.EnforceSpecCardinality = enforceCard;
                    break;
                case "ShadowModeEnabled":
                    if (bool.TryParse(child.Value, out var shadowEnabled))
                        flags.ShadowModeEnabled = shadowEnabled;
                    break;
                case "ShadowSampleRate":
                    if (double.TryParse(child.Value, out var rate))
                        flags.ShadowSampleRate = rate;
                    break;
                case "EnableValidationMode":
                    if (bool.TryParse(child.Value, out var enableValidation))
                        flags.EnableValidationMode = enableValidation;
                    break;
                case "FailOnValidationMismatch":
                    if (bool.TryParse(child.Value, out var failOnMismatch))
                        flags.FailOnValidationMismatch = failOnMismatch;
                    break;
            }
        }

        return flags;
    }
}
