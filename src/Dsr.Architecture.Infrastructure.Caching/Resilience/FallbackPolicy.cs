// Dsr.Architecture.Infrastructure.Caching/Resilience/FallbackPolicy.cs
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Caching.Resilience;

/// <summary>
/// Fallback policy that provides graceful degradation when cache providers fail.
/// Falls back to local memory cache or factory function.
/// </summary>
public class FallbackPolicy
{
    private readonly IMemoryCache? _fallbackCache;
    private readonly ILogger? _logger;

    public FallbackPolicy(
        IMemoryCache? fallbackCache = null,
        ILogger? logger = null)
    {
        _fallbackCache = fallbackCache;
        _logger = logger;
    }

    /// <summary>
    /// Attempts fallback retrieval from memory cache.
    /// </summary>
    public T? TryFallback<T>(string key)
    {
        if (_fallbackCache != null && _fallbackCache.TryGetValue(key, out T? value))
        {
            _logger?.LogDebug("Fallback memory cache hit for key '{Key}'", key);
            return value;
        }

        _logger?.LogDebug("Fallback unavailable for key '{Key}'", key);
        return default;
    }

    /// <summary>
    /// Executes fallback and stores result in memory cache with expiration.
    /// </summary>
    public async Task<T?> TryFactoryFallbackAsync<T>(
        string key,
        Func<Task<T>> factory,
        TimeSpan expiration,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var value = await factory().ConfigureAwait(false);
            if (value != null && _fallbackCache != null)
            {
                _fallbackCache.Set(key, value, expiration);
                _logger?.LogDebug("Factory fallback cached for key '{Key}'", key);
            }
            return value;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Factory fallback failed for key '{Key}'", key);
            return default;
        }
    }
}
