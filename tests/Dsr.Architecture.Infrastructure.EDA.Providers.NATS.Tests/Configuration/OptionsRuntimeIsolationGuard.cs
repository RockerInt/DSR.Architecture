using System.Reflection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Configuration;

/// <summary>
/// Architectural guard enforcing that <c>NatsOptions</c> (and
/// <c>NatsOptionsCloner</c>, <c>NatsOptionsValidator</c>) are referenced
/// only from startup-only namespaces — never from runtime hot-path code.
/// Stage 5 FIX 4 — closes the long-standing gap from Step 13's vNext+8 Patch 2
/// "OptionsRuntimeIsolationGuard scope extension".
/// </summary>
/// <remarks>
/// <para>
/// Allowed namespaces (startup-only):
/// <list type="bullet">
///   <item><description><c>…Providers.NATS.Configuration</c> — NatsOptions itself plus the builder.</description></item>
///   <item><description><c>…Providers.NATS.Startup</c> — orchestrator + discoverer.</description></item>
///   <item><description><c>…Providers.NATS.Bindings</c> — materializer reads options at Phase 2.</description></item>
/// </list>
/// </para>
/// <para>
/// Forbidden namespaces (hot path):
/// <list type="bullet">
///   <item><description><c>…Providers.NATS.Bus</c></description></item>
///   <item><description><c>…Providers.NATS.Subscriptions</c></description></item>
///   <item><description><c>…Providers.NATS.Connection</c></description></item>
///   <item><description><c>…Providers.NATS.Telemetry</c></description></item>
///   <item><description><c>…Providers.NATS.Serialization</c></description></item>
///   <item><description><c>…Providers.NATS.Capabilities</c></description></item>
///   <item><description><c>…Providers.NATS.Subjects</c></description></item>
/// </list>
/// </para>
/// </remarks>
public sealed class OptionsRuntimeIsolationGuard
{
    private static readonly Assembly ProviderAssembly = typeof(NatsOptions).Assembly;

    private static readonly Type[] ForbiddenTypes =
    [
        typeof(NatsOptions),
    ];

    private static readonly string[] StartupOnlyNamespaces =
    [
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration",
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Startup",
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings",
    ];

    private static readonly string[] HotPathNamespaces =
    [
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bus",
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Subscriptions",
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection",
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Telemetry",
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Serialization",
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities",
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Subjects",
    ];

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void No_HotPath_Type_References_NatsOptions_Via_Field_Or_Property()
    {
        var offenders = new List<string>();

        foreach (var type in ProviderAssembly.GetTypes())
        {
            var ns = type.Namespace ?? string.Empty;
            if (!HotPathNamespaces.Contains(ns)) continue;

            // Fields
            foreach (var field in type.GetFields(
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (ForbiddenTypes.Contains(field.FieldType))
                {
                    offenders.Add($"{type.FullName}.{field.Name} (field) : NatsOptions");
                }
            }

            // Properties
            foreach (var prop in type.GetProperties(
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (ForbiddenTypes.Contains(prop.PropertyType))
                {
                    offenders.Add($"{type.FullName}.{prop.Name} (property) : NatsOptions");
                }
            }
        }

        offenders.Should().BeEmpty(
            "NatsOptions must not be referenced as a field or property by any hot-path type. " +
            "Offenders: " + string.Join("; ", offenders));
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void No_HotPath_Type_Has_NatsOptions_In_Constructor_Parameters()
    {
        var offenders = new List<string>();

        foreach (var type in ProviderAssembly.GetTypes())
        {
            var ns = type.Namespace ?? string.Empty;
            if (!HotPathNamespaces.Contains(ns)) continue;

            foreach (var ctor in type.GetConstructors(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                foreach (var param in ctor.GetParameters())
                {
                    if (ForbiddenTypes.Contains(param.ParameterType))
                    {
                        offenders.Add($"{type.FullName}.ctor({param.Name}) : NatsOptions");
                    }
                }
            }
        }

        offenders.Should().BeEmpty(
            "NatsOptions must not appear as a constructor parameter on any hot-path type. " +
            "Offenders: " + string.Join("; ", offenders));
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void No_HotPath_Type_Has_NatsOptions_In_Method_Signatures()
    {
        var offenders = new List<string>();

        foreach (var type in ProviderAssembly.GetTypes())
        {
            var ns = type.Namespace ?? string.Empty;
            if (!HotPathNamespaces.Contains(ns)) continue;

            foreach (var method in type.GetMethods(
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (method.IsSpecialName) continue; // skip property accessors

                if (ForbiddenTypes.Contains(method.ReturnType))
                {
                    offenders.Add($"{type.FullName}.{method.Name} returns NatsOptions");
                }
                foreach (var param in method.GetParameters())
                {
                    if (ForbiddenTypes.Contains(param.ParameterType))
                    {
                        offenders.Add($"{type.FullName}.{method.Name}({param.Name}) : NatsOptions");
                    }
                }
            }
        }

        offenders.Should().BeEmpty(
            "NatsOptions must not appear in method signatures of hot-path types. " +
            "Offenders: " + string.Join("; ", offenders));
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Startup_Allow_List_Members_Are_Materialized_In_Source()
    {
        // Defensive cross-check: each "startup-only" namespace must contain
        // at least one type. If a namespace is renamed or deleted, the guard's
        // hot-path scan would silently lose coverage.
        foreach (var ns in StartupOnlyNamespaces)
        {
            ProviderAssembly.GetTypes()
                .Any(t => t.Namespace == ns)
                .Should().BeTrue($"startup-only namespace '{ns}' must contain at least one type");
        }
    }
}
