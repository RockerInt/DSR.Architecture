using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Capabilities;

/// <summary>
/// Capability-validator contract. Exhaustively covers accept + reject paths
/// along every dimension, asserts diagnostic content (mapping id, dimension,
/// declared need, bound value), and pins the outbox-eligibility cross-check
/// (Macro Plan vNext+3 R6).
/// </summary>
public sealed class NatsCapabilityValidatorTests
{
    private static readonly NatsCapabilitySet CoreNats =
        NatsCapabilityResolver.Resolve(NatsTransportMode.CoreNats);

    private static readonly NatsCapabilitySet JetStream =
        NatsCapabilityResolver.Resolve(NatsTransportMode.JetStream);

    // ── Null guards ──────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Validate_Rejects_Null_Intent()
    {
        var act = () => NatsCapabilityValidator.Validate(null!, CoreNats, out _);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Validate_Rejects_Null_Capabilities()
    {
        var intent = Intent();
        var act = () => NatsCapabilityValidator.Validate(intent, null!, out _);
        act.Should().Throw<ArgumentNullException>();
    }

    // ── Accept paths ─────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void CoreNats_Accepts_No_Declared_Requirements()
    {
        var intent = Intent();

        NatsCapabilityValidator.Validate(intent, CoreNats, out var error).Should().BeTrue(because: error);
        error.Should().BeNull();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void JetStream_Accepts_All_Declared_Requirements()
    {
        var intent = Intent(
            requiresDurability: true,
            requiresServerDrivenRetry: true,
            requiresPerSubjectOrdering: true,
            outboxDriven: true);

        NatsCapabilityValidator.Validate(intent, JetStream, out var error).Should().BeTrue(because: error);
        error.Should().BeNull();
    }

    // ── Reject — Durability dimension ────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void CoreNats_Rejects_RequiresDurability()
    {
        var intent = Intent(requiresDurability: true);

        NatsCapabilityValidator.Validate(intent, CoreNats, out var error).Should().BeFalse();

        error.Should().Contain("test-mapping");
        error.Should().Contain("Durability");
        error.Should().Contain("Persistent");
        error.Should().Contain("None");
    }

    // ── Reject — RetrySupport dimension ──────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void CoreNats_Rejects_RequiresServerDrivenRetry()
    {
        var intent = Intent(requiresServerDrivenRetry: true);

        NatsCapabilityValidator.Validate(intent, CoreNats, out var error).Should().BeFalse();

        error.Should().Contain("RetrySupport");
        error.Should().Contain("ServerDriven");
        error.Should().Contain("None");
    }

    // ── Reject — OrderingGuarantee dimension ─────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void CoreNats_Rejects_RequiresPerSubjectOrdering()
    {
        var intent = Intent(requiresPerSubjectOrdering: true);

        NatsCapabilityValidator.Validate(intent, CoreNats, out var error).Should().BeFalse();

        error.Should().Contain("OrderingGuarantee");
        error.Should().Contain("PerSubjectPerConsumer");
        error.Should().Contain("None");
    }

    // ── Reject — Outbox eligibility (R6) ─────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void CoreNats_Rejects_OutboxDriven_At_Most_Once_Subscription()
    {
        var intent = Intent(outboxDriven: true);

        NatsCapabilityValidator.Validate(intent, CoreNats, out var error).Should().BeFalse();

        error.Should().Contain("OutboxDriven");
        error.Should().Contain("Persistent");
        error.Should().Contain("ineligible");
        error.Should().Contain("vNext+3 R6");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void JetStream_Accepts_OutboxDriven_On_Persistent_Subscription()
    {
        var intent = Intent(outboxDriven: true);

        NatsCapabilityValidator.Validate(intent, JetStream, out _).Should().BeTrue();
    }

    // ── Short-circuit order: Durability → Retry → Ordering → Outbox ──────

    [Fact]
    [Trait("Category", "Unit")]
    public void First_Failing_Dimension_Is_Durability_When_Everything_Required()
    {
        var intent = Intent(
            requiresDurability: true,
            requiresServerDrivenRetry: true,
            requiresPerSubjectOrdering: true,
            outboxDriven: true);

        NatsCapabilityValidator.Validate(intent, CoreNats, out var error).Should().BeFalse();

        // All four requirements fail against CoreNats, but the validator must surface
        // Durability first per the documented evaluation order.
        error.Should().Contain("Durability");
        error.Should().NotContain("RetrySupport");
        error.Should().NotContain("OrderingGuarantee");
        error.Should().NotContain("ineligible"); // outbox check never reached
    }

    // ── Diagnostic content shape ─────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Diagnostic_Contains_Mapping_Id_And_Bound_Value()
    {
        var intent = Intent("orders.created.eu-west-1", requiresDurability: true);

        NatsCapabilityValidator.Validate(intent, CoreNats, out var error).Should().BeFalse();

        error.Should().Contain("orders.created.eu-west-1");
        error.Should().Contain("Durability = None");
    }

    // ── Builders ─────────────────────────────────────────────────────────

    private static NatsDeclaredIntent Intent(
        string id = "test-mapping",
        bool requiresDurability = false,
        bool requiresServerDrivenRetry = false,
        bool requiresPerSubjectOrdering = false,
        bool outboxDriven = false)
        => new(id, requiresDurability, requiresServerDrivenRetry, requiresPerSubjectOrdering, outboxDriven);
}
