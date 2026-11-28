using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Dsr.Architecture.Observability.Outcome;

namespace Dsr.Architecture.Observability.DependencyInjection;

/// <summary>
/// Framework-wide observability registration. Idempotent — consumers
/// that already called this from another module get the same singleton.
/// </summary>
public static class ObservabilityServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="OutcomeMetrics"/> as a singleton so
    /// <see cref="Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions"/>
    /// consumers (Application behaviors, EDA middleware, API edge) resolve
    /// the same <see cref="System.Diagnostics.Metrics.Meter"/> and counter.
    /// </summary>
    public static IServiceCollection AddDsrObservability(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<OutcomeMetrics>();
        return services;
    }
}
