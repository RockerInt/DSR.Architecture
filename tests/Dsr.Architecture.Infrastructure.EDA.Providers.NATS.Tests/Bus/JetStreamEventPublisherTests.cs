using System.Reflection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bus;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Result;
using NATS.Client.Core;
using NATS.Client.JetStream;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Bus;

/// <summary>
/// Unit tests for <see cref="JetStreamEventPublisher"/>. Mirrors the
/// Step-18 (<c>NatsCoreEventPublisherTests</c>) structure to expose any
/// classification divergence as a direct test diff.
///
/// <para>
/// Strict parity is asserted at the test level:
/// <list type="bullet">
///   <item><description>For every shared exception class, JetStream's <c>Classify</c> returns the same error code as the Core publisher's <c>Classify</c>.</description></item>
///   <item><description>JetStream-specific exception types (<c>NatsJSException</c>) extend the table with a terminal verdict per the Step-19 spec ("protocol/validation error → terminal").</description></item>
/// </list>
/// </para>
/// </summary>
public sealed class JetStreamEventPublisherTests
{
    // ── Constructor discipline ───────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_Subject()
    {
        var manager = new NatsConnectionManager(BuildDescriptor());

        Action act = () => _ = new JetStreamEventPublisher(null!, manager);

        act.Should().Throw<ArgumentException>().WithParameterName("subject");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Empty_Subject()
    {
        var manager = new NatsConnectionManager(BuildDescriptor());

        Action act = () => _ = new JetStreamEventPublisher("", manager);

        act.Should().Throw<ArgumentException>().WithParameterName("subject");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_ConnectionManager()
    {
        Action act = () => _ = new JetStreamEventPublisher("orders.created", null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("connectionManager");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Subject_Is_Bound_At_Construction_Time()
    {
        var manager = new NatsConnectionManager(BuildDescriptor());

        var publisher = new JetStreamEventPublisher("orders.created", manager);

        publisher.Subject.Should().Be("orders.created");
    }

    // ── Retry classification — transient ─────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_NatsException_Is_Transient_PersistenceTransient()
    {
        // Transport-level — ack absence surfaced as a transport fault on the
        // wire. Same verdict as Step 18 for the same exception type.
        var ex = new NatsException("transport hiccup");

        var outcome = JetStreamEventPublisher.Classify(ex, CancellationToken.None);

        outcome.Errors.Should().NotBeNullOrEmpty();
        outcome.Errors![0].Code.Should().Be(ErrorCatalog.PersistenceTransient);
        outcome.Errors[0].Category.Should().Be(ErrorCategory.Unavailable);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_Cancellation_With_Requested_Token_Is_Transient()
    {
        var cts = new CancellationTokenSource();
        cts.Cancel();
        var ex = new OperationCanceledException(cts.Token);

        var outcome = JetStreamEventPublisher.Classify(ex, cts.Token);

        outcome.Errors.Should().NotBeNullOrEmpty();
        outcome.Errors![0].Code.Should().Be(ErrorCatalog.PersistenceTransient);
    }

    // ── Retry classification — terminal ──────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_NatsJSException_Is_Terminal_CriticalUnknown_Protocol_Error()
    {
        // JetStream-specific protocol / validation error. Per Step-19 table:
        // "protocol/validation error → terminal".
        var ex = new NatsJSException("protocol violation");

        var outcome = JetStreamEventPublisher.Classify(ex, CancellationToken.None);

        outcome.Errors.Should().NotBeNullOrEmpty();
        outcome.Errors![0].Code.Should().Be(ErrorCatalog.CriticalUnknown);
        outcome.Errors[0].Category.Should().Be(ErrorCategory.Critical);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_InvalidOperationException_Is_Terminal()
    {
        var ex = new InvalidOperationException("state violation");

        var outcome = JetStreamEventPublisher.Classify(ex, CancellationToken.None);

        outcome.Errors.Should().NotBeNullOrEmpty();
        outcome.Errors![0].Code.Should().Be(ErrorCatalog.CriticalUnknown);
        outcome.Errors[0].Category.Should().Be(ErrorCategory.Critical);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_ArgumentException_Is_Terminal()
    {
        var ex = new ArgumentException("invalid envelope");

        var outcome = JetStreamEventPublisher.Classify(ex, CancellationToken.None);

        outcome.Errors.Should().NotBeNullOrEmpty();
        outcome.Errors![0].Code.Should().Be(ErrorCatalog.CriticalUnknown);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_Unknown_Exception_Is_Terminal()
    {
        var ex = new NotSupportedException("never expected");

        var outcome = JetStreamEventPublisher.Classify(ex, CancellationToken.None);

        outcome.Errors.Should().NotBeNullOrEmpty();
        outcome.Errors![0].Code.Should().Be(ErrorCatalog.CriticalUnknown);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_Rejects_Null_Exception()
    {
        Action act = () => JetStreamEventPublisher.Classify(null!, CancellationToken.None);

        act.Should().Throw<ArgumentNullException>();
    }

    // ── Strict parity with Step 18 (NatsCoreEventPublisher) ──────────────

    [Theory]
    [Trait("Category", "FitnessFunction")]
    [InlineData(typeof(NatsException), false)]            // transport
    [InlineData(typeof(InvalidOperationException), false)] // state
    [InlineData(typeof(ArgumentException), false)]         // validation
    [InlineData(typeof(NotSupportedException), false)]     // unknown
    public void Classification_Matches_Core_Publisher_For_Shared_Exception_Types(
        Type exceptionType, bool _)
    {
        // Construct the exception via reflection (cheap; default ctor or
        // single-string ctor are both available on these types).
        var ex = (Exception)Activator.CreateInstance(exceptionType, "test")!;

        var jetstreamOutcome = JetStreamEventPublisher.Classify(ex, CancellationToken.None);
        var coreOutcome = NatsCoreEventPublisher.Classify(ex, CancellationToken.None);

        jetstreamOutcome.Errors!.Single().Code.Should().Be(coreOutcome.Errors!.Single().Code,
            $"JetStream publisher must classify {exceptionType.Name} with the same verdict as the Core publisher (Step-19 'MUST MATCH Step 18')");
        jetstreamOutcome.Errors.Single().Category.Should().Be(coreOutcome.Errors.Single().Category);
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Cancellation_Classification_Matches_Core_Publisher()
    {
        var cts = new CancellationTokenSource();
        cts.Cancel();
        var ex = new OperationCanceledException(cts.Token);

        var jetstreamOutcome = JetStreamEventPublisher.Classify(ex, cts.Token);
        var coreOutcome = NatsCoreEventPublisher.Classify(ex, cts.Token);

        jetstreamOutcome.Errors!.Single().Code.Should().Be(coreOutcome.Errors!.Single().Code,
            "Cancellation must be classified identically by both publishers");
        jetstreamOutcome.Errors.Single().Category.Should().Be(coreOutcome.Errors.Single().Category);
    }

    // ── Architectural invariant — no capability/options/binding refs ─────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Publisher_Type_Has_No_Capability_Options_Or_Binding_References()
    {
        var type = typeof(JetStreamEventPublisher);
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
                $"JetStreamEventPublisher must not reference '{forbidden}' — capability dimensions were materialized OUT at Phase 2");
        }
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Publisher_Constructor_Takes_Only_Subject_And_ConnectionManager()
    {
        var ctor = typeof(JetStreamEventPublisher).GetConstructors(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Single();
        var parameters = ctor.GetParameters();

        parameters.Should().HaveCount(2,
            "JetStream publisher's ctor surface mirrors the Core publisher's ctor");
        parameters.Select(p => p.ParameterType).Should().Contain(typeof(string));
        parameters.Select(p => p.ParameterType).Should().Contain(typeof(NatsConnectionManager));
    }

    // ── Fixtures ─────────────────────────────────────────────────────────

    private static NatsConnectionDescriptor BuildDescriptor()
    {
        var options = new NatsOptions
        {
            BusName = "jetstream-test-bus",
            Servers = "nats://127.0.0.1:4222",
            ConnectionTimeout = TimeSpan.FromSeconds(5),
            ReconnectWait = TimeSpan.FromSeconds(1),
            MaxReconnects = -1,
            RequestTimeout = TimeSpan.FromSeconds(10),
        };
        var capabilities = NatsCapabilityResolver.Resolve(NatsTransportMode.JetStream);

        var (_, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.JetStream, options, capabilities,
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
            => throw new InvalidOperationException("no publish declarations in jetstream-test fixture");
    }

    private sealed class NoopSubscriptionFactory : ISubscriptionFactory
    {
        public IBoundSubscription Create(
            SubscriptionDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no subscription declarations in jetstream-test fixture");
    }
}
