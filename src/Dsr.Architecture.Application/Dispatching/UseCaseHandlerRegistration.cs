using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Dsr.Architecture.Application.UseCases;

namespace Dsr.Architecture.Application.Dispatching;

/// <summary>
/// Scans assemblies for use cases and their handlers, fails fast on a missing
/// or duplicate handler, registers handlers as transient, and builds the
/// per-type invoker registry.
/// </summary>
internal static class UseCaseHandlerRegistration
{
    [RequiresUnreferencedCode("Scans assemblies for use case handlers by reflection.")]
    [RequiresDynamicCode("Builds closed generic invokers at registration.")]
    public static void AddUseCaseHandlers(IServiceCollection services, IReadOnlyCollection<Assembly> assemblies)
    {
        var types = assemblies
            .Distinct()
            .SelectMany(LoadTypes)
            .Where(IsConcreteClosedType)
            .ToArray();

        var handlersByInterface = new Dictionary<Type, List<Type>>();
        var useCaseTypes = new HashSet<Type>();

        foreach (var type in types)
        {
            foreach (var implemented in type.GetInterfaces())
            {
                if (!implemented.IsGenericType) continue;
                var definition = implemented.GetGenericTypeDefinition();

                if (definition == typeof(IUseCaseHandler<,>))
                {
                    if (!handlersByInterface.TryGetValue(implemented, out var list))
                        handlersByInterface[implemented] = list = [];
                    list.Add(type);
                }
                else if (definition == typeof(IUseCase<>))
                {
                    useCaseTypes.Add(type);
                }
            }
        }

        ThrowOnInvalidHandlers(handlersByInterface, useCaseTypes);

        var invokers = new Dictionary<Type, object>();
        foreach (var (handlerInterface, handlerTypes) in handlersByInterface)
        {
            services.TryAddTransient(handlerInterface, handlerTypes[0]);
            var arguments = handlerInterface.GetGenericArguments();
            invokers[arguments[0]] = Activator.CreateInstance(
                typeof(UseCaseInvoker<,>).MakeGenericType(arguments))!;
        }

        PublishRegistry(services, invokers);
    }

    private static void ThrowOnInvalidHandlers(
        Dictionary<Type, List<Type>> handlersByInterface,
        HashSet<Type> useCaseTypes)
    {
        var errors = new List<string>();

        var handled = handlersByInterface.Keys.Select(i => i.GetGenericArguments()[0]).ToHashSet();
        foreach (var useCase in useCaseTypes.Where(u => !handled.Contains(u)).OrderBy(Name, StringComparer.Ordinal))
            errors.Add($"Use case '{Name(useCase)}' has no IUseCaseHandler in the scanned assemblies.");

        foreach (var (handlerInterface, handlerTypes) in handlersByInterface)
        {
            if (handlerTypes.Count < 2) continue;
            var names = handlerTypes.Select(Name).OrderBy(n => n, StringComparer.Ordinal);
            errors.Add(
                $"Use case '{Name(handlerInterface.GetGenericArguments()[0])}' has more than one handler: " +
                string.Join(", ", names) + ".");
        }

        if (errors.Count == 0) return;

        errors.Sort(StringComparer.Ordinal);
        throw new InvalidOperationException(
            "AddDsrApplication found invalid use case handler registrations. " + string.Join(" ", errors));
    }

    private static void PublishRegistry(IServiceCollection services, Dictionary<Type, object> invokers)
    {
        var existing = services.LastOrDefault(d => d.ServiceType == typeof(UseCaseInvokerRegistry));
        if (existing?.ImplementationInstance is UseCaseInvokerRegistry previous)
        {
            foreach (var (useCase, invoker) in previous.Invokers)
                invokers.TryAdd(useCase, invoker);
            services.Remove(existing);
        }

        services.AddSingleton(new UseCaseInvokerRegistry(invokers));
    }

    private static Type[] LoadTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t is not null).Select(t => t!).ToArray();
        }
    }

    private static bool IsConcreteClosedType(Type type) =>
        type is { IsAbstract: false, IsInterface: false, ContainsGenericParameters: false };

    private static string Name(Type type) => type.FullName ?? type.Name;
}
