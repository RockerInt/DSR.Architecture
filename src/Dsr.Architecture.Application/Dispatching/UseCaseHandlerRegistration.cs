using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Application.Dispatching;

/// <summary>
/// Scans assemblies for use cases and their handlers, merges each call into the
/// per-collection state, fails fast on a duplicate handler at the introducing
/// call, registers handlers as transient, and defers the missing-handler check to
/// host start (or first dispatcher resolution without a host).
/// </summary>
internal static class UseCaseHandlerRegistration
{
    [RequiresUnreferencedCode("Scans assemblies for use case handlers by reflection.")]
    [RequiresDynamicCode("Builds closed generic invokers at registration.")]
    public static void AddUseCaseHandlers(IServiceCollection services, IReadOnlyCollection<Assembly> assemblies)
    {
        var state = GetOrAddState(services);
        var registrations = state.Merge(assemblies);

        foreach (var (service, implementation) in registrations)
            services.TryAddTransient(service, implementation);
    }

    private static UseCaseRegistrationState GetOrAddState(IServiceCollection services)
    {
        var existing = services.LastOrDefault(d => d.ServiceType == typeof(UseCaseRegistrationState));
        if (existing?.ImplementationInstance is UseCaseRegistrationState previous) return previous;

        var state = new UseCaseRegistrationState();
        services.AddSingleton(state);
        services.AddSingleton<IValidateOptions<UseCaseHandlerStartupOptions>>(
            new UseCaseHandlerStartupValidation(state));
        services.AddOptions<UseCaseHandlerStartupOptions>().ValidateOnStart();
        services.AddSingleton(_ => state.BuildRegistry());
        return state;
    }
}
