using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Serialization;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Subscriptions;
using Dsr.Architecture.Result;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Subscriptions;

/// <summary>
/// Unit tests for <see cref="NatsCoreSubscriptionHost"/>. Covers:
/// <list type="number">
///   <item><description>Lifecycle invariants (StartAsync without open connection, idempotency, drain/stop discipline).</description></item>
///   <item><description>Per-message flow: pipeline invoked with deserialized envelope.</description></item>
///   <item><description>No local error swallowing — pipeline failures and mapper-poison both surface through the logger, not silently dropped.</description></item>
///   <item><description>Architectural reflection guards: no capability / options / bindings reference.</description></item>
/// </list>
/// Broker-dependent end-to-end flow lives in a Testcontainers-backed
/// integration suite added when the provider's DI wiring lands.
/// </summary>
public sealed class NatsCoreSubscriptionHostTests
{
    // ── 1. Constructor discipline ────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_Subject()
    {
        Action act = () => _ = new NatsCoreSubscriptionHost(
            null!, "qg", "consumer", "bus", BuildManager(), NoopPipeline);
        act.Should().Throw<ArgumentException>().WithParameterName("subject");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_ConsumerName()
    {
        Action act = () => _ = new NatsCoreSubscriptionHost(
            "s", "qg", null!, "bus", BuildManager(), NoopPipeline);
        act.Should().Throw<ArgumentException>().WithParameterName("consumerName");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_BusName()
    {
        Action act = () => _ = new NatsCoreSubscriptionHost(
            "s", "qg", "consumer", null!, BuildManager(), NoopPipeline);
        act.Should().Throw<ArgumentException>().WithParameterName("busName");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_ConnectionManager()
    {
        Action act = () => _ = new NatsCoreSubscriptionHost(
            "s", "qg", "consumer", "bus", null!, NoopPipeline);
        act.Should().Throw<ArgumentNullException>().WithParameterName("connectionManager");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Rejects_Null_Pipeline()
    {
        Action act = () => _ = new NatsCoreSubscriptionHost(
            "s", "qg", "consumer", "bus", BuildManager(), null!);
        act.Should().Throw<ArgumentNullException>().WithParameterName("pipeline");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Constructor_Accepts_Null_QueueGroup()
    {
        // QueueGroup is optional on Core NATS — null means subscribe without
        // a queue group (every subscriber receives every message).
        var host = new NatsCoreSubscriptionHost(
            "s", queueGroup: null, "consumer", "bus", BuildManager(), NoopPipeline);

        host.QueueGroup.Should().BeNull();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Bound_Properties_Reflect_Constructor_Inputs()
    {
        var host = new NatsCoreSubscriptionHost(
            "orders.created", "orders-workers", "order-consumer", "orders", BuildManager(), NoopPipeline);

        host.Subject.Should().Be("orders.created");
        host.QueueGroup.Should().Be("orders-workers");
        host.ConsumerName.Should().Be("order-consumer");
    }

    // ── 2. Lifecycle ─────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public async Task StartAsync_Throws_When_Connection_Is_Closed()
    {
        // The manager has not had ConnectAsync called → Connection is null.
        var host = new NatsCoreSubscriptionHost(
            "s", null, "consumer", "bus", BuildManager(), NoopPipeline);

        Func<Task> act = () => host.StartAsync(CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task DrainAsync_On_Never_Started_Host_Is_NoOp()
    {
        var host = new NatsCoreSubscriptionHost(
            "s", null, "consumer", "bus", BuildManager(), NoopPipeline);

        Func<Task> act = () => host.DrainAsync(CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task StopAsync_On_Never_Started_Host_Is_NoOp()
    {
        var host = new NatsCoreSubscriptionHost(
            "s", null, "consumer", "bus", BuildManager(), NoopPipeline);

        Func<Task> act = () => host.StopAsync(CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Never_Started_Host_Is_Not_Running()
    {
        var host = new NatsCoreSubscriptionHost(
            "s", null, "consumer", "bus", BuildManager(), NoopPipeline);

        host.IsRunning.Should().BeFalse();
    }

    // ── 3. Per-message flow — pipeline invocation ────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public async Task ProcessMessageAsync_Invokes_Pipeline_With_Deserialized_Envelope()
    {
        var captured = new ConcurrentBag<EventEnvelope>();
        ConsumerDelegate pipeline = (envelope, context, ct) =>
        {
            captured.Add(envelope);
            return Task.FromResult(Outcome.Success());
        };

        var host = new NatsCoreSubscriptionHost(
            "orders.created", null, "consumer", "orders", BuildManager(), pipeline);

        await host.ProcessMessageAsync(
            "orders.created", BuildHeaders(), BuildBody(), CancellationToken.None);

        captured.Should().HaveCount(1);
        captured.Single().Headers.MessageId.Should().Be(KnownMessageId);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task ProcessMessageAsync_Passes_ConsumerName_And_BusName_To_Pipeline_Context()
    {
        ConsumerContext? capturedContext = null;
        ConsumerDelegate pipeline = (envelope, context, ct) =>
        {
            capturedContext = context;
            return Task.FromResult(Outcome.Success());
        };

        var host = new NatsCoreSubscriptionHost(
            "orders.created", "orders-workers", "order-consumer", "orders-bus", BuildManager(), pipeline);

        await host.ProcessMessageAsync(
            "orders.created", BuildHeaders(), BuildBody(), CancellationToken.None);

        capturedContext.Should().NotBeNull();
        capturedContext!.ConsumerName.Should().Be("order-consumer");
        capturedContext.BusName.Should().Be("orders-bus");
    }

    // ── 4. No local error swallowing ─────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public async Task ProcessMessageAsync_Logs_Pipeline_Failure_Outcome()
    {
        var recorder = new RecordingLogger<NatsCoreSubscriptionHost>();
        ConsumerDelegate failing = (envelope, ctx, ct) =>
            Task.FromResult(Outcome.Failure(new Error(
                ErrorCatalog.BusinessRuleViolated, ErrorCategory.BusinessRule, "boom")));

        var host = new NatsCoreSubscriptionHost(
            "orders.created", null, "consumer", "orders", BuildManager(), failing)
        {
            Logger = recorder,
        };

        await host.ProcessMessageAsync(
            "orders.created", BuildHeaders(), BuildBody(), CancellationToken.None);

        recorder.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("pipeline failure"),
            "pipeline-reported failures must be surfaced through the logger — not silently swallowed");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task ProcessMessageAsync_Logs_Mapper_Poison_When_Mapping_Fails()
    {
        var recorder = new RecordingLogger<NatsCoreSubscriptionHost>();
        var pipelineWasInvoked = false;
        ConsumerDelegate pipeline = (envelope, ctx, ct) =>
        {
            pipelineWasInvoked = true;
            return Task.FromResult(Outcome.Success());
        };

        var host = new NatsCoreSubscriptionHost(
            "orders.created", null, "consumer", "orders", BuildManager(), pipeline)
        {
            Logger = recorder,
        };

        // Empty headers → mapper will fail (required MessageId missing).
        await host.ProcessMessageAsync(
            "orders.created", new NatsHeaders(), ReadOnlyMemory<byte>.Empty, CancellationToken.None);

        pipelineWasInvoked.Should().BeFalse(
            "an unmappable message must not enter the pipeline");
        recorder.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("unmappable"),
            "mapper-poison must be logged loudly — not silently swallowed");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task ProcessMessageAsync_Does_Not_Throw_When_Pipeline_Returns_Failure()
    {
        // Local error swallowing would manifest as exceptions thrown by the
        // pipeline being absorbed AND silently producing a Success. We
        // separately test that the host neither throws nor coerces the
        // pipeline outcome — the host's job is to LOG and continue.
        ConsumerDelegate failing = (envelope, ctx, ct) =>
            Task.FromResult(Outcome.Failure(new Error(
                ErrorCatalog.BusinessRuleViolated, ErrorCategory.BusinessRule, "boom")));

        var host = new NatsCoreSubscriptionHost(
            "orders.created", null, "consumer", "orders", BuildManager(), failing);

        Func<Task> act = () => host.ProcessMessageAsync(
            "orders.created", BuildHeaders(), BuildBody(), CancellationToken.None);

        await act.Should().NotThrowAsync(
            "the host must continue running after a pipeline failure; DLQ is the pipeline middleware's concern");
    }

    // ── 5. Architectural reflection guards ───────────────────────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Host_Type_Has_No_Capability_Options_Or_Binding_References()
    {
        var type = typeof(NatsCoreSubscriptionHost);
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
                $"NatsCoreSubscriptionHost must not reference '{forbidden}' — capability is materialized OUT into the concrete type at Phase 2");
        }
    }

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Host_Implements_IBoundSubscription()
    {
        typeof(IBoundSubscription).IsAssignableFrom(typeof(NatsCoreSubscriptionHost)).Should().BeTrue(
            "the host is the concrete type that materializes for Durability=None subscriptions");
    }

    // ── Fixtures ─────────────────────────────────────────────────────────

    private static readonly Guid KnownMessageId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid KnownCorrelationId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static readonly ConsumerDelegate NoopPipeline = (envelope, context, ct) =>
        Task.FromResult(Outcome.Success());

    private static NatsConnectionManager BuildManager()
    {
        var options = new NatsOptions
        {
            BusName = "subscription-test-bus",
            Servers = "nats://127.0.0.1:4222",
            ConnectionTimeout = TimeSpan.FromSeconds(5),
            ReconnectWait = TimeSpan.FromSeconds(1),
            MaxReconnects = -1,
            RequestTimeout = TimeSpan.FromSeconds(10),
        };
        var capabilities = NatsCapabilityResolver.Resolve(NatsTransportMode.CoreNats);
        var (_, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, options, capabilities,
            [], [], new NoopPublisherFactory(), new NoopSubscriptionFactory());
        return new NatsConnectionManager(descriptor);
    }

    private static NatsHeaders BuildHeaders()
    {
        var h = new NatsHeaders();
        h.Add(NatsHeaderKeys.MessageId, KnownMessageId.ToString("D", CultureInfo.InvariantCulture));
        h.Add(NatsHeaderKeys.MessageType, "OrderCreated");
        h.Add(NatsHeaderKeys.SchemaVersion, "1");
        h.Add(NatsHeaderKeys.CorrelationId, KnownCorrelationId.ToString("D", CultureInfo.InvariantCulture));
        h.Add(NatsHeaderKeys.Topic, "orders.created");
        h.Add(NatsHeaderKeys.ContentType, "application/json");
        h.Add(NatsHeaderKeys.OccurredAt, new DateTime(2026, 4, 27, 0, 0, 0, DateTimeKind.Utc)
            .ToString("O", CultureInfo.InvariantCulture));
        return h;
    }

    private static ReadOnlyMemory<byte> BuildBody() => new byte[] { 1, 2, 3, 4 };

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
            => throw new InvalidOperationException("no publish declarations in subscription-test fixture");
    }

    private sealed class NoopSubscriptionFactory : ISubscriptionFactory
    {
        public IBoundSubscription Create(
            SubscriptionDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no subscription declarations in subscription-test fixture");
    }
}
