using System.Reflection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bus;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Result;
using NATS.Client.Core;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Bus;

/// <summary>
/// Unit tests for <see cref="NatsCoreEventPublisher"/>. Covers:
/// <list type="number">
///   <item><description>Constructor discipline (null / empty args).</description></item>
///   <item><description>Retry classification matches Kafka's transient/terminal mapping via the internal <c>Classify</c> helper (exposed via InternalsVisibleTo).</description></item>
///   <item><description>Architectural invariants: no capability, options, bindings, or durability branching.</description></item>
///   <item><description>Subject is bound at construction and not re-read from envelope on publish.</description></item>
/// </list>
/// Broker-dependent happy-path ("publish success") and failure-injection paths
/// are naturally exercised by the consumer host integration suite in later
/// steps; the current unit tests cover classification deterministically.
/// </summary>
public sealed class NatsCoreEventPublisherTests
{
    // ── 1. Constructor discipline ────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_Subject()
    {
        var manager = new NatsConnectionManager(BuildDescriptor());

        Action act = () => _ = new NatsCoreEventPublisher(null!, manager);

        act.Should().Throw<ArgumentException>().WithParameterName("subject");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Empty_Subject()
    {
        var manager = new NatsConnectionManager(BuildDescriptor());

        Action act = () => _ = new NatsCoreEventPublisher("", manager);

        act.Should().Throw<ArgumentException>().WithParameterName("subject");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Whitespace_Subject()
    {
        var manager = new NatsConnectionManager(BuildDescriptor());

        Action act = () => _ = new NatsCoreEventPublisher("  ", manager);

        act.Should().Throw<ArgumentException>().WithParameterName("subject");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_ConnectionManager()
    {
        Action act = () => _ = new NatsCoreEventPublisher("orders.created", null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("connectionManager");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Subject_Is_Bound_At_Construction_Time()
    {
        var manager = new NatsConnectionManager(BuildDescriptor());

        var publisher = new NatsCoreEventPublisher("orders.created", manager);

        publisher.Subject.Should().Be("orders.created");
    }

    // ── 2. Retry classification — transient path ─────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_NatsException_Returns_Transient_PersistenceTransient()
    {
        var ex = new NatsException("transport hiccup");

        var outcome = NatsCoreEventPublisher.Classify(ex, CancellationToken.None);

        outcome.Errors.Should().NotBeNullOrEmpty();
        outcome.Errors![0].Code.Should().Be(ErrorCatalog.PersistenceTransient,
            "NatsException is a transport-level failure — aligns with Kafka's non-fatal 'retry' classification");
        outcome.Errors[0].Category.Should().Be(ErrorCategory.Unavailable);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_Cancellation_With_Requested_Token_Returns_Transient()
    {
        var cts = new CancellationTokenSource();
        cts.Cancel();
        var ex = new OperationCanceledException(cts.Token);

        var outcome = NatsCoreEventPublisher.Classify(ex, cts.Token);

        outcome.Errors.Should().NotBeNullOrEmpty();
        outcome.Errors![0].Code.Should().Be(ErrorCatalog.PersistenceTransient,
            "graceful cancellation is retriable on the next scheduling window");
    }

    // ── 3. Retry classification — terminal path ──────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_InvalidOperationException_Returns_Terminal_CriticalUnknown()
    {
        var ex = new InvalidOperationException("state violation");

        var outcome = NatsCoreEventPublisher.Classify(ex, CancellationToken.None);

        outcome.Errors.Should().NotBeNullOrEmpty();
        outcome.Errors![0].Code.Should().Be(ErrorCatalog.CriticalUnknown,
            "state violations are terminal — aligns with Kafka's fatal 'no-retry' classification");
        outcome.Errors[0].Category.Should().Be(ErrorCategory.Critical);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_ArgumentException_Returns_Terminal_CriticalUnknown()
    {
        var ex = new ArgumentException("invalid envelope");

        var outcome = NatsCoreEventPublisher.Classify(ex, CancellationToken.None);

        outcome.Errors.Should().NotBeNullOrEmpty();
        outcome.Errors![0].Code.Should().Be(ErrorCatalog.CriticalUnknown);
        outcome.Errors[0].Category.Should().Be(ErrorCategory.Critical);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_Unknown_Exception_Returns_Terminal_CriticalUnknown()
    {
        // Defensive: unknown exception types must not silently retry.
        var ex = new NotSupportedException("some never-expected failure");

        var outcome = NatsCoreEventPublisher.Classify(ex, CancellationToken.None);

        outcome.Errors.Should().NotBeNullOrEmpty();
        outcome.Errors![0].Code.Should().Be(ErrorCatalog.CriticalUnknown);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_Rejects_Null_Exception()
    {
        Action act = () => NatsCoreEventPublisher.Classify(null!, CancellationToken.None);

        act.Should().Throw<ArgumentNullException>();
    }

    // ── 4. Architectural invariant — no capability/options/binding refs ──

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Publisher_Type_Has_No_Capability_Options_Or_Binding_References()
    {
        var type = typeof(NatsCoreEventPublisher);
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
                $"NatsCoreEventPublisher must not reference '{forbidden}' — capability dimensions were materialized OUT at Phase 2");
        }
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Publisher_Constructor_Takes_Only_Subject_And_ConnectionManager()
    {
        var type = typeof(NatsCoreEventPublisher);
        var ctor = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single();
        var parameters = ctor.GetParameters();

        parameters.Should().HaveCount(2,
            "the publisher's ctor surface is deliberately narrow — no DI container, no IOptions, no bindings");

        parameters.Select(p => p.ParameterType).Should().Contain(typeof(string));
        parameters.Select(p => p.ParameterType).Should().Contain(typeof(NatsConnectionManager));
    }

    // ── Fixtures ─────────────────────────────────────────────────────────

    private static NatsConnectionDescriptor BuildDescriptor()
    {
        var options = new NatsOptions
        {
            BusName = "publisher-test-bus",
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
            => throw new InvalidOperationException("no publish declarations in publisher-test fixture");
    }

    private sealed class NoopSubscriptionFactory : ISubscriptionFactory
    {
        public IBoundSubscription Create(
            SubscriptionDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no subscription declarations in publisher-test fixture");
    }
}
