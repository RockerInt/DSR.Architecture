using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Dsr.Architecture.Application.UseCases;

namespace Dsr.Architecture.Application.Dispatching;

/// <summary>
/// Cumulative use case registration state of one <c>IServiceCollection</c>,
/// merged across every <c>AddDsrApplication</c> call. It owns the one-handler
/// check (duplicates, eagerly at the introducing call), the one shared
/// missing-handler routine used by both check points (host start and first
/// dispatcher resolution) and the invoker registry build.
/// </summary>
internal sealed class UseCaseRegistrationState
{
    private readonly object _gate = new();
    private readonly List<string> _sources = [];
    private readonly HashSet<Type> _useCases = [];
    private readonly Dictionary<Type, HandlerEntry> _handlers = [];
    private bool _validated;

    /// <summary>
    /// Scans one call's assemblies and merges the result. Throws on a duplicate
    /// handler without changing the state. Returns the handler registrations
    /// (service type, implementation type) of this call.
    /// </summary>
    [RequiresUnreferencedCode("Scans assemblies for use case handlers by reflection.")]
    [RequiresDynamicCode("Builds closed generic invokers at registration.")]
    public IReadOnlyList<(Type Service, Type Implementation)> Merge(IReadOnlyCollection<Assembly> assemblies)
    {
        var source = string.Join(
            ", ",
            assemblies.Distinct().Select(a => a.GetName().Name ?? a.FullName ?? "?").Order(StringComparer.Ordinal));

        var scan = Scan(assemblies);

        lock (_gate)
        {
            var errors = FindDuplicateErrors(scan.Handlers, source);
            if (errors.Count > 0)
            {
                errors.Sort(StringComparer.Ordinal);
                throw new InvalidOperationException(
                    "AddDsrApplication found invalid use case handler registrations. " + string.Join(" ", errors));
            }

            _sources.Add(source);
            _useCases.UnionWith(scan.UseCases);

            var registrations = new List<(Type, Type)>();
            foreach (var (handlerInterface, handlerTypes) in scan.Handlers)
            {
                var distinct = handlerTypes[0];
                registrations.Add((handlerInterface, distinct));
                var useCase = handlerInterface.GetGenericArguments()[0];
                if (_handlers.ContainsKey(useCase)) continue;

                var invoker = Activator.CreateInstance(
                    typeof(UseCaseInvoker<,>).MakeGenericType(handlerInterface.GetGenericArguments()))!;
                _handlers[useCase] = new HandlerEntry(distinct, source, invoker);
            }

            _validated = false;
            return registrations;
        }
    }

    /// <summary>
    /// The shared missing-handler routine. Returns the full actionable message,
    /// or <see langword="null"/> when every use case has a handler. Never
    /// resolves a handler.
    /// </summary>
    public string? FindMissingHandlers()
    {
        lock (_gate)
        {
            return BuildMissingMessage();
        }
    }

    /// <summary>Marks the current state as validated.</summary>
    public void MarkValidated()
    {
        lock (_gate)
        {
            _validated = true;
        }
    }

    /// <summary>
    /// Builds the registry. Runs the missing-handler check first unless the
    /// host-start validation already passed; a failure throws
    /// <see cref="InvalidOperationException"/> with the same text.
    /// </summary>
    public UseCaseInvokerRegistry BuildRegistry()
    {
        lock (_gate)
        {
            if (!_validated)
            {
                var message = BuildMissingMessage();
                if (message is not null) throw new InvalidOperationException(message);
                _validated = true;
            }

            return new UseCaseInvokerRegistry(
                _handlers.ToDictionary(pair => pair.Key, pair => pair.Value.Invoker));
        }
    }

    private string? BuildMissingMessage()
    {
        var missing = _useCases
            .Where(u => !_handlers.ContainsKey(u))
            .Select(Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (missing.Length == 0) return null;

        var sources = _sources.Distinct().Order(StringComparer.Ordinal).ToArray();
        return "AddDsrApplication found invalid use case handler registrations. " +
            string.Join(" ", missing.Select(n => $"Use case '{n}' has no IUseCaseHandler in the scanned assemblies.")) +
            " Scanned assemblies per AddDsrApplication call: " +
            string.Join("; ", sources.Select(s => $"[{s}]")) + ".";
    }

    private List<string> FindDuplicateErrors(Dictionary<Type, List<Type>> callHandlers, string source)
    {
        var errors = new List<string>();
        foreach (var (handlerInterface, handlerTypes) in callHandlers)
        {
            var useCase = handlerInterface.GetGenericArguments()[0];
            var candidates = handlerTypes.Select(t => (Type: t, Source: source)).ToList();
            if (_handlers.TryGetValue(useCase, out var existing) &&
                candidates.TrueForAll(c => c.Type != existing.HandlerType))
            {
                candidates.Add((existing.HandlerType, existing.Source));
            }

            if (candidates.Select(c => c.Type).Distinct().Count() < 2) continue;

            var described = candidates
                .OrderBy(c => Name(c.Type), StringComparer.Ordinal)
                .Select(c => $"{Name(c.Type)} (scanned from: {c.Source})");
            errors.Add(
                $"Use case '{Name(useCase)}' has more than one handler: " + string.Join(", ", described) + ".");
        }

        return errors;
    }

    [RequiresUnreferencedCode("Scans assemblies for use case handlers by reflection.")]
    private static (Dictionary<Type, List<Type>> Handlers, HashSet<Type> UseCases) Scan(
        IReadOnlyCollection<Assembly> assemblies)
    {
        var handlers = new Dictionary<Type, List<Type>>();
        var useCases = new HashSet<Type>();

        var types = assemblies
            .Distinct()
            .SelectMany(LoadTypes)
            .Where(t => t is { IsAbstract: false, IsInterface: false, ContainsGenericParameters: false });

        foreach (var type in types)
        {
            foreach (var implemented in type.GetInterfaces())
            {
                if (!implemented.IsGenericType) continue;
                var definition = implemented.GetGenericTypeDefinition();

                if (definition == typeof(IUseCaseHandler<,>))
                {
                    if (!handlers.TryGetValue(implemented, out var list))
                        handlers[implemented] = list = [];
                    list.Add(type);
                }
                else if (definition == typeof(IUseCase<>))
                {
                    useCases.Add(type);
                }
            }
        }

        return (handlers, useCases);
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

    private static string Name(Type type) => type.FullName ?? type.Name;

    private sealed record HandlerEntry(Type HandlerType, string Source, object Invoker);
}
