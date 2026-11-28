# 07 — Cross-Cutting Architecture

## Caching

### Architecture

```mermaid
graph TD
    subgraph "Consumer API"
        ICS["ICacheService"]
        IML["IMultiLayerCache"]
    end

    subgraph "Coordination"
        MLC["MultiLayerCacheCoordinator"]
    end

    subgraph "Layers"
        L1["L1: MemoryCacheService<br/>(IMemoryCache)"]
        L2["L2: RedisCacheService<br/>(IDistributedCache + StackExchange.Redis)"]
    end

    subgraph "Resilience"
        CB["CircuitBreakerPolicy"]
        RT["RetryPolicy"]
        FB["FallbackPolicy"]
        COMP["CompositeResiliencePolicy"]
    end

    subgraph "Observability"
        MET["CacheMetrics<br/>(OpenTelemetry)"]
        TEL["CacheTelemetry<br/>(ActivitySource)"]
        HC["CacheHealthCheck"]
    end

    subgraph "Distribution"
        BUS["ICacheInvalidationBus"]
        REDIS["RedisInvalidationBus<br/>(Pub/Sub)"]
    end

    subgraph "Warming"
        CW["CacheWarmer"]
        SW["ScheduledWarmer<br/>(BackgroundService)"]
    end

    ICS --> MLC
    IML --> MLC
    MLC --> L1
    MLC --> L2
    MLC --> COMP
    COMP --> CB
    COMP --> RT
    COMP --> FB
    MLC --> MET
    MLC --> TEL
    BUS --> REDIS
    CW --> MLC
    SW --> CW
```

### Multi-Layer Flow

**Read (GetOrSet):**
1. Check L1 (memory) → hit? Return immediately
2. Check L2 (Redis) → hit? Repopulate L1, return
3. Execute factory function → store in L1 and L2, return

**Write (Set):**
- Write-through: L1 + L2 synchronously
- Write-behind: L1 immediately, L2 asynchronously (configurable per profile)

**Invalidation:**
- Local: Remove from L1 and L2
- Distributed: Publish via Redis Pub/Sub → all instances remove from L1

### Cache Profiles

Profiles are named, reusable configurations registered via `ICacheProfileManager`:

| Profile | L1 Duration | L2 Duration | Strategy |
|---------|-------------|-------------|----------|
| ShortLived | 2 min | 5 min | Both layers |
| Aggressive | 30 min | 1 hour | Both layers |
| Analytics | 15 min | 30 min | Both layers |
| NoCache | — | — | Bypass |
| MemoryOnly | 5 min | — | L1 only |
| DistributedOnly | — | 10 min | L2 only |

### Cache Versioning

Keys are prefixed with a version string to enable safe deployments:

| Strategy | Source | Example Key |
|----------|--------|-------------|
| Assembly | Assembly version | `v1.0.5:orders:active` |
| GitCommit | Git commit hash | `abc123:orders:active` |
| Manual | Explicit string | `2026Q1:orders:active` |
| Environment | ENV variable | `staging:orders:active` |

### Repository Integration

`CachedReadRepositoryDecorator<TId, TAggregate>` wraps `IReadRepository` with transparent cache-aside:

```csharp
services.AddScoped<IReadRepository<Guid, Order>>(sp =>
    new CachedReadRepositoryDecorator<Guid, Order>(
        sp.GetRequiredService<ReadEFRepository<..., Guid, Order>>(),
        sp.GetRequiredService<IMultiLayerCache>(),
        sp.GetRequiredService<ICacheKeyStrategy>(),
        sp.GetRequiredService<ICacheProfileManager>()
    ));
```

### Resilience Pipeline

```mermaid
graph LR
    REQ["Cache request"] --> FB["FallbackPolicy"]
    FB --> RT["RetryPolicy"]
    RT --> CB["CircuitBreakerPolicy"]
    CB --> CACHE["Actual cache call"]

    CB -->|"Open"| FB
    RT -->|"Transient failure"| RT
    FB -->|"All failed"| FALLBACK["Memory fallback<br/>or factory"]
```

- **Circuit Breaker:** Opens after N failures, recovers after cooldown
- **Retry:** Exponential backoff with jitter (prevents thundering herd)
- **Fallback:** Memory cache or factory function as last resort

### Assessment

**Strengths:**
- Multi-layer coordination is well-designed — L1 repopulation on L2 hits reduces Redis round-trips
- Version-based keys solve cache invalidation on deployments
- Resilience pipeline is composable and correctly ordered
- OpenTelemetry metrics are thorough (hits, misses, per-layer, circuit state, warming)
- Health check integration is production-ready

**Weaknesses:**
- Depends on `Dsr.Architecture.Application` — should be a standalone infrastructure package
- `ICacheService` interface duplication between Application and Caching packages
- `KeyTrackingMemoryCache` maintains a `ConcurrentDictionary<string, byte>` for pattern-based removal — this doubles memory overhead for key storage
- No stampede protection (thundering herd) — concurrent cache misses for the same key all execute the factory

---

## Observability

### EF Core Persistence Observability

| Component | Metric/Trace | Purpose |
|-----------|-------------|---------|
| `CompiledQueryCache` | `CacheStats` (hits, misses, evictions) | Cache efficiency monitoring |
| `QueryCircuitBreaker` | `persistence.circuit_breaker.state` gauge | Circuit state monitoring |
| `ShadowExecutionChannel` | Counters (enqueued, dropped, executed, failed) | Shadow mode health |
| `CacheEfficiencyVerifier` | `persistence.verification.cache.hit_ratio` gauge | Sustained cache degradation alerts |
| `CardinalityTelemetry` | Cardinality usage statistics | Query pattern analysis |
| `LoggingSpecificationExecutor` | Structured logs (cardinality, criteria, includes, elapsed) | Per-query diagnostics |

### Caching Observability

| Component | Instrument | Purpose |
|-----------|-----------|---------|
| `CacheMetrics` | Counter: cache operations by type | Overall cache usage |
| `CacheMetrics` | Counter: hits/misses by layer | Per-layer effectiveness |
| `CacheMetrics` | Histogram: operation duration | Latency tracking |
| `CacheTelemetry` | ActivitySource traces | Distributed tracing integration |
| `CacheHealthCheck` | Health check endpoint | Infrastructure health |

### Assessment

**Strengths:**
- EF Core persistence has deep observability — cache stats, circuit state, shadow metrics
- Caching uses standard OpenTelemetry instruments (counters, histograms, gauges)
- Health checks enable load balancer integration

**Weaknesses:**
- MongoDB resilience metrics are through Polly's built-in telemetry — not custom meters
- Dapper has no observability beyond basic `ILogger` usage
- No unified observability strategy across providers — each does its own thing
- Application layer behaviors log but don't emit metrics to OpenTelemetry

---

## Error Handling

### Framework Error Flow

```mermaid
graph TD
    EX["Exception"] --> EHB["ExceptionHandlingBehavior"]
    EHB --> EP["IErrorPolicy"]
    EP --> DEC["ErrorPolicyDecision"]
    DEC --> RES["Result<T>"]
    DEC --> LOG["Log level decision"]
    DEC --> HTTP["HTTP status suggestion"]
    DEC --> RETRY["Retry eligibility"]
```

### Error Types and Mappings

| Source | Error Type | Result Status | HTTP Code |
|--------|-----------|--------------|-----------|
| Domain validation | `DomainException(Validation)` | Invalid | 400 |
| Business rule | `DomainException(BusinessRule)` | Error | 422 |
| Conflict | `DomainException(Conflict)` | Conflict | 409 |
| Not found | `DomainException(NotFound)` | NotFound | 404 |
| Unauthorized | `DomainException(Unauthorized)` | Unauthorized | 401 |
| Technical | `DomainException(Technical)` | Error | 500 |
| Timeout | `TimeoutException` | Unavailable | 503 |
| Cancellation | `TaskCanceledException` | Unavailable | 503 |
| Unknown | `Exception` | Error | 500 |

### TryCatch Utility

`Dsr.Architecture.TryCatch` provides fluent async exception handling:

```csharp
var result = await new TryCatch<Order>()
    .Try(async () => await repository.GetByIdAsync(id))
    .Catch<NotFoundException>(ex => Result.NotFound())
    .Catch<Exception>(ex => Result.Error(ex.Message))
    .Finally(async () => await cleanup())
    .ExecuteAsync();
```

Used internally by repository implementations for consistent error handling.

### Assessment

**Strengths:**
- `IErrorPolicy` is replaceable — consumers can customize all error transformations
- `ErrorPolicyDecision` carries rich metadata (retry, log level, HTTP code)
- Railway-oriented `Result<T>` prevents unhandled exceptions from reaching consumers

**Weaknesses:**
- `TryCatch` utility has a Newtonsoft.Json dependency for console logging — inappropriate for a core utility
- No structured error codes — error messages are free-form strings
- `DefaultErrorPolicy` detects replays by checking if error code contains "Replay" or "Duplicate" — brittle string matching

---

## REST Client (Infrastructure.Provider)

### Design

```csharp
public interface IClient
{
    Result<TResponse> Get<TResponse>(string url, ...);
    Result<TResponse> Post<TRequest, TResponse>(string url, TRequest body, ...);
    Result<TResponse> Update<TRequest, TResponse>(string url, TRequest body, ...);
    Result<TResponse> Delete<TResponse>(string url, ...);
}
```

`Client` implementation wraps `HttpClient` with `WebUtilities` for JSON serialization and `Result<T>` wrapping.

### Assessment

**Strengths:**
- Consistent `Result<T>` wrapping matches the framework's error handling model
- Header merging (base + per-request) is useful

**Weaknesses:**
- Uses Newtonsoft.Json via `WebUtilities` instead of `System.Text.Json`
- No retry/resilience — consumers must add Polly or similar
- No typed client factory integration (`IHttpClientFactory`)
- `WebUtilities.ConectAsync` has a typo in the method name ("Conect" instead of "Connect")
- Synchronous HTTP calls exist alongside async — sync methods should be removed

---

## Plug-and-Play Assessment

| Concern | Pluggable? | Mechanism | Assessment |
|---------|-----------|-----------|------------|
| Caching | Yes | DI registration | Good — `AddDsrCaching()` |
| Persistence (EF) | Yes | DI registration | Good — `AddUnifiedPersistence<TContext>()` |
| Persistence (Mongo) | Yes | DI registration | Good — `AddUnifiedMongoPersistence<TContext>()` |
| Persistence (Dapper) | Yes | DI registration | Good — `AddUnifiedDapperPersistence<TContext>()` |
| Error Policy | Yes | `TryAdd` pattern | Good — register before framework |
| Validation | Yes | FluentValidation DI | Good — auto-discovered |
| Authorization | Yes | `IUseCaseAuthorizer<T>` | Good — multi-provider |
| Metrics | Yes | `IUseCaseMetrics` | Good — multi-provider |
| Resilience (EF) | Yes | `AddQueryResiliency()` | Good — decorator chain |
| Resilience (Mongo) | Partial | Singleton Polly policy | Fixed configuration |
| Resilience (Dapper) | No | Not implemented | Missing |
| REST Client | Yes | `IClient` | Limited — no factory pattern |
