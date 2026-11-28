using System.Reflection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Startup;
using Microsoft.Extensions.Logging;

// Reach into the internal NatsConnectionContext via InternalsVisibleTo.
using NatsConnectionContext = Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration.NatsConnectionContext;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Startup;

/// <summary>
/// Unit tests for <see cref="NatsInfrastructureDiscoverer"/>. Focus areas
/// (Step-22 mandated):
/// <list type="number">
///   <item><description>Detects missing stream / missing consumer.</description></item>
///   <item><description>Does NOT attempt to create — verified by source-text scan for forbidden mutating method-call fragments.</description></item>
///   <item><description>Deterministic output — same expected/present sets produce equal <see cref="DiscoveryResult"/>.</description></item>
///   <item><description>Mode behavior — <c>LogOnly</c> emits warnings; <c>Assert</c> throws.</description></item>
///   <item><description>Architectural reflection guards — no <c>NatsOptions</c> / <c>NatsCapabilitySet</c> / <c>NatsTransportBindings</c>.</description></item>
/// </list>
/// </summary>
public sealed class NatsInfrastructureDiscovererTests
{
    // ── 1. Detects missing stream ────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Aggregate_Reports_Missing_Stream()
    {
        var result = NatsInfrastructureDiscoverer.Aggregate(
            expectedStreams: new[] { "ORDERS", "INVENTORY" },
            presentStreams: new[] { "ORDERS" },
            expectedConsumers: Array.Empty<ExpectedConsumer>(),
            presentConsumers: Array.Empty<ExpectedConsumer>());

        result.MissingStreams.Should().ContainSingle().Which.Should().Be("INVENTORY");
        result.MissingConsumers.Should().BeEmpty();
        result.IsEmpty.Should().BeFalse();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Aggregate_All_Streams_Present_Returns_Empty()
    {
        var result = NatsInfrastructureDiscoverer.Aggregate(
            expectedStreams: new[] { "ORDERS", "INVENTORY" },
            presentStreams: new[] { "ORDERS", "INVENTORY" },
            expectedConsumers: Array.Empty<ExpectedConsumer>(),
            presentConsumers: Array.Empty<ExpectedConsumer>());

        result.MissingStreams.Should().BeEmpty();
        result.IsEmpty.Should().BeTrue();
    }

    // ── 2. Detects missing consumer ──────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Aggregate_Reports_Missing_Consumer()
    {
        var c1 = new ExpectedConsumer("ORDERS", "order-worker");
        var c2 = new ExpectedConsumer("ORDERS", "billing-worker");

        var result = NatsInfrastructureDiscoverer.Aggregate(
            expectedStreams: Array.Empty<string>(),
            presentStreams: Array.Empty<string>(),
            expectedConsumers: new[] { c1, c2 },
            presentConsumers: new[] { c1 });

        result.MissingConsumers.Should().ContainSingle().Which.Should().Be(c2);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Aggregate_All_Consumers_Present_Returns_Empty_For_Consumers()
    {
        var c = new ExpectedConsumer("ORDERS", "order-worker");

        var result = NatsInfrastructureDiscoverer.Aggregate(
            expectedStreams: Array.Empty<string>(),
            presentStreams: Array.Empty<string>(),
            expectedConsumers: new[] { c },
            presentConsumers: new[] { c });

        result.MissingConsumers.Should().BeEmpty();
    }

    // ── 3. Deterministic output ──────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Aggregate_Is_Deterministic_For_Identical_Inputs()
    {
        var expected = new[] { "ORDERS", "INVENTORY", "BILLING" };
        var present = new[] { "ORDERS" };

        var first = NatsInfrastructureDiscoverer.Aggregate(
            expected, present, Array.Empty<ExpectedConsumer>(), Array.Empty<ExpectedConsumer>());
        var second = NatsInfrastructureDiscoverer.Aggregate(
            expected, present, Array.Empty<ExpectedConsumer>(), Array.Empty<ExpectedConsumer>());

        first.MissingStreams.Should().Equal(second.MissingStreams);
        first.MissingConsumers.Should().Equal(second.MissingConsumers);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Aggregate_Deduplicates_Repeated_Expected_Stream_Entries()
    {
        var result = NatsInfrastructureDiscoverer.Aggregate(
            expectedStreams: new[] { "ORDERS", "ORDERS", "INVENTORY" },
            presentStreams: Array.Empty<string>(),
            expectedConsumers: Array.Empty<ExpectedConsumer>(),
            presentConsumers: Array.Empty<ExpectedConsumer>());

        result.MissingStreams.Should().HaveCount(2);
        result.MissingStreams.Should().Contain(new[] { "ORDERS", "INVENTORY" });
    }

    // ── 4. Mode behavior — LogOnly ───────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyMode_LogOnly_Logs_Warnings_For_Missing_Items()
    {
        var recorder = new RecordingLogger<NatsInfrastructureDiscoverer>();
        var discoverer = new NatsInfrastructureDiscoverer(BuildContext())
        {
            Logger = recorder,
        };

        var result = new DiscoveryResult(
            MissingStreams: new[] { "ORDERS", "INVENTORY" },
            MissingConsumers: new[] { new ExpectedConsumer("ORDERS", "billing-worker") });

        Action act = () => discoverer.ApplyMode(result, DiscoveryMode.LogOnly);

        act.Should().NotThrow();
        recorder.Entries.Should().HaveCount(3,
            "two missing streams + one missing consumer = three warnings");
        recorder.Entries.Should().AllSatisfy(e => e.Level.Should().Be(LogLevel.Warning));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyMode_LogOnly_Empty_Result_Emits_No_Logs()
    {
        var recorder = new RecordingLogger<NatsInfrastructureDiscoverer>();
        var discoverer = new NatsInfrastructureDiscoverer(BuildContext())
        {
            Logger = recorder,
        };

        var result = new DiscoveryResult(Array.Empty<string>(), Array.Empty<ExpectedConsumer>());

        discoverer.ApplyMode(result, DiscoveryMode.LogOnly);

        recorder.Entries.Should().BeEmpty();
    }

    // ── 5. Mode behavior — Assert ────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyMode_Assert_Throws_On_Any_Missing_Item()
    {
        var discoverer = new NatsInfrastructureDiscoverer(BuildContext());
        var result = new DiscoveryResult(
            new[] { "ORDERS" },
            Array.Empty<ExpectedConsumer>());

        Action act = () => discoverer.ApplyMode(result, DiscoveryMode.Assert);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*ORDERS*");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyMode_Assert_Empty_Result_Does_Not_Throw()
    {
        var discoverer = new NatsInfrastructureDiscoverer(BuildContext());
        var result = new DiscoveryResult(Array.Empty<string>(), Array.Empty<ExpectedConsumer>());

        Action act = () => discoverer.ApplyMode(result, DiscoveryMode.Assert);

        act.Should().NotThrow();
    }

    // ── 6. Constructor discipline ────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_Context()
    {
        Action act = () => _ = new NatsInfrastructureDiscoverer(null!);
        act.Should().Throw<ArgumentNullException>().WithParameterName("context");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task DiscoverAsync_Throws_When_Connection_Is_Closed()
    {
        var discoverer = new NatsInfrastructureDiscoverer(BuildContext());

        Func<Task> act = () => discoverer.DiscoverAsync(
            Array.Empty<string>(), Array.Empty<ExpectedConsumer>(), DiscoveryMode.LogOnly, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    // ── 7. Read-only verification (source-text scan) ─────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Discoverer_Source_Contains_No_Mutation_Method_Calls()
    {
        // Phase 3 invariant: NEVER modifies broker state. We verify by
        // grepping the discoverer's source for known JetStream mutating
        // method-call fragments. If any of these appear, the read-only
        // contract is violated.
        var sourcePath = LocateSourceFile();
        var source = File.ReadAllText(sourcePath);

        var forbiddenFragments = new[]
        {
            ".CreateStreamAsync",
            ".CreateOrUpdateStreamAsync",
            ".CreateConsumerAsync",
            ".CreateOrUpdateConsumerAsync",
            ".UpdateStreamAsync",
            ".UpdateConsumerAsync",
            ".DeleteStreamAsync",
            ".DeleteConsumerAsync",
            ".PurgeStreamAsync",
            ".PurgeAsync",
        };

        foreach (var fragment in forbiddenFragments)
        {
            source.Should().NotContain(fragment,
                $"Phase 3 is read-only — '{fragment}' would mutate broker state");
        }
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Discoverer_Source_Uses_Only_Get_Probes_For_Existence_Checks()
    {
        // Positive companion to the previous test: the existence checks
        // must be `Get*` calls, not custom HTTP probes or undocumented
        // shortcuts.
        var sourcePath = LocateSourceFile();
        var source = File.ReadAllText(sourcePath);

        source.Should().Contain(".GetStreamAsync(",
            "stream existence is probed via GetStreamAsync");
        source.Should().Contain(".GetConsumerAsync(",
            "consumer existence is probed via GetConsumerAsync");
    }

    // ── 8. Architectural reflection guards ───────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Discoverer_Type_Has_No_Capability_Options_Or_Binding_References()
    {
        var type = typeof(NatsInfrastructureDiscoverer);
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
                $"NatsInfrastructureDiscoverer must not reference '{forbidden}'");
        }
    }

    // ── Fixtures ─────────────────────────────────────────────────────────

    private static NatsConnectionContext BuildContext()
    {
        var options = new NatsOptions
        {
            BusName = "discoverer-test",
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

        // Stage 5: discoverer takes a NatsConnectionContext (not a manager).
        // Pre-populate the context so the discoverer's manager-resolution
        // succeeds at DiscoverAsync time.
        var context = new NatsConnectionContext();
        context.GetOrCreateManager(descriptor);
        return context;
    }

    private static string LocateSourceFile()
    {
        const string relative = "src/Dsr.Architecture.Infrastructure.EDA.Providers.NATS/Startup/NatsInfrastructureDiscoverer.cs";
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }
        throw new FileNotFoundException(
            "Could not locate NatsInfrastructureDiscoverer.cs source file.", relative);
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class NoopPublisherFactory : IPublisherFactory
    {
        public Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus.IEventPublisher Create(
            PublishMappingDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no publish declarations in discoverer-test fixture");
    }

    private sealed class NoopSubscriptionFactory : ISubscriptionFactory
    {
        public IBoundSubscription Create(
            SubscriptionDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no subscription declarations in discoverer-test fixture");
    }
}
