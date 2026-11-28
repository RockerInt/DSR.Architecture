// Dsr.Architecture.Infrastructure.Caching/Resilience/CompositeResiliencePolicy.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.Caching.Resilience;

/// <summary>
/// Orchestrates circuit breaker, retry, and fallback policies in sequence.
/// This is the main entry point for all cache resilience operations.
/// </summary>
public class CompositeResiliencePolicy : ICacheResiliencePolicy
{
    private readonly CircuitBreakerPolicy _circuitBreaker;
    private readonly RetryPolicy _retryPolicy;
    private readonly FallbackPolicy _fallbackPolicy;
    private readonly CacheResilienceOptions _options;
    private readonly ILogger<CompositeResiliencePolicy>? _logger;

    public CompositeResiliencePolicy(
        IOptions<CacheResilienceOptions> options,
        IMemoryCache? fallbackCache = null,
        ILogger<CompositeResiliencePolicy>? logger = null)
    {
        _options = options.Value;
        _logger = logger;

        _circuitBreaker = new CircuitBreakerPolicy(
            options.Value.FailureThreshold,
            options.Value.CircuitBreakDuration,
            options.Value.RecoveryThreshold);

        _retryPolicy = new RetryPolicy(
            options.Value.MaxRetryAttempts,
            options.Value.RetryInitialDelay,
            options.Value.RetryJitterFactor);

        _fallbackPolicy = new FallbackPolicy(
            fallbackCache);
    }

    /// <inheritdoc />
    public async Task<T?> ExecuteAsync<T>(
        Func<Task<T>> operation,
        string? key = null,
        CancellationToken cancellationToken = default)
    {
        // Circuit breaker check
        if (_options.EnableCircuitBreaker && _circuitBreaker.IsOpen)
        {
            _logger?.LogInformation("Circuit breaker open, returning default for key '{Key}'", key);

            // Try fallback if available
            if (_options.EnableMemoryFallback && !string.IsNullOrEmpty(key))
            {
                var fallback = _fallbackPolicy.TryFallback<T>(key!);
                if (fallback != null)
                {
                    // We're returning a stale value, not calling operation at all
                    return fallback;
                }
            }

            return default;
        }

        // Check all disabled
        if (!_options.EnableRetry)
        {
            try
            {
                var result = await operation().ConfigureAwait(false);
                if (_options.EnableCircuitBreaker) RecordSuccess();
                return result;
            }
            catch (Exception ex)
            {
                if (_options.EnableCircuitBreaker) RecordFailure(ex);
                return await HandleFallbackAsync(operation, key!, cancellationToken).ConfigureAwait(false);
            }
        }

        // Retry + circuit breaker path
        var attempt = 0;
        try
        {
            var result = await _retryPolicy.ExecuteAsync(async () =>
            {
                attempt++;
                return await operation().ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            if (_options.EnableCircuitBreaker)
            {
                RecordSuccess();
            }

            return result;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                ex,
                "Cache operation failed for key '{Key}' after {Attempts} attempt(s)",
                key, attempt);

            if (_options.EnableCircuitBreaker)
            {
                RecordFailure(ex);
            }

            return await HandleFallbackAsync(operation, key!, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(
        Func<Task> operation,
        string? key = null,
        CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            await operation().ConfigureAwait(false);
            return true;
        }, key, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public CircuitState GetCircuitState() => _circuitBreaker.State;

    /// <inheritdoc />
    public void RecordSuccess()
    {
        _circuitBreaker.RecordSuccess();
    }

    /// <inheritdoc />
    public void RecordFailure(Exception exception)
    {
        _circuitBreaker.RecordFailure();
    }

    private async Task<T?> HandleFallbackAsync<T>(
        Func<Task<T>> operation,
        string key,
        CancellationToken cancellationToken)
    {
        if (_options.EnableMemoryFallback)
        {
            var fallback = _fallbackPolicy.TryFallback<T>(key);
            if (fallback != null) return fallback;
        }

        if (_options.EnableFactoryFallback)
        {
            _logger?.LogDebug("Attempting factory fallback for key '{Key}'", key);
            return await _fallbackPolicy.TryFactoryFallbackAsync(key, operation, TimeSpan.FromMinutes(1), cancellationToken).ConfigureAwait(false);
        }

        _logger?.LogDebug("No fallback configured for key '{Key}'", key);
        return default;
    }
}
