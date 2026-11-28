# Dsr.Architecture.Infrastructure.Caching - Implementation Plan

## Executive Summary

This document outlines the implementation plan for a **distributed, observable, self-healing, production-grade caching platform** that integrates seamlessly with the existing DSR.Architecture framework, following Clean Architecture, DDD principles, and the Specification pattern.

This system is designed to behave like Netflix/Uber style distributed caching: fully observable, safe across deployments, resilient under failure, and scalable across instances.

---

## Table of Contents

1.  [Architecture Overview](#1-architecture-overview)
2.  [Project Structure](#2-project-structure)
3.  [Core Abstractions](#3-core-abstractions)
4.  [Cache Key Strategy & Versioning](#4-cache-key-strategy--versioning)
5.  [Cache Policy & Profiles](#5-cache-policy--profiles)
6.  [Specification Integration](#6-specification-integration)
7.  [Provider Implementations](#7-provider-implementations)
8.  [Multi-Layer Cache Coordination](#8-multi-layer-cache-coordination)
9.  [Distributed Invalidation](#9-distributed-invalidation)
10. [Fault Tolerance & Resilience](#10-fault-tolerance--resilience)
11. [Cache Warming](#11-cache-warming)
12. [Observability & OpenTelemetry](#12-observability--opentelemetry)
13. [Repository Integration](#13-repository-integration)
14. [Dependency Injection](#14-dependency-injection)
15. [Implementation Phases](#15-implementation-phases)
16. [Usage Examples](#16-usage-examples)

---

## 1. Architecture Overview

### Design Principles

| Principle | Implementation |
| ---------- | --------------- |
| **Opt-in** | Caching is disabled by default; enabled via `ICacheableSpecification` |
| **Transparent** | No manual cache key management; automatic via `ICacheKeyStrategy` |
| **Provider-agnostic** | Core abstractions independent of Redis/Memory implementation |
| **Non-invasive** | Does not modify existing `ISpecification` interface |
| **Distributed-ready** | Pub/Sub invalidation, multi-instance coordination |
| **Observable** | OpenTelemetry integration for tracing and metrics |
| **Resilient** | Graceful degradation, circuit breaker, retry policies |
| **Versioned** | Safe deployments with automatic cache versioning |
| **SOLID** | Single responsibility per component, open for extension |

### Component Diagram

```text
┌─────────────────────────────────────────────────────────────────────────────┐
│                          Application Layer                                   │
│  ┌─────────────────────────────────────────────────────────────────────┐   │
│  │                    ICacheableSpecification                           │   │
│  │              (enables caching on specifications)                      │   │
│  └─────────────────────────────────────────────────────────────────────┘   │
└─────────────────────────────────────────────────────────────────────────────┘
                                    │
                                    ▼
┌─────────────────────────────────────────────────────────────────────────────┐
│                         Infrastructure Layer                                  │
│  ┌───────────────────────────────────────────────────────────────────────┐  │
│  │                     Core Caching Components                             │  │
│  │  ┌───────────────┐ ┌───────────────┐ ┌────────────────┐ ┌───────────┐ │  │
│  │  │ICacheService  │ │ICacheKeyStrategy│ │CacheCoordinator│ │CacheVersion│ │  │
│  │  │               │ │               │ │                │ │Provider   │ │  │
│  │  └───────────────┘ └───────────────┘ └────────────────┘ └───────────┘ │  │
│  │  ┌───────────────┐ ┌───────────────┐ ┌────────────────┐ ┌───────────┐ │  │
│  │  │CacheProfile   │ │ICacheWarmer   │ │ICacheResilience│ │ICacheMetrics│ │  │
│  │  │Manager        │ │               │ │Policy          │ │           │ │  │
│  │  └───────────────┘ └───────────────┘ └────────────────┘ └───────────┘ │  │
│  └───────────────────────────────────────────────────────────────────────┘  │
│                                    │                                         │
│  ┌───────────────────────────────────────────────────────────────────────┐  │
│  │                    Distributed Layer                                    │  │
│  │  ┌───────────────────┐ ┌──────────────────┐ ┌───────────────────────┐ │  │
│  │  │ICacheInvalidationBus│ │MultiLayerCache  │ │InvalidationCoordinator│ │  │
│  │  │                   │ │Coordinator       │ │                       │ │  │
│  │  └───────────────────┘ └──────────────────┘ └───────────────────────┘ │  │
│  └───────────────────────────────────────────────────────────────────────┘  │
│                                    │                                         │
│  ┌───────────────────────────────────────────────────────────────────────┐  │
│  │                    Providers Layer                                      │  │
│  │  ┌─────────────────────┐      ┌───────────────────────────────────┐   │  │
│  │  │   MemoryCache       │      │         RedisCache                 │   │  │
│  │  │   (L1)              │      │         (L2)                       │   │  │
│  │  │   IMemoryCache      │      │   IConnectionMultiplexer            │   │  │
│  │  │   Fast, Local       │      │   Distributed, Shared              │   │  │
│  │  └─────────────────────┘      └───────────────────────────────────┘   │  │
│  └───────────────────────────────────────────────────────────────────────┘  │
│                                    │                                         │
│  ┌───────────────────────────────────────────────────────────────────────┐  │
│  │                    Observability Layer                                  │  │
│  │  ┌───────────────────┐ ┌──────────────────┐ ┌───────────────────────┐ │  │
│  │  │CacheTelemetry     │ │HealthChecks      │ │MetricsExporters       │ │  │
│  │  │(OpenTelemetry)    │ │                  │ │(Prometheus/OTLP)       │ │  │
│  │  └───────────────────┘ └──────────────────┘ └───────────────────────┘ │  │
│  └───────────────────────────────────────────────────────────────────────┘  │
│                                    │                                         │
│  ┌───────────────────────────────────────────────────────────────────────┐  │
│  │                    Repository Integration                               │  │
│  │  (CachedRepositoryDecorator checks ICacheableSpecification)             │  │
│  └───────────────────────────────────────────────────────────────────────┘  │
└─────────────────────────────────────────────────────────────────────────────┘
                                    │
                                    ▼
┌─────────────────────────────────────────────────────────────────────────────┐
│                      Distributed Bus (Redis Pub/Sub)                        │
│  Instance A ── publishes invalidation ──> Instance B ── clears local cache   │
│                              Instance C ── clears local cache                 │
└─────────────────────────────────────────────────────────────────────────────┘
```

---

## 2. Project Structure

```text
src/Dsr.Architecture.Infrastructure.Caching/
│
├── Abstractions/
│   ├── ICacheService.cs                      # Core cache operations
│   ├── ICacheKeyStrategy.cs                   # Key generation strategy
│   ├── ICacheableSpecification.cs             # Marker + policy interface
│   ├── ICacheMetrics.cs                       # Observability interface
│   ├── ICacheInvalidator.cs                   # Pattern-based invalidation
│   ├── ICacheVersionProvider.cs               # Cache versioning interface
│   ├── ICacheInvalidationBus.cs               # Distributed invalidation bus
│   ├── ICacheWarmer.cs                        # Cache warming interface
│   ├── ICacheResiliencePolicy.cs              # Fault tolerance interface
│   ├── ICacheProfileManager.cs                # Cache profiles interface
│   └── Models/
│       ├── CachePolicy.cs                     # Expiration configuration
│       ├── CacheProfile.cs                    # Named cache profile
│       ├── CacheEntry.cs                      # Cache entry wrapper
│       ├── CacheKey.cs                        # Structured key model
│       ├── CacheVersion.cs                    # Version information
│       └── InvalidationMessage.cs             # Distributed invalidation message
│
├── Core/
│   ├── CacheKeyStrategy.cs                    # Default key generation
│   ├── CacheCoordinator.cs                    # Orchestrates multi-layer operations
│   ├── CacheVersionProvider.cs                # Default version management
│   ├── CacheProfileManager.cs                 # Profile management
│   ├── CachedResult.cs                        # Result wrapper
│   └── Extensions/
│       └── SpecificationCacheExtensions.cs    # Extension methods
│
├── Distributed/
│   ├── ICacheInvalidationBus.cs               # Pub/Sub abstraction
│   ├── RedisInvalidationBus.cs                # Redis Pub/Sub implementation
│   ├── InvalidationCoordinator.cs             # Coordinates invalidation
│   └── InvalidationMessageHandler.cs          # Handles received messages
│
├── MultiLayer/
│   ├── IMultiLayerCache.cs                   # L1+L2 cache interface
│   ├── MultiLayerCacheCoordinator.cs         # Coordinates L1/L2
│   ├── LayerConfiguration.cs                  # Layer TTL configuration
│   └── LayerSynchronizationPolicy.cs          # L1/L2 sync policy
│
├── Resilience/
│   ├── ICacheResiliencePolicy.cs              # Resilience abstraction
│   ├── CircuitBreakerPolicy.cs                # Circuit breaker implementation
│   ├── RetryPolicy.cs                         # Retry with backoff
│   ├── FallbackPolicy.cs                      # Fallback to memory/DB
│   └── CompositeResiliencePolicy.cs           # Combined policies
│
├── Warming/
│   ├── ICacheWarmer.cs                       # Cache warming interface
│   ├── CacheWarmer.cs                        # Default implementation
│   ├── WarmEntry.cs                          # Warm entry definition
│   └── ScheduledWarmer.cs                     # Background warming service
│
├── Observability/
│   ├── CacheTelemetry.cs                     # OpenTelemetry integration
│   ├── CacheMetrics.cs                       # Metrics definitions
│   ├── CacheActivitySource.cs                # Activity source
│   └── HealthChecks/
│       └── CacheHealthCheck.cs               # Health check implementation
│
├── Providers/
│   ├── Memory/
│   │   ├── MemoryCacheService.cs              # IMemoryCache implementation
│   │   ├── MemoryCacheOptions.cs              # Configuration
│   │   └── KeyTrackingMemoryCache.cs         # Pattern-capable memory cache
│   └── Redis/
│       ├── RedisCacheService.cs               # Redis implementation
│       ├── RedisCacheOptions.cs               # Configuration
│       └── Internal/
│           ├── RedisKeyNormalizer.cs          # Key handling
│           ├── RedisHashOperations.cs         # Hash operations
│           └── RedisPubSubManager.cs          # Pub/Sub management
│
├── Integration/
│   ├── CachedReadRepositoryDecorator.cs       # Repository decorator
│   └── CachedReadRepositoryOptions.cs         # Configuration
│
├── Profiles/
│   ├── CacheProfiles.cs                      # Built-in profiles
│   └── ProfileBuilder.cs                      # Fluent profile builder
│
├── Extensions/
│   ├── ServiceCollectionExtensions.cs         # DI registration
│   └── SpecificationBuilderExtensions.cs      # Fluent API extensions
│
├── DependencyInjection.cs                     # Main DI entry point
├── README.md                                  # Documentation
└── Dsr.Architecture.Infrastructure.Caching.csproj
```

---

## 3. Core Abstractions

### 3.1 ICacheService (Enhanced)

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Core caching service interface with multi-layer and resilience support.
/// </summary>
public interface ICacheService
{
    /// <summary>
    /// Gets a cached value or sets it using the factory if not present.
    /// Implements cache-aside pattern with multi-layer coordination.
    /// </summary>
    Task<Result<T?>> GetOrSetAsync<T>(
        string key,
        Func<Task<T>> factory,
        CachePolicy? policy = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets a cached value by key, checking all layers.
    /// </summary>
    Task<Result<T?>> GetAsync<T>(
        string key,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets a value in the cache across all configured layers.
    /// </summary>
    Task<Result> SetAsync<T>(
        string key,
        T value,
        CachePolicy? policy = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a cached value by key from all layers.
    /// </summary>
    Task<Result> RemoveAsync(
        string key,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes all keys matching a pattern from all layers.
    /// </summary>
    Task<Result<int>> RemoveByPatternAsync(
        string pattern,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks if a key exists in any cache layer.
    /// </summary>
    Task<Result<bool>> ExistsAsync(
        string key,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Invalidates a key and broadcasts to all instances.
    /// </summary>
    Task<Result> InvalidateAsync(
        string key,
        bool broadcast = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Invalidates by pattern and broadcasts to all instances.
    /// </summary>
    Task<Result<int>> InvalidateByPatternAsync(
        string pattern,
        bool broadcast = true,
        CancellationToken cancellationToken = default);
}
```

### 3.2 ICacheVersionProvider (NEW - Safe Deployments)

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Provides cache key versioning for safe deployments.
/// Every key includes a version prefix to handle stale cache after deployments.
/// </summary>
public interface ICacheVersionProvider
{
    /// <summary>
    /// Gets the current cache version.
    /// </summary>
    string CurrentVersion { get; }

    /// <summary>
    /// Gets the version for a specific cache profile.
    /// </summary>
    string GetVersionForProfile(string profileName);

    /// <summary>
    /// Bumps the global cache version (useful after deployments).
    /// </summary>
    Task BumpVersionAsync();

    /// <summary>
    /// Bumps the version for a specific profile.
    /// </summary>
    Task BumpProfileVersionAsync(string profileName);

    /// <summary>
    /// Prepends version to a cache key.
    /// </summary>
    string VersionKey(string key);

    /// <summary>
    /// Prepends version to a pattern for invalidation.
    /// </summary>
    string VersionPattern(string pattern);
}

/// <summary>
/// Configuration for version sources.
/// </summary>
public class CacheVersionOptions
{
    /// <summary>
    /// Version source strategy.
    /// </summary>
    public VersionSource Source { get; set; } = VersionSource.AssemblyVersion;

    /// <summary>
    /// Manual version override (used when Source = Manual).
    /// </summary>
    public string? ManualVersion { get; set; }

    /// <summary>
    /// Custom version format string.
    /// </summary>
    public string? VersionFormat { get; set; }

    /// <summary>
    /// Store version in Redis for distributed consistency.
    /// </summary>
    public bool UseDistributedVersion { get; set; }

    /// <summary>
    /// Redis key for distributed version storage.
    /// </summary>
    public string DistributedVersionKey { get; set; } = "cache:version";
}

public enum VersionSource
{
    AssemblyVersion,
    AppVersion,
    Manual,
    GitCommitHash,
    EnvironmentVariable
}
```

### 3.3 ICacheInvalidationBus (NEW - Distributed Invalidation)

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Abstraction for distributed cache invalidation across multiple instances.
/// Uses Pub/Sub pattern for multi-instance coordination.
/// </summary>
public interface ICacheInvalidationBus
{
    /// <summary>
    /// Publishes an invalidation message to all instances.
    /// </summary>
    Task PublishAsync(
        InvalidationMessage message,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Subscribes to invalidation messages.
    /// </summary>
    Task SubscribeAsync(
        Action<InvalidationMessage> handler,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Unsubscribes from invalidation messages.
    /// </summary>
    Task UnsubscribeAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets whether the bus is connected.
    /// </summary>
    bool IsConnected { get; }
}

/// <summary>
/// Message for distributed cache invalidation.
/// </summary>
public record InvalidationMessage
{
    /// <summary>
    /// Unique message identifier.
    /// </summary>
    public required Guid MessageId { get; init; }

    /// <summary>
    /// Source instance identifier.
    /// </summary>
    public required string SourceInstance { get; init; }

    /// <summary>
    /// Timestamp of the invalidation.
    /// </summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>
    /// Type of invalidation.
    /// </summary>
    public required InvalidationType Type { get; init; }

    /// <summary>
    /// Key or pattern to invalidate.
    /// </summary>
    public required string Pattern { get; init; }

    /// <summary>
    /// Aggregate type for context.
    /// </summary>
    public string? AggregateType { get; init; }

    /// <summary>
    /// Reason for invalidation.
    /// </summary>
    public string? Reason { get; init; }
}

public enum InvalidationType
{
    Key,
    Pattern,
    AggregateType,
    All,
    Profile
}
```

### 3.4 ICacheWarmer (NEW - Intelligent Cache Warming)

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Interface for intelligent cache warming.
/// Pre-loads critical cache entries on startup or scheduled intervals.
/// </summary>
public interface ICacheWarmer
{
    /// <summary>
    /// Warms the cache with specified entries.
    /// </summary>
    Task WarmAsync(
        IEnumerable<WarmEntry> entries,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Warms the cache for a specific specification.
    /// </summary>
    Task WarmAsync<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification,
        Func<Task<IEnumerable<TAggregate>>> factory,
        CachePolicy? policy = null,
        CancellationToken cancellationToken = default)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Schedules cache warming to run at specified intervals.
    /// </summary>
    Task ScheduleWarmingAsync(
        IEnumerable<ScheduledWarmEntry> entries,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets warming status.
    /// </summary>
    WarmingStatus GetStatus();
}

/// <summary>
/// Entry for cache warming.
/// </summary>
public record WarmEntry
{
    /// <summary>
    /// Unique identifier for the warm entry.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Cache key to warm.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>
    /// Factory function to generate the value.
    /// </summary>
    public required Func<Task<object>> Factory { get; init; }

    /// <summary>
    /// Cache policy for the entry.
    /// </summary>
    public CachePolicy? Policy { get; init; }

    /// <summary>
    /// Priority for warming order.
    /// </summary>
    public WarmPriority Priority { get; init; } = WarmPriority.Normal;
}

/// <summary>
/// Scheduled cache warming entry.
/// </summary>
public record ScheduledWarmEntry : WarmEntry
{
    /// <summary>
    /// Interval for repeated warming.
    /// </summary>
    public TimeSpan Interval { get; init; }

    /// <summary>
    /// Start time for first warming.
    /// </summary>
    public DateTimeOffset? StartTime { get; init; }
}

public enum WarmPriority
{
    Critical,    // Warm immediately on startup
    High,        // Warm within first minute
    Normal,      // Warm on-demand or background
    Low          // Warm only during low load
}

public record WarmingStatus
{
    public bool IsRunning { get; init; }
    public int TotalEntries { get; init; }
    public int WarmedEntries { get; init; }
    public int FailedEntries { get; init; }
    public DateTimeOffset? StartTime { get; init; }
    public DateTimeOffset? EstimatedCompletion { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];
}
```

### 3.5 ICacheResiliencePolicy (NEW - Fault Tolerance)

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Interface for cache resilience and fault tolerance.
/// Provides graceful degradation when cache providers fail.
/// </summary>
public interface ICacheResiliencePolicy
{
    /// <summary>
    /// Executes a cache operation with resilience.
    /// </summary>
    Task<Result<T>> ExecuteAsync<T>(
        Func<Task<Result<T>>> operation,
        string? key = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the current circuit state.
    /// </summary>
    CircuitState GetCircuitState();

    /// <summary>
    /// Records a successful operation.
    /// </summary>
    void RecordSuccess();

    /// <summary>
    /// Records a failed operation.
    /// </summary>
    void RecordFailure(Exception exception);
}

public enum CircuitState
{
    Closed,      // Normal operation
    Open,        // Failing fast
    HalfOpen    // Testing recovery
}

/// <summary>
/// Configuration for resilience policies.
/// </summary>
public class CacheResilienceOptions
{
    /// <summary>
    /// Enable circuit breaker pattern.
    /// </summary>
    public bool EnableCircuitBreaker { get; set; } = true;

    /// <summary>
    /// Number of failures before opening circuit.
    /// </summary>
    public int FailureThreshold { get; set; } = 5;

    /// <summary>
    /// Duration to keep circuit open before testing recovery.
    /// </summary>
    public TimeSpan CircuitBreakDuration { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Enable retry with exponential backoff.
    /// </summary>
    public bool EnableRetry { get; set; } = true;

    /// <summary>
    /// Maximum retry attempts.
    /// </summary>
    public int MaxRetryAttempts { get; set; } = 3;

    /// <summary>
    /// Initial delay for retry.
    /// </summary>
    public TimeSpan RetryInitialDelay { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Enable fallback to memory cache when Redis fails.
    /// </summary>
    public bool EnableMemoryFallback { get; set; } = true;

    /// <summary>
    /// Enable fallback to factory (database) when all caches fail.
    /// </summary>
    public bool EnableFactoryFallback { get; set; } = true;

    /// <summary>
    /// Timeout for cache operations.
    /// </summary>
    public TimeSpan OperationTimeout { get; set; } = TimeSpan.FromSeconds(5);
}
```

### 3.6 ICacheProfileManager (NEW - Cache Profiles)

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Manages cache profiles for reusable configuration.
/// </summary>
public interface ICacheProfileManager
{
    /// <summary>
    /// Gets a profile by name.
    /// </summary>
    CacheProfile GetProfile(string name);

    /// <summary>
    /// Gets all registered profiles.
    /// </summary>
    IReadOnlyDictionary<string, CacheProfile> GetAllProfiles();

    /// <summary>
    /// Registers a profile.
    /// </summary>
    void RegisterProfile(string name, CacheProfile profile);

    /// <summary>
    /// Removes a profile.
    /// </summary>
    bool RemoveProfile(string name);
}

/// <summary>
/// Named cache profile with all configuration options.
/// </summary>
public class CacheProfile
{
    /// <summary>
    /// Profile name for reference.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Absolute expiration time.
    /// </summary>
    public TimeSpan? AbsoluteExpiration { get; init; }

    /// <summary>
    /// Sliding expiration time.
    /// </summary>
    public TimeSpan? SlidingExpiration { get; init; }

    /// <summary>
    /// L1 (Memory) expiration - usually shorter than L2.
    /// </summary>
    public TimeSpan? L1Expiration { get; init; }

    /// <summary>
    /// L2 (Redis) expiration - usually longer than L1.
    /// </summary>
    public TimeSpan? L2Expiration { get; init; }

    /// <summary>
    /// Cache priority.
    /// </summary>
    public CachePriority Priority { get; init; } = CachePriority.Normal;

    /// <summary>
    /// Enable refresh-ahead.
    /// </summary>
    public bool EnableRefreshAhead { get; init; }

    /// <summary>
    /// Enable L1 (memory) caching.
    /// </summary>
    public bool EnableL1 { get; init; } = true;

    /// <summary>
    /// Enable L2 (distributed) caching.
    /// </summary>
    public bool EnableL2 { get; init; } = true;

    /// <summary>
    /// Repopulate L1 on L2 hit.
    /// </summary>
    public bool RepopulateL1OnL2Hit { get; init; } = true;

    /// <summary>
    /// Broadcast invalidation across instances.
    /// </summary>
    public bool BroadcastInvalidation { get; init; } = true;

    /// <summary>
    /// Enable metrics collection.
    /// </summary>
    public bool EnableMetrics { get; init; } = true;

    /// <summary>
    /// Enable tracing.
    /// </summary>
    public bool EnableTracing { get; init; } = true;

    /// <summary>
    /// Converts to a CachePolicy for specific operations.
    /// </summary>
    public CachePolicy ToPolicy()
    {
        return new CachePolicy
        {
            AbsoluteExpiration = AbsoluteExpiration ?? L2Expiration,
            SlidingExpiration = SlidingExpiration,
            Priority = Priority,
            EnableRefreshAhead = EnableRefreshAhead,
            EnableL1 = EnableL1,
            EnableL2 = EnableL2,
            L1Expiration = L1Expiration,
            L2Expiration = L2Expiration,
            RepopulateL1OnL2Hit = RepopulateL1OnL2Hit,
            BroadcastInvalidation = BroadcastInvalidation
        };
    }
}

/// <summary>
/// Built-in cache profiles.
/// </summary>
public static class CacheProfiles
{
    /// <summary>
    /// Short-lived cache (1-5 minutes).
    /// </summary>
    public static CacheProfile ShortLived => new()
    {
        Name = nameof(ShortLived),
        AbsoluteExpiration = TimeSpan.FromMinutes(5),
        L1Expiration = TimeSpan.FromMinutes(1),
        L2Expiration = TimeSpan.FromMinutes(5),
        EnableL1 = true,
        EnableL2 = true
    };

    /// <summary>
    /// Aggressive caching (30+ minutes).
    /// </summary>
    public static CacheProfile Aggressive => new()
    {
        Name = nameof(Aggressive),
        AbsoluteExpiration = TimeSpan.FromHours(1),
        L1Expiration = TimeSpan.FromMinutes(10),
        L2Expiration = TimeSpan.FromHours(1),
        EnableRefreshAhead = true,
        EnableL1 = true,
        EnableL2 = true
    };

    /// <summary>
    /// Analytics profile (long-lived, refresh-ahead).
    /// </summary>
    public static CacheProfile Analytics => new()
    {
        Name = nameof(Analytics),
        AbsoluteExpiration = TimeSpan.FromHours(2),
        L1Expiration = TimeSpan.FromMinutes(30),
        L2Expiration = TimeSpan.FromHours(2),
        EnableRefreshAhead = true,
        EnableL1 = true,
        EnableL2 = true,
        Priority = CachePriority.High
    };

    /// <summary>
    /// No caching profile.
    /// </summary>
    public static CacheProfile NoCache => new()
    {
        Name = nameof(NoCache),
        EnableL1 = false,
        EnableL2 = false
    };

    /// <summary>
    /// Memory-only profile (no distributed cache).
    /// </summary>
    public static CacheProfile MemoryOnly => new()
    {
        Name = nameof(MemoryOnly),
        AbsoluteExpiration = TimeSpan.FromMinutes(5),
        EnableL1 = true,
        EnableL2 = false
    };

    /// <summary>
    /// Distributed-only profile (no local cache).
    /// </summary>
    public static CacheProfile DistributedOnly => new()
    {
        Name = nameof(DistributedOnly),
        AbsoluteExpiration = TimeSpan.FromHours(1),
        EnableL1 = false,
        EnableL2 = true
    };
}
```

### 3.7 ICacheMetrics (Enhanced)

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Enhanced interface for cache metrics and observability.
/// </summary>
public interface ICacheMetrics
{
    // Basic metrics
    void RecordHit(string key, string? layer = null, TimeSpan duration = default);
    void RecordMiss(string key, string? layer = null, TimeSpan duration = default);
    void RecordRefresh(string key);
    void RecordInvalidation(string pattern, int count, string? source = null);

    // Layer-specific metrics
    void RecordL1Hit(string key, TimeSpan duration = default);
    void RecordL2Hit(string key, TimeSpan duration = default);
    void RecordL1Miss(string key, TimeSpan duration = default);
    void RecordL2Miss(string key, TimeSpan duration = default);

    // Resilience metrics
    void RecordCircuitBreakerOpen();
    void RecordCircuitBreakerClose();
    void RecordFallback(string reason);
    void RecordRetry(int attempt, bool success);

    // Distributed metrics
    void RecordInvalidationBroadcast(string pattern, int instanceCount);
    void RecordInvalidationReceived(string sourceInstance);

    // Warming metrics
    void RecordWarmingStart(int entryCount);
    void RecordWarmingComplete(TimeSpan duration);
    void RecordWarmingFailure(string key, Exception exception);

    /// <summary>
    /// Gets current metrics snapshot.
    /// </summary>
    CacheMetricsSnapshot GetSnapshot();

    /// <summary>
    /// Gets metrics for a specific aggregate type.
    /// </summary>
    CacheMetricsSnapshot GetSnapshotForAggregate(string aggregateType);
}

/// <summary>
/// Enhanced snapshot of cache metrics.
/// </summary>
public record CacheMetricsSnapshot
{
    // Basic metrics
    public long TotalHits { get; init; }
    public long TotalMisses { get; init; }
    public double HitRate { get; init; }
    public TimeSpan AverageLatency { get; init; }

    // Layer metrics
    public long L1Hits { get; init; }
    public long L2Hits { get; init; }
    public long L1Misses { get; init; }
    public long L2Misses { get; init; }
    public double L1HitRate { get; init; }
    public double L2HitRate { get; init; }

    // Resilience metrics
    public int CircuitBreakerOpenCount { get; init; }
    public int FallbackCount { get; init; }
    public int RetryCount { get; init; }

    // Distributed metrics
    public int InvalidationsSent { get; init; }
    public int InvalidationsReceived { get; init; }

    // Warming metrics
    public int WarmingAttempts { get; init; }
    public int WarmingSuccesses { get; init; }

    // Key access counts
    public Dictionary<string, long> KeyAccessCounts { get; init; } = new();

    // Timing
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;
}
```

### 3.8 Models

#### CachePolicy (Enhanced)

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;

/// <summary>
/// Enhanced configuration for cache entry expiration and behavior.
/// </summary>
public class CachePolicy
{
    // Basic expiration
    public TimeSpan? AbsoluteExpiration { get; set; }
    public TimeSpan? SlidingExpiration { get; set; }
    public CachePriority Priority { get; set; } = CachePriority.Normal;

    // Refresh-ahead
    public bool EnableRefreshAhead { get; set; }
    public TimeSpan? RefreshAheadThreshold { get; set; }

    // Multi-layer support
    public bool EnableL1 { get; set; } = true;
    public bool EnableL2 { get; set; } = true;
    public TimeSpan? L1Expiration { get; set; }
    public TimeSpan? L2Expiration { get; set; }
    public bool RepopulateL1OnL2Hit { get; set; } = true;

    // Distributed features
    public bool BroadcastInvalidation { get; set; } = true;

    // Observability
    public bool EnableMetrics { get; set; } = true;
    public bool EnableTracing { get; set; } = true;

    // Resilience
    public bool EnableFallback { get; set; } = true;

    // Profile reference
    public string? ProfileName { get; set; }

    // Factory methods
    public static CachePolicy Absolute(TimeSpan expiration)
        => new() { AbsoluteExpiration = expiration };

    public static CachePolicy Sliding(TimeSpan expiration)
        => new() { SlidingExpiration = expiration };

    public static CachePolicy WithRefreshAhead(TimeSpan absolute, TimeSpan? threshold = null)
        => new()
        {
            AbsoluteExpiration = absolute,
            EnableRefreshAhead = true,
            RefreshAheadThreshold = threshold ?? TimeSpan.FromMinutes(1)
        };

    public static CachePolicy FromProfile(string profileName)
        => new() { ProfileName = profileName };

    public static CachePolicy MultiLayer(TimeSpan l1, TimeSpan l2)
        => new()
        {
            L1Expiration = l1,
            L2Expiration = l2,
            AbsoluteExpiration = l2,
            EnableL1 = true,
            EnableL2 = true
        };
}

public enum CachePriority
{
    Low,
    Normal,
    High,
    NeverRemove
}
```

---

## 4. Cache Key Strategy & Versioning

### 4.1 Enhanced CacheKeyStrategy

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Core;

/// <summary>
/// Enhanced cache key generation with versioning support.
/// </summary>
public class CacheKeyStrategy : ICacheKeyStrategy
{
    private readonly HashAlgorithm _hashAlgorithm = SHA256.Create();
    private readonly ICacheVersionProvider _versionProvider;

    public CacheKeyStrategy(ICacheVersionProvider versionProvider)
    {
        _versionProvider = versionProvider;
    }

    public string GenerateKey<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification,
        string? operationSuffix = null,
        CachePolicy? policy = null)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var key = BuildKey(specification, operationSuffix);

        // Apply versioning
        var versionedKey = _versionProvider.VersionKey(key);

        return versionedKey;
    }

    private string BuildKey<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification,
        string? operationSuffix)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var components = new List<string>
        {
            typeof(TAggregate).Name,
            operationSuffix ?? "List"
        };

        // Add criteria hash
        if (specification.Criteria != null)
            components.Add(HashExpression(specification.Criteria));

        // Add includes
        foreach (var include in specification.Includes)
            components.Add($"Inc:{HashExpression(include)}");

        foreach (var includeStr in specification.IncludeStrings)
            components.Add($"Inc:{includeStr}");

        // Add ordering
        if (specification.OrderByExpression != null)
            components.Add($"OrdAsc:{HashExpression(specification.OrderByExpression)}");

        if (specification.OrderByDescendingExpression != null)
            components.Add($"OrdDesc:{HashExpression(specification.OrderByDescendingExpression)}");

        // Add pagination
        if (specification.Skip.HasValue)
            components.Add($"Skip:{specification.Skip}");

        if (specification.Take.HasValue)
            components.Add($"Take:{specification.Take}");

        // Add cardinality
        components.Add($"Card:{(int)specification.SpecCardinality}");

        // Handle analytics specifications
        if (specification is IAnalyticsSpecification<TId, TAggregate> analytics)
        {
            components.Add(HashAnalyticsSpec(analytics));
        }

        // Add cache prefix if applicable
        if (specification is ICacheableSpecification cacheable &&
            !string.IsNullOrEmpty(cacheable.CacheKeyPrefix))
        {
            components.Insert(0, cacheable.CacheKeyPrefix);
        }

        return string.Join(":", components);
    }

    public string GeneratePattern<TId, TAggregate>(
        ISpecification<TId, TAggregate>? specification = null)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var prefix = specification is ICacheableSpecification cacheable &&
                     !string.IsNullOrEmpty(cacheable.CacheKeyPrefix)
            ? $"{cacheable.CacheKeyPrefix}:"
            : string.Empty;

        var pattern = $"{prefix}{typeof(TAggregate).Name}:*";

        return _versionProvider.VersionPattern(pattern);
    }

    public string GenerateScalarKey<TId, TAggregate, TResult>(
        ISpecification<TId, TAggregate> specification,
        string operation)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        return GenerateKey(specification, $"Scalar:{operation}:{typeof(TResult).Name}");
    }

    private string HashExpression(LambdaExpression expression)
    {
        var body = expression.Body.ToString();
        var hash = _hashAlgorithm.ComputeHash(Encoding.UTF8.GetBytes(body));
        return Convert.ToBase64String(hash)[..16];
    }

    private string HashAnalyticsSpec<TId, TAggregate>(
        IAnalyticsSpecification<TId, TAggregate> analytics)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var components = new List<string>();

        if (analytics.GroupByExpression != null)
            components.Add($"GroupBy:{HashExpression(analytics.GroupByExpression)}");

        foreach (var agg in analytics.Aggregations)
        {
            components.Add($"Agg:{agg.Type}:{agg.Alias}");
        }

        if (analytics.HavingExpression != null)
            components.Add($"Having:{HashExpression(analytics.HavingExpression)}");

        if (analytics.Projection != null)
            components.Add($"Proj:{HashExpression(analytics.Projection)}");

        return string.Join(":", components);
    }
}
```

### 4.2 CacheVersionProvider

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Core;

/// <summary>
/// Provides cache key versioning for safe deployments.
/// </summary>
public class CacheVersionProvider : ICacheVersionProvider
{
    private readonly CacheVersionOptions _options;
    private readonly IConnectionMultiplexer? _redis;
    private readonly ILogger<CacheVersionProvider> _logger;
    private readonly ConcurrentDictionary<string, string> _profileVersions = new();
    private string _currentVersion;
    private readonly object _versionLock = new();

    public CacheVersionProvider(
        IOptions<CacheVersionOptions> options,
        IConnectionMultiplexer? redis = null,
        ILogger<CacheVersionProvider>? logger = null)
    {
        _options = options.Value;
        _redis = redis;
        _logger = logger ?? LoggerFactory.Create(builder => builder.AddConsole()).CreateLogger<CacheVersionProvider>();
        _currentVersion = DetermineInitialVersion();
    }

    public string CurrentVersion
    {
        get
        {
            if (_options.UseDistributedVersion && _redis != null)
            {
                return GetDistributedVersionAsync().GetAwaiter().GetResult();
            }
            return _currentVersion;
        }
    }

    public string GetVersionForProfile(string profileName)
    {
        return _profileVersions.TryGetValue(profileName, out var version)
            ? version
            : CurrentVersion;
    }

    public async Task BumpVersionAsync()
    {
        var newVersion = GenerateNewVersion();

        if (_options.UseDistributedVersion && _redis != null)
        {
            await SetDistributedVersionAsync(newVersion);
        }

        lock (_versionLock)
        {
            _currentVersion = newVersion;
        }

        _logger.LogInformation("Cache version bumped to {Version}", newVersion);
    }

    public async Task BumpProfileVersionAsync(string profileName)
    {
        var newVersion = GenerateNewVersion();

        if (_options.UseDistributedVersion && _redis != null)
        {
            var db = _redis.GetDatabase();
            await db.StringSetAsync(
                $"cache:version:{profileName}",
                newVersion);
        }

        _profileVersions[profileName] = newVersion;

        _logger.LogInformation(
            "Cache version for profile {Profile} bumped to {Version}",
            profileName, newVersion);
    }

    public string VersionKey(string key)
    {
        var version = CurrentVersion;
        return $"v{version}:{key}";
    }

    public string VersionPattern(string pattern)
    {
        var version = CurrentVersion;
        return $"v{version}:{pattern}";
    }

    private string DetermineInitialVersion()
    {
        return _options.Source switch
        {
            VersionSource.AssemblyVersion => GetAssemblyVersion(),
            VersionSource.AppVersion => GetAppVersion(),
            VersionSource.Manual => _options.ManualVersion ?? "1.0.0",
            VersionSource.GitCommitHash => GetGitCommitHash(),
            VersionSource.EnvironmentVariable => Environment.GetEnvironmentVariable("CACHE_VERSION") ?? "1.0.0",
            _ => "1.0.0"
        };
    }

    private string GetAssemblyVersion()
    {
        var version = Assembly.GetEntryAssembly()?.GetName().Version;
        return version != null ? $"{version.Major}.{version.Minor}.{version.Build}" : "1.0.0";
    }

    private string GetAppVersion()
    {
        // Try to get from app settings or environment
        return Environment.GetEnvironmentVariable("APP_VERSION") ?? GetAssemblyVersion();
    }

    private string GetGitCommitHash()
    {
        // Implementation would read from git or environment
        return Environment.GetEnvironmentVariable("GIT_COMMIT")?.Substring(0, 8) ?? "unknown";
    }

    private string GenerateNewVersion()
    {
        return DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
    }

    private async Task<string> GetDistributedVersionAsync()
    {
        if (_redis == null) return _currentVersion;

        try
        {
            var db = _redis.GetDatabase();
            var version = await db.StringGetAsync(_options.DistributedVersionKey);

            if (version.HasValue)
            {
                return version!;
            }

            // Initialize if not present
            await SetDistributedVersionAsync(_currentVersion);
            return _currentVersion;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to get distributed version, using local");
            return _currentVersion;
        }
    }

    private async Task SetDistributedVersionAsync(string version)
    {
        if (_redis == null) return;

        try
        {
            var db = _redis.GetDatabase();
            await db.StringSetAsync(_options.DistributedVersionKey, version);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to set distributed version");
        }
    }
}
```

---

## 5. Cache Policy & Profiles

### 5.1 Options Configuration

```csharp
namespace Dsr.Architecture.Infrastructure.Caching;

/// <summary>
/// Main configuration options for caching infrastructure.
/// </summary>
public class CachingOptions
{
    // Provider configuration
    public CacheProvider Provider { get; set; } = CacheProvider.Memory;
    public CachePolicy DefaultPolicy { get; set; } = new()
    {
        AbsoluteExpiration = TimeSpan.FromMinutes(10)
    };

    // Multi-layer configuration
    public bool EnableMultiLayerCache { get; set; }
    public TimeSpan DefaultL1Expiration { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan DefaultL2Expiration { get; set; } = TimeSpan.FromMinutes(30);

    // Distributed features
    public bool EnableDistributedInvalidation { get; set; }
    public bool EnableVersioning { get; set; } = true;
    public CacheVersionOptions VersionOptions { get; set; } = new();

    // Resilience
    public bool EnableResilience { get; set; } = true;
    public CacheResilienceOptions ResilienceOptions { get; set; } = new();

    // Observability
    public bool EnableMetrics { get; set; } = true;
    public bool EnableTracing { get; set; }
    public bool EnableHealthChecks { get; set; } = true;

    // Warming
    public bool EnableCacheWarming { get; set; }
    public List<WarmEntry> WarmEntries { get; set; } = new();

    // Instance configuration
    public string? InstanceName { get; set; }
    public string? InstanceId { get; set; }

    // Provider-specific options
    public RedisCacheOptions RedisOptions { get; set; } = new();
    public MemoryCacheOptions MemoryOptions { get; set; } = new();
}

public enum CacheProvider
{
    Memory,
    Redis,
    MultiLayer  // Both Memory + Redis
}
```

---

## 6. Specification Integration

### 6.1 CacheableSpecification (Enhanced)

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Enhanced base class for specifications with caching support.
/// </summary>
public abstract class CacheableSpecification<TId, TAggregate>
    : Specification<TId, TAggregate>, ICacheableSpecification
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    public virtual bool EnableCache { get; protected set; } = true;
    public virtual CachePolicy CachePolicy { get; protected set; } = new();
    public virtual string? CacheKeyPrefix { get; protected set; }
    public virtual bool EnableRefreshAhead { get; protected set; }

    // New: Profile support
    public virtual string? ProfileName { get; protected set; }

    // New: Layer control
    public virtual bool EnableL1 { get; protected set; } = true;
    public virtual bool EnableL2 { get; protected set; } = true;

    // New: Distributed invalidation
    public virtual bool BroadcastInvalidation { get; protected set; } = true;

    // Configuration methods
    public CacheableSpecification<TId, TAggregate> WithCache(
        TimeSpan? absoluteExpiration = null,
        TimeSpan? slidingExpiration = null,
        string? prefix = null)
    {
        EnableCache = true;
        CachePolicy = new CachePolicy
        {
            AbsoluteExpiration = absoluteExpiration,
            SlidingExpiration = slidingExpiration
        };
        CacheKeyPrefix = prefix;
        return this;
    }

    public CacheableSpecification<TId, TAggregate> WithProfile(string profileName)
    {
        ProfileName = profileName;
        EnableCache = true;
        return this;
    }

    public CacheableSpecification<TId, TAggregate> WithoutCache()
    {
        EnableCache = false;
        return this;
    }

    public CacheableSpecification<TId, TAggregate> WithRefreshAhead(
        TimeSpan? threshold = null)
    {
        EnableRefreshAhead = true;
        CachePolicy.EnableRefreshAhead = true;
        CachePolicy.RefreshAheadThreshold = threshold;
        return this;
    }

    public CacheableSpecification<TId, TAggregate> MemoryOnly()
    {
        EnableL1 = true;
        EnableL2 = false;
        CachePolicy.EnableL1 = true;
        CachePolicy.EnableL2 = false;
        return this;
    }

    public CacheableSpecification<TId, TAggregate> DistributedOnly()
    {
        EnableL1 = false;
        EnableL2 = true;
        CachePolicy.EnableL1 = false;
        CachePolicy.EnableL2 = true;
        return this;
    }

    public CacheableSpecification<TId, TAggregate> MultiLayer(
        TimeSpan l1Expiration,
        TimeSpan l2Expiration)
    {
        EnableL1 = true;
        EnableL2 = true;
        CachePolicy = CachePolicy.MultiLayer(l1Expiration, l2Expiration);
        return this;
    }

    public CacheableSpecification<TId, TAggregate> NoBroadcast()
    {
        BroadcastInvalidation = false;
        CachePolicy.BroadcastInvalidation = false;
        return this;
    }
}
```

---

## 7. Provider Implementations

### 7.1 Multi-Layer Cache Coordinator

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.MultiLayer;

/// <summary>
/// Coordinates L1 (Memory) and L2 (Redis) cache layers.
/// </summary>
public class MultiLayerCacheCoordinator : ICacheService
{
    private readonly IMemoryCache _l1Cache;
    private readonly IConnectionMultiplexer _redis;
    private readonly ICacheKeyStrategy _keyStrategy;
    private readonly ICacheVersionProvider _versionProvider;
    private readonly ICacheMetrics _metrics;
    private readonly ICacheResiliencePolicy _resiliencePolicy;
    private readonly ICacheInvalidationBus _invalidationBus;
    private readonly MultiLayerConfiguration _config;
    private readonly ILogger<MultiLayerCacheCoordinator> _logger;
    private readonly IDatabase _database;

    public MultiLayerCacheCoordinator(
        IMemoryCache l1Cache,
        IConnectionMultiplexer redis,
        ICacheKeyStrategy keyStrategy,
        ICacheVersionProvider versionProvider,
        ICacheMetrics metrics,
        ICacheResiliencePolicy resiliencePolicy,
        ICacheInvalidationBus invalidationBus,
        IOptions<MultiLayerConfiguration> config,
        ILogger<MultiLayerCacheCoordinator> logger)
    {
        _l1Cache = l1Cache;
        _redis = redis;
        _database = redis.GetDatabase();
        _keyStrategy = keyStrategy;
        _versionProvider = versionProvider;
        _metrics = metrics;
        _resiliencePolicy = resiliencePolicy;
        _invalidationBus = invalidationBus;
        _config = config.Value;
        _logger = logger;
    }

    public async Task<Result<T?>> GetOrSetAsync<T>(
        string key,
        Func<Task<T>> factory,
        CachePolicy? policy = null,
        CancellationToken cancellationToken = default)
    {
        var effectivePolicy = policy ?? new CachePolicy();

        // Try L1 first
        if (effectivePolicy.EnableL1)
        {
            var l1Result = await GetFromL1Async<T>(key);
            if (l1Result.IsSuccess && l1Result.Value != null)
            {
                _metrics.RecordL1Hit(key);
                return l1Result;
            }
        }

        // Try L2
        if (effectivePolicy.EnableL2)
        {
            var l2Result = await GetFromL2Async<T>(key);
            if (l2Result.IsSuccess && l2Result.Value != null)
            {
                _metrics.RecordL2Hit(key);

                // Repopulate L1 on L2 hit
                if (effectivePolicy.RepopulateL1OnL2Hit && effectivePolicy.EnableL1)
                {
                    await SetInL1Async(key, l2Result.Value, effectivePolicy);
                }

                return l2Result;
            }
        }

        // Cache miss - execute factory
        _metrics.RecordMiss(key);
        var factoryResult = await factory();

        if (factoryResult == null)
        {
            return Result<T?>.Success(default);
        }

        // Set in both layers
        if (effectivePolicy.EnableL2)
        {
            await SetInL2Async(key, factoryResult, effectivePolicy);
        }

        if (effectivePolicy.EnableL1)
        {
            await SetInL1Async(key, factoryResult, effectivePolicy);
        }

        return Result<T?>.Success(factoryResult);
    }

    public async Task<Result> RemoveAsync(
        string key,
        CancellationToken cancellationToken = default)
    {
        // Remove from L1
        _l1Cache.Remove(key);

        // Remove from L2
        try
        {
            await _database.KeyDeleteAsync(key);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to remove key {Key} from L2", key);
        }

        return Result.Success();
    }

    public async Task<Result<int>> RemoveByPatternAsync(
        string pattern,
        CancellationToken cancellationToken = default)
    {
        var count = 0;

        // Clear L1 (if pattern tracking is enabled)
        // Note: IMemoryCache doesn't support pattern matching natively

        // Clear L2
        try
        {
            var endpoints = _redis.GetEndPoints();
            var server = _redis.GetServer(endpoints[0]);

            await foreach (var key in server.KeysAsync(pattern: pattern))
            {
                await _database.KeyDeleteAsync(key);
                count++;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to remove keys by pattern {Pattern}", pattern);
            return Result<int>.Failure($"Failed to remove keys: {ex.Message}");
        }

        return Result<int>.Success(count);
    }

    public async Task<Result> InvalidateAsync(
        string key,
        bool broadcast = true,
        CancellationToken cancellationToken = default)
    {
        await RemoveAsync(key, cancellationToken);

        if (broadcast)
        {
            await _invalidationBus.PublishAsync(new InvalidationMessage
            {
                MessageId = Guid.NewGuid(),
                SourceInstance = _config.InstanceId,
                Timestamp = DateTimeOffset.UtcNow,
                Type = InvalidationType.Key,
                Pattern = key
            }, cancellationToken);
        }

        return Result.Success();
    }

    public async Task<Result<int>> InvalidateByPatternAsync(
        string pattern,
        bool broadcast = true,
        CancellationToken cancellationToken = default)
    {
        var result = await RemoveByPatternAsync(pattern, cancellationToken);

        if (broadcast && result.IsSuccess)
        {
            await _invalidationBus.PublishAsync(new InvalidationMessage
            {
                MessageId = Guid.NewGuid(),
                SourceInstance = _config.InstanceId,
                Timestamp = DateTimeOffset.UtcNow,
                Type = InvalidationType.Pattern,
                Pattern = pattern
            }, cancellationToken);
        }

        return result;
    }

    private async Task<Result<T?>> GetFromL1Async<T>(string key)
    {
        if (_l1Cache.TryGetValue(key, out T? value))
        {
            return Result<T?>.Success(value);
        }
        return Result<T?>.Success(default);
    }

    private async Task<Result<T?>> GetFromL2Async<T>(string key)
    {
        try
        {
            var value = await _database.StringGetAsync(key);
            if (value.HasValue)
            {
                var deserialized = JsonSerializer.Deserialize<T>(value!);
                return Result<T?>.Success(deserialized);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to get key {Key} from L2", key);
        }

        return Result<T?>.Success(default);
    }

    private Task SetInL1Async<T>(string key, T value, CachePolicy policy)
    {
        var options = new MemoryCacheEntryOptions();

        if (policy.L1Expiration.HasValue)
            options.AbsoluteExpirationRelativeToNow = policy.L1Expiration;
        else if (policy.AbsoluteExpiration.HasValue)
            options.AbsoluteExpirationRelativeToNow = policy.AbsoluteExpiration;

        if (policy.SlidingExpiration.HasValue)
            options.SlidingExpiration = policy.SlidingExpiration;

        _l1Cache.Set(key, value, options);
        return Task.CompletedTask;
    }

    private async Task SetInL2Async<T>(string key, T value, CachePolicy policy)
    {
        var expiry = policy.L2Expiration ?? policy.AbsoluteExpiration;

        try
        {
            var serialized = JsonSerializer.SerializeToUtf8Bytes(value);
            await _database.StringSetAsync(key, serialized, expiry);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to set key {Key} in L2", key);
        }
    }

    // Additional interface methods...
    public Task<Result<T?>> GetAsync<T>(string key, CancellationToken cancellationToken = default)
        => GetOrSetAsync<T>(key, () => Task.FromResult<T?>(default), null, cancellationToken);

    public Task<Result> SetAsync<T>(string key, T value, CachePolicy? policy = null, CancellationToken cancellationToken = default)
        => SetAsync(key, value, policy, cancellationToken);

    public Task<Result<bool>> ExistsAsync(string key, CancellationToken cancellationToken = default)
    {
        var inL1 = _l1Cache.TryGetValue(key, out _);
        return Task.FromResult(Result<bool>.Success(inL1));
    }
}
```

---

## 8. Distributed Invalidation

### 8.1 Redis Invalidation Bus

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Distributed;

/// <summary>
/// Redis Pub/Sub implementation for distributed cache invalidation.
/// </summary>
public class RedisInvalidationBus : ICacheInvalidationBus, IDisposable
{
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisInvalidationBus> _logger;
    private readonly string _channelName;
    private readonly string _instanceId;
    private ISubscriber? _subscriber;
    private Action<InvalidationMessage>? _handler;
    private readonly ConcurrentBag<Action<InvalidationMessage>> _handlers = new();

    public bool IsConnected => _subscriber != null;

    public RedisInvalidationBus(
        IConnectionMultiplexer redis,
        IOptions<CachingOptions> options,
        ILogger<RedisInvalidationBus> logger)
    {
        _redis = redis;
        _logger = logger;
        _channelName = options.Value.InstanceName ?? "dsr:cache:invalidation";
        _instanceId = options.Value.InstanceId ?? Guid.NewGuid().ToString();
    }

    public async Task PublishAsync(
        InvalidationMessage message,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var subscriber = GetOrCreateSubscriber();
            var json = JsonSerializer.Serialize(message);

            await subscriber.PublishAsync(RedisChannel.Literal(_channelName), json);

            _logger.LogDebug(
                "Published invalidation {Type} for {Pattern} from {Source}",
                message.Type, message.Pattern, message.SourceInstance);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish invalidation message");
        }
    }

    public async Task SubscribeAsync(
        Action<InvalidationMessage> handler,
        CancellationToken cancellationToken = default)
    {
        _handlers.Add(handler);

        var subscriber = GetOrCreateSubscriber();

        await subscriber.SubscribeAsync(RedisChannel.Literal(_channelName), OnMessage);

        _logger.LogInformation("Subscribed to invalidation channel {Channel}", _channelName);
    }

    public async Task UnsubscribeAsync(CancellationToken cancellationToken = default)
    {
        if (_subscriber != null)
        {
            await _subscriber.UnsubscribeAsync(RedisChannel.Literal(_channelName));
            _logger.LogInformation("Unsubscribed from invalidation channel");
        }
    }

    private void OnMessage(RedisChannel channel, RedisValue message)
    {
        try
        {
            var invalidation = JsonSerializer.Deserialize<InvalidationMessage>(message!);

            if (invalidation == null)
            {
                _logger.LogWarning("Received null invalidation message");
                return;
            }

            // Don't process our own messages
            if (invalidation.SourceInstance == _instanceId)
            {
                return;
            }

            _logger.LogDebug(
                "Received invalidation {Type} for {Pattern} from {Source}",
                invalidation.Type, invalidation.Pattern, invalidation.SourceInstance);

            // Notify all handlers
            foreach (var handler in _handlers)
            {
                try
                {
                    handler(invalidation);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in invalidation handler");
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing invalidation message");
        }
    }

    private ISubscriber GetOrCreateSubscriber()
    {
        if (_subscriber == null)
        {
            _subscriber = _redis.GetSubscriber();
        }
        return _subscriber;
    }

    public void Dispose()
    {
        _subscriber?.Unsubscribe(RedisChannel.Literal(_channelName));
    }
}
```

### 8.2 Invalidation Coordinator

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Distributed;

/// <summary>
/// Coordinates invalidation across local cache and distributed bus.
/// </summary>
public class InvalidationCoordinator
{
    private readonly IMemoryCache _localCache;
    private readonly ICacheService _distributedCache;
    private readonly ICacheInvalidationBus _bus;
    private readonly ICacheKeyStrategy _keyStrategy;
    private readonly ICacheMetrics _metrics;
    private readonly ILogger<InvalidationCoordinator> _logger;

    public InvalidationCoordinator(
        IMemoryCache localCache,
        ICacheService distributedCache,
        ICacheInvalidationBus bus,
        ICacheKeyStrategy keyStrategy,
        ICacheMetrics metrics,
        ILogger<InvalidationCoordinator> logger)
    {
        _localCache = localCache;
        _distributedCache = distributedCache;
        _bus = bus;
        _keyStrategy = keyStrategy;
        _metrics = metrics;
        _logger = logger;

        // Subscribe to invalidation messages
        _ = bus.SubscribeAsync(HandleRemoteInvalidation);
    }

    /// <summary>
    /// Invalidates cache for an aggregate type and broadcasts to all instances.
    /// </summary>
    public async Task InvalidateAggregateAsync<TId, TAggregate>(
        CancellationToken cancellationToken = default)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var pattern = _keyStrategy.GeneratePattern<TId, TAggregate>();

        // Clear local cache
        ClearLocalByPattern(pattern);

        // Broadcast to other instances
        await _bus.PublishAsync(new InvalidationMessage
        {
            MessageId = Guid.NewGuid(),
            SourceInstance = GetInstanceId(),
            Timestamp = DateTimeOffset.UtcNow,
            Type = InvalidationType.AggregateType,
            Pattern = pattern,
            AggregateType = typeof(TAggregate).Name,
            Reason = "AggregateInvalidation"
        }, cancellationToken);

        _metrics.RecordInvalidation(pattern, 0, GetInstanceId());
    }

    /// <summary>
    /// Invalidates cache for a specific key and broadcasts.
    /// </summary>
    public async Task InvalidateKeyAsync(
        string key,
        CancellationToken cancellationToken = default)
    {
        // Clear local
        _localCache.Remove(key);

        // Clear distributed
        await _distributedCache.RemoveAsync(key, cancellationToken);

        // Broadcast
        await _bus.PublishAsync(new InvalidationMessage
        {
            MessageId = Guid.NewGuid(),
            SourceInstance = GetInstanceId(),
            Timestamp = DateTimeOffset.UtcNow,
            Type = InvalidationType.Key,
            Pattern = key
        }, cancellationToken);
    }

    private void HandleRemoteInvalidation(InvalidationMessage message)
    {
        _logger.LogInformation(
            "Processing remote invalidation {Type} for {Pattern}",
            message.Type, message.Pattern);

        switch (message.Type)
        {
            case InvalidationType.Key:
                _localCache.Remove(message.Pattern);
                break;

            case InvalidationType.Pattern:
            case InvalidationType.AggregateType:
                ClearLocalByPattern(message.Pattern);
                break;

            case InvalidationType.All:
                // Clear all local cache entries
                // Note: Requires key tracking or MemoryCache clear
                _logger.LogWarning("Full cache clear requested");
                break;
        }

        _metrics.RecordInvalidationReceived(message.SourceInstance);
    }

    private void ClearLocalByPattern(string pattern)
    {
        // Note: IMemoryCache doesn't support pattern matching
        // This requires either key tracking or a custom MemoryCache implementation
        _logger.LogDebug("Clearing local cache for pattern {Pattern}", pattern);
    }

    private string GetInstanceId() => Environment.MachineName;
}
```

---

## 9. Fault Tolerance & Resilience

### 9.1 Composite Resilience Policy

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Resilience;

/// <summary>
/// Combines circuit breaker, retry, and fallback policies.
/// </summary>
public class CompositeResiliencePolicy : ICacheResiliencePolicy
{
    private readonly CacheResilienceOptions _options;
    private readonly IMemoryCache _fallbackCache;
    private readonly ILogger<CompositeResiliencePolicy> _logger;

    private CircuitState _circuitState = CircuitState.Closed;
    private int _failureCount;
    private DateTimeOffset _circuitOpenedAt;
    private readonly object _circuitLock = new();

    public CompositeResiliencePolicy(
        IOptions<CacheResilienceOptions> options,
        IMemoryCache fallbackCache,
        ILogger<CompositeResiliencePolicy> logger)
    {
        _options = options.Value;
        _fallbackCache = fallbackCache;
        _logger = logger;
    }

    public async Task<Result<T>> ExecuteAsync<T>(
        Func<Task<Result<T>>> operation,
        string? key = null,
        CancellationToken cancellationToken = default)
    {
        // Check circuit state
        if (!CanExecute())
        {
            _logger.LogWarning("Circuit breaker is open, using fallback");
            return await FallbackAsync<T>(key, "CircuitOpen");
        }

        // Execute with retry
        var attempts = 0;
        Exception? lastException = null;

        while (attempts <= _options.MaxRetryAttempts)
        {
            attempts++;

            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(_options.OperationTimeout);

                var result = await operation();

                RecordSuccess();
                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw; // Propagate user cancellation
            }
            catch (Exception ex)
            {
                lastException = ex;
                RecordFailure(ex);

                if (attempts <= _options.MaxRetryAttempts)
                {
                    var delay = GetRetryDelay(attempts);
                    _logger.LogWarning(
                        ex,
                        "Cache operation failed (attempt {Attempt}), retrying in {Delay}ms",
                        attempts, delay.TotalMilliseconds);

                    RecordRetry(attempts, success: false);
                    await Task.Delay(delay, cancellationToken);
                }
            }
        }

        // All retries exhausted, use fallback
        _logger.LogError(lastException, "Cache operation failed after {Attempts} attempts", attempts);
        return await FallbackAsync<T>(key, "RetriesExhausted");
    }

    public CircuitState GetCircuitState()
    {
        lock (_circuitLock)
        {
            // Check if circuit should transition from Open to HalfOpen
            if (_circuitState == CircuitState.Open &&
                DateTimeOffset.UtcNow >= _circuitOpenedAt.Add(_options.CircuitBreakDuration))
            {
                _circuitState = CircuitState.HalfOpen;
            }

            return _circuitState;
        }
    }

    public void RecordSuccess()
    {
        lock (_circuitLock)
        {
            _failureCount = 0;

            if (_circuitState == CircuitState.HalfOpen)
            {
                _circuitState = CircuitState.Closed;
                _logger.LogInformation("Circuit breaker closed after successful operation");
            }
        }
    }

    public void RecordFailure(Exception exception)
    {
        lock (_circuitLock)
        {
            _failureCount++;

            if (_failureCount >= _options.FailureThreshold && _circuitState == CircuitState.Closed)
            {
                _circuitState = CircuitState.Open;
                _circuitOpenedAt = DateTimeOffset.UtcNow;
                _logger.LogWarning(
                    "Circuit breaker opened after {Count} failures",
                    _failureCount);
            }
        }
    }

    private void RecordRetry(int attempt, bool success)
    {
        // Metrics would be recorded here
    }

    private bool CanExecute()
    {
        var state = GetCircuitState();
        return state != CircuitState.Open;
    }

    private TimeSpan GetRetryDelay(int attempt)
    {
        var baseDelay = _options.RetryInitialDelay;
        var exponentialDelay = baseDelay * Math.Pow(2, attempt - 1);
        return TimeSpan.FromMilliseconds(Math.Min(exponentialDelay, 5000));
    }

    private async Task<Result<T>> FallbackAsync<T>(string? key, string reason)
    {
        if (!_options.EnableMemoryFallback)
        {
            return Result<T>.Failure($"Cache unavailable: {reason}");
        }

        // Try memory cache fallback
        if (key != null && _fallbackCache.TryGetValue(key, out T? cached))
        {
            _logger.LogDebug("Using memory cache fallback for key {Key}", key);
            return Result<T>.Success(cached!);
        }

        // Return failure - factory should be called
        return Result<T>.Failure($"Cache unavailable: {reason}");
    }
}
```

---

## 10. Cache Warming

### 10.1 Cache Warmer Implementation

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Warming;

/// <summary>
/// Intelligent cache warmer for pre-loading critical entries.
/// </summary>
public class CacheWarmer : ICacheWarmer, IHostedService
{
    private readonly ICacheService _cacheService;
    private readonly ICacheKeyStrategy _keyStrategy;
    private readonly ICacheMetrics _metrics;
    private readonly ILogger<CacheWarmer> _logger;
    private readonly ConcurrentDictionary<string, ScheduledWarmEntry> _scheduledEntries = new();
    private Timer? _scheduledTimer;
    private WarmingStatus _status = new();

    public CacheWarmer(
        ICacheService cacheService,
        ICacheKeyStrategy keyStrategy,
        ICacheMetrics metrics,
        ILogger<CacheWarmer> logger)
    {
        _cacheService = cacheService;
        _keyStrategy = keyStrategy;
        _metrics = metrics;
        _logger = logger;
    }

    public async Task WarmAsync(
        IEnumerable<WarmEntry> entries,
        CancellationToken cancellationToken = default)
    {
        _status = new WarmingStatus
        {
            IsRunning = true,
            TotalEntries = entries.Count(),
            StartTime = DateTimeOffset.UtcNow
        };

        _metrics.RecordWarmingStart(_status.TotalEntries);

        var errors = new List<string>();

        // Sort by priority
        var orderedEntries = entries
            .OrderBy(e => e.Priority)
            .ToList();

        foreach (var entry in orderedEntries)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            try
            {
                var value = await entry.Factory();

                await _cacheService.SetAsync(
                    entry.Key,
                    value,
                    entry.Policy,
                    cancellationToken);

                _status = _status with { WarmedEntries = _status.WarmedEntries + 1 };

                _logger.LogDebug("Warmed cache entry {Key}", entry.Key);
            }
            catch (Exception ex)
            {
                _status = _status with { FailedEntries = _status.FailedEntries + 1 };
                errors.Add($"{entry.Key}: {ex.Message}");

                _logger.LogWarning(ex, "Failed to warm cache entry {Key}", entry.Key);
                _metrics.RecordWarmingFailure(entry.Key, ex);
            }
        }

        _status = _status with
        {
            IsRunning = false,
            Errors = errors
        };

        var duration = DateTimeOffset.UtcNow - _status.StartTime;
        _metrics.RecordWarmingComplete(duration ?? TimeSpan.Zero);

        _logger.LogInformation(
            "Cache warming completed: {Warmed} entries warmed, {Failed} failed, duration: {Duration}",
            _status.WarmedEntries, _status.FailedEntries, duration);
    }

    public async Task WarmAsync<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification,
        Func<Task<IEnumerable<TAggregate>>> factory,
        CachePolicy? policy = null,
        CancellationToken cancellationToken = default)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var key = _keyStrategy.GenerateKey(specification);

        var entry = new WarmEntry
        {
            Id = Guid.NewGuid().ToString(),
            Key = key,
            Factory = async () => await factory(),
            Policy = policy,
            Priority = WarmPriority.Normal
        };

        await WarmAsync(new[] { entry }, cancellationToken);
    }

    public Task ScheduleWarmingAsync(
        IEnumerable<ScheduledWarmEntry> entries,
        CancellationToken cancellationToken = default)
    {
        foreach (var entry in entries)
        {
            _scheduledEntries[entry.Id] = entry;
        }

        return Task.CompletedTask;
    }

    public WarmingStatus GetStatus() => _status;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Start scheduled warming timer
        _scheduledTimer = new Timer(
            ProcessScheduledWarming,
            null,
            TimeSpan.FromMinutes(1),
            TimeSpan.FromMinutes(5));

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _scheduledTimer?.Dispose();
        return Task.CompletedTask;
    }

    private async void ProcessScheduledWarming(object? state)
    {
        var now = DateTimeOffset.UtcNow;
        var toWarm = _scheduledEntries.Values
            .Where(e => e.StartTime == null || e.StartTime <= now)
            .ToList();

        if (toWarm.Any())
        {
            _logger.LogInformation("Processing {Count} scheduled cache warming entries", toWarm.Count);
            await WarmAsync(toWarm);
        }
    }
}
```

---

## 11. Observability & OpenTelemetry

### 11.1 Cache Telemetry

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Observability;

/// <summary>
/// OpenTelemetry integration for cache observability.
/// </summary>
public class CacheTelemetry
{
    private static readonly ActivitySource ActivitySource = new("Dsr.Architecture.Caching");
    private static readonly Meter Meter = new("Dsr.Architecture.Caching");

    // Counters
    private static readonly Counter<long> HitCounter = Meter.CreateCounter<long>("cache.hits");
    private static readonly Counter<long> MissCounter = Meter.CreateCounter<long>("cache.misses");
    private static readonly Counter<long> InvalidationCounter = Meter.CreateCounter<long>("cache.invalidations");
    private static readonly Counter<long> RefreshCounter = Meter.CreateCounter<long>("cache.refreshes");

    // Histograms
    private static readonly Histogram<double> LatencyHistogram = Meter.CreateHistogram<double>("cache.latency", "ms");
    private static readonly Histogram<double> L1LatencyHistogram = Meter.CreateHistogram<double>("cache.l1.latency", "ms");
    private static readonly Histogram<double> L2LatencyHistogram = Meter.CreateHistogram<double>("cache.l2.latency", "ms");

    // UpDownCounters
    private static readonly UpDownCounter<long> CircuitStateCounter = Meter.CreateUpDownCounter<long>("cache.circuit_state");

    // Tags
    private static readonly KeyValuePair<string, object?>[] EmptyTags = Array.Empty<KeyValuePair<string, object?>>();

    public static Activity? StartGetActivity(string key, string? layer = null)
    {
        var activity = ActivitySource.StartActivity("cache.get");

        if (activity != null)
        {
            activity.SetTag("cache.key", key);
            if (layer != null)
                activity.SetTag("cache.layer", layer);
        }

        return activity;
    }

    public static Activity? StartSetActivity(string key, string? layer = null)
    {
        var activity = ActivitySource.StartActivity("cache.set");

        if (activity != null)
        {
            activity.SetTag("cache.key", key);
            if (layer != null)
                activity.SetTag("cache.layer", layer);
        }

        return activity;
    }

    public static void RecordHit(string key, string? layer = null, TimeSpan duration = default)
    {
        var tags = CreateTags("key", key, "layer", layer ?? "unknown");
        HitCounter.Add(1, tags);

        if (duration != TimeSpan.Zero)
        {
            LatencyHistogram.Record(duration.TotalMilliseconds, tags);

            if (layer == "L1")
                L1LatencyHistogram.Record(duration.TotalMilliseconds, tags);
            else if (layer == "L2")
                L2LatencyHistogram.Record(duration.TotalMilliseconds, tags);
        }
    }

    public static void RecordMiss(string key, string? layer = null, TimeSpan duration = default)
    {
        var tags = CreateTags("key", key, "layer", layer ?? "unknown");
        MissCounter.Add(1, tags);

        if (duration != TimeSpan.Zero)
        {
            LatencyHistogram.Record(duration.TotalMilliseconds, tags);
        }
    }

    public static void RecordInvalidation(string pattern, int count)
    {
        var tags = CreateTags("pattern", pattern);
        InvalidationCounter.Add(count, tags);
    }

    public static void RecordRefresh(string key)
    {
        var tags = CreateTags("key", key);
        RefreshCounter.Add(1, tags);
    }

    public static void RecordCircuitBreakerOpen()
    {
        CircuitStateCounter.Add(1);
    }

    public static void RecordCircuitBreakerClose()
    {
        CircuitStateCounter.Add(-1);
    }

    private static KeyValuePair<string, object?>[] CreateTags(params object?[] keyValuePairs)
    {
        var tags = new List<KeyValuePair<string, object?>>();

        for (int i = 0; i < keyValuePairs.Length - 1; i += 2)
        {
            if (keyValuePairs[i + 1] != null)
            {
                tags.Add(new KeyValuePair<string, object?>(
                    keyValuePairs[i]?.ToString() ?? "",
                    keyValuePairs[i + 1]));
            }
        }

        return tags.ToArray();
    }
}

/// <summary>
/// Extension methods for OpenTelemetry configuration.
/// </summary>
public static class CacheTelemetryExtensions
{
    public static TracerProviderBuilder AddCachingInstrumentation(
        this TracerProviderBuilder builder)
    {
        return builder.AddSource("Dsr.Architecture.Caching");
    }

    public static MeterProviderBuilder AddCachingMetrics(
        this MeterProviderBuilder builder)
    {
        return builder.AddMeter("Dsr.Architecture.Caching");
    }
}
```

---

## 12. Repository Integration

### 12.1 Cached Read Repository Decorator

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Integration;

/// <summary>
/// Enhanced repository decorator with multi-layer caching and observability.
/// </summary>
public class CachedReadRepositoryDecorator<TId, TAggregate, TContext>
    : IReadRepository<TId, TAggregate>
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    private readonly IReadRepository<TId, TAggregate> _inner;
    private readonly ICacheService _cacheService;
    private readonly ICacheKeyStrategy _keyStrategy;
    private readonly ICacheProfileManager _profileManager;
    private readonly ICacheMetrics? _metrics;
    private readonly ILogger<CachedReadRepositoryDecorator<TId, TAggregate, TContext>> _logger;

    public CachedReadRepositoryDecorator(
        IReadRepository<TId, TAggregate> inner,
        ICacheService cacheService,
        ICacheKeyStrategy keyStrategy,
        ICacheProfileManager profileManager,
        ICacheMetrics? metrics,
        ILogger<CachedReadRepositoryDecorator<TId, TAggregate, TContext>> logger)
    {
        _inner = inner;
        _cacheService = cacheService;
        _keyStrategy = keyStrategy;
        _profileManager = profileManager;
        _metrics = metrics;
        _logger = logger;
    }

    public async Task<Result<IEnumerable<TAggregate>>> ListAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        if (!ShouldCache(specification))
        {
            return await _inner.ListAsync(specification, cancellationToken);
        }

        var policy = GetPolicy(specification);
        var key = _keyStrategy.GenerateKey(specification, "List", policy);

        using var activity = CacheTelemetry.StartGetActivity(key);

        var result = await _cacheService.GetOrSetAsync(
            key,
            async () =>
            {
                var innerResult = await _inner.ListAsync(specification, cancellationToken);
                return innerResult.IsSuccess ? innerResult.Value : null;
            },
            policy,
            cancellationToken);

        if (result.IsSuccess && result.Value != null)
        {
            return Result<IEnumerable<TAggregate>>.Success(result.Value);
        }

        // Fallback to database on cache failure
        _logger.LogWarning("Cache failed for {Key}, falling back to database", key);
        return await _inner.ListAsync(specification, cancellationToken);
    }

    public async Task<Result<TAggregate>> GetAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        if (!ShouldCache(specification))
        {
            return await _inner.GetAsync(specification, cancellationToken);
        }

        var policy = GetPolicy(specification);
        var key = _keyStrategy.GenerateKey(specification, "Get", policy);

        var result = await _cacheService.GetOrSetAsync(
            key,
            async () =>
            {
                var innerResult = await _inner.GetAsync(specification, cancellationToken);
                return innerResult.IsSuccess ? innerResult.Value : null;
            },
            policy,
            cancellationToken);

        if (result.IsSuccess && result.Value != null)
        {
            return Result<TAggregate>.Success(result.Value);
        }

        return await _inner.GetAsync(specification, cancellationToken);
    }

    public async Task<Result<TProjected>> ListAsync<TProjected>(
        ISpecification<TId, TAggregate> specification,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken cancellationToken = default)
    {
        if (!ShouldCache(specification))
        {
            return await _inner.ListAsync(specification, projection, cancellationToken);
        }

        var policy = GetPolicy(specification);
        var key = _keyStrategy.GenerateKey(specification, $"Project:{typeof(TProjected).Name}", policy);

        var result = await _cacheService.GetOrSetAsync(
            key,
            async () =>
            {
                var innerResult = await _inner.ListAsync(specification, projection, cancellationToken);
                return innerResult.IsSuccess ? innerResult.Value : null;
            },
            policy,
            cancellationToken);

        if (result.IsSuccess && result.Value != null)
        {
            return Result<TProjected>.Success(result.Value);
        }

        return await _inner.ListAsync(specification, projection, cancellationToken);
    }

    public async Task<Result<IEnumerable<dynamic>>> ListDynamicAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        if (!ShouldCache(specification))
        {
            return await _inner.ListDynamicAsync(specification, cancellationToken);
        }

        var policy = GetPolicy(specification);
        var key = _keyStrategy.GenerateKey(specification, "Dynamic", policy);

        var result = await _cacheService.GetOrSetAsync(
            key,
            async () =>
            {
                var innerResult = await _inner.ListDynamicAsync(specification, cancellationToken);
                return innerResult.IsSuccess ? innerResult.Value : null;
            },
            policy,
            cancellationToken);

        if (result.IsSuccess && result.Value != null)
        {
            return Result<IEnumerable<dynamic>>.Success(result.Value);
        }

        return await _inner.ListDynamicAsync(specification, cancellationToken);
    }

    public async Task<Result<int>> CountAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        if (!ShouldCache(specification))
        {
            return await _inner.CountAsync(specification, cancellationToken);
        }

        var policy = GetPolicy(specification);
        var key = _keyStrategy.GenerateScalarKey<TId, TAggregate, int>(specification, "Count");

        var result = await _cacheService.GetOrSetAsync(
            key,
            async () =>
            {
                var innerResult = await _inner.CountAsync(specification, cancellationToken);
                return innerResult.IsSuccess ? innerResult.Value : 0;
            },
            policy,
            cancellationToken);

        if (result.IsSuccess)
        {
            return Result<int>.Success(result.Value);
        }

        return await _inner.CountAsync(specification, cancellationToken);
    }

    // Synchronous methods pass through without caching
    public Result<IEnumerable<TAggregate>> List(ISpecification<TId, TAggregate> specification)
        => _inner.List(specification);

    public Result<TAggregate> Get(ISpecification<TId, TAggregate> specification)
        => _inner.Get(specification);

    public Result<IEnumerable<TProjected>> List<TProjected>(
        ISpecification<TId, TAggregate> specification,
        Expression<Func<TAggregate, TProjected>> projection)
        => _inner.List(specification, projection);

    public Result<IEnumerable<dynamic>> ListDynamic(ISpecification<TId, TAggregate> specification)
        => _inner.ListDynamic(specification);

    public Result<int> Count(ISpecification<TId, TAggregate> specification)
        => _inner.Count(specification);

    public Result<bool> Any(ISpecification<TId, TAggregate> specification)
        => _inner.Any(specification);

    public Result<TAggregate> GetById(TId id)
        => _inner.GetById(id);

    public Result<T> GetScalar<T>(ISpecification<TId, TAggregate> specification) where T : struct
        => _inner.GetScalar<T>(specification);

    public async Task<Result<TAggregate>> GetByIdAsync(TId id, CancellationToken cancellationToken = default)
        => await _inner.GetByIdAsync(id, cancellationToken);

    public async Task<Result<T>> GetScalarAsync<T>(ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default) where T : struct
        => await _inner.GetScalarAsync<T>(specification, cancellationToken);

    public async Task<Result<bool>> AnyAsync(ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default)
        => await _inner.AnyAsync(specification, cancellationToken);

    private bool ShouldCache(ISpecification<TId, TAggregate> specification)
    {
        if (specification is ICacheableSpecification cacheable)
        {
            return cacheable.EnableCache;
        }
        return false;
    }

    private CachePolicy GetPolicy(ISpecification<TId, TAggregate> specification)
    {
        if (specification is ICacheableSpecification cacheable)
        {
            // If profile name is set, get from profile manager
            if (!string.IsNullOrEmpty(cacheable.ProfileName))
            {
                var profile = _profileManager.GetProfile(cacheable.ProfileName);
                return profile.ToPolicy();
            }

            return cacheable.CachePolicy;
        }

        return new CachePolicy();
    }
}
```

---

## 13. Dependency Injection

### 13.1 Enhanced Service Collection Extensions

```csharp
namespace Dsr.Architecture.Infrastructure.Caching.Extensions;

/// <summary>
/// Enhanced extension methods for registering caching services.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds complete caching infrastructure with all features.
    /// </summary>
    public static IServiceCollection AddCachingInfrastructure(
        this IServiceCollection services,
        Action<CachingOptions> configure)
    {
        var options = new CachingOptions();
        configure(options);

        services.Configure(configure);

        // Core services
        services.AddSingleton<ICacheKeyStrategy, CacheKeyStrategy>();
        services.AddSingleton<ICacheVersionProvider, CacheVersionProvider>();
        services.AddSingleton<ICacheProfileManager, CacheProfileManager>();
        services.AddSingleton<ICacheMetrics, CacheMetricsCollector>();

        // Resilience
        if (options.EnableResilience)
        {
            services.AddSingleton<ICacheResiliencePolicy, CompositeResiliencePolicy>();
        }

        // Profiles
        RegisterBuiltInProfiles(services);

        // Provider-specific registration
        switch (options.Provider)
        {
            case CacheProvider.Memory:
                AddMemoryProvider(services, options);
                break;

            case CacheProvider.Redis:
                AddRedisProvider(services, options);
                break;

            case CacheProvider.MultiLayer:
                AddMultiLayerProvider(services, options);
                break;
        }

        // Distributed invalidation
        if (options.EnableDistributedInvalidation && options.Provider != CacheProvider.Memory)
        {
            services.AddSingleton<ICacheInvalidationBus, RedisInvalidationBus>();
            services.AddSingleton<InvalidationCoordinator>();
        }

        // Cache warming
        if (options.EnableCacheWarming)
        {
            services.AddSingleton<ICacheWarmer, CacheWarmer>();
            services.AddHostedService(provider => (CacheWarmer)provider.GetRequiredService<ICacheWarmer>());
        }

        // Health checks
        if (options.EnableHealthChecks)
        {
            services.AddHealthChecks()
                .AddCheck<CacheHealthCheck>("cache-health");
        }

        // OpenTelemetry
        if (options.EnableTracing)
        {
            services.AddOpenTelemetry()
                .WithTracing(builder => builder.AddCachingInstrumentation())
                .WithMetrics(builder => builder.AddCachingMetrics());
        }

        return services;
    }

    /// <summary>
    /// Adds caching decorator for read repositories.
    /// </summary>
    public static IServiceCollection AddCachedRepositories(
        this IServiceCollection services)
    {
        services.Decorate(
            typeof(IReadRepository<,>),
            typeof(CachedReadRepositoryDecorator<,,>));

        return services;
    }

    /// <summary>
    /// Adds specific cached repository.
    /// </summary>
    public static IServiceCollection AddCachedReadRepository<TId, TAggregate, TContext>(
        this IServiceCollection services)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        services.Decorate<IReadRepository<TId, TAggregate>,
            CachedReadRepositoryDecorator<TId, TAggregate, TContext>>();

        return services;
    }

    private static void AddMemoryProvider(IServiceCollection services, CachingOptions options)
    {
        services.AddMemoryCache();
        services.AddSingleton<IMemoryCache>(sp => sp.GetRequiredService<MemoryCache>());

        if (options.EnableResilience)
        {
            services.AddSingleton<ICacheService>(sp =>
            {
                var memoryCache = sp.GetRequiredService<IMemoryCache>();
                var resiliencePolicy = sp.GetRequiredService<ICacheResiliencePolicy>();
                var metrics = sp.GetRequiredService<ICacheMetrics>();
                var logger = sp.GetRequiredService<ILogger<MemoryCacheService>>();

                return new MemoryCacheService(
                    memoryCache,
                    Options.Create(options.MemoryOptions),
                    metrics,
                    logger);
            });
        }
        else
        {
            services.AddSingleton<ICacheService, MemoryCacheService>();
        }
    }

    private static void AddRedisProvider(IServiceCollection services, CachingOptions options)
    {
        services.AddSingleton<IConnectionMultiplexer>(sp =>
            ConnectionMultiplexer.Connect(options.RedisOptions.ConnectionString));

        services.AddSingleton<ICacheService, RedisCacheService>();
    }

    private static void AddMultiLayerProvider(IServiceCollection services, CachingOptions options)
    {
        services.AddMemoryCache();

        services.AddSingleton<IConnectionMultiplexer>(sp =>
            ConnectionMultiplexer.Connect(options.RedisOptions.ConnectionString));

        services.AddSingleton<IMemoryCache>(sp => sp.GetRequiredService<MemoryCache>());

        services.AddSingleton<ICacheService, MultiLayerCacheCoordinator>();
    }

    private static void RegisterBuiltInProfiles(IServiceCollection services)
    {
        services.PostConfigure<ICacheProfileManager>(manager =>
        {
            manager.RegisterProfile("ShortLived", CacheProfiles.ShortLived);
            manager.RegisterProfile("Aggressive", CacheProfiles.Aggressive);
            manager.RegisterProfile("Analytics", CacheProfiles.Analytics);
            manager.RegisterProfile("NoCache", CacheProfiles.NoCache);
            manager.RegisterProfile("MemoryOnly", CacheProfiles.MemoryOnly);
            manager.RegisterProfile("DistributedOnly", CacheProfiles.DistributedOnly);
        });
    }
}
```

---

## 14. Implementation Phases

### Phase 1: Core Abstractions (Priority: Critical)
**Estimated: 6-8 hours**

1. Enhanced `ICacheService` interface
2. `ICacheVersionProvider` interface and implementation
3. `ICacheProfileManager` and `CacheProfile`
4. Enhanced `CachePolicy` with multi-layer support
5. `CacheKeyStrategy` with versioning

### Phase 2: Multi-Layer Cache (Priority: Critical)
**Estimated: 8-10 hours**

1. `MultiLayerCacheCoordinator` implementation
2. L1/L2 coordination logic
3. Layer-specific expiration
4. Repopulate-on-hit logic

### Phase 3: Distributed Invalidation (Priority: Critical)
**Estimated: 6-8 hours**

1. `ICacheInvalidationBus` interface
2. `RedisInvalidationBus` implementation
3. `InvalidationCoordinator`
4. Pub/Sub message handling

### Phase 4: Fault Tolerance (Priority: High)
**Estimated: 6-8 hours**

1. `ICacheResiliencePolicy` interface
2. `CompositeResiliencePolicy` implementation
3. Circuit breaker pattern
4. Retry with exponential backoff
5. Fallback mechanisms

### Phase 5: Cache Warming (Priority: High)
**Estimated: 4-6 hours**

1. `ICacheWarmer` interface
2. `CacheWarmer` implementation
3. Priority-based warming
4. Scheduled warming service

### Phase 6: Observability (Priority: High)
**Estimated: 4-6 hours**

1. `CacheTelemetry` with OpenTelemetry
2. Enhanced `ICacheMetrics`
3. Activity source for tracing
4. Metrics exporters (Prometheus/OTLP)
5. Health check implementation

### Phase 7: Provider Implementations (Priority: High)
**Estimated: 6-8 hours**

1. Enhanced `MemoryCacheService`
2. Enhanced `RedisCacheService`
3. `KeyTrackingMemoryCache` for pattern matching

### Phase 8: Repository Integration (Priority: High)
**Estimated: 4-6 hours**

1. Enhanced `CachedReadRepositoryDecorator`
2. Profile-based policy resolution
3. Resilience integration
4. Telemetry integration

### Phase 9: Testing & Documentation (Priority: Standard)
**Estimated: 12-16 hours**

1. Unit tests for all components
2. Integration tests with repositories
3. Distributed invalidation tests
4. Performance benchmarks
5. README documentation
6. Migration guide

---

## 15. Usage Examples

### 15.1 Basic Configuration

```csharp
// Program.cs - Multi-layer cache with distributed invalidation
services.AddCachingInfrastructure(options =>
{
    options.Provider = CacheProvider.MultiLayer;
    options.EnableDistributedInvalidation = true;
    options.EnableVersioning = true;
    options.EnableResilience = true;
    options.EnableMetrics = true;
    options.EnableTracing = true;
    options.EnableCacheWarming = true;

    options.DefaultL1Expiration = TimeSpan.FromMinutes(5);
    options.DefaultL2Expiration = TimeSpan.FromMinutes(30);

    options.RedisOptions.ConnectionString = Configuration.GetConnectionString("Redis")!;
    options.InstanceName = "MyApp";
    options.InstanceId = Environment.MachineName;

    options.VersionOptions.Source = VersionSource.AppVersion;
    options.VersionOptions.UseDistributedVersion = true;

    options.ResilienceOptions.FailureThreshold = 5;
    options.ResilienceOptions.CircuitBreakDuration = TimeSpan.FromMinutes(1);
    options.ResilienceOptions.EnableMemoryFallback = true;
});

services.AddCachedRepositories();
```

### 15.2 Cacheable Specification with Profile

```csharp
// Using cache profiles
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

    // Use built-in profile
    public override string? ProfileName => CacheProfiles.Analytics.Name;

    // Or configure directly
    public override CachePolicy CachePolicy => new()
    {
        L1Expiration = TimeSpan.FromMinutes(5),
        L2Expiration = TimeSpan.FromMinutes(30),
        EnableRefreshAhead = true,
        EnableL1 = true,
        EnableL2 = true,
        RepopulateL1OnL2Hit = true
    };
}
```

### 15.3 Distributed Invalidation

```csharp
public class OrderService
{
    private readonly IWriteRepository<int, Order> _orderRepository;
    private readonly InvalidationCoordinator _invalidator;

    public async Task<Result<Order>> CreateOrderAsync(Order order)
    {
        var result = await _orderRepository.AddAsync(order);

        if (result.IsSuccess)
        {
            // Invalidate all Order cache entries across all instances
            await _invalidator.InvalidateAggregateAsync<int, Order>();

            // This broadcasts to all instances via Redis Pub/Sub
            // Instance A → publishes "Order:* invalidation"
            // Instance B, C, D → receive and clear local cache
        }

        return result;
    }
}
```

### 15.4 Cache Warming on Startup

```csharp
public class StartupCacheWarming : IHostedService
{
    private readonly ICacheWarmer _warmer;
    private readonly ILogger<StartupCacheWarming> _logger;

    public StartupCacheWarming(ICacheWarmer warmer, ILogger<StartupCacheWarming> logger)
    {
        _warmer = warmer;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting cache warming...");

        var warmEntries = new List<WarmEntry>
        {
            new()
            {
                Id = "featured-products",
                Key = "Product:Featured",
                Factory = async () => await LoadFeaturedProducts(),
                Policy = CacheProfiles.Aggressive.ToPolicy(),
                Priority = WarmPriority.Critical
            },
            new()
            {
                Id = "categories",
                Key = "Category:All",
                Factory = async () => await LoadCategories(),
                Policy = CacheProfiles.Aggressive.ToPolicy(),
                Priority = WarmPriority.High
            }
        };

        await _warmer.WarmAsync(warmEntries, cancellationToken);

        _logger.LogInformation("Cache warming completed");
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
```

### 15.5 Version Bump After Deployment

```csharp
public class DeploymentService
{
    private readonly ICacheVersionProvider _versionProvider;

    public async Task OnDeploymentCompleteAsync()
    {
        // Bump cache version to invalidate all cached data
        // Old keys: v1:User:List:hash
        // New keys: v2:User:List:hash
        await _versionProvider.BumpVersionAsync();

        // Or bump specific profile
        await _versionProvider.BumpProfileVersionAsync("Analytics");
    }
}
```

### 15.6 Resilience in Action

```csharp
// Cache operations automatically handle failures
var result = await _cacheService.GetOrSetAsync(
    "User:123",
    async () => await _userRepository.GetByIdAsync(123),
    CacheProfiles.ShortLived.ToPolicy());

// If Redis fails:
// 1. Circuit breaker opens after 5 failures
// 2. Falls back to MemoryCache (L1)
// 3. If MemoryCache also fails, executes factory
// 4. NEVER breaks application flow
```

---

## Appendix A: File List

| File Path | Purpose |
| --------- | ------- |
| `Abstractions/ICacheService.cs` | Enhanced core cache operations |
| `Abstractions/ICacheVersionProvider.cs` | Cache versioning interface |
| `Abstractions/ICacheInvalidationBus.cs` | Distributed invalidation bus |
| `Abstractions/ICacheWarmer.cs` | Cache warming interface |
| `Abstractions/ICacheResiliencePolicy.cs` | Fault tolerance interface |
| `Abstractions/ICacheProfileManager.cs` | Cache profiles interface |
| `Abstractions/Models/CachePolicy.cs` | Enhanced policy with layers |
| `Abstractions/Models/CacheProfile.cs` | Named cache profile |
| `Abstractions/Models/InvalidationMessage.cs` | Pub/Sub message |
| `Core/CacheKeyStrategy.cs` | Key generation with versioning |
| `Core/CacheVersionProvider.cs` | Version management |
| `Core/CacheProfileManager.cs` | Profile management |
| `MultiLayer/MultiLayerCacheCoordinator.cs` | L1/L2 coordination |
| `Distributed/RedisInvalidationBus.cs` | Redis Pub/Sub implementation |
| `Distributed/InvalidationCoordinator.cs` | Cross-instance coordination |
| `Resilience/CompositeResiliencePolicy.cs` | Circuit breaker + retry |
| `Warming/CacheWarmer.cs` | Startup cache warming |
| `Observability/CacheTelemetry.cs` | OpenTelemetry integration |
| `Providers/Memory/MemoryCacheService.cs` | Memory implementation |
| `Providers/Redis/RedisCacheService.cs` | Redis implementation |
| `Integration/CachedReadRepositoryDecorator.cs` | Enhanced decorator |

---

## Appendix B: Dependencies

```xml
<ItemGroup>
    <!-- Core -->
    <PackageReference Include="Dsr.Architecture.Application" Version="1.0.6" />
    <PackageReference Include="Dsr.Architecture.Domain.Specifications" Version="1.0.5" />
    <PackageReference Include="Dsr.Architecture.Persistence.Abstractions" Version="1.0.7" />

    <!-- Redis -->
    <PackageReference Include="Microsoft.Extensions.Caching.StackExchangeRedis" Version="10.0.3" />
    <PackageReference Include="StackExchange.Redis" Version="2.8.24" />

    <!-- Memory Cache -->
    <PackageReference Include="Microsoft.Extensions.Caching.Memory" Version="10.0.3" />

    <!-- Health Checks -->
    <PackageReference Include="Microsoft.Extensions.Diagnostics.HealthChecks" Version="10.0.3" />

    <!-- OpenTelemetry -->
    <PackageReference Include="OpenTelemetry" Version="1.11.2" />
    <PackageReference Include="OpenTelemetry.Extensions.Hosting" Version="1.11.2" />
    <PackageReference Include="OpenTelemetry.Exporter.Prometheus.AspNetCore" Version="1.11.2-beta.1" />

    <!-- DI -->
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="10.0.3" />
    <PackageReference Include="Microsoft.Extensions.Options" Version="10.0.3" />
    <PackageReference Include="Scrutor" Version="5.1.0" />
</ItemGroup>
```

---

## Appendix C: Future Improvements

1.  **Compression Support**
    - Automatic compression for large payloads
    - Configurable compression threshold

2.  **Cache Analytics Dashboard**
    - Real-time hit/miss rates
    - Key access patterns
    - Performance insights

3.  **Distributed Locking**
    - Redis-based distributed locks
    - Prevent thundering herd problem

4.  **Incremental Cache Updates**
    - Delta updates for large cached collections
    - Partial invalidation

5.  **ML-Based Warming**
    - Predict cache needs based on access patterns
    - Intelligent pre-loading

---

*Document Version: 2.0*
*Last Updated: 2026-03-29*
*Author: Claude (AI Assistant)*