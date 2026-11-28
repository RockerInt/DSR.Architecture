using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bus;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Startup;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Subscriptions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;

/// <summary>
/// Public composition-root for the NATS transport. Wired into an
/// <see cref="IEdaBuilder"/> via <c>AddTransport&lt;NatsTransportBuilder&gt;</c>
/// or the convenience <c>AddNats(...)</c> extension.
/// </summary>
/// <remarks>
/// <para>
/// Public surface is deliberately minimal:
/// <list type="bullet">
///   <item><description><see cref="ProviderName"/> — stable identifier.</description></item>
///   <item><description><see cref="Options"/> — mutable <see cref="NatsOptions"/> populated by the caller's configurator.</description></item>
///   <item><description><see cref="UseCoreNats"/> / <see cref="UseJetStream"/> — fluent mode selection at registration time. No runtime branching.</description></item>
/// </list>
/// All internal architecture constructs (<c>NatsConnectionDescriptor</c>,
/// <c>NatsTransportBindings</c>, <c>NatsCapabilitySet</c>,
/// <c>NatsSubjectRuleSet</c>, the various factories and contexts) are
/// <c>internal</c> and never escape the assembly.
/// </para>
/// <para>
/// <see cref="Build"/> performs DI registration only. It does not execute
/// startup phases, validate options, materialize bindings, or open
/// connections — those run at host-start time via the registered
/// <see cref="NatsStartupOrchestrator"/>.
/// </para>
/// </remarks>
public sealed class NatsTransportBuilder : EdaTransportBuilder
{
    /// <summary>Stable provider identifier — surfaces in <c>IConsumerHost.ProviderName</c>.</summary>
    public override string ProviderName => "nats";

    /// <summary>Mutable options populated by the caller configurator; cloned into named options at <see cref="Build"/>.</summary>
    public NatsOptions Options { get; } = new();

    // Mode is captured as an internal enum value at registration time. The
    // public surface for selection is the two named methods below; the
    // internal value flows into the registered factory selection.
    internal NatsTransportMode Mode { get; private set; } = NatsTransportMode.CoreNats;

    /// <summary>Selects core NATS (Durability = None) at registration time.</summary>
    public NatsTransportBuilder UseCoreNats()
    {
        Mode = NatsTransportMode.CoreNats;
        return this;
    }

    /// <summary>Selects JetStream (Durability = Persistent) at registration time.</summary>
    public NatsTransportBuilder UseJetStream()
    {
        Mode = NatsTransportMode.JetStream;
        return this;
    }

    /// <inheritdoc />
    protected override void Build(IEdaBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var services = builder.Services;
        var busName = builder.BusName;
        Options.BusName = busName;
        var capturedMode = Mode;

        // 1. Bind NatsOptions with validator hook. The validation reports the
        //    validator's reason instead of a fixed message.
        services.AddOptions<NatsOptions>(busName)
            .Configure(o => NatsOptionsCloner.CopyInto(Options, o))
            .ValidateOnStart();
        services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<NatsOptions>>(
            new NatsOptionsValidation(busName));

        // 2. Mode-bound publisher / subscription factories. Registration-time
        //    decision; no runtime branching.
        services.TryAddSingleton(new NatsTransportRegistration(busName, capturedMode));

        if (capturedMode == NatsTransportMode.JetStream)
        {
            services.TryAddSingleton<IPublisherFactory, JetStreamPublisherFactoryImpl>();
            services.TryAddSingleton<ISubscriptionFactory, JetStreamSubscriptionFactoryImpl>();
        }
        else
        {
            services.TryAddSingleton<IPublisherFactory, NatsCorePublisherFactoryImpl>();
            services.TryAddSingleton<ISubscriptionFactory, NatsCoreSubscriptionFactoryImpl>();
        }

        // 3. Connection context — holds the shared NatsConnectionManager.
        //    Stage 5: factories populate the context lazily on first
        //    Materialize call; the manager is no longer registered as a
        //    standalone DI service. Discoverer and DLQ writer take the
        //    context (not the manager) so they can be DI-resolved before
        //    Phase 2 has populated it.
        services.TryAddSingleton<NatsConnectionContext>();

        // 4. Runtime services. Both now take NatsConnectionContext (Stage 5
        //    FIX 2 + 3) — eliminates the prior factory ⇄ manager ⇄ context
        //    cycle by deferring manager resolution to call-time.
        services.TryAddSingleton<NatsInfrastructureDiscoverer>();
        services.TryAddSingleton<NatsStartupOrchestrator>();

        // 5. DLQ writer (Step 17). Resolves the manager from the context at
        //    call-time; throws if invoked before Phase 2 has populated it.
        services.TryAddSingleton<NatsDeadLetterWriter>();

        // 6. Stage 6 TASK 1 — host-start integration. The hosted service
        //    resolves the orchestrator and runs the three-phase pipeline
        //    automatically when the application starts. The request source
        //    is the accumulator the registration pipeline populates with
        //    intents / declarations / expected infrastructure.
        services.TryAddSingleton<NatsStartupRequestSource>();
        services.AddHostedService<NatsStartupHostedService>();
    }
}

/// <summary>
/// Public extension surface for fluent NATS registration on
/// <see cref="IEdaBuilder"/>. Equivalent to
/// <c>AddTransport&lt;NatsTransportBuilder&gt;(configure)</c>.
/// </summary>
public static class NatsEdaBuilderExtensions
{
    /// <summary>Registers the NATS transport with the supplied configurator.</summary>
    public static IEdaBuilder AddNats(this IEdaBuilder builder, Action<NatsTransportBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        return builder.AddTransport<NatsTransportBuilder>(configure);
    }
}

// ── Internal wiring (not part of the public surface) ─────────────────────

/// <summary>
/// Captures the bus name and resolution-time NATS transport mode for use by
/// downstream registrants (factories, hosted services). Internal; never
/// exposed publicly.
/// </summary>
internal sealed record NatsTransportRegistration(string BusName, NatsTransportMode Mode);

/// <summary>
/// Holds the shared <see cref="NatsConnectionManager"/> produced lazily on
/// first use. Stage 5 (post-audit) replaces the original <c>Initialize</c>-
/// based pattern with a first-write-wins API: the first caller to invoke
/// <see cref="GetOrCreateManager"/> with a descriptor seeds the singleton;
/// subsequent calls return the cached instance regardless of the supplied
/// descriptor. The system is thus self-consistent after Phase 2 with no
/// external bootstrap call.
/// </summary>
internal sealed class NatsConnectionContext
{
    private readonly object _lock = new();
    private NatsConnectionManager? _manager;

    /// <summary>
    /// Returns the shared manager, creating it from <paramref name="descriptor"/>
    /// on first call. Subsequent calls return the cached instance and ignore
    /// any further descriptors — the descriptor seen during Phase 2
    /// materialization is authoritative for the bus's lifetime.
    /// </summary>
    public NatsConnectionManager GetOrCreateManager(NatsConnectionDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        lock (_lock)
        {
            return _manager ??= new NatsConnectionManager(descriptor);
        }
    }

    /// <summary>
    /// Returns the shared manager if it has been created; <see langword="null"/>
    /// otherwise. Used by post-Phase-2 consumers (discoverer, DLQ writer) that
    /// must observe the manager initialized by the materializer's factories.
    /// </summary>
    public NatsConnectionManager? GetManagerOrNull()
    {
        lock (_lock) { return _manager; }
    }
}

// ── Mode-bound factories ────────────────────────────────────────────────

internal sealed class NatsCorePublisherFactoryImpl : IPublisherFactory
{
    private readonly NatsConnectionContext _context;

    public NatsCorePublisherFactoryImpl(NatsConnectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    public IEventPublisher Create(
        PublishMappingDeclaration declaration,
        NatsTransportMode mode,
        NatsConnectionDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        ArgumentNullException.ThrowIfNull(descriptor);
        var manager = _context.GetOrCreateManager(descriptor);
        return new NatsCoreEventPublisher(declaration.Subject, manager);
    }
}

internal sealed class JetStreamPublisherFactoryImpl : IPublisherFactory
{
    private readonly NatsConnectionContext _context;

    public JetStreamPublisherFactoryImpl(NatsConnectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    public IEventPublisher Create(
        PublishMappingDeclaration declaration,
        NatsTransportMode mode,
        NatsConnectionDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        ArgumentNullException.ThrowIfNull(descriptor);
        var manager = _context.GetOrCreateManager(descriptor);
        return new JetStreamEventPublisher(declaration.Subject, manager);
    }
}

internal sealed class NatsCoreSubscriptionFactoryImpl : ISubscriptionFactory
{
    private readonly NatsConnectionContext _context;
    private readonly ConsumerDelegate _pipeline;
    private readonly NatsTransportRegistration _registration;

    public NatsCoreSubscriptionFactoryImpl(
        NatsConnectionContext context,
        ConsumerDelegate pipeline,
        NatsTransportRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(registration);
        _context = context;
        _pipeline = pipeline;
        _registration = registration;
    }

    public IBoundSubscription Create(
        SubscriptionDeclaration declaration,
        NatsTransportMode mode,
        NatsConnectionDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        ArgumentNullException.ThrowIfNull(descriptor);
        var manager = _context.GetOrCreateManager(descriptor);
        return new NatsCoreSubscriptionHost(
            subject: declaration.Subject,
            queueGroup: declaration.QueueGroup,
            consumerName: declaration.Key,
            busName: _registration.BusName,
            connectionManager: manager,
            pipeline: _pipeline);
    }
}

internal sealed class JetStreamSubscriptionFactoryImpl : ISubscriptionFactory
{
    private readonly NatsConnectionContext _context;
    private readonly ConsumerDelegate _pipeline;
    private readonly Abstractions.Consumers.IConsumerDispositionResolver _resolver;
    private readonly NatsTransportRegistration _registration;

    public JetStreamSubscriptionFactoryImpl(
        NatsConnectionContext context,
        ConsumerDelegate pipeline,
        Abstractions.Consumers.IConsumerDispositionResolver resolver,
        NatsTransportRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(registration);
        _context = context;
        _pipeline = pipeline;
        _resolver = resolver;
        _registration = registration;
    }

    public IBoundSubscription Create(
        SubscriptionDeclaration declaration,
        NatsTransportMode mode,
        NatsConnectionDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        ArgumentNullException.ThrowIfNull(descriptor);

        // Stage 5 FIX 1: stream name comes from the declaration's explicit
        // StreamName property, NOT from the subject pattern. JetStream
        // stream identifiers (e.g. "ORDERS") are distinct from NATS subject
        // patterns (e.g. "orders.>").
        var streamName = declaration.StreamName
            ?? throw new InvalidOperationException(
                $"JetStream subscription '{declaration.Key}' is missing a StreamName. " +
                "Set SubscriptionDeclaration.StreamName for Durability=Persistent declarations.");

        var manager = _context.GetOrCreateManager(descriptor);
        return new JetStreamSubscriptionHost(
            streamName: streamName,
            consumerName: declaration.Key,
            busName: _registration.BusName,
            connectionManager: manager,
            pipeline: _pipeline,
            dispositionResolver: _resolver);
    }
}
