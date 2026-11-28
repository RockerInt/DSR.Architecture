using System.Reflection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Capabilities;

/// <summary>
/// Architectural guard enforcing that no hot-path component references the
/// capability model (<see cref="NatsCapabilitySet"/>,
/// <see cref="NatsCapabilityResolver"/>, <see cref="NatsCapabilityValidator"/>)
/// at compile time. Hot-path components are types whose namespace ends with
/// <c>.Bus</c>, <c>.Subscriptions</c>, or <c>.Connection</c>.
/// </summary>
/// <remarks>
/// Static, type-graph-level check: iterates every type in the provider
/// assembly, filters to hot-path namespaces, and asserts that every
/// declared field, property, method parameter, method return type, and
/// constructor parameter avoids the capability model. CI-blocking from
/// Step 13 per Execution Plan §3 (vNext+7 Patch 3).
/// </remarks>
public sealed class CapabilityRuntimeIsolationGuard
{
    private static readonly Assembly ProviderAssembly = typeof(NatsCapabilitySet).Assembly;

    private static readonly HashSet<Type> ForbiddenTypes = new()
    {
        typeof(NatsCapabilitySet),
        typeof(NatsCapabilityResolver),
        typeof(NatsCapabilityValidator),
        typeof(NatsCapabilityResolver).Assembly.GetType(
            "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities.NatsCapabilityResolver")!,
    };

    private static readonly string[] HotPathNamespaceSuffixes =
    [
        ".Bus",
        ".Subscriptions",
        ".Connection",
    ];

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void No_HotPath_Type_References_Capability_Model()
    {
        var offenders = new List<string>();

        foreach (var type in ProviderAssembly.GetTypes())
        {
            if (type.Namespace is null) continue;
            if (!HotPathNamespaceSuffixes.Any(s => type.Namespace.EndsWith(s, StringComparison.Ordinal))) continue;

            // Fields
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Static |
                                                 BindingFlags.Public | BindingFlags.NonPublic |
                                                 BindingFlags.DeclaredOnly))
            {
                if (IsForbidden(field.FieldType))
                {
                    offenders.Add($"{type.FullName}.{field.Name} (field of {field.FieldType.Name})");
                }
            }

            // Properties
            foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Static |
                                                        BindingFlags.Public | BindingFlags.NonPublic |
                                                        BindingFlags.DeclaredOnly))
            {
                if (IsForbidden(property.PropertyType))
                {
                    offenders.Add($"{type.FullName}.{property.Name} (property of {property.PropertyType.Name})");
                }
            }

            // Constructors
            foreach (var ctor in type.GetConstructors(BindingFlags.Instance |
                                                     BindingFlags.Public | BindingFlags.NonPublic |
                                                     BindingFlags.DeclaredOnly))
            {
                foreach (var parameter in ctor.GetParameters())
                {
                    if (IsForbidden(parameter.ParameterType))
                    {
                        offenders.Add($"{type.FullName}..ctor({parameter.Name}: {parameter.ParameterType.Name})");
                    }
                }
            }

            // Methods (parameters + return)
            foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Static |
                                                   BindingFlags.Public | BindingFlags.NonPublic |
                                                   BindingFlags.DeclaredOnly))
            {
                if (IsForbidden(method.ReturnType))
                {
                    offenders.Add($"{type.FullName}.{method.Name} (returns {method.ReturnType.Name})");
                }
                foreach (var parameter in method.GetParameters())
                {
                    if (IsForbidden(parameter.ParameterType))
                    {
                        offenders.Add($"{type.FullName}.{method.Name}({parameter.Name}: {parameter.ParameterType.Name})");
                    }
                }
            }
        }

        offenders.Should().BeEmpty(
            "no type under Bus/, Subscriptions/, or Connection/ may reference the capability model " +
            "(NatsCapabilitySet, NatsCapabilityResolver, NatsCapabilityValidator); found illicit references: " +
            string.Join("; ", offenders));
    }

    private static bool IsForbidden(Type t)
    {
        if (ForbiddenTypes.Contains(t)) return true;
        if (t.IsGenericType && ForbiddenTypes.Contains(t.GetGenericTypeDefinition())) return true;
        return false;
    }
}
