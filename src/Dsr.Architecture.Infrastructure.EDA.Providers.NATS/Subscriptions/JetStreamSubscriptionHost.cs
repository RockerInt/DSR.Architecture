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
using NATS.Client.JetStream;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Subscriptions;

/// <summary>
/// Subscription host for <c>Durability = Persistent</c> — JetStream
/// at-least-once semantics. Bound to a single (stream, durable consumer)
/// pair at Phase 2 by <c>NatsBindingMaterializer</c>.
/// </summary>
/// <remarks>
/// <para>
/// Step 21 contract — pipeline outcome → JetStream disposition mapping ONLY:
/// <list type="bullet">
///   <item><description><c>ConsumerDisposition.Ack</c> → <c>NatsJSMsg.AckAsync()</c></description></item>
///   <item><description><c>ConsumerDisposition.Retry</c> → <c>NatsJSMsg.NakAsync()</c></description></item>
///   <item><description><c>ConsumerDisposition.DeadLetter</c> → <c>NatsJSMsg.AckTerminateAsync()</c></description></item>
/// </list>
/// </para>
/// <para>
/// What this host does NOT do:
/// <list type="bullet">
///   <item><description>No retry decisions — <c>IConsumerDispositionResolver</c> is the single source of truth. The host translates the disposition; it does not interpret exceptions to decide ack/nak.</description></item>
///   <item><description>No DLQ publish — DLQ is the pipeline middleware's responsibility (Step 17 writer + middleware).</description></item>
///   <item><description>No retry loop — JetStream's at-least-once + nak primitives provide redelivery. The host neither retries nor sleeps.</description></item>
///   <item><description>No capability / options reads — capability is materialized OUT into this concrete type's identity.</description></item>
/// </list>
/// </para>
/// </remarks>
internal sealed class JetStreamSubscriptionHost : IBoundSubscription
{
    private readonly string _streamName;
    private readonly string _consumerName;
    private readonly string _busName;
    private readonly NatsConnectionManager _connectionManager;
    private readonly ConsumerDelegate _pipeline;
    private readonly IConsumerDispositionResolver _dispositionResolver;

    private CancellationTokenSource? _runnerCts;
    private Task? _runnerTask;

    public JetStreamSubscriptionHost(
        string streamName,
        string consumerName,
        string busName,
        NatsConnectionManager connectionManager,
        ConsumerDelegate pipeline,
        IConsumerDispositionResolver dispositionResolver)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(streamName);
        ArgumentException.ThrowIfNullOrWhiteSpace(consumerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(busName);
        ArgumentNullException.ThrowIfNull(connectionManager);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(dispositionResolver);

        _streamName = streamName;
        _consumerName = consumerName;
        _busName = busName;
        _connectionManager = connectionManager;
        _pipeline = pipeline;
        _dispositionResolver = dispositionResolver;
    }

    /// <summary>Test-visible: deterministic clock for context construction.</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>Test-visible: structural logger.</summary>
    public ILogger<JetStreamSubscriptionHost> Logger { get; init; } =
        NullLogger<JetStreamSubscriptionHost>.Instance;

    internal string StreamName => _streamName;
    internal string ConsumerName => _consumerName;
    internal string BusName => _busName;
    internal bool IsRunning => _runnerTask is not null && !_runnerTask.IsCompleted;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_runnerTask is not null && !_runnerTask.IsCompleted)
        {
            return Task.CompletedTask;
        }

        var connection = _connectionManager.Connection
            ?? throw new InvalidOperationException(
                "NATS connection is not open. Call NatsConnectionManager.ConnectAsync before starting the JetStream subscription host.");

        cancellationToken.ThrowIfCancellationRequested();

        _runnerCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _runnerCts.Token;
        _runnerTask = Task.Run(() => RunAsync(connection, token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        var cts = _runnerCts;
        var task = _runnerTask;
        if (cts is null || task is null)
        {
            return;
        }

        try { cts.Cancel(); }
        catch (ObjectDisposedException) { return; }

        try { await task.ConfigureAwait(false); }
        catch (OperationCanceledException) { /* expected on graceful drain */ }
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

    private async Task RunAsync(INatsConnection connection, CancellationToken ct)
    {
        try
        {
            var js = new NatsJSContext(connection);
            var consumer = await js.GetConsumerAsync(_streamName, _consumerName, ct).ConfigureAwait(false);

            await foreach (var msg in consumer.ConsumeAsync<byte[]>(cancellationToken: ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                await ProcessMessageAsync(msg, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Graceful drain.
        }
        catch (Exception ex)
        {
            // Loud termination — runner is exiting. NOT swallowed.
            LogRunnerFailed(Logger, _streamName, _consumerName, ex);
            throw;
        }
    }

    // ── Per-message processing — internal for direct unit testing ────────

    /// <summary>
    /// Maps a JetStream frame onto an envelope, invokes the pipeline, and
    /// translates the resulting <see cref="ConsumerDisposition"/> into the
    /// JetStream disposition primitive.
    /// </summary>
    /// <remarks>
    /// Disposition mapping is the SOLE decision logic — see
    /// <see cref="MapDisposition"/>. No try/catch decides ack/nak; an
    /// unexpected exception during processing is logged and the message
    /// is left un-acked, leaning on JetStream's redelivery contract per
    /// at-least-once semantics. Mapper-poison surfaces via the same
    /// loud-log + no-ack discipline; max-deliver-count on the server
    /// eventually terminates poison loops.
    /// </remarks>
    internal async Task ProcessMessageAsync(NatsJSMsg<byte[]> msg, CancellationToken cancellationToken)
    {
        Abstractions.Contracts.EventEnvelope envelope;
        try
        {
            envelope = NatsMessageMapper.FromNatsMessage(
                msg.Subject,
                msg.Headers,
                msg.Data is null ? ReadOnlyMemory<byte>.Empty : msg.Data.AsMemory());
        }
        catch (Exception ex)
        {
            // Mapper poison — leave un-acked. Server-side max-deliver-count
            // eventually terminates redelivery; this host does not interpret
            // mapper exceptions to choose ack/nak/term.
            LogMapperPoison(Logger, msg.Subject, ex);
            return;
        }

        var activity = Activity.Current;
        if (activity is not null)
        {
            NatsActivityEnrichment.EnrichConsume(activity, msg.Subject, _consumerName);
        }

        var context = new ConsumerContext(
            ConsumerName: _consumerName,
            BusName: _busName,
            DeliveryAttempt: envelope.Headers.DeliveryAttempt,
            DequeuedAtUtc: TimeProvider.GetUtcNow().UtcDateTime,
            Activity: activity);

        Result.Outcome outcome;
        try
        {
            outcome = await _pipeline(envelope, context, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The pipeline contract says outcomes — never throws. An exception
            // here is a contract violation; log, leave un-acked, let JetStream
            // redelivery + max-deliver-count handle it. Do NOT decide
            // ack/nak/term from this catch — that would be exception-driven
            // disposition.
            LogPipelineThrew(Logger, _consumerName, msg.Subject, ex);
            return;
        }

        var disposition = _dispositionResolver.Resolve(envelope, outcome);
        var action = MapDisposition(disposition);

        await ApplyDispositionAsync(msg, action, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Pure mapping: <see cref="ConsumerDisposition"/> →
    /// <see cref="JetStreamAction"/>. The single decision point in this host;
    /// exposed internally for deterministic unit testing.
    /// </summary>
    internal static JetStreamAction MapDisposition(ConsumerDisposition disposition) =>
        disposition switch
        {
            ConsumerDisposition.Ack => JetStreamAction.Ack,
            ConsumerDisposition.Retry => JetStreamAction.Nak,
            ConsumerDisposition.DeadLetter => JetStreamAction.Term,
            _ => throw new ArgumentOutOfRangeException(
                nameof(disposition), disposition,
                "ConsumerDisposition value is not in the JetStream mapping table."),
        };

    /// <summary>Applies the chosen JetStream action to the message. Awaited.</summary>
    private static async Task ApplyDispositionAsync(
        NatsJSMsg<byte[]> msg, JetStreamAction action, CancellationToken cancellationToken)
    {
        switch (action)
        {
            case JetStreamAction.Ack:
                await msg.AckAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                break;
            case JetStreamAction.Nak:
                await msg.NakAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                break;
            case JetStreamAction.Term:
                await msg.AckTerminateAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                break;
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(action), action,
                    "JetStreamAction value is unknown.");
        }
    }

    // ── Logging ──────────────────────────────────────────────────────────

    private static readonly Action<ILogger, string, string, Exception> LogRunnerFailed =
        LoggerMessage.Define<string, string>(
            LogLevel.Error,
            new EventId(421, nameof(LogRunnerFailed)),
            "JetStream subscription runner failed for stream '{Stream}' consumer '{Consumer}'");

    private static readonly Action<ILogger, string, Exception> LogMapperPoison =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(422, nameof(LogMapperPoison)),
            "JetStream subscription dropped unmappable message on subject '{Subject}'");

    private static readonly Action<ILogger, string, string, Exception> LogPipelineThrew =
        LoggerMessage.Define<string, string>(
            LogLevel.Error,
            new EventId(423, nameof(LogPipelineThrew)),
            "JetStream pipeline threw (contract violation) for consumer '{Consumer}' subject '{Subject}'");
}

/// <summary>
/// Transport-action verb resolved from a <see cref="ConsumerDisposition"/>.
/// Internal to the JetStream host for testable mapping; not part of any
/// abstraction.
/// </summary>
internal enum JetStreamAction
{
    /// <summary>Acknowledge the delivery; no redelivery.</summary>
    Ack,

    /// <summary>Negative-acknowledge; request redelivery per consumer policy.</summary>
    Nak,

    /// <summary>Terminate the delivery; no redelivery; advisory event raised.</summary>
    Term,
}
