using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Capabilities;

/// <summary>
/// Resolver contract tests. The resolver is a pure switch over
/// <see cref="NatsTransportMode"/>; tests assert the full dimension mapping
/// per transport mode, idempotence (same input → same output), and that
/// unknown modes fail loudly rather than producing a default capability set.
/// </summary>
public sealed class NatsCapabilityResolverTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void Resolve_CoreNats_Produces_All_None_Dimensions()
    {
        var set = NatsCapabilityResolver.Resolve(NatsTransportMode.CoreNats);

        set.Durability.Should().Be(Durability.None);
        set.RetrySupport.Should().Be(RetrySupport.None);
        set.OrderingGuarantee.Should().Be(OrderingGuarantee.None);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Resolve_JetStream_Produces_Full_Capability_Dimensions()
    {
        var set = NatsCapabilityResolver.Resolve(NatsTransportMode.JetStream);

        set.Durability.Should().Be(Durability.Persistent);
        set.RetrySupport.Should().Be(RetrySupport.ServerDriven);
        set.OrderingGuarantee.Should().Be(OrderingGuarantee.PerSubjectPerConsumer);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Resolve_Is_Idempotent_Per_Mode()
    {
        var a = NatsCapabilityResolver.Resolve(NatsTransportMode.CoreNats);
        var b = NatsCapabilityResolver.Resolve(NatsTransportMode.CoreNats);
        var c = NatsCapabilityResolver.Resolve(NatsTransportMode.JetStream);
        var d = NatsCapabilityResolver.Resolve(NatsTransportMode.JetStream);

        a.Should().Be(b, "core-NATS resolution must be deterministic across calls");
        c.Should().Be(d, "JetStream resolution must be deterministic across calls");
        a.Should().NotBe(c, "core-NATS and JetStream must resolve to distinct capability sets");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Resolve_Unknown_Mode_Throws()
    {
        // Cast an out-of-range int to NatsTransportMode to simulate a future-added enum
        // value reaching the resolver without explicit handling. The resolver must fail
        // loudly rather than silently defaulting.
        var unknown = (NatsTransportMode)999;

        var act = () => NatsCapabilityResolver.Resolve(unknown);

        act.Should().Throw<ArgumentOutOfRangeException>()
            .Where(e => e.ParamName == "mode");
    }
}
