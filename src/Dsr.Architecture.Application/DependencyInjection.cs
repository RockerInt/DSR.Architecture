using System.Reflection;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.Settings;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Observability.DependencyInjection;

namespace Dsr.Architecture.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the Application pipeline. Order of <c>AddOpenBehavior</c>
    /// calls determines order of execution — outermost first.
    /// </summary>
    public static IServiceCollection AddDsrApplication(
        this IServiceCollection services,
        IConfiguration configuration,
        params Assembly[] scanAssemblies)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<ApplicationPipelineOptions>(
            configuration.GetSection(ApplicationPipelineOptions.SectionName));
        services.Configure<LoggingRedactionOptions>(
            configuration.GetSection(LoggingRedactionOptions.SectionName));

        services.TryAddSingleton<ApplicationTelemetry>();
        services.TryAddSingleton<IErrorPolicy, DefaultErrorPolicy>();
        services.TryAddSingleton<IRequestSanitizer, NoOpRequestSanitizer>();

        // Framework-wide outcome telemetry seam.
        services.AddDsrObservability();

        services.TryAddSingleton<DefaultCorrelationContext>();
        services.TryAddSingleton<ICorrelationContext>(
            sp => sp.GetRequiredService<DefaultCorrelationContext>());
        services.TryAddSingleton<ICorrelationContextInitializer>(
            sp => sp.GetRequiredService<DefaultCorrelationContext>());

        services.TryAddScoped(typeof(ValidatorCache<>));
        services.TryAddScoped(typeof(AuthorizerCache<>));
        services.TryAddSingleton<MetricsSinkCache>();

        var assemblies = scanAssemblies is { Length: > 0 }
            ? scanAssemblies
            : [typeof(DependencyInjection).Assembly];

        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssemblies(assemblies);

            // Default order — outermost first:
            //   1. Validation → 2. Authorization → 3. Logging →
            //   4. Metrics → 5. ExceptionHandling → 6. Idempotency →
            //   7. Transaction → 8. DomainEventDispatch.
            cfg.AddOpenBehavior(typeof(ValidationBehavior<,>));
            cfg.AddOpenBehavior(typeof(AuthorizationBehavior<,>));
            cfg.AddOpenBehavior(typeof(LoggingBehavior<,>));
            cfg.AddOpenBehavior(typeof(MetricsBehavior<,>));
            cfg.AddOpenBehavior(typeof(ExceptionHandlingBehavior<,>));
            cfg.AddOpenBehavior(typeof(IdempotencyBehavior<,>));
            cfg.AddOpenBehavior(typeof(TransactionBehavior<,>));
            cfg.AddOpenBehavior(typeof(DomainEventDispatchBehavior<,>));
        });

        services.AddValidatorsFromAssemblies(assemblies, includeInternalTypes: true);

        return services;
    }

    private sealed class NoOpRequestSanitizer : IRequestSanitizer
    {
        public object? Redact(object? payload) => payload?.GetType().Name;
    }
}
