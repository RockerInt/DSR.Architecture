using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Startup;

/// <summary>
/// Stage 6 — TASK 1. Resolves <see cref="NatsStartupOrchestrator"/> at host
/// start and executes its three-phase pipeline. Application start fails if
/// any phase throws (idiomatic <see cref="IHostedService.StartAsync"/>
/// behavior — exceptions propagate to the host and abort the application).
/// </summary>
/// <remarks>
/// <para>
/// The hosted service is the single automatic invocation point of the
/// orchestrator. It assembles the <see cref="StartupRequest"/> from
/// DI-resolved sources:
/// <list type="bullet">
///   <item><description><see cref="NatsTransportRegistration"/> — bus name + mode (registration-time).</description></item>
///   <item><description><see cref="IOptionsMonitor{NatsOptions}"/> — named-options binding.</description></item>
///   <item><description><see cref="IPublisherFactory"/> + <see cref="ISubscriptionFactory"/> — mode-bound factories.</description></item>
///   <item><description><see cref="NatsStartupRequestSource"/> — accumulator for intents, declarations, and expected infrastructure (populated by the registration pipeline before host start).</description></item>
/// </list>
/// </para>
/// <para>
/// The hosted service does not retry, does not swallow, and does not log
/// successful startup at anything more than <see cref="LogLevel.Information"/>.
/// Failures are logged at <see cref="LogLevel.Critical"/> before being
/// rethrown to abort the host.
/// </para>
/// </remarks>
internal sealed class NatsStartupHostedService : IHostedService
{
    private readonly NatsStartupOrchestrator _orchestrator;
    private readonly NatsTransportRegistration _registration;
    private readonly IOptionsMonitor<NatsOptions> _options;
    private readonly IPublisherFactory _publisherFactory;
    private readonly ISubscriptionFactory _subscriptionFactory;
    private readonly NatsStartupRequestSource _requestSource;

    public NatsStartupHostedService(
        NatsStartupOrchestrator orchestrator,
        NatsTransportRegistration registration,
        IOptionsMonitor<NatsOptions> options,
        IPublisherFactory publisherFactory,
        ISubscriptionFactory subscriptionFactory,
        NatsStartupRequestSource requestSource)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(publisherFactory);
        ArgumentNullException.ThrowIfNull(subscriptionFactory);
        ArgumentNullException.ThrowIfNull(requestSource);

        _orchestrator = orchestrator;
        _registration = registration;
        _options = options;
        _publisherFactory = publisherFactory;
        _subscriptionFactory = subscriptionFactory;
        _requestSource = requestSource;
    }

    /// <summary>Test-visible: structural logger.</summary>
    public ILogger<NatsStartupHostedService> Logger { get; init; } =
        NullLogger<NatsStartupHostedService>.Instance;

    /// <summary>Test-visible: cached startup result, populated after a successful StartAsync.</summary>
    public StartupResult? Result { get; private set; }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var options = _options.Get(_registration.BusName);
        var request = _requestSource.Build(
            _registration, options, _publisherFactory, _subscriptionFactory);

        try
        {
            Result = await _orchestrator.RunAsync(request, cancellationToken).ConfigureAwait(false);
            LogStartupComplete(Logger, _registration.BusName, _registration.Mode, null);
        }
        catch (Exception ex)
        {
            // Loud-fail and rethrow — IHostedService contract requires
            // exceptions to abort the host.
            LogStartupFailed(Logger, _registration.BusName, _registration.Mode, ex);
            throw;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // ── Structured logs ──────────────────────────────────────────────────

    private static readonly Action<ILogger, string, NatsTransportMode, Exception?> LogStartupComplete =
        LoggerMessage.Define<string, NatsTransportMode>(
            LogLevel.Information,
            new EventId(601, nameof(LogStartupComplete)),
            "NATS provider startup complete: bus '{Bus}' mode {Mode}");

    private static readonly Action<ILogger, string, NatsTransportMode, Exception> LogStartupFailed =
        LoggerMessage.Define<string, NatsTransportMode>(
            LogLevel.Critical,
            new EventId(602, nameof(LogStartupFailed)),
            "NATS provider startup FAILED: bus '{Bus}' mode {Mode}");
}

/// <summary>
/// Accumulator for the inputs to <see cref="NatsStartupOrchestrator.RunAsync"/>.
/// Populated by the registration pipeline (typically the
/// <see cref="NatsTransportBuilder"/> + downstream registration extensions)
/// and read by the <see cref="NatsStartupHostedService"/> at host start.
/// Internal; never exposed publicly.
/// </summary>
internal sealed class NatsStartupRequestSource
{
    private readonly List<NatsDeclaredIntent> _intents = new();
    private readonly List<PublishMappingDeclaration> _publishDeclarations = new();
    private readonly List<SubscriptionDeclaration> _subscriptionDeclarations = new();
    private readonly List<string> _expectedStreams = new();
    private readonly List<ExpectedConsumer> _expectedConsumers = new();

    /// <summary>Discovery mode for Phase 3. Defaults to <see cref="DiscoveryMode.LogOnly"/>.</summary>
    public DiscoveryMode DiscoveryMode { get; set; } = DiscoveryMode.LogOnly;

    public NatsStartupRequestSource AddIntent(NatsDeclaredIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        _intents.Add(intent);
        return this;
    }

    public NatsStartupRequestSource AddPublishDeclaration(PublishMappingDeclaration declaration)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        _publishDeclarations.Add(declaration);
        return this;
    }

    public NatsStartupRequestSource AddSubscriptionDeclaration(SubscriptionDeclaration declaration)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        _subscriptionDeclarations.Add(declaration);
        return this;
    }

    public NatsStartupRequestSource AddExpectedStream(string streamName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(streamName);
        _expectedStreams.Add(streamName);
        return this;
    }

    public NatsStartupRequestSource AddExpectedConsumer(string streamName, string consumerName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(streamName);
        ArgumentException.ThrowIfNullOrWhiteSpace(consumerName);
        _expectedConsumers.Add(new ExpectedConsumer(streamName, consumerName));
        return this;
    }

    public StartupRequest Build(
        NatsTransportRegistration registration,
        NatsOptions options,
        IPublisherFactory publisherFactory,
        ISubscriptionFactory subscriptionFactory)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(publisherFactory);
        ArgumentNullException.ThrowIfNull(subscriptionFactory);

        return new StartupRequest(
            Mode: registration.Mode,
            Options: options,
            Intents: _intents.ToArray(),
            PublishDeclarations: _publishDeclarations.ToArray(),
            SubscriptionDeclarations: _subscriptionDeclarations.ToArray(),
            PublisherFactory: publisherFactory,
            SubscriptionFactory: subscriptionFactory,
            ExpectedStreams: _expectedStreams.ToArray(),
            ExpectedConsumers: _expectedConsumers.ToArray(),
            DiscoveryMode: DiscoveryMode);
    }
}
