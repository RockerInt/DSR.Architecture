// Dsr.Architecture.Infrastructure.Caching/Integration/CachedReadRepositoryDecorator.cs
using System.Diagnostics;
using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Result;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using Dsr.Architecture.Infrastructure.Caching.Observability;
using Dsr.Architecture.Persistence.Abstractions;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Caching.Integration;

/// <summary>
/// Repository decorator that adds cache-aside capabilities to <see cref="IReadRepository{TId,TAggregate}"/>.
/// Only caches async operations and only when the specification implements <see cref="ICacheableSpecification"/>.
/// Integrates resilience (circuit breaker, retry, fallback) and OpenTelemetry tracing.
/// </summary>
public class CachedReadRepositoryDecorator<TId, TAggregate>
    : IReadRepository<TId, TAggregate>
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    private const string ActivitySourceName = "Dsr.Architecture.Caching.Repository";
    private static readonly ActivitySource _activitySource = new(ActivitySourceName);

    private readonly IReadRepository<TId, TAggregate> _inner;
    private readonly ICacheService _cacheService;
    private readonly ICacheKeyStrategy _keyStrategy;
    private readonly ICacheProfileManager _profileManager;
    private readonly ICacheResiliencePolicy? _resilience;
    private readonly ICacheMetrics? _metrics;
    private readonly ILogger? _logger;

    public CachedReadRepositoryDecorator(
        IReadRepository<TId, TAggregate> inner,
        ICacheService cacheService,
        ICacheKeyStrategy keyStrategy,
        ICacheProfileManager profileManager,
        ICacheResiliencePolicy? resilience = null,
        ICacheMetrics? metrics = null,
        ILogger<CachedReadRepositoryDecorator<TId, TAggregate>>? logger = null)
    {
        _inner = inner;
        _cacheService = cacheService;
        _keyStrategy = keyStrategy;
        _profileManager = profileManager;
        _resilience = resilience;
        _metrics = metrics;
        _logger = logger;
    }

    // ============= Async methods with caching =============

    public async Task<Outcome<IEnumerable<TAggregate>>> ListAsync
        (ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default)
    {
        if (!ShouldCache(specification))
            return await _inner.ListAsync(specification, cancellationToken).ConfigureAwait(false);

        var traceKey = GetTraceKey(specification, "List");
        return await ExecuteWithTelemetryAndResilience(async () =>
        {
            var policy = GetPolicy(specification);
            var key = _keyStrategy.GenerateKey(specification, "List");

            _metrics?.RecordL1Miss(key);

            var sw = Stopwatch.StartNew();
            var result = await _cacheService.GetOrSetAsync(
                key,
                async () =>
                {
                    var innerResult = await _inner.ListAsync(specification, cancellationToken).ConfigureAwait(false);
                    return innerResult.IsSuccess ? innerResult.Value : null!;
                },
                policy,
                cancellationToken).ConfigureAwait(false);

            sw.Stop();
            if (result != null)
                _metrics?.RecordL1Hit(key, sw.Elapsed);
            else
                _metrics?.RecordL1Miss(key, sw.Elapsed);

            if (result != null)
                return Outcome<IEnumerable<TAggregate>>.Success(result);

            _logger?.LogWarning("Cache fallback for {Key}, querying database", key);
            return await _inner.ListAsync(specification, cancellationToken).ConfigureAwait(false);
        }, traceKey, "List").ConfigureAwait(false);
    }

    public async Task<Outcome<IEnumerable<TProjected>>> ListAsync<TProjected>
        (ISpecification<TId, TAggregate> specification,
         Expression<Func<TAggregate, TProjected>> projection,
         CancellationToken cancellationToken = default)
    {
        if (!ShouldCache(specification))
            return await _inner.ListAsync(specification, projection, cancellationToken).ConfigureAwait(false);

        var traceKey = GetTraceKey(specification, $"Project:{typeof(TProjected).Name}");
        return await ExecuteWithTelemetryAndResilience(async () =>
        {
            var policy = GetPolicy(specification);
            var key = _keyStrategy.GenerateKey(specification, $"Project:{typeof(TProjected).Name}");

            var result = await _cacheService.GetOrSetAsync(
                key,
                async () =>
                {
                    var innerResult = await _inner.ListAsync(specification, projection, cancellationToken).ConfigureAwait(false);
                    return innerResult.IsSuccess ? innerResult.Value! : Enumerable.Empty<TProjected>();
                },
                policy,
                cancellationToken).ConfigureAwait(false);

            return result is not null
                ? Outcome<IEnumerable<TProjected>>.Success(result)
                : await _inner.ListAsync(specification, projection, cancellationToken).ConfigureAwait(false);
        }, traceKey, $"Project:{typeof(TProjected).Name}").ConfigureAwait(false);
    }

    public async Task<Outcome<TAggregate>> GetAsync
        (ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default)
    {
        if (!ShouldCache(specification))
            return await _inner.GetAsync(specification, cancellationToken).ConfigureAwait(false);

        var traceKey = GetTraceKey(specification, "Get");
        return await ExecuteWithTelemetryAndResilience(async () =>
        {
            var policy = GetPolicy(specification);
            var key = _keyStrategy.GenerateKey(specification, "Get");

            var cached = await _cacheService.GetAsync<TAggregate>(key, cancellationToken).ConfigureAwait(false);
            if (cached != null)
            {
                _metrics?.RecordL1Hit(key);
                return Outcome<TAggregate>.Success(cached);
            }
            _metrics?.RecordL1Miss(key);

            var result = await _cacheService.GetOrSetAsync(
                key,
                async () =>
                {
                    var innerResult = await _inner.GetAsync(specification, cancellationToken).ConfigureAwait(false);
                    return innerResult.IsSuccess ? innerResult.Value : default;
                },
                policy,
                cancellationToken).ConfigureAwait(false);

            return result is not null
                ? Outcome<TAggregate>.Success(result)
                : await _inner.GetAsync(specification, cancellationToken).ConfigureAwait(false);
        }, traceKey, "Get").ConfigureAwait(false);
    }

    public async Task<Outcome<IEnumerable<dynamic>>> ListDynamicAsync
        (ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default)
    {
        if (!ShouldCache(specification))
            return await _inner.ListDynamicAsync(specification, cancellationToken).ConfigureAwait(false);

        var traceKey = GetTraceKey(specification, "DynamicList");
        return await ExecuteWithTelemetryAndResilience(async () =>
        {
            var policy = GetPolicy(specification);
            var key = _keyStrategy.GenerateKey(specification, "DynamicList");

            var result = await _cacheService.GetOrSetAsync(
                key,
                async () =>
                {
                    var innerResult = await _inner.ListDynamicAsync(specification, cancellationToken).ConfigureAwait(false);
                    return innerResult.IsSuccess ? innerResult.Value! : Enumerable.Empty<dynamic>();
                },
                policy,
                cancellationToken).ConfigureAwait(false);

            return result is not null
                ? Outcome<IEnumerable<dynamic>>.Success(result)
                : await _inner.ListDynamicAsync(specification, cancellationToken).ConfigureAwait(false);
        }, traceKey, "DynamicList").ConfigureAwait(false);
    }

    public async Task<Outcome<int>> CountAsync
        (ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default)
    {
        if (!ShouldCache(specification))
            return await _inner.CountAsync(specification, cancellationToken).ConfigureAwait(false);

        return await ExecuteWithTelemetryAndResilience(async () =>
        {
            var policy = GetPolicy(specification);
            var key = _keyStrategy.GenerateKey(specification, "Count");

            var cacheValue = await _cacheService.GetOrSetAsync(
                key,
                async () =>
                {
                    var innerResult = await _inner.CountAsync(specification, cancellationToken).ConfigureAwait(false);
                    return innerResult.IsSuccess ? innerResult.Value : 0;
                },
                policy,
                cancellationToken).ConfigureAwait(false);

            return Outcome<int>.Success(cacheValue);
        }, GetTraceKey(specification, "Count"), "Count").ConfigureAwait(false);
    }

    public async Task<Outcome<T>> GetScalarAsync<T>
        (ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default) where T : struct
    {
        if (!ShouldCache(specification))
            return await _inner.GetScalarAsync<T>(specification, cancellationToken).ConfigureAwait(false);

        return await ExecuteWithTelemetryAndResilience(async () =>
        {
            var policy = GetPolicy(specification);
            var key = _keyStrategy.GenerateKey(specification, $"Scalar:{typeof(T).Name}");

            var cacheValue = await _cacheService.GetOrSetAsync(
                key,
                async () =>
                {
                    var innerResult = await _inner.GetScalarAsync<T>(specification, cancellationToken).ConfigureAwait(false);
                    return innerResult.IsSuccess ? innerResult.Value : default(T);
                },
                policy,
                cancellationToken).ConfigureAwait(false);

            return Outcome<T>.Success(cacheValue);
        }, GetTraceKey(specification, $"Scalar:{typeof(T).Name}"), $"Scalar:{typeof(T).Name}").ConfigureAwait(false);
    }

    public async Task<Outcome<bool>> AnyAsync
        (ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default)
    {
        if (!ShouldCache(specification))
            return await _inner.AnyAsync(specification, cancellationToken).ConfigureAwait(false);

        return await ExecuteWithTelemetryAndResilience(async () =>
        {
            var policy = GetPolicy(specification);
            var key = _keyStrategy.GenerateKey(specification, "Any");

            var cacheValue = await _cacheService.GetOrSetAsync(
                key,
                async () =>
                {
                    var innerResult = await _inner.AnyAsync(specification, cancellationToken).ConfigureAwait(false);
                    return innerResult.IsSuccess ? innerResult.Value : false;
                },
                policy,
                cancellationToken).ConfigureAwait(false);

            return Outcome<bool>.Success(cacheValue);
        }, GetTraceKey(specification, "Any"), "Any").ConfigureAwait(false);
    }

    public async Task<Outcome<TAggregate>> GetByIdAsync
        (TId id, CancellationToken cancellationToken = default)
    {
        var key = _keyStrategy.GenerateKey<TId, TAggregate>(id);

        return await ExecuteWithTelemetryAndResilience(async () =>
        {
            var cached = await _cacheService.GetAsync<TAggregate>(key, cancellationToken).ConfigureAwait(false);
            if (cached != null)
            {
                _metrics?.RecordL1Hit(key);
                return Outcome<TAggregate>.Success(cached);
            }
            _metrics?.RecordL1Miss(key);

            var result = await _inner.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess && result.Value != null)
            {
                var policy = CachePolicy.WithLayeredExpiration(
                    TimeSpan.FromMinutes(5),
                    TimeSpan.FromMinutes(30));
                await _cacheService.SetAsync(key, result.Value, policy, cancellationToken).ConfigureAwait(false);
            }

            return result;
        }, key, "GetById").ConfigureAwait(false);
    }

    // ============= Private helpers =============

    /// <summary>
    /// Wraps a cache operation in telemetry tracing and resilience policy.
    /// If resilience is configured, the operation runs through the circuit breaker / retry / fallback pipeline.
    /// If tracing is active (listeners attached), an <see cref="Activity"/> is created with relevant tags.
    /// </summary>
    private async Task<TResult> ExecuteWithTelemetryAndResilience<TResult>(
        Func<Task<TResult>> operation,
        string traceKey,
        string operationName)
    {
        var sw = Stopwatch.StartNew();
        using var activity = _activitySource.HasListeners()
            ? _activitySource.StartActivity(
                $"cache.repository.{operationName}",
                ActivityKind.Internal,
                Activity.Current?.Context ?? default,
                new ActivityTagsCollection
                {
                    ["cache.trace_key"] = traceKey,
                    ["cache.operation"] = operationName,
                    ["cache.entity_type"] = typeof(TAggregate).Name
                })
            : null;

        try
        {
            var result = _resilience != null
                ? await _resilience.ExecuteAsync(() => operation(), traceKey).ConfigureAwait(false)
                : await operation().ConfigureAwait(false);

            activity?.SetStatus(ActivityStatusCode.Ok);
            return result!;
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }
        finally
        {
            sw.Stop();
            activity?.AddTag("cache.duration_ms", sw.ElapsedMilliseconds);
        }
    }

    private static string GetTraceKey(ISpecification<TId, TAggregate> spec, string operationName)
    {
        if (spec is ICacheableSpecification cacheable)
        {
            var prefix = cacheable.CacheKeyPrefix ?? $"{typeof(TAggregate).Name}:{spec.GetType().Name}";
            return $"{prefix}:{operationName}";
        }
        return $"{typeof(TAggregate).Name}:{spec.GetType().Name}:{operationName}";
    }

    private static bool ShouldCache(ISpecification<TId, TAggregate> spec)
    {
        if (spec is ICacheableSpecification c)
            return c.EnableCache;
        return false;
    }

    private CachePolicy GetPolicy(ISpecification<TId, TAggregate> spec)
    {
        var cacheable = (ICacheableSpecification)spec;
        if (!string.IsNullOrEmpty(cacheable.ProfileName))
        {
            var profile = _profileManager.GetProfile(cacheable.ProfileName);
            if (profile != null)
                return profile.ToPolicy();
        }
        return cacheable.CachePolicy;
    }
}
