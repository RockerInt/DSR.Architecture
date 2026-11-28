// Dsr.Architecture.Infrastructure.Caching/DependencyInjection.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using Dsr.Architecture.Infrastructure.Caching.Core;
using Dsr.Architecture.Infrastructure.Caching.Distributed;
using Dsr.Architecture.Infrastructure.Caching.MultiLayer;
using Dsr.Architecture.Infrastructure.Caching.Providers.Memory;
using Dsr.Architecture.Infrastructure.Caching.Resilience;
using Dsr.Architecture.Infrastructure.Caching.Services;
using Dsr.Architecture.Infrastructure.Caching.Warming;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Infrastructure.Caching.Integration;
using Dsr.Architecture.Infrastructure.Caching.Observability;
using Dsr.Architecture.Infrastructure.Caching.Observability.HealthChecks;
using Dsr.Architecture.Persistence.Abstractions;
using Microsoft.Extensions.Hosting;

namespace Dsr.Architecture.Infrastructure.Caching;

/// <summary>
/// Static class for dependency injection of caching services. This class provides an extension method to register the caching infrastructure,
/// including the Redis cache implementation of the ICacheService interface.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds caching services to the specified <see cref="IServiceCollection"/>.
    /// This method configures the Redis cache using the connection string from the application configuration and registers the <see cref="ICacheService"/> implementation.
    /// Is necesary to have the Redis connection string defined in the configuration (e.g., appsettings.json) under "ConnectionStrings:RedisConnection" for this to work properly.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The service collection with caching services registered.</returns>
    public static IServiceCollection AddCachingInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        return services.AddCachingInfrastructure(options =>
        {
            options.ConfigureRedis(configuration);
        });
    }

    /// <summary>
    /// Adds caching services to the specified <see cref="IServiceCollection"/> with configurable options.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configureOptions">Action to configure caching options.</param>
    /// <returns>The service collection with caching services registered.</returns>
    public static IServiceCollection AddCachingInfrastructure(
        this IServiceCollection services,
        Action<CachingInfrastructureOptions> configureOptions)
    {
        var options = new CachingInfrastructureOptions();
        configureOptions(options);

        // Register IDistributedCache (Redis)
        services.AddStackExchangeRedisCache(redisOptions =>
        {
            redisOptions.Configuration = options.RedisConnectionString;
            redisOptions.InstanceName = options.InstanceName;
        });

        // Register core abstractions
        services.AddSingleton<ICacheProfileManager, CacheProfileManager>();
        services.AddSingleton<ICacheVersionProvider, CacheVersionProvider>();
        services.AddSingleton<ICacheKeyStrategy, CacheKeyStrategy>();

        // Register options
        services.Configure<CacheVersionOptions>(opt =>
        {
            opt.Source = options.VersionOptions.Source;
            opt.ManualVersion = options.VersionOptions.ManualVersion;
            opt.VersionFormat = options.VersionOptions.VersionFormat;
            opt.UseDistributedVersion = options.VersionOptions.UseDistributedVersion;
            opt.DistributedVersionKey = options.VersionOptions.DistributedVersionKey;
            opt.KeyPrefix = options.VersionOptions.KeyPrefix;
            opt.KeySeparator = options.VersionOptions.KeySeparator;
        });

        // Distributed invalidation bus (Phase 3)
        if (options.EnableDistributedInvalidation && options.Provider != CacheProvider.Memory)
        {
            services.AddSingleton<ICacheInvalidationBus>(sp =>
                new RedisInvalidationBus(
                    sp.GetRequiredService<IDistributedCache>(),
                    options.InstanceName,
                    sp.GetService<Microsoft.Extensions.Logging.ILogger<RedisInvalidationBus>>()));

            services.AddHostedService(sp =>
                new InvalidationCoordinator(
                    sp.GetRequiredService<ICacheInvalidationBus>(),
                    sp.GetRequiredService<IDistributedCache>(),
                    options.InstanceName,
                    logger: sp.GetService<Microsoft.Extensions.Logging.ILogger<InvalidationCoordinator>>()));
        }

        // Fault tolerance & resilience (Phase 4)
        if (options.EnableResilience)
        {
            services.AddMemoryCache();
            services.Configure<CacheResilienceOptions>(opt =>
            {
                opt.EnableCircuitBreaker = options.ResilienceOptions.EnableCircuitBreaker;
                opt.FailureThreshold = options.ResilienceOptions.FailureThreshold;
                opt.CircuitBreakDuration = options.ResilienceOptions.CircuitBreakDuration;
                opt.RecoveryThreshold = options.ResilienceOptions.RecoveryThreshold;
                opt.EnableRetry = options.ResilienceOptions.EnableRetry;
                opt.MaxRetryAttempts = options.ResilienceOptions.MaxRetryAttempts;
                opt.RetryInitialDelay = options.ResilienceOptions.RetryInitialDelay;
                opt.RetryJitterFactor = options.ResilienceOptions.RetryJitterFactor;
                opt.EnableMemoryFallback = options.ResilienceOptions.EnableMemoryFallback;
                opt.EnableFactoryFallback = options.ResilienceOptions.EnableFactoryFallback;
                opt.OperationTimeout = options.ResilienceOptions.OperationTimeout;
            });

            services.AddSingleton<ICacheResiliencePolicy, CompositeResiliencePolicy>();
        }

        // Register provider-specific services based on provider type
        switch (options.Provider)
        {
            case CacheProvider.Memory:
                RegisterMemoryCache(services, options);
                break;

            case CacheProvider.MultiLayer:
                RegisterMultiLayerCache(services, options);
                break;

            case CacheProvider.Redis:
            default:
                RegisterRedisCache(services, options);
                break;
        }

        // Cache warming (Phase 5)
        if (options.EnableCacheWarming)
        {
            services.AddSingleton<ICacheWarmer, CacheWarmer>();

            // Register scheduled entries if any (consumed by ScheduledWarmer)
            services.AddHostedService<ScheduledWarmer>();
        }

        // Observability (Phase 6)
        services.AddSingleton<ICacheMetrics, CacheMetrics>();

        return services;
    }

    /// <summary>
    /// Registers cached <see cref="IReadRepository{TId,TAggregate}"/> decorators for a specific aggregate type.
    /// The decorator wraps the registered <see cref="IReadRepository{TId,TAggregate}"/> with caching,
    /// resilience (circuit breaker, retry, fallback), and OpenTelemetry tracing support.
    /// </summary>
    /// <remarks>
    /// The underlying <see cref="IReadRepository{TId,TAggregate}"/> must already be registered in the service collection
    /// before calling this method. This method replaces the existing registration with a decorator factory.
    /// </remarks>
    /// <typeparam name="TId">The type of the aggregate's identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate. Must implement <see cref="IAggregateRoot{TId}"/>.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection with the cached read repository registered.</returns>
    public static IServiceCollection AddCachedReadRepository<TId, TAggregate>(this IServiceCollection services)
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : class, IAggregateRoot<TId>
    {
        // Capture the existing registration so we can wrap it.
        // Remove the original descriptor and add a factory that creates the decorator with the inner repository.
        var descriptor = services.FirstOrDefault(d => d.ServiceType == typeof(IReadRepository<TId, TAggregate>))
            ?? throw new InvalidOperationException(
                $"No IReadRepository<{typeof(TId).Name}, {typeof(TAggregate).Name}> is registered. " +
                "Register the concrete repository before calling AddCachedReadRepository.");

        services.Remove(descriptor);

        services.AddScoped(typeof(IReadRepository<TId, TAggregate>), sp =>
        {
            // Resolve the inner repository
            IReadRepository<TId, TAggregate>? inner = null;
            if (descriptor.ImplementationType != null)
                inner = (IReadRepository<TId, TAggregate>)ActivatorUtilities.CreateInstance(sp, descriptor.ImplementationType);
            else if (descriptor.ImplementationFactory != null)
                inner = (IReadRepository<TId, TAggregate>)descriptor.ImplementationFactory(sp)!;

            // Resolve decorator dependencies
            var cacheService = sp.GetRequiredService<ICacheService>();
            var keyStrategy = sp.GetRequiredService<ICacheKeyStrategy>();
            var profileManager = sp.GetRequiredService<ICacheProfileManager>();
            var resilience = sp.GetService<ICacheResiliencePolicy>();
            var metrics = sp.GetService<ICacheMetrics>();

            return ActivatorUtilities.CreateInstance<CachedReadRepositoryDecorator<TId, TAggregate>>(
                sp, inner!, cacheService, keyStrategy, profileManager, resilience!, metrics!);
        });

        return services;
    }

    private static void RegisterMemoryCache(IServiceCollection services, CachingInfrastructureOptions options)
    {
        services.Configure<MemoryCacheOptions>(opt =>
        {
            opt.SizeLimit = options.MemoryCacheOptions.SizeLimit;
            opt.UseSizeLimit = options.MemoryCacheOptions.UseSizeLimit;
            opt.ExpirationScanFrequency = options.MemoryCacheOptions.ExpirationScanFrequency;
            opt.CompactionPercentage = options.MemoryCacheOptions.CompactionPercentage;
        });

        services.AddSingleton<IMemoryCacheService, MemoryCacheService>();
        services.AddTransient<ICacheService, RedisCacheService>();
    }

    private static void RegisterMultiLayerCache(IServiceCollection services, CachingInfrastructureOptions options)
    {
        // Register memory cache for L1
        services.Configure<MemoryCacheOptions>(opt =>
        {
            opt.SizeLimit = options.MemoryCacheOptions.SizeLimit;
            opt.UseSizeLimit = options.MemoryCacheOptions.UseSizeLimit;
            opt.ExpirationScanFrequency = options.MemoryCacheOptions.ExpirationScanFrequency;
            opt.CompactionPercentage = options.MemoryCacheOptions.CompactionPercentage;
        });

        services.AddSingleton<IMemoryCacheService, MemoryCacheService>();

        // Register multi-layer configuration
        services.Configure<MultiLayerConfiguration>(opt =>
        {
            opt.EnableL1 = options.MultiLayerOptions.EnableL1;
            opt.EnableL2 = options.MultiLayerOptions.EnableL2;
            opt.RepopulateL1OnL2Hit = options.MultiLayerOptions.RepopulateL1OnL2Hit;
            opt.WriteThrough = options.MultiLayerOptions.WriteThrough;
            opt.SynchronousReplication = options.MultiLayerOptions.SynchronousReplication;
            opt.DefaultL1Expiration = options.MultiLayerOptions.DefaultL1Expiration;
            opt.DefaultL2Expiration = options.MultiLayerOptions.DefaultL2Expiration;
            opt.MaxL1Size = options.MultiLayerOptions.MaxL1Size;
            opt.EnableL1SizeMonitoring = options.MultiLayerOptions.EnableL1SizeMonitoring;
            opt.L1SizeThreshold = options.MultiLayerOptions.L1SizeThreshold;
            opt.L1RepopulationDelay = options.MultiLayerOptions.L1RepopulationDelay;
        });

        // Register multi-layer cache coordinator
        services.AddSingleton<IMultiLayerCache, MultiLayerCacheCoordinator>();

        // Register distributed cache service for multi-layer coordinator's L2 dependency
        // Note: MultiLayerCacheCoordinator is the IMultiLayerCache; RedisCacheService serves as ICacheService for invalidation
        services.AddTransient<ICacheService, RedisCacheService>();
    }

    private static void RegisterRedisCache(IServiceCollection services, CachingInfrastructureOptions options)
    {
        if (options.EnableDistributedInvalidation)
        {
            services.AddTransient<ICacheService>(sp =>
                new RedisCacheService(
                    sp.GetRequiredService<IDistributedCache>(),
                    sp.GetRequiredService<ICacheVersionProvider>(),
                    sp.GetService<ICacheInvalidationBus>(),
                    options.InstanceName,
                    sp.GetService<Microsoft.Extensions.Logging.ILogger<RedisCacheService>>()));
        }
        else
        {
            services.AddTransient<ICacheService>(sp =>
                new RedisCacheService(
                    sp.GetRequiredService<IDistributedCache>(),
                    sp.GetRequiredService<ICacheVersionProvider>(),
                    instanceId: options.InstanceName,
                    logger: sp.GetService<Microsoft.Extensions.Logging.ILogger<RedisCacheService>>()));
        }
    }

    /// <summary>
    /// Adds caching services to the specified <see cref="IServiceCollection"/> with minimal configuration.
    /// Uses Redis as the distributed cache provider.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="redisConnectionString">The Redis connection string.</param>
    /// <param name="instanceName">Optional instance name prefix for cache keys.</param>
    /// <returns>The service collection with caching services registered.</returns>
    public static IServiceCollection AddCachingInfrastructure(
        this IServiceCollection services,
        string redisConnectionString,
        string? instanceName = null)
    {
        return services.AddCachingInfrastructure(options =>
        {
            options.RedisConnectionString = redisConnectionString;
            if (!string.IsNullOrEmpty(instanceName))
            {
                options.InstanceName = instanceName;
            }
        });
    }
}

/// <summary>
/// Configuration options for caching infrastructure.
/// </summary>
public class CachingInfrastructureOptions
{
    /// <summary>
    /// The Redis connection string.
    /// </summary>
    public string RedisConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// The instance name prefix for cache keys.
    /// </summary>
    public string InstanceName { get; set; } = "DsrInstance_";

    /// <summary>
    /// Cache version options.
    /// </summary>
    public CacheVersionOptions VersionOptions { get; set; } = new();

    /// <summary>
    /// Multi-layer cache configuration.
    /// </summary>
    public MultiLayerConfiguration MultiLayerOptions { get; set; } = new();

    /// <summary>
    /// Memory cache options.
    /// </summary>
    public MemoryCacheOptions MemoryCacheOptions { get; set; } = new();

    /// <summary>
    /// Resilience options for fault tolerance.
    /// </summary>
    public CacheResilienceOptions ResilienceOptions { get; set; } = new();

    /// <summary>
    /// Gets or sets the cache provider type.
    /// </summary>
    public CacheProvider Provider { get; set; } = CacheProvider.Redis;

    /// <summary>
    /// Gets or sets whether distributed invalidation is enabled.
    /// </summary>
    public bool EnableDistributedInvalidation { get; set; }

    /// <summary>
    /// Gets or sets whether resilience features are enabled.
    /// </summary>
    public bool EnableResilience { get; set; } = true;

    /// <summary>
    /// Gets or sets whether cache warming is enabled.
    /// </summary>
    public bool EnableCacheWarming { get; set; }

    /// <summary>
    /// Configures Redis options from application configuration.
    /// </summary>
    /// <param name="configuration">The application configuration.</param>
    public void ConfigureRedis(IConfiguration configuration)
    {
        RedisConnectionString = configuration.GetConnectionString("RedisConnection")
            ?? configuration.GetConnectionString("Redis")
            ?? throw new InvalidOperationException(
                "Redis connection string not found. Please configure 'RedisConnection' or 'Redis' connection string.");
    }
}

/// <summary>
/// Cache provider type.
/// </summary>
public enum CacheProvider
{
    /// <summary>
    /// Redis only (distributed cache).
    /// </summary>
    Redis,

    /// <summary>
    /// Memory only (in-process cache).
    /// </summary>
    Memory,

    /// <summary>
    /// Multi-layer (Memory + Redis).
    /// </summary>
    MultiLayer
}

