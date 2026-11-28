using System.Diagnostics;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Serialization;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Telemetry;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Subscriptions;

/// <summary>
/// Subscription host for <c>Durability = None</c> — core NATS, at-most-once
/// semantics. Bound to a single subject + optional queue-group at Phase 2 by
/// <c>NatsBindingMaterializer</c> via <c>ISubscriptionFactory.Create</c>.
/// </summary>
/// <remarks>
/// <para>
/// Design (Step 20 constraints):
/// <list type="bullet">
///   <item><description>Subject + queue-group are bound at construction — no runtime selection, no durability branching.</description></item>
///   <item><description>No <c>NatsOptions</c> / <c>NatsCapabilitySet</c> reference; capability is encoded by this concrete type's identity.</description></item>
///   <item><description>Transport access via <see cref="NatsConnectionManager.Connection"/>; subscription is opened in <see cref="StartAsync"/>.</description></item>
///   <item><description>Per-message flow: map via <c>NatsMessageMapper</c>, enrich the ambient activity via <c>NatsActivityEnrichment.EnrichConsume</c>, invoke the supplied pipeline.</description></item>
///   <item><description>At-most-once: no ack / nak; pipeline result is observed but not converted to a transport-level disposition. DLQ handling lives inside the pipeline middleware chain — not here.</description></item>
///   <item><description>No subject-rule logic — startup validation already enforced the subject contract.</description></item>
///   <item><description>Errors are NOT swallowed: mapper failures and pipeline-failure outcomes are surfaced through the structured logger so observers see them.</description></item>
/// </list>
/// </para>
/// </remarks>
internal sealed class NatsCoreSubscriptionHost : IBoundSubscription
{
    private readonly string _subject;
    private readonly string? _queueGroup;
    private readonly string _consumerName;
    private readonly string _busName;
    private readonly NatsConnectionManager _connectionManager;
    private readonly ConsumerDelegate _pipeline;

    private CancellationTokenSource? _runnerCts;
    private Task? _runnerTask;

    public NatsCoreSubscriptionHost(
        string subject,
        string? queueGroup,
        string consumerName,
        string busName,
        NatsConnectionManager connectionManager,
        ConsumerDelegate pipeline)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(consumerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(busName);
        ArgumentNullException.ThrowIfNull(connectionManager);
        ArgumentNullException.ThrowIfNull(pipeline);

        _subject = subject;
        _queueGroup = queueGroup; // null means no queue group
        _consumerName = consumerName;
        _busName = busName;
        _connectionManager = connectionManager;
        _pipeline = pipeline;
    }

    /// <summary>Test-visible: deterministic clock for context construction.</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>Test-visible: structural logger.</summary>
    public ILogger<NatsCoreSubscriptionHost> Logger { get; init; } =
        NullLogger<NatsCoreSubscriptionHost>.Instance;

    /// <summary>Test-visible: bound subject.</summary>
    internal string Subject => _subject;

    /// <summary>Test-visible: bound queue-group, if any.</summary>
    internal string? QueueGroup => _queueGroup;

    /// <summary>Test-visible: bound consumer name.</summary>
    internal string ConsumerName => _consumerName;

    /// <summary>Test-visible: indicates whether a runner task is currently active.</summary>
    internal bool IsRunning => _runnerTask is not null && !_runnerTask.IsCompleted;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Idempotent: a running host re-entering StartAsync is a no-op.
        if (_runnerTask is not null && !_runnerTask.IsCompleted)
        {
            return Task.CompletedTask;
        }

        var connection = _connectionManager.Connection
            ?? throw new InvalidOperationException(
                "NATS connection is not open. Call NatsConnectionManager.ConnectAsync before starting the subscription host.");

        cancellationToken.ThrowIfCancellationRequested();

        _runnerCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _runnerCts.Token;
        _runnerTask = Task.Run(() => RunAsync(connection, token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        // Cancel the receive loop; allow in-flight processing to finish naturally.
        var cts = _runnerCts;
        var task = _runnerTask;
        if (cts is null || task is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed — DrainAsync is idempotent.
            return;
        }

        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected on graceful drain.
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await DrainAsync(cancellationToken).ConfigureAwait(false);

        var cts = _runnerCts;
        _runnerCts = null;
        _runnerTask = null;
        cts?.Dispose();
    }

    // ── Receive loop ─────────────────────────────────────────────────────

    private async Task RunAsync(NatsConnection connection, CancellationToken ct)
    {
        try
        {
            await foreach (var msg in connection
                .SubscribeAsync<byte[]>(subject: _subject, queueGroup: _queueGroup, cancellationToken: ct)
                .ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                await ProcessMessageAsync(
                    msg.Subject,
                    msg.Headers,
                    (msg.Data is null) ? ReadOnlyMemory<byte>.Empty : msg.Data.AsMemory(),
                    ct)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Graceful drain.
        }
        catch (Exception ex)
        {
            // Loud termination — runner is exiting. NOT swallowed.
            LogRunnerFailed(Logger, _subject, ex);
            throw;
        }
    }

    // ── Per-message processing — internal for direct unit testing ────────

    /// <summary>
    /// Maps a single NATS frame onto an envelope and invokes the supplied
    /// pipeline. Pipeline-reported failures are surfaced via the logger; they
    /// are NOT retried locally and NOT routed to DLQ from this host (DLQ is a
    /// pipeline-middleware concern).
    /// </summary>
    /// <remarks>
    /// Mapper-poison messages (unmappable headers / payload) are logged at
    /// <see cref="LogLevel.Warning"/> and dropped. Core NATS has no
    /// redelivery so retry is not meaningful; provider-level DLQ for
    /// unmappable payloads is out of scope for Step 20.
    /// </remarks>
    internal async Task ProcessMessageAsync(
        string subject,
        NatsHeaders? headers,
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        Abstractions.Contracts.EventEnvelope envelope;
        try
        {
            envelope = NatsMessageMapper.FromNatsMessage(subject, headers, body);
        }
        catch (Exception ex)
        {
            // Mapper-poison: at-most-once core NATS has no redelivery, no nak.
            // Log loudly; do NOT swallow silently. DLQ for unmappable payloads
            // is the responsibility of the consumer-host wiring (later step).
            LogMapperPoison(Logger, subject, ex);
            return;
        }

        var activity = Activity.Current;
        if (activity is not null)
        {
            NatsActivityEnrichment.EnrichConsume(activity, subject, _queueGroup);
        }

        var context = new ConsumerContext(
            ConsumerName: _consumerName,
            BusName: _busName,
            DeliveryAttempt: envelope.Headers.DeliveryAttempt,
            DequeuedAtUtc: TimeProvider.GetUtcNow().UtcDateTime,
            Activity: activity);

        var outcome = await _pipeline(envelope, context, cancellationToken).ConfigureAwait(false);

        if (outcome.Errors is { Count: > 0 })
        {
            // Loud diagnostic: pipeline reported a failure. Not swallowed.
            // Pipeline middleware chain (DLQ middleware) is responsible for
            // routing the failure — we just observe and log here.
            LogPipelineFailed(Logger, _consumerName, subject, outcome.Errors.Count, outcome.Errors[0].Message, null);
        }
    }

    // ── Logging ──────────────────────────────────────────────────────────

    private static readonly Action<ILogger, string, Exception> LogRunnerFailed =
        LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(401, nameof(LogRunnerFailed)),
            "NATS core subscription runner failed for subject '{Subject}'");

    private static readonly Action<ILogger, string, Exception> LogMapperPoison =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(402, nameof(LogMapperPoison)),
            "NATS core subscription dropped unmappable message on subject '{Subject}'");

    private static readonly Action<ILogger, string, string, int, string, Exception?> LogPipelineFailed =
        LoggerMessage.Define<string, string, int, string>(
            LogLevel.Warning,
            new EventId(403, nameof(LogPipelineFailed)),
            "NATS core subscription pipeline failure: consumer '{Consumer}' subject '{Subject}' errors={Count} firstMessage='{FirstError}'");
}
