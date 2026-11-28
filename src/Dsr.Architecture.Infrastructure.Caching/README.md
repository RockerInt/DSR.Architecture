# Dsr.Architecture.Infrastructure.Caching

![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Infrastructure.Caching?style=flat-square)

A **distributed, observable, self-healing, production-grade caching platform** designed for the DSR.Architecture framework. Implements Netflix/Uber-style distributed caching with Clean Architecture, DDD, and Specification pattern integration.

## Features

- **Multi-Layer Caching** — L1 (Memory) + L2 (Redis) coordination with configurable expiration per layer, repopulate-on-hit, and write-through/write-behind modes
- **Specification Pattern Integration** — cache is opt-in via `ICacheableSpecification`; no manual cache key management needed
- **Distributed Invalidation** — Redis Pub/Sub for cross-instance cache invalidation; all instances stay in sync
- **Cache Versioning** — deployment-safe invalidation; bump the version and all stale caches become unreachable instantly
- **Fault Tolerance** — circuit breaker, retry with exponential backoff, and fallback mechanisms (memory cache → factory fallback)
- **Cache Warming** — startup warming and scheduled background warming with priority ordering (Critical > High > Normal > Low)
- **Observability** — OpenTelemetry metrics (counters, gauges, histograms) and distributed tracing via `ActivitySource`
- **Profile Manager** — reusable named profiles (`ShortLived`, `Aggressive`, `Analytics`, `NoCache`, `MemoryOnly`, `DistributedOnly`) with fluent configuration
- **Repository Decorator** — `CachedReadRepositoryDecorator` wraps any `IReadRepository` transparently with caching, resilience, and telemetry

## Installation

```bash
dotnet add package Dsr.Architecture.Infrastructure.Caching
```

## Usage

### Basic Configuration

```csharp
// Program.cs — minimal setup
services.AddCachingInfrastructure(Configuration);

// Or with full options
services.AddCachingInfrastructure(options =>
{
    options.Provider = CacheProvider.MultiLayer;  // Memory + Redis
    options.RedisConnectionString = "localhost:6379";
    options.EnableDistributedInvalidation = true;
    options.EnableResilience = true;
    options.EnableCacheWarming = true;

    options.DefaultL1Expiration = TimeSpan.FromMinutes(5);
    options.DefaultL2Expiration = TimeSpan.FromMinutes(30);
    options.InstanceName = "MyApp";
});
```

### Cacheable Specification

```csharp
public class ActiveOrdersByCustomerSpecification
    : CacheableSpecification<int, Order>
{
    private readonly int _customerId;

    public ActiveOrdersByCustomerSpecification(int customerId)
    {
        _customerId = customerId;
        Where(o => o.CustomerId == customerId && o.Status == OrderStatus.Active);
        OrderByDescending(o => o.CreatedAt);
    }

    // Use a built-in profile
    public override string? ProfileName => CacheProfiles.Analytics.Name;
}

// Or configure directly
public override CachePolicy CachePolicy => new()
{
    L1Expiration = TimeSpan.FromMinutes(5),
    L2Expiration = TimeSpan.FromMinutes(30),
    EnableRefreshAhead = true,
};
```

### Cached Repository Registration

```csharp
// Register the inner repository first, then decorate it
services.AddScoped<IReadRepository<int, Order>, OrderRepository>();
services.AddCachedReadRepository<int, Order>();
```

### Distributed Invalidation

```csharp
// In a service, inject the InvalidationCoordinator
public class OrderService
{
    private readonly InvalidationCoordinator _invalidator;

    public async Task<Result<Order>> CreateOrderAsync(Order order)
    {
        var result = await _orderRepository.AddAsync(order);
        if (result.IsSuccess)
        {
            // Invalidates all Order cache entries across all instances via Redis Pub/Sub
            await _invalidator.InvalidateAggregateAsync<int, Order>();
        }
        return result;
    }
}
```

### Cache Warming on Startup

```csharp
public class StartupCacheWarming : IHostedService
{
    private readonly ICacheWarmer _warmer;

    public async Task StartAsync(CancellationToken ct)
    {
        await _warmer.WarmAsync(new[]
        {
            new WarmEntry
            {
                Id = "featured-products",
                Key = "Product:Featured",
                Factory = async () => await LoadFeaturedProducts(),
                Policy = CacheProfiles.Aggressive.ToPolicy(),
                Priority = WarmPriority.Critical,
            }
        }, ct);
    }
}
```

## Cache Provider Configuration

| Provider | Description |
|----------|-------------|
| `CacheProvider.Redis` | Distributed-only (Redis) |
| `CacheProvider.Memory` | In-memory only (`IMemoryCache`) |
| `CacheProvider.MultiLayer` | L1 Memory + L2 Redis with coordination |

## Built-in Cache Profiles

| Profile | L1 | L2 | Use Case |
|---------|----|-------|----------|
| `ShortLived` | 1min | 5min | User sessions, real-time data |
| `Aggressive` | 10min | 1hr | Reference data, lookups |
| `Analytics` | 30min | 2hr | Aggregations, reports (refresh-ahead) |
| `NoCache` | off | off | Bypass caching entirely |
| `MemoryOnly` | 10min | off | Instance-local data |
| `DistributedOnly` | off | 30min | Shared data across instances |

## Architecture

```
┌───────────────────── Application Layer ─────────────────────┐
│  ICacheableSpecification (enables caching on specifications)│
└─────────────────────────────┬───────────────────────────────┘
                              ▼
┌───────────────── Infrastructure Layer ──────────────────────┐
│  ┌───────────┐ ┌────────────┐ ┌─────────────┐ ┌──────────┐ │
│  │ICacheService│ │ICacheKeyStrategy│ │CacheCoordinator│ │CacheVersion│ │
│  │CacheProfileMgr│ │ICacheWarmer│ │ICacheResilience│ │ICacheMetrics│ │
│  └───────────┘ └────────────┘ └─────────────┘ └──────────┘ │
│                                                             │
│  ┌─────────────── Multi-Layer Coordination ───────────────┐ │
│  │  MemoryCacheService (L1)  ◄──►  RedisCacheService (L2)│ │
│  └────────────────────────────────────────────────────────┘ │
│                                                             │
│  ┌────────── Distributed Layer ─────────────────────────────┐ │
│  │  RedisInvalidationBus (Pub/Sub) + InvalidationCoordinator│ │
│  └──────────────────────────────────────────────────────────┘ │
│                                                             │
│  ┌────────── Observability ─────────────────────────────────┐ │
│  │  CacheTelemetry (OpenTelemetry) + CacheHealthCheck         │
│  └──────────────────────────────────────────────────────────┘ │
│                                                             │
│  ┌────────── Repository Integration ────────────────────────┐ │
│  │  CachedReadRepositoryDecorator<TId, TAggregate>           │
│  └──────────────────────────────────────────────────────────┘ │
└────────────────────────────────────────────────────────────────┘
```

## Dependencies

- `Dsr.Architecture.Domain`
- `Dsr.Architecture.Domain.Specifications`
- `Dsr.Architecture.Persistence.Abstractions`
- `Microsoft.Extensions.Caching.StackExchangeRedis`
- `Microsoft.Extensions.Caching.Memory`
- `System.Diagnostics.DiagnosticSource`

## Contributing

Contributions are welcome! Please submit issues or pull requests via [GitHub](https://github.com/RockerInt/DSR.Architecture).

## License

This project is licensed under the MIT License. See the [LICENSE](https://github.com/RockerInt/DSR.Architecture/LICENSE) for details.

## Authors

- Jonathan Jimenez

## Tags

caching, redis, distributed-cache, multi-layer, resilience, opentelemetry, cache-warming, repository-pattern, specification-pattern, dsr-architecture
