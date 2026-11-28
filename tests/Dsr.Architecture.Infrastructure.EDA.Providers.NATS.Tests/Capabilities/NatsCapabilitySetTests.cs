using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Capabilities;

/// <summary>
/// Construction, equality, and dimension-coverage tests for
/// <c>NatsCapabilitySet</c>. The type is a frozen value record with trivial
/// invariants; tests focus on the contract rather than behavior.
/// </summary>
public sealed class NatsCapabilitySetTests
{
    // ── Construction ─────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Construction_Binds_Dimensions_As_Provided()
    {
        var set = new NatsCapabilitySet(
            Durability.Persistent,
            RetrySupport.ServerDriven,
            OrderingGuarantee.PerSubjectPerConsumer);

        set.Durability.Should().Be(Durability.Persistent);
        set.RetrySupport.Should().Be(RetrySupport.ServerDriven);
        set.OrderingGuarantee.Should().Be(OrderingGuarantee.PerSubjectPerConsumer);
    }

    // ── Value-semantic equality ──────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Equal_Sets_Are_Equal()
    {
        var a = new NatsCapabilitySet(Durability.None, RetrySupport.None, OrderingGuarantee.None);
        var b = new NatsCapabilitySet(Durability.None, RetrySupport.None, OrderingGuarantee.None);

        (a == b).Should().BeTrue();
        a.GetHashCode().Should().Be(b.GetHashCode());
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Sets_Differing_In_Any_Dimension_Are_Not_Equal()
    {
        var baseline = new NatsCapabilitySet(Durability.None, RetrySupport.None, OrderingGuarantee.None);

        var variants = new[]
        {
            new NatsCapabilitySet(Durability.Persistent, RetrySupport.None, OrderingGuarantee.None),
            new NatsCapabilitySet(Durability.None, RetrySupport.ServerDriven, OrderingGuarantee.None),
            new NatsCapabilitySet(Durability.None, RetrySupport.None, OrderingGuarantee.PerSubjectPerConsumer),
        };

        foreach (var variant in variants)
        {
            (baseline == variant).Should().BeFalse(
                $"sets differing in any dimension must not be equal (variant={variant})");
        }
    }

    // ── Dimension coverage exhaustiveness ────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Durability_Dimension_Has_Exactly_The_Expected_Values()
    {
        var values = Enum.GetValues<Durability>();
        values.Should().BeEquivalentTo(new[] { Durability.None, Durability.Persistent });
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RetrySupport_Dimension_Has_Exactly_The_Expected_Values()
    {
        var values = Enum.GetValues<RetrySupport>();
        values.Should().BeEquivalentTo(new[] { RetrySupport.None, RetrySupport.ServerDriven });
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void OrderingGuarantee_Dimension_Has_Exactly_The_Expected_Values()
    {
        var values = Enum.GetValues<OrderingGuarantee>();
        values.Should().BeEquivalentTo(new[] { OrderingGuarantee.None, OrderingGuarantee.PerSubjectPerConsumer });
    }

    // ── Immutability: no mutator exists ──────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void CapabilitySet_Exposes_No_Setters()
    {
        var properties = typeof(NatsCapabilitySet).GetProperties(
            System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);

        foreach (var p in properties)
        {
            var setter = p.GetSetMethod(nonPublic: true);
            if (setter is null) continue;
            // Init-only setters have the IsInitOnly modifier on their return-parameter modreq list.
            // We permit init-only; we forbid fully mutable setters.
            var returnParameter = setter.ReturnParameter;
            var modReqs = returnParameter.GetRequiredCustomModifiers();
            var isInitOnly = modReqs.Any(t => t.FullName == "System.Runtime.CompilerServices.IsExternalInit");
            isInitOnly.Should().BeTrue(
                $"property {p.Name} must be init-only; fully mutable setters violate the frozen invariant");
        }
    }
}
