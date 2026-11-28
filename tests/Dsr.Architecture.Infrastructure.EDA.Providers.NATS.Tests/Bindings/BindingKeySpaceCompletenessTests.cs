using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Bindings;

/// <summary>
/// Phase-2 completeness tests for <see cref="NatsTransportBindings"/> key
/// spaces and the companion <see cref="NatsConnectionDescriptor"/>. Enforces
/// the vNext+8 Patch 2 closed-key-space invariant and the Step 13 constraint
/// that every Phase-2 artifact leaves the materializer fully resolved.
/// <list type="number">
///   <item><description>The set of publish keys on the materialized bindings equals the set of declared publish keys (total function).</description></item>
///   <item><description>The set of subscription keys on the materialized bindings equals the set of declared subscription keys (total function).</description></item>
///   <item><description>Every retrieved publisher is the exact instance produced by the factory for its declaration (identity preservation — no proxy, no wrap).</description></item>
///   <item><description>Every retrieved subscription is the exact instance produced by the factory for its declaration.</description></item>
///   <item><description>Publish and subscription key spaces are disjoint by construction — the same key string is permitted in both namespaces without conflict.</description></item>
///   <item><description>Every Phase-2 materialized <see cref="NatsConnectionDescriptor"/> is fully populated — no null required fields, no empty endpoints, no sentinel placeholders (runtime companion to the static descriptor guard).</description></item>
///   <item><description>An intent naming an unbound key raises at Phase 2 with a diagnostic containing the key's identity (anchor test — binds this file to Execution Plan vNext+8 Patch 2 §Consequent updates).</description></item>
/// </list>
/// </summary>
/// <remarks>
/// This class focuses on the positive completeness properties of the key
/// space. Negative duplication and factory-null behaviors for the general
/// case are covered by <c>NatsBindingMaterializerTests</c>; the anchor test
/// here is retained intentionally to bind the file's name to the plan's
/// literal contract text.
/// </remarks>
public sealed class BindingKeySpaceCompletenessTests
{
    // ── 1. Publish key-space totality ────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Every_Declared_Publish_Key_Is_Retrievable()
    {
        var declarations = new[]
        {
            new PublishMappingDeclaration("orders.created", "orders.created", Intent()),
            new PublishMappingDeclaration("orders.shipped", "orders.shipped", Intent()),
            new PublishMappingDeclaration("inventory.adjusted", "inventory.adjusted", Intent()),
        };

        var (bindings, _) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
            declarations, [],
            new StubPublisherFactory(), NullSubscriptionFactory.Instance);

        foreach (var declaration in declarations)
        {
            var act = () => bindings.GetPublisher(declaration.Key);
            act.Should().NotThrow(
                $"publish key '{declaration.Key}' was declared at Phase 2 and must be retrievable");
        }
    }

    // ── 2. Subscription key-space totality ───────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Every_Declared_Subscription_Key_Is_Retrievable()
    {
        var declarations = new[]
        {
            new SubscriptionDeclaration("sub-orders", "orders.>", "orders-workers", Intent()),
            new SubscriptionDeclaration("sub-inventory", "inventory.>", "inventory-workers", Intent()),
            new SubscriptionDeclaration("sub-shipments", "shipments.>", "shipments-workers", Intent()),
        };

        var (bindings, _) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
            [], declarations,
            NullPublisherFactory.Instance, new StubSubscriptionFactory());

        foreach (var declaration in declarations)
        {
            var act = () => bindings.GetSubscription(declaration.Key);
            act.Should().NotThrow(
                $"subscription key '{declaration.Key}' was declared at Phase 2 and must be retrievable");
        }
    }

    // ── 3. Subscription enumeration matches declaration count ────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void AllSubscriptions_Count_Equals_Declared_Subscription_Count()
    {
        var declarations = new[]
        {
            new SubscriptionDeclaration("a", "a.>", "g", Intent()),
            new SubscriptionDeclaration("b", "b.>", "g", Intent()),
            new SubscriptionDeclaration("c", "c.>", "g", Intent()),
            new SubscriptionDeclaration("d", "d.>", "g", Intent()),
        };

        var (bindings, _) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
            [], declarations,
            NullPublisherFactory.Instance, new StubSubscriptionFactory());

        bindings.AllSubscriptions.Should().HaveCount(declarations.Length,
            "the subscription key space is closed at Phase 2 — no synthetic or extra entries may appear");
    }

    // ── 4. Identity preservation (publishers) ────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Retrieved_Publisher_Is_Exact_Instance_Produced_By_Factory()
    {
        var factory = new IdentityPublisherFactory();
        var declarations = new[]
        {
            new PublishMappingDeclaration("pub-a", "a", Intent()),
            new PublishMappingDeclaration("pub-b", "b", Intent()),
        };

        var (bindings, _) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
            declarations, [],
            factory, NullSubscriptionFactory.Instance);

        bindings.GetPublisher("pub-a").Should().BeSameAs(factory.Produced["pub-a"]);
        bindings.GetPublisher("pub-b").Should().BeSameAs(factory.Produced["pub-b"]);
    }

    // ── 5. Identity preservation (subscriptions) ─────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Retrieved_Subscription_Is_Exact_Instance_Produced_By_Factory()
    {
        var factory = new IdentitySubscriptionFactory();
        var declarations = new[]
        {
            new SubscriptionDeclaration("sub-a", "a.>", "g", Intent()),
            new SubscriptionDeclaration("sub-b", "b.>", "g", Intent()),
        };

        var (bindings, _) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
            [], declarations,
            NullPublisherFactory.Instance, factory);

        bindings.GetSubscription("sub-a").Should().BeSameAs(factory.Produced["sub-a"]);
        bindings.GetSubscription("sub-b").Should().BeSameAs(factory.Produced["sub-b"]);
    }

    // ── 6. Disjoint key spaces ───────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Same_Key_Is_Permitted_In_Both_Publish_And_Subscription_Namespaces()
    {
        // The closed-key-space invariant is per-namespace: publishers and
        // subscriptions are independent dictionaries. A collision across
        // namespaces is not a conflict.
        var publishDeclarations = new[]
        {
            new PublishMappingDeclaration("shared", "shared", Intent()),
        };
        var subscriptionDeclarations = new[]
        {
            new SubscriptionDeclaration("shared", "shared.>", "g", Intent()),
        };

        var act = () => NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
            publishDeclarations, subscriptionDeclarations,
            new StubPublisherFactory(), new StubSubscriptionFactory());

        act.Should().NotThrow(
            "publish and subscription key spaces are disjoint by construction");
    }

    // ── 7. Descriptor instance-level completeness ────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Materialized_Descriptor_Is_Fully_Populated_With_No_Null_Or_Placeholder_Fields()
    {
        // Companion to the static ConnectionDescriptorImmutabilityGuard:
        // that guard enforces the type-graph contract (no Lazy<T>, no Func<>,
        // init-only, forbidden references). This test asserts the *runtime*
        // invariant — every Phase-2 materialized descriptor leaves the
        // materializer with all required fields resolved to their final
        // values. No null, no empty, no placeholder.
        var options = ValidBaseline();
        options.ClientName = "nats-test-client";

        var (_, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, options, CoreNatsCapabilities,
            [], [], NullPublisherFactory.Instance, NullSubscriptionFactory.Instance);

        // Endpoints: resolved, non-empty, every entry non-null and non-whitespace.
        descriptor.Endpoints.Should().NotBeNull();
        descriptor.Endpoints.Should().NotBeEmpty(
            "Phase 2 must resolve at least one endpoint; an empty list would indicate a deferred decision");
        descriptor.Endpoints.Should().OnlyContain(e => !string.IsNullOrWhiteSpace(e),
            "every endpoint must be a concrete value, not a placeholder");

        // Scalar connection fields: final policy values, not sentinels.
        descriptor.ConnectionTimeout.Should().NotBe(default,
            "ConnectionTimeout must carry a resolved value after Phase 2");
        descriptor.ReconnectWait.Should().NotBe(default,
            "ReconnectWait must carry a resolved value after Phase 2");
        descriptor.RequestTimeout.Should().NotBe(default,
            "RequestTimeout must carry a resolved value after Phase 2");
        // MaxReconnects: -1 means unbounded (legal final value); any int is a final decision.

        // ClientName: forwarded verbatim from options when provided.
        descriptor.ClientName.Should().Be("nats-test-client");

        // Composite sub-records: present (required), no deferred wrapper around them.
        descriptor.Tls.Should().NotBeNull();
        descriptor.Credentials.Should().NotBeNull();

        // Sub-record modes: resolved to a concrete enum value, not a "to-be-decided" sentinel.
        descriptor.Tls.Mode.Should().BeOneOf(
            NatsConnectionTlsMode.None, NatsConnectionTlsMode.Required);
        descriptor.Credentials.Mode.Should().BeOneOf(
            NatsConnectionCredentialsMode.None,
            NatsConnectionCredentialsMode.UsernamePassword,
            NatsConnectionCredentialsMode.CredentialsFile,
            NatsConnectionCredentialsMode.Nkey,
            NatsConnectionCredentialsMode.JwtAndSeed);
    }

    // ── 8. Anchor rejection test (binds file to vNext+8 Patch 2 text) ────

    [Fact]
    [Trait("Category", "Unit")]
    public void Intent_Naming_An_Unbound_Key_Fails_Phase_2_With_Key_Named_Diagnostic()
    {
        // Anchor test: the Execution Plan vNext+8 Patch 2 §Consequent updates
        // literally requires a Phase-2 unit test that rejects an intent naming
        // an unbound key with a diagnostic containing that key's identity.
        // A factory that cannot materialize the declaration — surfaced as a
        // null return — is the canonical way an unbound key presents at Phase 2.
        const string unboundKey = "completeness-anchor-key";
        var declarations = new[]
        {
            new PublishMappingDeclaration(unboundKey, "a", Intent()),
        };

        var act = () => NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, ValidBaseline(), CoreNatsCapabilities,
            declarations, [],
            new NullReturningPublisherFactory(), NullSubscriptionFactory.Instance);

        act.Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain($"'{unboundKey}'",
                "the Phase-2 diagnostic must name the unbound key's identity");
    }

    // ── Shared fixtures ──────────────────────────────────────────────────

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

    // ── Test doubles ─────────────────────────────────────────────────────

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

    private sealed class IdentityPublisherFactory : IPublisherFactory
    {
        public Dictionary<string, IEventPublisher> Produced { get; } =
            new(StringComparer.Ordinal);

        public IEventPublisher Create(PublishMappingDeclaration declaration, NatsTransportMode mode, NatsConnectionDescriptor descriptor)
        {
            var publisher = new StubPublisher();
            Produced[declaration.Key] = publisher;
            return publisher;
        }
    }

    private sealed class IdentitySubscriptionFactory : ISubscriptionFactory
    {
        public Dictionary<string, IBoundSubscription> Produced { get; } =
            new(StringComparer.Ordinal);

        public IBoundSubscription Create(SubscriptionDeclaration declaration, NatsTransportMode mode, NatsConnectionDescriptor descriptor)
        {
            var subscription = new StubBoundSubscription();
            Produced[declaration.Key] = subscription;
            return subscription;
        }
    }
}
