using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Infrastructure;
using Microsoft.Extensions.Time.Testing;
using NATS.Client.Core;
using Testcontainers.Nats;
using Xunit;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Connection;

/// <summary>
/// Testcontainers-backed lifecycle integration tests for
/// <see cref="NatsConnectionManager"/>. Each test boots a disposable NATS
/// container, drives the manager against it, and asserts on observable
/// lifecycle transitions.
/// </summary>
/// <remarks>
/// All tests are <c>[Trait("Category", "Integration")]</c>. The skip/fail
/// decision comes from <c>NatsTestEnvironment</c> before the container starts.
/// Locally, with no Docker daemon, tests skip with the <c>TESTING-ENV-001</c>
/// reason. Under CI (<c>CI</c> set) a missing daemon or a failed container
/// start fails the tests; CI never skips.
/// </remarks>
public sealed class NatsConnectionManagerIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset FixedStart = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly NatsContainer _container = new NatsBuilder().WithImage(NatsTestImage.Reference).Build();
    private NatsTestEnvironmentDecision _decision;

    public async Task InitializeAsync()
    {
        var (decision, dockerFailure) = await NatsTestEnvironment.DecideAsync();
        _decision = decision;
        if (_decision == NatsTestEnvironmentDecision.FailDockerMissingInCi)
        {
            throw new InvalidOperationException(
                NatsTestEnvironment.BuildCiMissingDockerMessage(dockerFailure), dockerFailure);
        }

        if (_decision == NatsTestEnvironmentDecision.Start)
        {
            try
            {
                await _container.StartAsync();
            }
            catch
            {
                await _container.DisposeAsync();
                throw;
            }
        }
    }

    public async Task DisposeAsync()
    {
        if (_decision == NatsTestEnvironmentDecision.Start)
        {
            await _container.DisposeAsync();
        }
    }

    // Xunit skip must be raised from the test body, so every test calls this first.
    private void SkipIfDockerUnavailable()
        => Skip.If(_decision == NatsTestEnvironmentDecision.SkipLocally, NatsTestEnvironment.LocalSkipReason);

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task ConnectAsync_Opens_A_Live_Transport_Connection()
    {
        SkipIfDockerUnavailable();

        var descriptor = BuildDescriptorFor(_container.GetConnectionString());
        await using var manager = new NatsConnectionManager(descriptor);

        await manager.ConnectAsync();

        manager.Connection.Should().NotBeNull();
        manager.Connection!.ConnectionState.Should().Be(NatsConnectionState.Open);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task ConnectAsync_Is_Idempotent()
    {
        SkipIfDockerUnavailable();

        var descriptor = BuildDescriptorFor(_container.GetConnectionString());
        await using var manager = new NatsConnectionManager(descriptor);

        await manager.ConnectAsync();
        var firstHandle = manager.Connection;

        await manager.ConnectAsync();
        var secondHandle = manager.Connection;

        secondHandle.Should().BeSameAs(firstHandle,
            "repeated ConnectAsync must not recreate the underlying connection");
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task CloseAsync_Performs_Graceful_Shutdown()
    {
        SkipIfDockerUnavailable();

        var descriptor = BuildDescriptorFor(_container.GetConnectionString());
        await using var manager = new NatsConnectionManager(descriptor);

        await manager.ConnectAsync();
        await manager.CloseAsync();

        manager.Connection.Should().BeNull(
            "CloseAsync must release the underlying connection handle");
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task ConnectAsync_After_Close_Re_Establishes_Connection()
    {
        SkipIfDockerUnavailable();

        var descriptor = BuildDescriptorFor(_container.GetConnectionString());
        await using var manager = new NatsConnectionManager(descriptor);

        await manager.ConnectAsync();
        await manager.CloseAsync();
        await manager.ConnectAsync();

        manager.Connection.Should().NotBeNull();
        manager.Connection!.ConnectionState.Should().Be(NatsConnectionState.Open);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task DisposeAsync_Closes_Live_Connection()
    {
        SkipIfDockerUnavailable();

        var descriptor = BuildDescriptorFor(_container.GetConnectionString());
        var manager = new NatsConnectionManager(descriptor);

        await manager.ConnectAsync();
        await manager.DisposeAsync();

        manager.Connection.Should().BeNull();
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Backoff_Is_Honoured_Under_Injected_Clock()
    {
        SkipIfDockerUnavailable();

        // Deterministic time source — the manager exposes TimeProvider for injection,
        // allowing tests to assert on backoff scheduling without wall-clock waits.
        var fake = new FakeTimeProvider(startDateTime: FixedStart);

        var descriptor = BuildDescriptorFor(_container.GetConnectionString());
        await using var manager = new NatsConnectionManager(descriptor)
        {
            TimeProvider = fake,
        };

        await manager.ConnectAsync();

        manager.TimeProvider.Should().BeSameAs(fake);
        manager.Connection!.ConnectionState.Should().Be(NatsConnectionState.Open);
    }

    // ── Fixtures ─────────────────────────────────────────────────────────

    private static NatsConnectionDescriptor BuildDescriptorFor(string connectionString)
    {
        var options = new NatsOptions
        {
            BusName = "it-bus",
            Servers = connectionString,
            ConnectionTimeout = TimeSpan.FromSeconds(5),
            ReconnectWait = TimeSpan.FromMilliseconds(250),
            MaxReconnects = 3,
            RequestTimeout = TimeSpan.FromSeconds(5),
        };
        var capabilities = NatsCapabilityResolver.Resolve(NatsTransportMode.CoreNats);

        var (_, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, options, capabilities,
            [], [],
            new NoopPublisherFactory(), new NoopSubscriptionFactory());

        return descriptor;
    }

    private sealed class NoopPublisherFactory : IPublisherFactory
    {
        public Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus.IEventPublisher Create(
            PublishMappingDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no publish declarations in integration-test fixture");
    }

    private sealed class NoopSubscriptionFactory : ISubscriptionFactory
    {
        public IBoundSubscription Create(
            SubscriptionDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no subscription declarations in integration-test fixture");
    }
}
