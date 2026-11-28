using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Bindings;

/// <summary>
/// Materializer contract tests. Cover:
/// <list type="bullet">
///   <item><description>Connection-descriptor population (endpoints, TLS, credentials modes mapped).</description></item>
///   <item><description>Publisher + subscription key-space materialization; keyed lookup parity with declared keys.</description></item>
///   <item><description>Key-space completeness rejection: duplicate keys, factory returning null.</description></item>
///   <item><description>Idempotent normalization across repeated calls (same inputs → structurally equal descriptor).</description></item>
///   <item><description>Null-argument rejection.</description></item>
/// </list>
/// </summary>
public sealed class NatsBindingMaterializerTests
{
    // ── Descriptor population ────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Descriptor_Endpoints_Parsed_From_Comma_Separated_Servers()
    {
        var options = ValidBaseline();
        options.Servers = "nats://host-1:4222, nats://host-2:4222";

        var (_, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, options, CoreNatsCapabilities,
            [], [], NullPublisherFactory.Instance, NullSubscriptionFactory.Instance);

        descriptor.Endpoints.Should().HaveCount(2);
        descriptor.Endpoints[0].Should().Be("nats://host-1:4222");
        descriptor.Endpoints[1].Should().Be("nats://host-2:4222");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Descriptor_Carries_Normalized_Connection_Timings()
    {
        var options = ValidBaseline();
        options.ConnectionTimeout = TimeSpan.FromSeconds(7);
        options.ReconnectWait = TimeSpan.FromSeconds(3);
        options.MaxReconnects = 42;
        options.RequestTimeout = TimeSpan.FromSeconds(15);

        var (_, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, options, CoreNatsCapabilities,
            [], [], NullPublisherFactory.Instance, NullSubscriptionFactory.Instance);

        descriptor.ConnectionTimeout.Should().Be(TimeSpan.FromSeconds(7));
        descriptor.ReconnectWait.Should().Be(TimeSpan.FromSeconds(3));
        descriptor.MaxReconnects.Should().Be(42);
        descriptor.RequestTimeout.Should().Be(TimeSpan.FromSeconds(15));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Descriptor_Maps_Tls_Options_To_Connection_Tls()
    {
        var options = ValidBaseline();
        options.Servers = "tls://host:4222";
        options.Security.TlsMode = NatsTlsMode.Required;
        options.Security.CaFile = "/tls/ca.crt";
        options.Security.CertFile = "/tls/cli.crt";
        options.Security.KeyFile = "/tls/cli.key";
        options.Security.KeyPassword = "secret";

        var (_, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, options, CoreNatsCapabilities,
            [], [], NullPublisherFactory.Instance, NullSubscriptionFactory.Instance);

        descriptor.Tls.Mode.Should().Be(NatsConnectionTlsMode.Required);
        descriptor.Tls.CaFile.Should().Be("/tls/ca.crt");
        descriptor.Tls.CertFile.Should().Be("/tls/cli.crt");
        descriptor.Tls.KeyFile.Should().Be("/tls/cli.key");
        descriptor.Tls.KeyPassword.Should().Be("secret");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Descriptor_Maps_Every_Credentials_Mode()
    {
        var cases = new (NatsCredentialsMode options, NatsConnectionCredentialsMode descriptor)[]
        {
            (NatsCredentialsMode.None, NatsConnectionCredentialsMode.None),
            (NatsCredentialsMode.UsernamePassword, NatsConnectionCredentialsMode.UsernamePassword),
            (NatsCredentialsMode.CredentialsFile, NatsConnectionCredentialsMode.CredentialsFile),
            (NatsCredentialsMode.Nkey, NatsConnectionCredentialsMode.Nkey),
            (NatsCredentialsMode.JwtAndSeed, NatsConnectionCredentialsMode.JwtAndSeed),
        };

        foreach (var (optionsMode, descriptorMode) in cases)
        {
            var options = ValidBaseline();
            options.Security.CredentialsMode = optionsMode;

            var (_, descriptor) = NatsBindingMaterializer.Materialize(
                NatsTransportMode.CoreNats, options, CoreNatsCapabilities,
                [], [], NullPublisherFactory.Instance, NullSubscriptionFactory.Instance);

            descriptor.Credentials.Mode.Should().Be(descriptorMode,
                $"options credentials mode {optionsMode} must map to descriptor mode {descriptorMode}");
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Descriptor_Is_Structurally_Equivalent_Under_Repeated_Materialization()
    {
        var options = ValidBaseline();

        var (_, d1) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, options, CoreNatsCapabilities,
            [], [], NullPublisherFactory.Instance, NullSubscriptionFactory.Instance);

        var (_, d2) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, options, CoreNatsCapabilities,
            [], [], NullPublisherFactory.Instance, NullSubscriptionFactory.Instance);

        // Scalar fields compare by value; the endpoints collection is compared by content.
        // Record equality on NatsConnectionDescriptor would compare the endpoints reference,
        // which differs across calls because each Materialize builds a fresh array — expected.
        d1.ClientName.Should().Be(d2.ClientName);
        d1.ConnectionTimeout.Should().Be(d2.ConnectionTimeout);
        d1.ReconnectWait.Should().Be(d2.ReconnectWait);
        d1.MaxReconnects.Should().Be(d2.MaxReconnects);
        d1.RequestTimeout.Should().Be(d2.RequestTimeout);
        d1.Endpoints.Should().Equal(d2.Endpoints);
        d1.Tls.Should().Be(d2.Tls);
        d1.Credentials.Should().Be(d2.Credentials);
    }

    // ── Key-space materialization ────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Publishers_Are_Bound_By_Declaration_Key()
    {
        var declarations = new[]
        {
            new PublishMappingDeclaration("orders.created", "orders.created", Intent()),
            new PublishMappingDeclaration("orders.shipped", "orders.shipped", Intent()),
        };

        var (bindings, _) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
            declarations, [],
            new StubPublisherFactory(), NullSubscriptionFactory.Instance);

        bindings.GetPublisher("orders.created").Should().NotBeNull();
        bindings.GetPublisher("orders.shipped").Should().NotBeNull();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Subscriptions_Are_Bound_By_Declaration_Key()
    {
        var declarations = new[]
        {
            new SubscriptionDeclaration("sub-orders", "orders.>", "orders-workers", Intent()),
            new SubscriptionDeclaration("sub-inventory", "inventory.>", "inventory-workers", Intent()),
        };

        var (bindings, _) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
            [], declarations,
            NullPublisherFactory.Instance, new StubSubscriptionFactory());

        bindings.GetSubscription("sub-orders").Should().NotBeNull();
        bindings.GetSubscription("sub-inventory").Should().NotBeNull();
    }

    // ── Key-space closure failures ───────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Duplicate_Publish_Keys_Fail_Phase_2_With_Named_Diagnostic()
    {
        var declarations = new[]
        {
            new PublishMappingDeclaration("dup", "a", Intent()),
            new PublishMappingDeclaration("dup", "b", Intent()),
        };

        var act = () => NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
            declarations, [],
            new StubPublisherFactory(), NullSubscriptionFactory.Instance);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*duplicate publish key 'dup'*");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Duplicate_Subscription_Keys_Fail_Phase_2_With_Named_Diagnostic()
    {
        var declarations = new[]
        {
            new SubscriptionDeclaration("sub-x", "a.>", "g", Intent()),
            new SubscriptionDeclaration("sub-x", "b.>", "g", Intent()),
        };

        var act = () => NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
            [], declarations,
            NullPublisherFactory.Instance, new StubSubscriptionFactory());

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*duplicate subscription key 'sub-x'*");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Publisher_Factory_Returning_Null_Fails_Phase_2()
    {
        var declarations = new[]
        {
            new PublishMappingDeclaration("ghost", "a", Intent()),
        };

        var act = () => NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
            declarations, [],
            new NullReturningPublisherFactory(), NullSubscriptionFactory.Instance);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*publisher factory returned null for mapping key 'ghost'*");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Subscription_Factory_Returning_Null_Fails_Phase_2()
    {
        var declarations = new[]
        {
            new SubscriptionDeclaration("sub-ghost", "a.>", "g", Intent()),
        };

        var act = () => NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
            [], declarations,
            NullPublisherFactory.Instance, new NullReturningSubscriptionFactory());

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*subscription factory returned null for subscription key 'sub-ghost'*");
    }

    // ── Null-argument rejection ──────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Materialize_Rejects_Null_Arguments()
    {
        Action[] cases =
        [
            () => NatsBindingMaterializer.Materialize(
                NatsTransportMode.CoreNats, null!, CoreNatsCapabilities,
                [], [], NullPublisherFactory.Instance, NullSubscriptionFactory.Instance),

            () => NatsBindingMaterializer.Materialize(
                NatsTransportMode.CoreNats, ValidBaseline(), null!,
                [], [], NullPublisherFactory.Instance, NullSubscriptionFactory.Instance),

            () => NatsBindingMaterializer.Materialize(
                NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
                null!, [], NullPublisherFactory.Instance, NullSubscriptionFactory.Instance),

            () => NatsBindingMaterializer.Materialize(
                NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
                [], null!, NullPublisherFactory.Instance, NullSubscriptionFactory.Instance),

            () => NatsBindingMaterializer.Materialize(
                NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
                [], [], null!, NullSubscriptionFactory.Instance),

            () => NatsBindingMaterializer.Materialize(
                NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
                [], [], NullPublisherFactory.Instance, null!),
        ];

        foreach (var c in cases)
        {
            c.Should().Throw<ArgumentNullException>();
        }
    }

    // ── Builders + stubs ─────────────────────────────────────────────────

    private static readonly NatsCapabilitySet CoreNatsCapabilities =
        NatsCapabilityResolver.Resolve(NatsTransportMode.CoreNats);

    private static NatsOptions ValidBaseline() => new()
    {
        BusName = "test-bus",
        Servers = "nats://localhost:4222",
        ConnectionTimeout = TimeSpan.FromSeconds(5),
        ReconnectWait = TimeSpan.FromSeconds(2),
        MaxReconnects = -1,
        RequestTimeout = TimeSpan.FromSeconds(10),
    };

    private static NatsDeclaredIntent Intent() =>
        new("test", false, false, false, false);

    private sealed class StubPublisher : IEventPublisher
    {
        public Task<Outcome> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("test stub");

        public Task<Outcome> PublishBatchAsync(IReadOnlyCollection<EventEnvelope> envelopes, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("test stub");
    }

    private sealed class StubBoundSubscription : IBoundSubscription
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task DrainAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class StubPublisherFactory : IPublisherFactory
    {
        public IEventPublisher Create(PublishMappingDeclaration declaration, NatsTransportMode mode, NatsConnectionDescriptor descriptor)
            => new StubPublisher();
    }

    private sealed class StubSubscriptionFactory : ISubscriptionFactory
    {
        public IBoundSubscription Create(SubscriptionDeclaration declaration, NatsTransportMode mode, NatsConnectionDescriptor descriptor)
            => new StubBoundSubscription();
    }

    private sealed class NullPublisherFactory : IPublisherFactory
    {
        public static readonly NullPublisherFactory Instance = new();
        public IEventPublisher Create(PublishMappingDeclaration declaration, NatsTransportMode mode, NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no publish declarations expected in this test");
    }

    private sealed class NullSubscriptionFactory : ISubscriptionFactory
    {
        public static readonly NullSubscriptionFactory Instance = new();
        public IBoundSubscription Create(SubscriptionDeclaration declaration, NatsTransportMode mode, NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no subscription declarations expected in this test");
    }

    private sealed class NullReturningPublisherFactory : IPublisherFactory
    {
        public IEventPublisher Create(PublishMappingDeclaration declaration, NatsTransportMode mode, NatsConnectionDescriptor descriptor)
            => null!;
    }

    private sealed class NullReturningSubscriptionFactory : ISubscriptionFactory
    {
        public IBoundSubscription Create(SubscriptionDeclaration declaration, NatsTransportMode mode, NatsConnectionDescriptor descriptor)
            => null!;
    }
}
