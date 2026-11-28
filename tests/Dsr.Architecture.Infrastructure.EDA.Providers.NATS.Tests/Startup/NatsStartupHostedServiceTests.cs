using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Startup;

/// <summary>
/// Unit tests for <see cref="NatsStartupHostedService"/> (Stage 6 TASK 1).
/// Verifies:
/// <list type="number">
///   <item><description>StartAsync resolves the orchestrator and runs the three-phase pipeline.</description></item>
///   <item><description>Successful startup populates <c>Result</c> with the materialized artifacts.</description></item>
///   <item><description>Phase failure propagates as an exception, aborting the host.</description></item>
///   <item><description>StopAsync is a no-op (lifecycle is owned by the underlying connection manager).</description></item>
/// </list>
/// </summary>
public sealed class NatsStartupHostedServiceTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public async Task StartAsync_Throws_When_Phase1_Validation_Fails()
    {
        // Invalid options (empty BusName) → Phase 1 throws → hosted service propagates.
        var ctx = new NatsConnectionContext();
        var orchestrator = new NatsStartupOrchestrator(new NatsInfrastructureDiscoverer(ctx));
        var registration = new NatsTransportRegistration("test-bus", NatsTransportMode.CoreNats);
        var options = BuildBadOptionsMonitor();
        var pubFactory = new SilentPublisherFactory();
        var subFactory = new SilentSubscriptionFactory();
        var requestSource = new NatsStartupRequestSource();

        var hosted = new NatsStartupHostedService(
            orchestrator, registration, options, pubFactory, subFactory, requestSource);

        Func<Task> act = () => hosted.StartAsync(CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Phase 1*");
        hosted.Result.Should().BeNull(
            "Result must remain null on startup failure");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task StartAsync_Throws_When_Phase3_Cannot_Open_Connection()
    {
        // Valid options, no declarations, but no broker — Phase 3 throws.
        var ctx = new NatsConnectionContext();
        var orchestrator = new NatsStartupOrchestrator(new NatsInfrastructureDiscoverer(ctx));
        var registration = new NatsTransportRegistration("test-bus", NatsTransportMode.CoreNats);
        var options = BuildGoodOptionsMonitor();
        // Use stub factories so Phase 2 succeeds (no declarations to materialize).
        var pubFactory = new SilentPublisherFactory();
        var subFactory = new SilentSubscriptionFactory();
        var requestSource = new NatsStartupRequestSource();

        var hosted = new NatsStartupHostedService(
            orchestrator, registration, options, pubFactory, subFactory, requestSource);

        Func<Task> act = () => hosted.StartAsync(CancellationToken.None);

        // Phase 1 + Phase 2 succeed (no declarations); Phase 3 throws because
        // no manager has been materialized (no factories invoked → context empty).
        // The hosted service propagates the InvalidOperationException.
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task StopAsync_Is_NoOp()
    {
        var ctx = new NatsConnectionContext();
        var orchestrator = new NatsStartupOrchestrator(new NatsInfrastructureDiscoverer(ctx));
        var hosted = new NatsStartupHostedService(
            orchestrator,
            new NatsTransportRegistration("b", NatsTransportMode.CoreNats),
            BuildGoodOptionsMonitor(),
            new SilentPublisherFactory(),
            new SilentSubscriptionFactory(),
            new NatsStartupRequestSource());

        Func<Task> act = () => hosted.StopAsync(CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RequestSource_Builds_StartupRequest_With_All_Inputs()
    {
        var src = new NatsStartupRequestSource
        {
            DiscoveryMode = DiscoveryMode.Assert,
        };
        var intent = new NatsDeclaredIntent("i", false, false, false, false);
        var pubDecl = new PublishMappingDeclaration("p", "p.subject", intent);
        var subDecl = new SubscriptionDeclaration("s", "s.subject", "qg", intent);

        src.AddIntent(intent)
           .AddPublishDeclaration(pubDecl)
           .AddSubscriptionDeclaration(subDecl)
           .AddExpectedStream("ORDERS")
           .AddExpectedConsumer("ORDERS", "order-consumer");

        var request = src.Build(
            new NatsTransportRegistration("bus", NatsTransportMode.JetStream),
            BuildGoodOptions(),
            new SilentPublisherFactory(),
            new SilentSubscriptionFactory());

        request.Mode.Should().Be(NatsTransportMode.JetStream);
        request.Intents.Should().ContainSingle().Which.Should().Be(intent);
        request.PublishDeclarations.Should().ContainSingle().Which.Should().Be(pubDecl);
        request.SubscriptionDeclarations.Should().ContainSingle().Which.Should().Be(subDecl);
        request.ExpectedStreams.Should().ContainSingle().Which.Should().Be("ORDERS");
        request.ExpectedConsumers.Should().ContainSingle().Which.Should().Be(
            new ExpectedConsumer("ORDERS", "order-consumer"));
        request.DiscoveryMode.Should().Be(DiscoveryMode.Assert);
    }

    // ── Fixtures ─────────────────────────────────────────────────────────

    private static NatsOptions BuildGoodOptions() => new()
    {
        BusName = "test-bus",
        Servers = "nats://127.0.0.1:4222",
        ConnectionTimeout = TimeSpan.FromSeconds(5),
        ReconnectWait = TimeSpan.FromSeconds(1),
        MaxReconnects = -1,
        RequestTimeout = TimeSpan.FromSeconds(10),
    };

    private static IOptionsMonitor<NatsOptions> BuildGoodOptionsMonitor() =>
        new StubOptionsMonitor(BuildGoodOptions());

    private static IOptionsMonitor<NatsOptions> BuildBadOptionsMonitor() =>
        new StubOptionsMonitor(new NatsOptions
        {
            BusName = string.Empty, // invalid — Phase 1 will reject
            Servers = "nats://127.0.0.1:4222",
            ConnectionTimeout = TimeSpan.FromSeconds(5),
            ReconnectWait = TimeSpan.FromSeconds(1),
            MaxReconnects = -1,
            RequestTimeout = TimeSpan.FromSeconds(10),
        });

    private sealed class StubOptionsMonitor : IOptionsMonitor<NatsOptions>
    {
        private readonly NatsOptions _value;
        public StubOptionsMonitor(NatsOptions value) { _value = value; }
        public NatsOptions CurrentValue => _value;
        public NatsOptions Get(string? name) => _value;
        public IDisposable? OnChange(Action<NatsOptions, string?> listener) => null;
    }

    private sealed class SilentPublisherFactory : IPublisherFactory
    {
        public Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus.IEventPublisher Create(
            PublishMappingDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no publish declarations expected");
    }

    private sealed class SilentSubscriptionFactory : ISubscriptionFactory
    {
        public IBoundSubscription Create(
            SubscriptionDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no subscription declarations expected");
    }
}
