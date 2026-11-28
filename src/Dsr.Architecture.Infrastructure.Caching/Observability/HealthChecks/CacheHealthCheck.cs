using System.Globalization;
// Dsr.Architecture.Infrastructure.Caching/Observability/HealthChecks/CacheHealthCheck.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Dsr.Architecture.Infrastructure.Caching.Observability.HealthChecks;

/// <summary>
/// Health check for the caching infrastructure.
/// Reports health based on the cache service connectivity and circuit breaker state.
/// </summary>
public class CacheHealthCheck : IHealthCheck
{
    private readonly ICacheService _cacheService;
    private readonly ICacheResiliencePolicy? _resiliencePolicy;

    public CacheHealthCheck(ICacheService cacheService, ICacheResiliencePolicy? resiliencePolicy = null)
    {
        _cacheService = cacheService;
        _resiliencePolicy = resiliencePolicy;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var circuitState = _resiliencePolicy?.GetCircuitState() ?? CircuitState.Closed;

        try
        {
            // Simple connectivity check: read/write a heartbeat key
            var heartbeatKey = "__health__ping";
            var pingValue = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.CurrentCulture);

            await _cacheService.SetAsync(heartbeatKey, pingValue, policy: null, cancellationToken).ConfigureAwait(false);
            var retrieved = await _cacheService.GetAsync<string>(heartbeatKey, cancellationToken).ConfigureAwait(false);
            await _cacheService.RemoveAsync(heartbeatKey, cancellationToken).ConfigureAwait(false);

            var isHealthy = retrieved == pingValue;

            var data = new Dictionary<string, object>
            {
                ["circuit_state"] = circuitState.ToString(),
                ["ping_latency_ms"] = "0"
            };

            return isHealthy
                ? HealthCheckResult.Healthy("Cache is operational", data)
                : HealthCheckResult.Degraded("Cache is operational but heartbeat ping/pong failed", data: data);
        }
        catch (Exception ex)
        {
            var state = circuitState;
            var severity = state == CircuitState.Open
                ? HealthStatus.Unhealthy
                : HealthStatus.Degraded;

            return new HealthCheckResult(
                severity,
                $"Cache health check failed: {ex.Message}",
                ex,
                new Dictionary<string, object> { ["circuit_state"] = state.ToString() });
        }
    }
}
