using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Connection;

/// <summary>
/// Unit tests for <see cref="NatsConnectionManager"/> that do not require a
/// running broker. Covers constructor discipline, init-only infrastructure
/// override, and disposal idempotency.
/// </summary>
/// <remarks>
/// Broker-dependent lifecycle assertions (connect / disconnect / reconnect /
/// graceful shutdown under real traffic) live in
/// <c>NatsConnectionManagerIntegrationTests</c> and run against a
/// Testcontainers-managed NATS instance.
/// </remarks>
public sealed class NatsConnectionManagerTests
{
    // ── Constructor discipline ───────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_Descriptor()
    {
        Action act = () => _ = new NatsConnectionManager(null!);

        act.Should().Throw<ArgumentNullException>()
            .WithParameterName("descriptor");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Accepts_Valid_Descriptor_Without_Connecting()
    {
        var descriptor = BuildDescriptor();

        var manager = new NatsConnectionManager(descriptor);

        // No connect was performed — Connection is still null until ConnectAsync runs.
        manager.Connection.Should().BeNull(
            "the constructor must not open a transport connection; Phase 3 is caller-driven");
    }

    // ── Init-only infrastructure override ────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void TimeProvider_Is_Overridable_Via_Object_Initializer()
    {
        var fake = new FakeTimeProvider(startDateTime: new DateTimeOffset(2026, 4, 24, 0, 0, 0, TimeSpan.Zero));

        var manager = new NatsConnectionManager(BuildDescriptor())
        {
            TimeProvider = fake,
        };

        manager.TimeProvider.Should().BeSameAs(fake,
            "tests rely on deterministic time control; the manager must expose TimeProvider for injection");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Logger_Is_Overridable_Via_Object_Initializer()
    {
        var recording = new RecordingLogger();

        var manager = new NatsConnectionManager(BuildDescriptor())
        {
            Logger = recording,
        };

        manager.Logger.Should().BeSameAs(recording);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Default_TimeProvider_Is_System()
    {
        var manager = new NatsConnectionManager(BuildDescriptor());

        manager.TimeProvider.Should().BeSameAs(TimeProvider.System);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Default_Logger_Is_Null_Sink()
    {
        var manager = new NatsConnectionManager(BuildDescriptor());

        manager.Logger.Should().BeOfType<NullLogger<NatsConnectionManager>>();
    }

    // ── Disposal discipline ──────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public async Task DisposeAsync_On_Never_Connected_Manager_Is_Safe()
    {
        var manager = new NatsConnectionManager(BuildDescriptor());

        Func<Task> act = async () => await manager.DisposeAsync();

        await act.Should().NotThrowAsync();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task DisposeAsync_Is_Idempotent()
    {
        var manager = new NatsConnectionManager(BuildDescriptor());

        await manager.DisposeAsync();
        Func<Task> act = async () => await manager.DisposeAsync();

        await act.Should().NotThrowAsync();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task CloseAsync_On_Never_Connected_Manager_Is_NoOp()
    {
        var manager = new NatsConnectionManager(BuildDescriptor());

        Func<Task> act = async () => await manager.CloseAsync();

        await act.Should().NotThrowAsync();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task ConnectAsync_After_DisposeAsync_Throws_ObjectDisposed()
    {
        var manager = new NatsConnectionManager(BuildDescriptor());
        await manager.DisposeAsync();

        Func<Task> act = async () => await manager.ConnectAsync();

        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    // ── Fixtures ─────────────────────────────────────────────────────────

    private static NatsConnectionDescriptor BuildDescriptor()
    {
        var options = new NatsOptions
        {
            BusName = "unit-test-bus",
            Servers = "nats://127.0.0.1:4222",
            ConnectionTimeout = TimeSpan.FromSeconds(5),
            ReconnectWait = TimeSpan.FromSeconds(1),
            MaxReconnects = -1,
            RequestTimeout = TimeSpan.FromSeconds(10),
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
            => throw new InvalidOperationException("no publish declarations in unit-test fixture");
    }

    private sealed class NoopSubscriptionFactory : ISubscriptionFactory
    {
        public IBoundSubscription Create(
            SubscriptionDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no subscription declarations in unit-test fixture");
    }

    private sealed class RecordingLogger : ILogger<NatsConnectionManager>
    {
        public List<string> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add(formatter(state, exception));
    }
}
