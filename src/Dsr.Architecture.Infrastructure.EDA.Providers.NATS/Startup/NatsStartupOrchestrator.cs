using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Startup;

/// <summary>
/// Three-phase startup gate executor for the NATS provider. Runs
/// Validation → Materialization → Discovery strictly in order, with no
/// parallelism, no skipping, no recovery, and no fallback.
/// </summary>
/// <remarks>
/// <para>
/// Step 23 contract:
/// <list type="number">
///   <item><description><b>Phase 1 — Validation.</b> <see cref="NatsOptionsValidator"/> + <see cref="NatsCapabilityValidator"/> per declared intent. On any failure → throw.</description></item>
///   <item><description><b>Phase 2 — Materialization.</b> <see cref="NatsBindingMaterializer.Materialize"/> produces <see cref="NatsTransportBindings"/> + <see cref="NatsConnectionDescriptor"/>. On any failure → throw.</description></item>
///   <item><description><b>Phase 3 — Discovery.</b> <see cref="NatsInfrastructureDiscoverer.DiscoverAsync"/> with the configured <see cref="DiscoveryMode"/>.</description></item>
/// </list>
/// </para>
/// <para>
/// Hard invariants:
/// <list type="bullet">
///   <item><description>No <c>try/catch</c> wraps any phase — exceptions propagate immediately to the caller.</description></item>
///   <item><description>Phases are <c>await</c>-ed sequentially; no <c>Task.WhenAll</c>, no <c>Task.Run</c>, no parallelism.</description></item>
///   <item><description>If Phase N throws, Phases N+1.. are NEVER invoked.</description></item>
///   <item><description>No retry, no fallback, no partial success.</description></item>
/// </list>
/// </para>
/// </remarks>
internal sealed class NatsStartupOrchestrator
{
    private readonly NatsInfrastructureDiscoverer _discoverer;

    public NatsStartupOrchestrator(NatsInfrastructureDiscoverer discoverer)
    {
        ArgumentNullException.ThrowIfNull(discoverer);
        _discoverer = discoverer;
    }

    public ILogger<NatsStartupOrchestrator> Logger { get; init; } =
        NullLogger<NatsStartupOrchestrator>.Instance;

    /// <summary>
    /// Executes the three-phase startup. Returns a <see cref="StartupResult"/>
    /// only on full success. On any phase failure the exception propagates
    /// to the caller; subsequent phases are not invoked.
    /// </summary>
    public async Task<StartupResult> RunAsync(StartupRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Phase 1 — Validation. Synchronous; throws on failure; no try/catch.
        var capabilities = ExecutePhase1(request);

        // Phase 2 — Materialization. Synchronous; throws on failure; no try/catch.
        var (bindings, descriptor) = ExecutePhase2(request, capabilities);

        // Phase 3 — Discovery. Async; throws on failure (Assert mode) or
        // returns a populated result (LogOnly mode); no try/catch.
        var discovery = await ExecutePhase3(request, cancellationToken).ConfigureAwait(false);

        return new StartupResult(capabilities, bindings, descriptor, discovery);
    }

    // ── Phase 1 — Validation ─────────────────────────────────────────────

    /// <summary>
    /// Phase 1 — runs <see cref="NatsOptionsValidator"/> and
    /// <see cref="NatsCapabilityValidator"/>. Pure / synchronous.
    /// Returns the resolved <see cref="NatsCapabilitySet"/> for use by Phase 2.
    /// Throws <see cref="InvalidOperationException"/> on any validation failure.
    /// </summary>
    internal static NatsCapabilitySet ExecutePhase1(StartupRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!NatsOptionsValidator.Validate(request.Options, out var optionsError))
        {
            throw new InvalidOperationException(
                $"NATS startup Phase 1 (validation): options validation failed — {optionsError}");
        }

        var capabilities = NatsCapabilityResolver.Resolve(request.Mode);

        foreach (var intent in request.Intents)
        {
            if (!NatsCapabilityValidator.Validate(intent, capabilities, out var capabilityError))
            {
                throw new InvalidOperationException(
                    $"NATS startup Phase 1 (validation): capability validation failed — {capabilityError}");
            }
        }

        return capabilities;
    }

    // ── Phase 2 — Materialization ────────────────────────────────────────

    /// <summary>
    /// Phase 2 — runs <see cref="NatsBindingMaterializer.Materialize"/>.
    /// Pure / synchronous over the validated configuration.
    /// </summary>
    internal static (NatsTransportBindings Bindings, NatsConnectionDescriptor Descriptor) ExecutePhase2(
        StartupRequest request, NatsCapabilitySet capabilities)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(capabilities);

        return NatsBindingMaterializer.Materialize(
            request.Mode,
            request.Options,
            capabilities,
            request.PublishDeclarations,
            request.SubscriptionDeclarations,
            request.PublisherFactory,
            request.SubscriptionFactory);
    }

    // ── Phase 3 — Discovery ──────────────────────────────────────────────

    /// <summary>
    /// Phase 3 — runs <see cref="NatsInfrastructureDiscoverer.DiscoverAsync"/>.
    /// Async; honors <see cref="StartupRequest.DiscoveryMode"/> via the
    /// discoverer's reporting modes (LogOnly: log; Assert: throw).
    /// </summary>
    internal Task<DiscoveryResult> ExecutePhase3(StartupRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return _discoverer.DiscoverAsync(
            request.ExpectedStreams,
            request.ExpectedConsumers,
            request.DiscoveryMode,
            cancellationToken);
    }
}

/// <summary>
/// Inputs to <see cref="NatsStartupOrchestrator.RunAsync"/>. Immutable; all
/// fields are required upfront so the orchestrator never reads
/// configuration / DI state during phase execution.
/// </summary>
internal sealed record StartupRequest(
    NatsTransportMode Mode,
    NatsOptions Options,
    IReadOnlyCollection<NatsDeclaredIntent> Intents,
    IReadOnlyCollection<PublishMappingDeclaration> PublishDeclarations,
    IReadOnlyCollection<SubscriptionDeclaration> SubscriptionDeclarations,
    IPublisherFactory PublisherFactory,
    ISubscriptionFactory SubscriptionFactory,
    IReadOnlyCollection<string> ExpectedStreams,
    IReadOnlyCollection<ExpectedConsumer> ExpectedConsumers,
    DiscoveryMode DiscoveryMode);

/// <summary>
/// Outputs from <see cref="NatsStartupOrchestrator.RunAsync"/>. Returned
/// only on full three-phase success.
/// </summary>
internal sealed record StartupResult(
    NatsCapabilitySet Capabilities,
    NatsTransportBindings Bindings,
    NatsConnectionDescriptor Descriptor,
    DiscoveryResult Discovery);
