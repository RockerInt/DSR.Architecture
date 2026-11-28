# Phase 4: Fault Tolerance & Resilience

## Executive Summary
Fault tolerance and resilience for DSR.Architecture caching infrastructure. Provides graceful degradation, circuit breaking, retry with exponential backoff, and fallback mechanisms.

---

## Files Created

### Abstractions
- `Abstractions/ICacheResiliencePolicy.cs` - Core resilience interface with `ExecuteAsync<T>`, circuit state, success/failure tracking
- `Abstractions/Models/CacheResilienceOptions.cs` - Configuration options for circuit breaker, retry, fallback, and timeout

### Resilience Implementations
- `Resilience/CircuitBreakerPolicy.cs` - Circuit breaker with Closed/Open/HalfOpen states, configurable failure threshold, break duration, and recovery threshold
- `Resilience/RetryPolicy.cs` - Retry with exponential backoff and jitter (prevents thundering herd)
- `Resilience/FallbackPolicy.cs` - Two-tier fallback: local memory cache → factory function
- `Resilience/CompositeResiliencePolicy.cs` - Orchestrator combining all policies: circuit breaker → retry → fallback

### Integration
- `DependencyInjection.cs` - Registers `ICacheResiliencePolicy` as `CompositeResiliencePolicy` when `EnableResilience=true`, configures `CacheResilienceOptions`
- `Dsr.Architecture.Infrastructure.Caching.csproj` - Added `Microsoft.Extensions.Caching.Memory` and `Microsoft.Extensions.Hosting.Abstractions` packages
- `CachingInfrastructureOptions` - Added `EnableResilience` flag and `ResilienceOptions` property

---

## Architecture

```
┌─────────────────────────────────────────────────────────────────┐
│                  CompositeResiliencePolicy                       │
│                                                                  │
│  ┌───────────────────┐  ┌──────────────┐  ┌──────────────────┐  │
│  │ CircuitBreaker     │  │ RetryPolicy   │  │ FallbackPolicy    │ │
│  │ - Closed/Open/     │  │ - Exp backoff │  │ - Memory cache    │ │
│  │   HalfOpen         │  │ - Jitter      │  │ - Factory         │ │
│  │ - Break duration   │  │ - Max attempts│  │ - Graceful deg.   │ │
│  └───────────────────┘  └──────────────┘  └──────────────────┘  │
└─────────────────────────────────────────────────────────────────┘
```

### Flow
1. Check circuit breaker — if Open, skip operation and attempt fallback
2. Execute with retry (exponential backoff + jitter) on failure
3. If retries exhausted, attempt memory cache fallback
4. If memory missing, attempt factory fallback
5. Record success/failure to circuit breaker

---

## Configuration

```csharp
options.EnableResilience = true;
options.ResilienceOptions.FailureThreshold = 5;
options.ResilienceOptions.CircuitBreakDuration = TimeSpan.FromMinutes(1);
options.ResilienceOptions.MaxRetryAttempts = 3;
options.ResilienceOptions.RetryInitialDelay = TimeSpan.FromMilliseconds(100);
options.ResilienceOptions.RetryJitterFactor = 0.3;
options.ResilienceOptions.EnableMemoryFallback = true;
options.ResilienceOptions.EnableFactoryFallback = true;
options.ResilienceOptions.OperationTimeout = TimeSpan.FromSeconds(5);</think>
