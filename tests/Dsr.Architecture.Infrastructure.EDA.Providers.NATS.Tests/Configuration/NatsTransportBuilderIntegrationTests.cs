using System.Reflection;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Startup;
using Dsr.Architecture.Result;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Configuration;

/// <summary>
/// Stage 5 integration tests — verify that the full DI graph resolves
/// end-to-end and that the materializer can execute Phase 2 against the
/// resolved factories without hitting the prior factory ⇄ manager ⇄
/// context cycle.
/// </summary>
public sealed class NatsTransportBuilderIntegrationTests
{
    // ── DI graph resolves ────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void DI_Graph_Resolves_Without_Bootstrap_For_CoreNats()
    {
        var sp = BuildContainer(b => b.UseCoreNats());

        // After Stage 5: each runtime service must be DI-resolvable BEFORE
        // Phase 2 has run. Manager-dependent services (discoverer, DLQ writer)
        // take the context, not the manager directly.
        sp.GetRequiredService<NatsConnectionContext>().Should().NotBeNull();
        sp.GetRequiredService<IPublisherFactory>().Should().NotBeNull();
        sp.GetRequiredService<ISubscriptionFactory>().Should().NotBeNull();
        sp.GetRequiredService<NatsInfrastructureDiscoverer>().Should().NotBeNull();
        sp.GetRequiredService<NatsStartupOrchestrator>().Should().NotBeNull();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void DI_Graph_Resolves_Without_Bootstrap_For_JetStream()
    {
        var sp = BuildContainer(b => b.UseJetStream());

        sp.GetRequiredService<IPublisherFactory>().Should().NotBeNull();
        sp.GetRequiredService<ISubscriptionFactory>().Should().NotBeNull();
        sp.GetRequiredService<NatsInfrastructureDiscoverer>().Should().NotBeNull();
        sp.GetRequiredService<NatsStartupOrchestrator>().Should().NotBeNull();
    }

    // ── Materializer executes end-to-end via DI-resolved factories ───────

    [Fact]
    [Trait("Category", "Unit")]
    public void Materializer_Executes_End_To_End_With_DI_Resolved_Factories_CoreNats()
    {
        var sp = BuildContainer(b => b.UseCoreNats());
        var publisherFactory = sp.GetRequiredService<IPublisherFactory>();
        var subscriptionFactory = sp.GetRequiredService<ISubscriptionFactory>();

        var options = new NatsOptions
        {
            BusName = "integration-test",
            Servers = "nats://127.0.0.1:4222",
            ConnectionTimeout = TimeSpan.FromSeconds(5),
            ReconnectWait = TimeSpan.FromSeconds(1),
            MaxReconnects = -1,
            RequestTimeout = TimeSpan.FromSeconds(10),
        };
        var capabilities = NatsCapabilityResolver.Resolve(NatsTransportMode.CoreNats);

        var publishDecls = new[]
        {
            new PublishMappingDeclaration("orders.created", "orders.created", DefaultIntent),
        };
        var subscriptionDecls = new[]
        {
            new SubscriptionDeclaration("sub-orders", "orders.>", "orders-workers", DefaultIntent),
        };

        var (bindings, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, options, capabilities,
            publishDecls, subscriptionDecls,
            publisherFactory, subscriptionFactory);

        bindings.Should().NotBeNull();
        descriptor.Should().NotBeNull();
        bindings.GetPublisher("orders.created").Should().NotBeNull(
            "publisher created via DI factory must be retrievable from materialized bindings");
        bindings.GetSubscription("sub-orders").Should().NotBeNull(
            "subscription created via DI factory must be retrievable from materialized bindings");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Materializer_Executes_End_To_End_With_DI_Resolved_Factories_JetStream()
    {
        var sp = BuildContainer(b => b.UseJetStream());
        var publisherFactory = sp.GetRequiredService<IPublisherFactory>();
        var subscriptionFactory = sp.GetRequiredService<ISubscriptionFactory>();

        var options = new NatsOptions
        {
            BusName = "integration-test",
            Servers = "nats://127.0.0.1:4222",
            ConnectionTimeout = TimeSpan.FromSeconds(5),
            ReconnectWait = TimeSpan.FromSeconds(1),
            MaxReconnects = -1,
            RequestTimeout = TimeSpan.FromSeconds(10),
        };
        var capabilities = NatsCapabilityResolver.Resolve(NatsTransportMode.JetStream);

        var publishDecls = new[]
        {
            new PublishMappingDeclaration("orders.created", "orders.created", PersistentIntent),
        };
        // Stage 5 FIX 1: JetStream subscriptions require StreamName.
        var subscriptionDecls = new[]
        {
            new SubscriptionDeclaration("sub-orders", "orders.>", "orders-workers", PersistentIntent)
            {
                StreamName = "ORDERS",
            },
        };

        var (bindings, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.JetStream, options, capabilities,
            publishDecls, subscriptionDecls,
            publisherFactory, subscriptionFactory);

        bindings.GetPublisher("orders.created").Should().NotBeNull();
        bindings.GetSubscription("sub-orders").Should().NotBeNull();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void JetStream_Subscription_Without_StreamName_Throws_Clear_Error()
    {
        var sp = BuildContainer(b => b.UseJetStream());
        var subscriptionFactory = sp.GetRequiredService<ISubscriptionFactory>();

        var options = new NatsOptions
        {
            BusName = "integration-test",
            Servers = "nats://127.0.0.1:4222",
            ConnectionTimeout = TimeSpan.FromSeconds(5),
            ReconnectWait = TimeSpan.FromSeconds(1),
            MaxReconnects = -1,
            RequestTimeout = TimeSpan.FromSeconds(10),
        };
        var capabilities = NatsCapabilityResolver.Resolve(NatsTransportMode.JetStream);
        var (_, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.JetStream, options, capabilities,
            [], [], sp.GetRequiredService<IPublisherFactory>(), subscriptionFactory);

        // No StreamName set on the subscription declaration.
        var declWithoutStream = new SubscriptionDeclaration(
            "sub-orders", "orders.>", "orders-workers", PersistentIntent);

        Action act = () => subscriptionFactory.Create(declWithoutStream, NatsTransportMode.JetStream, descriptor);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*missing a StreamName*",
                "Stage 5 FIX 1: subject and stream name are distinct; JetStream factory must require an explicit StreamName");
    }

    // ── Shared manager across factories (single connection per bus) ──────

    [Fact]
    [Trait("Category", "Unit")]
    public void Shared_Manager_Used_Across_All_Publishers_From_Same_Container()
    {
        // Stage 5 invariant: NatsConnectionContext is a singleton; first
        // factory invocation creates the manager, subsequent calls reuse it.
        // This means all publishers share the same connection per bus.
        var sp = BuildContainer(b => b.UseCoreNats());
        var publisherFactory = sp.GetRequiredService<IPublisherFactory>();
        var context = sp.GetRequiredService<NatsConnectionContext>();

        var (_, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats,
            BuildOptions(),
            NatsCapabilityResolver.Resolve(NatsTransportMode.CoreNats),
            [], [], publisherFactory, sp.GetRequiredService<ISubscriptionFactory>());

        var pub1 = publisherFactory.Create(
            new PublishMappingDeclaration("a", "a", DefaultIntent),
            NatsTransportMode.CoreNats, descriptor);
        var pub2 = publisherFactory.Create(
            new PublishMappingDeclaration("b", "b", DefaultIntent),
            NatsTransportMode.CoreNats, descriptor);

        // Both publishers share the same manager from the context.
        var manager = context.GetManagerOrNull();
        manager.Should().NotBeNull(
            "the first factory call seeds the context's manager; subsequent calls return it");

        // Reflection: both publishers reference the same NatsConnectionManager instance.
        var managerField = pub1.GetType().GetField("_connectionManager",
            BindingFlags.Instance | BindingFlags.NonPublic);
        managerField.Should().NotBeNull();
        var pub1Manager = managerField!.GetValue(pub1);
        var pub2Manager = managerField.GetValue(pub2);
        pub1Manager.Should().BeSameAs(pub2Manager,
            "all publishers from the same container must share the same NatsConnectionManager — single connection per bus");
        pub1Manager.Should().BeSameAs(manager);
    }

    // ── No more Initialize call (FIX 3) ──────────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void NatsConnectionContext_Does_Not_Expose_Initialize_Method()
    {
        // Stage 5 FIX 3: the previous Initialize(descriptor) entry point is
        // eliminated. The context is self-consistent after Phase 2 because
        // factories populate it via GetOrCreateManager.
        var contextType = typeof(NatsConnectionContext);
        var initialize = contextType.GetMethod("Initialize",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        initialize.Should().BeNull(
            "Initialize was the prior bootstrap hook; Stage 5 replaces it with first-write-wins GetOrCreateManager");
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private static readonly NatsDeclaredIntent DefaultIntent =
        new("default", false, false, false, false);

    private static readonly NatsDeclaredIntent PersistentIntent =
        new("persistent", RequiresDurability: true, RequiresServerDrivenRetry: false,
            RequiresPerSubjectOrdering: false, OutboxDriven: false);

    private static NatsOptions BuildOptions() => new()
    {
        BusName = "integration-test",
        Servers = "nats://127.0.0.1:4222",
        ConnectionTimeout = TimeSpan.FromSeconds(5),
        ReconnectWait = TimeSpan.FromSeconds(1),
        MaxReconnects = -1,
        RequestTimeout = TimeSpan.FromSeconds(10),
    };

    private static IServiceProvider BuildContainer(Action<NatsTransportBuilder> configure)
    {
        var services = new ServiceCollection();
        var builder = new NatsTransportBuilder();
        builder.Options.Servers = "nats://localhost:4222";
        builder.Options.ConnectionTimeout = TimeSpan.FromSeconds(5);
        builder.Options.ReconnectWait = TimeSpan.FromSeconds(1);
        builder.Options.MaxReconnects = -1;
        builder.Options.RequestTimeout = TimeSpan.FromSeconds(10);
        configure(builder);

        var fakeBuilder = new TestEdaBuilder("integration-test", services);
        typeof(EdaTransportBuilder)
            .GetMethod("Build", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(builder, new object[] { fakeBuilder });

        services.AddSingleton<ConsumerDelegate>(
            (envelope, ctx, ct) => Task.FromResult(Outcome.Success()));
        services.AddSingleton<IConsumerDispositionResolver>(new StubDispositionResolver());
        services.AddLogging();

        return services.BuildServiceProvider();
    }

    private sealed class TestEdaBuilder : IEdaBuilder
    {
        public TestEdaBuilder(string busName, IServiceCollection services)
        {
            BusName = busName;
            Services = services;
        }
        public string BusName { get; }
        public IServiceCollection Services { get; }
        public IEdaBuilder UseSerializer<TSerializer>() where TSerializer : class, Abstractions.Serialization.IEventSerializer => this;
        public IEdaBuilder UseTopicResolver<TResolver>() where TResolver : class, Abstractions.Routing.ITopicResolver => this;
        public IEdaBuilder MapEvent<TEvent>(Action<EventMappingBuilder<TEvent>>? configure = null) where TEvent : Abstractions.Contracts.IIntegrationEvent => this;
        public IEdaBuilder ConfigureConsumerPipeline(Action<EdaConsumerPipelineOptions> configure) => this;
        public IEdaBuilder AddTransport<TTransport>(Action<TTransport> configure) where TTransport : EdaTransportBuilder, new() => this;
        public IEdaBuilder AddOutbox<TOutboxStore>() where TOutboxStore : class, Abstractions.Outbox.IOutboxStore => this;
        public IEdaBuilder AddInbox<TInboxStore>() where TInboxStore : class, Abstractions.Inbox.IInboxStore => this;
        public IEdaBuilder MapConsumer<TEvent, TConsumer>(Action<ConsumerMappingBuilder>? configure = null)
            where TEvent : Abstractions.Contracts.IIntegrationEvent
            where TConsumer : class, IEventConsumer<TEvent>
            => this;
    }

    private sealed class StubDispositionResolver : IConsumerDispositionResolver
    {
        public ConsumerDisposition Resolve(Abstractions.Contracts.EventEnvelope envelope, Outcome outcome)
            => ConsumerDisposition.Ack;
    }
}
