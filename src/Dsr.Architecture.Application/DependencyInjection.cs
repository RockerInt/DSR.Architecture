using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Application.Dispatching;
using Dsr.Architecture.Application.Settings;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Observability.DependencyInjection;

namespace Dsr.Architecture.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the Application pipeline. Scans <paramref name="scanAssemblies"/>
    /// (default: the Application assembly) for use cases and
    /// <see cref="IUseCaseHandler{TUseCase, TResponse}"/> implementations and enforces
    /// the one-handler guarantee across all calls on the same container: every
    /// use case has exactly one handler, counting every scanned assembly of every call.
    /// A duplicate handler throws <see cref="InvalidOperationException"/> at the
    /// <c>AddDsrApplication</c> call that introduces it. A use case without a handler
    /// throws <c>OptionsValidationException</c> at host start (options startup
    /// validation, before any hosted service starts); without a host it throws
    /// <see cref="InvalidOperationException"/>, with the same text, at the first
    /// resolution of <see cref="IUseCaseDispatcher"/>. <c>ValidateOnBuild</c> alone does
    /// not run the missing-handler check. Registers
    /// <see cref="IUseCaseDispatcher"/>, the handlers and the default behaviors as
    /// transient; the order of the behavior registrations determines the order of
    /// execution, outermost first. A handler registered by hand outside the scan is
    /// not dispatched. Repeated calls register the dispatcher and each behavior once.
    /// </summary>
    [RequiresUnreferencedCode("Scans assemblies for use case handlers by reflection.")]
    [RequiresDynamicCode("Builds closed generic invokers at registration.")]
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

        UseCaseHandlerRegistration.AddUseCaseHandlers(services, assemblies);
        services.TryAddTransient<IUseCaseDispatcher, UseCaseDispatcher>();

        // Default order — outermost first:
        //   1. Validation → 2. Authorization → 3. Logging →
        //   4. Metrics → 5. ExceptionHandling → 6. Idempotency →
        //   7. Transaction → 8. DomainEventDispatch.
        services.TryAddEnumerable(ServiceDescriptor.Transient(typeof(IUseCaseBehavior<,>), typeof(ValidationBehavior<,>)));
        services.TryAddEnumerable(ServiceDescriptor.Transient(typeof(IUseCaseBehavior<,>), typeof(AuthorizationBehavior<,>)));
        services.TryAddEnumerable(ServiceDescriptor.Transient(typeof(IUseCaseBehavior<,>), typeof(LoggingBehavior<,>)));
        services.TryAddEnumerable(ServiceDescriptor.Transient(typeof(IUseCaseBehavior<,>), typeof(MetricsBehavior<,>)));
        services.TryAddEnumerable(ServiceDescriptor.Transient(typeof(IUseCaseBehavior<,>), typeof(ExceptionHandlingBehavior<,>)));
        services.TryAddEnumerable(ServiceDescriptor.Transient(typeof(IUseCaseBehavior<,>), typeof(IdempotencyBehavior<,>)));
        services.TryAddEnumerable(ServiceDescriptor.Transient(typeof(IUseCaseBehavior<,>), typeof(TransactionBehavior<,>)));
        services.TryAddEnumerable(ServiceDescriptor.Transient(typeof(IUseCaseBehavior<,>), typeof(DomainEventDispatchBehavior<,>)));

        services.AddValidatorsFromAssemblies(assemblies, includeInternalTypes: true);

        return services;
    }

    private sealed class NoOpRequestSanitizer : IRequestSanitizer
    {
        public object? Redact(object? payload) => payload?.GetType().Name;
    }
}
