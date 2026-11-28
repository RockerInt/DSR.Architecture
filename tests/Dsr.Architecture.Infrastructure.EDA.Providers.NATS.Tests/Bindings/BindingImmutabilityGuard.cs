using System.Reflection;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Bindings;

/// <summary>
/// Architectural guard enforcing the <c>NatsTransportBindings</c> contract
/// (Micro Plan vNext+6 Step 12 + vNext+7 Patch 2 + vNext+8 Patch 2).
/// Static, type-graph-level checks: no runtime execution of production code.
/// </summary>
/// <remarks>
/// Asserts:
/// <list type="number">
///   <item><description>No mutator methods (<c>Set*</c>, <c>Replace*</c>, <c>Recompute*</c>, <c>Add*</c>, <c>Remove*</c>, <c>Clear*</c>).</description></item>
///   <item><description>All instance fields are <c>readonly</c>.</description></item>
///   <item><description>No publicly or internally readable property of a capability-dimension type (<c>Durability</c>, <c>RetrySupport</c>, <c>OrderingGuarantee</c>) and no property of <c>NatsCapabilitySet</c>.</description></item>
///   <item><description>Sole producer — only <c>NatsBindingMaterializer</c> constructs the type.</description></item>
///   <item><description>No <c>Try*</c> lookup method is exposed at any visibility — total semantics only.</description></item>
/// </list>
/// CI-blocking from Step 13 per Execution Plan §3.
/// </remarks>
public sealed class BindingImmutabilityGuard
{
    private static readonly Type BindingsType = typeof(NatsTransportBindings);
    private static readonly Assembly ProviderAssembly = BindingsType.Assembly;

    private static readonly string[] ForbiddenMethodPrefixes =
    [
        "Set",
        "Replace",
        "Recompute",
        "Add",
        "Remove",
        "Clear",
    ];

    private static readonly Type[] ForbiddenPropertyTypes =
    [
        typeof(Durability),
        typeof(RetrySupport),
        typeof(OrderingGuarantee),
        typeof(NatsCapabilitySet),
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

    // ── 1. No mutator methods ────────────────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Bindings_Type_Defines_No_Mutator_Methods()
    {
        var offenders = BindingsType
            .GetMethods(
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName) // exclude property accessors (get_Foo)
            .Where(m => ForbiddenMethodPrefixes.Any(p => m.Name.StartsWith(p, StringComparison.Ordinal)))
            .Select(m => m.Name)
            .ToList();

        offenders.Should().BeEmpty(
            "NatsTransportBindings must not expose mutator methods; found: " + string.Join(", ", offenders));
    }

    // ── 2. All fields are readonly ───────────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void All_Instance_Fields_Are_Readonly()
    {
        var fields = BindingsType.GetFields(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

        foreach (var field in fields)
        {
            field.IsInitOnly.Should().BeTrue(
                $"{BindingsType.Name}.{field.Name} must be readonly to preserve the frozen-registry invariant");
        }
    }

    // ── 3. No capability-dimension or capability-set properties ──────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void No_Capability_Dimension_Or_CapabilitySet_Properties()
    {
        var properties = BindingsType.GetProperties(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

        foreach (var property in properties)
        {
            ForbiddenPropertyTypes.Should().NotContain(property.PropertyType,
                $"{BindingsType.Name}.{property.Name} exposes a capability type ({property.PropertyType.Name}); hot-path code must not see dimension values");
        }
    }

    // ── 4. Sole producer ─────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Only_Allowed_Types_Construct_NatsTransportBindings()
    {
        // A type "constructs" the bindings if it declares a method (incl. constructor)
        // whose return type is NatsTransportBindings directly, or a generic whose
        // type arguments include NatsTransportBindings (e.g., the materializer's
        // ValueTuple<NatsTransportBindings, NatsConnectionDescriptor>, or any rogue
        // Task<NatsTransportBindings>, IEnumerable<NatsTransportBindings>, …).
        // The allow-list keeps the materializer green; anyone else is an offender.
        var offenders = new List<string>();

        foreach (var type in ProviderAssembly.GetTypes())
        {
            if (type == BindingsType) continue;

            var methods = type.GetMethods(
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.DeclaredOnly);

            foreach (var method in methods)
            {
                if (ReturnTypeReferencesBindings(method.ReturnType) &&
                    !AllowedProducerTypeNames.Contains(type.Name))
                {
                    offenders.Add($"{type.Name}.{method.Name}");
                }
            }
        }

        offenders.Should().BeEmpty(
            "only NatsBindingMaterializer may produce NatsTransportBindings (direct or via generic/tuple return); found illicit producers: " +
            string.Join(", ", offenders));
    }

    private static bool ReturnTypeReferencesBindings(Type returnType)
    {
        if (returnType == BindingsType) return true;
        if (!returnType.IsGenericType) return false;

        foreach (var arg in returnType.GetGenericArguments())
        {
            if (arg == BindingsType) return true;
        }
        return false;
    }

    // ── 5. No Try* lookup surface exposed to hot path ────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Bindings_Type_Exposes_No_Try_Lookup_Methods()
    {
        var offenders = BindingsType
            .GetMethods(
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName)
            .Where(m => m.Name.StartsWith("Try", StringComparison.Ordinal))
            .Select(m => m.Name)
            .ToList();

        offenders.Should().BeEmpty(
            "NatsTransportBindings must expose only total lookup semantics; Try* methods are forbidden on the hot path (vNext+8 Patch 2). Found: " +
            string.Join(", ", offenders));
    }

    // ── 6. Behavioral: total lookup throws on miss ───────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void GetPublisher_On_Unknown_Key_Throws_KeyNotFoundException()
    {
        var bindings = new NatsTransportBindings(
            new Dictionary<string, IEventPublisher>(StringComparer.Ordinal),
            new Dictionary<string, IBoundSubscription>(StringComparer.Ordinal));

        var act = () => bindings.GetPublisher("missing-key");

        act.Should().Throw<KeyNotFoundException>()
            .WithMessage("*binding key space is closed at Phase 2*");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetSubscription_On_Unknown_Key_Throws_KeyNotFoundException()
    {
        var bindings = new NatsTransportBindings(
            new Dictionary<string, IEventPublisher>(StringComparer.Ordinal),
            new Dictionary<string, IBoundSubscription>(StringComparer.Ordinal));

        var act = () => bindings.GetSubscription("missing-key");

        act.Should().Throw<KeyNotFoundException>()
            .WithMessage("*binding key space is closed at Phase 2*");
    }

    // ── 7. Constructor rejects null inputs ───────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_Publishers()
    {
        var act = () => new NatsTransportBindings(
            publishers: null!,
            subscriptions: new Dictionary<string, IBoundSubscription>(StringComparer.Ordinal));
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_Subscriptions()
    {
        var act = () => new NatsTransportBindings(
            publishers: new Dictionary<string, IEventPublisher>(StringComparer.Ordinal),
            subscriptions: null!);
        act.Should().Throw<ArgumentNullException>();
    }
}
