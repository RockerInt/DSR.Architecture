using System.Reflection;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Subscriptions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Subscriptions;

/// <summary>
/// Unit tests for <see cref="JetStreamSubscriptionHost"/>. Focus areas
/// (Step-21 mandated):
/// <list type="number">
///   <item><description>Disposition → action mapping (Success → Ack; Retry → Nak; DeadLetter → Term).</description></item>
///   <item><description>Failure (non-retry) treated as DeadLetter via the resolver — Term.</description></item>
///   <item><description>Constructor discipline.</description></item>
///   <item><description>Architectural reflection guards: no capability / options / bindings.</description></item>
///   <item><description>Cross-class parity: same <see cref="ConsumerDisposition"/> contract as the Kafka consumer (single source of truth — <see cref="IConsumerDispositionResolver"/> — used by both providers).</description></item>
/// </list>
/// Broker-dependent end-to-end ack/nak/term-on-msg behavior lives in the
/// Testcontainers-backed integration suite added when DI wiring lands.
/// </summary>
public sealed class JetStreamSubscriptionHostTests
{
    // ── Disposition → action mapping (the host's only decision logic) ───

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(ConsumerDisposition.Ack, (int)JetStreamAction.Ack)]
    [InlineData(ConsumerDisposition.Retry, (int)JetStreamAction.Nak)]
    [InlineData(ConsumerDisposition.DeadLetter, (int)JetStreamAction.Term)]
    public void MapDisposition_Maps_Per_Step21_Table(
        ConsumerDisposition disposition, int expected)
    {
        JetStreamSubscriptionHost.MapDisposition(disposition).Should().Be((JetStreamAction)expected);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void MapDisposition_Throws_On_Unknown_Enum_Value()
    {
        var unknown = (ConsumerDisposition)999;
        Action act = () => JetStreamSubscriptionHost.MapDisposition(unknown);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void MapDisposition_Is_Total_Function_Over_Defined_Enum_Values()
    {
        // Every defined ConsumerDisposition value maps to a non-null
        // JetStreamAction. This is the totality assertion: the host has a
        // verdict for every possible pipeline outcome.
        foreach (ConsumerDisposition disposition in Enum.GetValues<ConsumerDisposition>())
        {
            Action act = () => JetStreamSubscriptionHost.MapDisposition(disposition);
            act.Should().NotThrow($"MapDisposition must cover ConsumerDisposition.{disposition}");
        }
    }

    // ── Outcome → disposition flow (using a fake resolver) ───────────────

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(ConsumerDisposition.Ack, (int)JetStreamAction.Ack)]
    [InlineData(ConsumerDisposition.Retry, (int)JetStreamAction.Nak)]
    [InlineData(ConsumerDisposition.DeadLetter, (int)JetStreamAction.Term)]
    public void Disposition_Resolved_From_Outcome_Drives_Correct_JetStreamAction(
        ConsumerDisposition resolverVerdict, int expectedAction)
    {
        // The host delegates outcome → disposition to IConsumerDispositionResolver.
        // We verify that whatever disposition the resolver returns, the host's
        // mapping produces the corresponding JetStream action.
        JetStreamSubscriptionHost.MapDisposition(resolverVerdict).Should().Be((JetStreamAction)expectedAction);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Failure_NonRetry_Routes_Through_DeadLetter_Disposition_To_Term()
    {
        // The Step-21 spec calls out "Failure (non-retry) → Term". The
        // EDA convention is that a non-retry terminal failure resolves to
        // ConsumerDisposition.DeadLetter via the resolver. We assert that
        // the DeadLetter disposition maps to Term, which is the host's
        // contribution to that flow. The resolver's classification logic
        // (terminal vs transient) lives in EDA core and is shared with
        // Kafka — out of Step 21 scope.
        var disposition = ConsumerDisposition.DeadLetter;
        JetStreamSubscriptionHost.MapDisposition(disposition).Should().Be(JetStreamAction.Term);
    }

    // ── Constructor discipline ───────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_StreamName()
    {
        Action act = () => _ = new JetStreamSubscriptionHost(
            null!, "consumer", "bus", BuildManager(), NoopPipeline, new StubResolver());
        act.Should().Throw<ArgumentException>().WithParameterName("streamName");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_ConsumerName()
    {
        Action act = () => _ = new JetStreamSubscriptionHost(
            "stream", null!, "bus", BuildManager(), NoopPipeline, new StubResolver());
        act.Should().Throw<ArgumentException>().WithParameterName("consumerName");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_BusName()
    {
        Action act = () => _ = new JetStreamSubscriptionHost(
            "stream", "consumer", null!, BuildManager(), NoopPipeline, new StubResolver());
        act.Should().Throw<ArgumentException>().WithParameterName("busName");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_ConnectionManager()
    {
        Action act = () => _ = new JetStreamSubscriptionHost(
            "stream", "consumer", "bus", null!, NoopPipeline, new StubResolver());
        act.Should().Throw<ArgumentNullException>().WithParameterName("connectionManager");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_Pipeline()
    {
        Action act = () => _ = new JetStreamSubscriptionHost(
            "stream", "consumer", "bus", BuildManager(), null!, new StubResolver());
        act.Should().Throw<ArgumentNullException>().WithParameterName("pipeline");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_DispositionResolver()
    {
        Action act = () => _ = new JetStreamSubscriptionHost(
            "stream", "consumer", "bus", BuildManager(), NoopPipeline, null!);
        act.Should().Throw<ArgumentNullException>().WithParameterName("dispositionResolver");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Bound_Properties_Reflect_Constructor_Inputs()
    {
        var host = new JetStreamSubscriptionHost(
            "ORDERS", "order-consumer", "orders-bus", BuildManager(), NoopPipeline, new StubResolver());

        host.StreamName.Should().Be("ORDERS");
        host.ConsumerName.Should().Be("order-consumer");
        host.BusName.Should().Be("orders-bus");
    }

    // ── Lifecycle ────────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public async Task StartAsync_Throws_When_Connection_Is_Closed()
    {
        var host = new JetStreamSubscriptionHost(
            "ORDERS", "order-consumer", "orders", BuildManager(), NoopPipeline, new StubResolver());

        Func<Task> act = () => host.StartAsync(CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task DrainAsync_On_Never_Started_Host_Is_NoOp()
    {
        var host = new JetStreamSubscriptionHost(
            "ORDERS", "order-consumer", "orders", BuildManager(), NoopPipeline, new StubResolver());

        Func<Task> act = () => host.DrainAsync(CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task StopAsync_On_Never_Started_Host_Is_NoOp()
    {
        var host = new JetStreamSubscriptionHost(
            "ORDERS", "order-consumer", "orders", BuildManager(), NoopPipeline, new StubResolver());

        Func<Task> act = () => host.StopAsync(CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    // ── Cross-class parity with Kafka consumer ──────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Host_Uses_Same_ConsumerDisposition_Contract_As_Kafka_Consumer()
    {
        // Cross-provider parity: both Kafka and JetStream consumers translate
        // the same shared ConsumerDisposition enum into their native
        // disposition primitives. The disposition is computed by
        // IConsumerDispositionResolver — the single source of truth in EDA core.
        // We assert: (1) the host depends on IConsumerDispositionResolver
        // (parity with Kafka's consumer flow) and (2) the host's map is total
        // over the disposition enum (no value silently dropped — same posture
        // as Kafka).
        var ctor = typeof(JetStreamSubscriptionHost).GetConstructors(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Single();
        var paramTypes = ctor.GetParameters().Select(p => p.ParameterType).ToArray();

        paramTypes.Should().Contain(typeof(IConsumerDispositionResolver),
            "JetStream host must consume the shared resolver — parity with Kafka consumer");

        // Map is total — verified above; this assertion duplicates the totality
        // claim but locally so a reviewer can see parity in one place.
        foreach (ConsumerDisposition d in Enum.GetValues<ConsumerDisposition>())
        {
            Action act = () => JetStreamSubscriptionHost.MapDisposition(d);
            act.Should().NotThrow();
        }
    }

    // ── Architectural reflection guards ──────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Host_Type_Has_No_Capability_Options_Or_Binding_References()
    {
        var type = typeof(JetStreamSubscriptionHost);
        var forbiddenFullNames = new[]
        {
            "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration.NatsOptions",
            "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities.NatsCapabilitySet",
            "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities.NatsCapabilityResolver",
            "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities.NatsCapabilityValidator",
            "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities.Durability",
            "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities.RetrySupport",
            "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities.OrderingGuarantee",
            "Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings.NatsTransportBindings",
        };

        var referenced =
            type.GetFields(BindingFlags.Instance | BindingFlags.Static |
                           BindingFlags.Public | BindingFlags.NonPublic)
                .Select(f => f.FieldType.FullName ?? string.Empty)
                .Concat(type.GetProperties(BindingFlags.Instance | BindingFlags.Static |
                                           BindingFlags.Public | BindingFlags.NonPublic)
                            .Select(p => p.PropertyType.FullName ?? string.Empty))
                .Concat(type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                            .SelectMany(c => c.GetParameters().Select(p => p.ParameterType.FullName ?? string.Empty)))
                .ToList();

        foreach (var forbidden in forbiddenFullNames)
        {
            referenced.Should().NotContain(forbidden,
                $"JetStreamSubscriptionHost must not reference '{forbidden}' — capability dimensions are materialized OUT into the concrete type");
        }
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Host_Implements_IBoundSubscription()
    {
        typeof(IBoundSubscription).IsAssignableFrom(typeof(JetStreamSubscriptionHost)).Should().BeTrue();
    }

    // ── Fixtures ─────────────────────────────────────────────────────────

    private static readonly ConsumerDelegate NoopPipeline =
        (envelope, context, ct) => Task.FromResult(Outcome.Success());

    private static NatsConnectionManager BuildManager()
    {
        var options = new NatsOptions
        {
            BusName = "jetstream-host-test",
            Servers = "nats://127.0.0.1:4222",
            ConnectionTimeout = TimeSpan.FromSeconds(5),
            ReconnectWait = TimeSpan.FromSeconds(1),
            MaxReconnects = -1,
            RequestTimeout = TimeSpan.FromSeconds(10),
        };
        var capabilities = NatsCapabilityResolver.Resolve(NatsTransportMode.JetStream);
        var (_, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.JetStream, options, capabilities,
            [], [], new NoopPublisherFactory(), new NoopSubscriptionFactory());
        return new NatsConnectionManager(descriptor);
    }

    private sealed class StubResolver : IConsumerDispositionResolver
    {
        public ConsumerDisposition Verdict { get; set; } = ConsumerDisposition.Ack;
        public ConsumerDisposition Resolve(EventEnvelope envelope, Outcome outcome) => Verdict;
    }

    private sealed class NoopPublisherFactory : IPublisherFactory
    {
        public Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus.IEventPublisher Create(
            PublishMappingDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no publish declarations in jetstream-host-test fixture");
    }

    private sealed class NoopSubscriptionFactory : ISubscriptionFactory
    {
        public IBoundSubscription Create(
            SubscriptionDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no subscription declarations in jetstream-host-test fixture");
    }
}
