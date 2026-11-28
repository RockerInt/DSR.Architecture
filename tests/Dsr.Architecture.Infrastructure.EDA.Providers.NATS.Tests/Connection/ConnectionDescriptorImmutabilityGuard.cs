using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Connection;

/// <summary>
/// Architectural guard enforcing the <c>NatsConnectionDescriptor</c> contract
/// (Micro Plan vNext+6 Patches 1 &amp; 5). Static, type-graph-level checks:
/// no runtime execution of production code.
/// </summary>
/// <remarks>
/// Six invariants are asserted:
/// <list type="number">
///   <item><description>Type shape — init-only properties; no settable fields; read-only collections.</description></item>
///   <item><description>Member discipline — no methods beyond record-generated plumbing.</description></item>
///   <item><description>No deferred evaluation — no <c>Lazy&lt;T&gt;</c>, <c>Func&lt;&gt;</c>, delegate, or <c>IOptions&lt;&gt;</c>-flavored members.</description></item>
///   <item><description>No forbidden references — no <c>NatsOptions</c>, <c>NatsCapabilitySet</c>, <c>NatsTransportBindings</c>, DI abstractions, or capability-dimension types in the transitive property graph.</description></item>
///   <item><description>Sole producer — instantiated only by <c>NatsBindingMaterializer</c>. The check scans direct returns and generic/tuple returns so <c>ValueTuple&lt;NatsTransportBindings, NatsConnectionDescriptor&gt;</c> is caught as production of the descriptor.</description></item>
///   <item><description>Sole consumer — accepted only by <c>NatsConnectionManager</c>.</description></item>
/// </list>
/// CI-blocking from Step 13 per Execution Plan §3 (vNext+7 Patch 3).
/// </remarks>
public sealed class ConnectionDescriptorImmutabilityGuard
{
    private static readonly Assembly ProviderAssembly = typeof(NatsConnectionDescriptor).Assembly;

    private static readonly Type[] DescriptorRelatedTypes =
    [
        typeof(NatsConnectionDescriptor),
        typeof(NatsConnectionTls),
        typeof(NatsConnectionCredentials),
    ];

    private static readonly string[] AllowedProducerTypeNames =
    [
        "NatsBindingMaterializer",
        // Pass-through holders, not constructors: NatsStartupOrchestrator.ExecutePhase2
        // returns NatsBindingMaterializer.Materialize(...) unchanged, and the internal
        // StartupResult record carries that result for NatsStartupHostedService.Result.
        // Construction still happens only in NatsBindingMaterializer.
        "NatsStartupOrchestrator",
        "StartupResult",
    ];

    private static readonly string[] AllowedConsumerTypeNames =
    [
        "NatsConnectionManager",
        // StartupResult only carries the descriptor produced by the materializer (its
        // record constructor takes it); it never opens a connection with it.
        "StartupResult",
    ];

    private static readonly string[] ForbiddenTypeFullNames =
    [
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration.NatsOptions",
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities.NatsCapabilitySet",
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities.Durability",
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities.RetrySupport",
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities.OrderingGuarantee",
        // Bindings type present as of Step 12; descriptor must not transitively reference it:
        "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings.NatsTransportBindings",
        // DI container + options abstractions:
        "System.IServiceProvider",
        "Microsoft.Extensions.Options.IOptions`1",
        "Microsoft.Extensions.Options.IOptionsMonitor`1",
        "Microsoft.Extensions.Options.IOptionsSnapshot`1",
    ];

    // ── 1. Type shape ────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void All_Properties_Are_InitOnly()
    {
        foreach (var type in DescriptorRelatedTypes)
        {
            foreach (var property in DeclaredProperties(type))
            {
                var setter = property.GetSetMethod(nonPublic: true);
                if (setter is null) continue; // read-only is fine
                IsInitOnly(setter).Should().BeTrue(
                    $"{type.Name}.{property.Name} must be init-only; fully mutable setters violate the frozen invariant");
            }
        }
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void No_Declared_Instance_Fields_With_Setters()
    {
        foreach (var type in DescriptorRelatedTypes)
        {
            var declaredFields = type.GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

            foreach (var field in declaredFields)
            {
                // Compiler-generated backing fields are always present but private. They cannot be mutated externally
                // because record init-only setters only fire during construction. We simply assert the field is not
                // declared as publicly-writable state.
                field.IsInitOnly.Should().BeTrue(
                    $"{type.Name}.{field.Name} must be readonly; records emit backing fields as readonly by default");
            }
        }
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Collection_Members_Are_ReadOnly_Or_Immutable()
    {
        foreach (var type in DescriptorRelatedTypes)
        {
            foreach (var property in DeclaredProperties(type))
            {
                var propType = property.PropertyType;
                if (!IsCollectionLike(propType)) continue;

                IsReadOnlyOrImmutableCollection(propType).Should().BeTrue(
                    $"{type.Name}.{property.Name} is a mutable collection type ({propType}); use IReadOnlyList/IReadOnlyDictionary or an ImmutableX collection instead");
            }
        }
    }

    // ── 2. Member discipline ─────────────────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Descriptor_Defines_No_Methods_Beyond_Record_Plumbing()
    {
        // Records auto-generate ToString, Equals, GetHashCode, PrintMembers, <Clone>$, op_Equality, op_Inequality,
        // Deconstruct (positional), property accessors, and EqualityContract. Nothing else is permitted on these
        // types — no business behavior, no helpers, no factories.
        var allowedMethodNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "ToString",
            "Equals",
            "GetHashCode",
            "PrintMembers",
            "<Clone>$",
            "op_Equality",
            "op_Inequality",
            "Deconstruct",
        };

        foreach (var type in DescriptorRelatedTypes)
        {
            var methods = type.GetMethods(
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.DeclaredOnly);

            foreach (var method in methods)
            {
                // Skip property accessors (get_Foo / set_Foo).
                if (method.IsSpecialName && (method.Name.StartsWith("get_", StringComparison.Ordinal) ||
                                             method.Name.StartsWith("set_", StringComparison.Ordinal)))
                {
                    continue;
                }

                allowedMethodNames.Should().Contain(method.Name,
                    $"{type.Name}.{method.Name} is a method beyond record-generated plumbing; descriptors may not carry behavior");
            }
        }
    }

    // ── 3. No deferred evaluation ────────────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void No_Property_Types_Deferred_Or_Indirect()
    {
        foreach (var type in DescriptorRelatedTypes)
        {
            foreach (var property in DeclaredProperties(type))
            {
                var propType = property.PropertyType;
                IsDeferredEvaluationShape(propType).Should().BeFalse(
                    $"{type.Name}.{property.Name} declares a deferred/indirect type ({propType}); Lazy<T>, Func<>, delegates, IOptions<>, and IServiceProvider are forbidden on the descriptor contract");
            }
        }
    }

    // ── 4. No forbidden references ───────────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Descriptor_Property_Graph_Contains_No_Forbidden_Types()
    {
        var visited = new HashSet<Type>();
        foreach (var type in DescriptorRelatedTypes)
        {
            WalkPropertyGraph(type, visited);
        }

        foreach (var t in visited)
        {
            var fullName = t.FullName ?? string.Empty;
            // Generic type definitions surface as e.g. "IOptions`1"; normalize comparison.
            var normalized = t.IsGenericType ? t.GetGenericTypeDefinition().FullName ?? fullName : fullName;

            ForbiddenTypeFullNames.Should().NotContain(normalized,
                $"descriptor transitively references forbidden type '{normalized}'");
            ForbiddenTypeFullNames.Should().NotContain(fullName,
                $"descriptor transitively references forbidden type '{fullName}'");
        }
    }

    // ── 5. Sole producer ─────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Only_Allowed_Types_Return_NatsConnectionDescriptor()
    {
        // A type "produces" the descriptor if any declared method returns it
        // directly, or returns a generic whose type arguments include the
        // descriptor (e.g., ValueTuple<NatsTransportBindings, NatsConnectionDescriptor>
        // on the materializer, Task<NatsConnectionDescriptor>, etc.). The
        // allow-list keeps the materializer green; anyone else is an offender.
        var offenders = new List<string>();

        foreach (var type in ProviderAssembly.GetTypes())
        {
            if (DescriptorRelatedTypes.Contains(type)) continue;

            foreach (var method in type.GetMethods(
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.DeclaredOnly))
            {
                if (ReturnTypeReferencesDescriptor(method.ReturnType) &&
                    !AllowedProducerTypeNames.Contains(type.Name))
                {
                    offenders.Add($"{type.Name}.{method.Name}");
                }
            }
        }

        offenders.Should().BeEmpty(
            "only NatsBindingMaterializer may produce NatsConnectionDescriptor (direct or via generic/tuple return); found illicit producers: " +
            string.Join(", ", offenders));
    }

    private static bool ReturnTypeReferencesDescriptor(Type returnType)
    {
        if (returnType == typeof(NatsConnectionDescriptor)) return true;
        if (!returnType.IsGenericType) return false;

        foreach (var arg in returnType.GetGenericArguments())
        {
            if (arg == typeof(NatsConnectionDescriptor)) return true;
        }
        return false;
    }

    // ── 6. Sole consumer ─────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Only_Allowed_Types_Accept_NatsConnectionDescriptor_As_Constructor_Parameter()
    {
        var offenders = new List<string>();

        foreach (var type in ProviderAssembly.GetTypes())
        {
            if (DescriptorRelatedTypes.Contains(type)) continue;

            foreach (var ctor in type.GetConstructors(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (ctor.GetParameters().Any(p => p.ParameterType == typeof(NatsConnectionDescriptor)) &&
                    !AllowedConsumerTypeNames.Contains(type.Name))
                {
                    offenders.Add(type.Name);
                }
            }
        }

        offenders.Should().BeEmpty(
            "only NatsConnectionManager may accept NatsConnectionDescriptor as a constructor parameter; found illicit consumers: " +
            string.Join(", ", offenders));
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private static IEnumerable<PropertyInfo> DeclaredProperties(Type type) =>
        type.GetProperties(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

    private static bool IsInitOnly(MethodInfo setter) =>
        setter.ReturnParameter.GetRequiredCustomModifiers()
              .Any(t => t.FullName == "System.Runtime.CompilerServices.IsExternalInit");

    private static bool IsCollectionLike(Type t) =>
        t != typeof(string) &&
        (typeof(IEnumerable).IsAssignableFrom(t) ||
         (t.IsGenericType && typeof(IEnumerable<>).IsAssignableFrom(t.GetGenericTypeDefinition())));

    private static bool IsReadOnlyOrImmutableCollection(Type t)
    {
        var def = t.IsGenericType ? t.GetGenericTypeDefinition() : t;
        if (def == typeof(IReadOnlyList<>) ||
            def == typeof(IReadOnlyCollection<>) ||
            def == typeof(IReadOnlyDictionary<,>) ||
            def == typeof(IReadOnlySet<>))
        {
            return true;
        }

        // ImmutableX family
        if (def.Namespace == "System.Collections.Immutable") return true;

        // Frozen family (System.Collections.Frozen)
        if (def.Namespace == "System.Collections.Frozen") return true;

        return false;
    }

    private static bool IsDeferredEvaluationShape(Type t)
    {
        if (typeof(Delegate).IsAssignableFrom(t)) return true;
        if (t.IsGenericType)
        {
            var def = t.GetGenericTypeDefinition();
            if (def == typeof(Lazy<>)) return true;
            if (def == typeof(Func<>)) return true;
            if (def.FullName is not null && def.FullName.StartsWith("System.Func`", StringComparison.Ordinal)) return true;
            if (def.FullName is not null && def.FullName.StartsWith("Microsoft.Extensions.Options.IOptions`", StringComparison.Ordinal)) return true;
            if (def.FullName is not null && def.FullName.StartsWith("Microsoft.Extensions.Options.IOptionsMonitor`", StringComparison.Ordinal)) return true;
            if (def.FullName is not null && def.FullName.StartsWith("Microsoft.Extensions.Options.IOptionsSnapshot`", StringComparison.Ordinal)) return true;
        }
        if (t == typeof(IServiceProvider)) return true;
        return false;
    }

    private static void WalkPropertyGraph(Type type, HashSet<Type> visited)
    {
        if (!visited.Add(type)) return;
        if (type.IsPrimitive || type == typeof(string) || type == typeof(TimeSpan) ||
            type == typeof(DateTime) || type.IsEnum)
        {
            return;
        }

        foreach (var property in DeclaredProperties(type))
        {
            var pt = property.PropertyType;
            var element = ExtractElementType(pt);
            if (element is not null) WalkPropertyGraph(element, visited);
            WalkPropertyGraph(pt, visited);
        }
    }

    private static Type? ExtractElementType(Type t)
    {
        if (t.IsArray) return t.GetElementType();
        if (t.IsGenericType)
        {
            var args = t.GetGenericArguments();
            if (args.Length == 1) return args[0];
            if (args.Length == 2) return args[1]; // dictionary value
        }
        return null;
    }
}
