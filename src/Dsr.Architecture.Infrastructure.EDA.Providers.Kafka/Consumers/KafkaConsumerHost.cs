using System.Diagnostics;
using Confluent.Kafka;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Bus;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Internal;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Serialization;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Telemetry;
using Dsr.Architecture.Infrastructure.EDA.Telemetry;
using Dsr.Architecture.Result;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Consumers;

/// <summary>
/// Kafka implementation of <see cref="IConsumerHost"/>. Runs ONE background
/// poll loop per bus; translates <see cref="ConsumerDisposition"/> to Kafka
/// primitives per §2.2 and §6. Rebalance safety lives in
/// <see cref="KafkaRebalanceCoordinator"/>; DLQ publish in
/// <see cref="KafkaDeadLetterWriter"/>.
/// </summary>
internal sealed partial class KafkaConsumerHost : IConsumerHost, IHostedService, IDisposable
{
    private readonly string _busName;
    private readonly KafkaConsumerFactory _consumerFactory;
    private readonly KafkaRebalanceCoordinator _coordinator;
    private readonly KafkaDeadLetterWriter _deadLetterWriter;
    private readonly IConsumerRegistry _registry;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConsumerDispositionResolver _resolver;
    private readonly IOptionsMonitor<KafkaOptions> _optionsMonitor;
    private readonly ILogger<KafkaConsumerHost> _logger;
    private readonly TimeProvider _timeProvider;

    private IConsumer<byte[], byte[]>? _consumer;
    private CancellationTokenSource? _hostCts;
    private Task? _runTask;
    private DateTimeOffset _lastPeriodicCommit;
    private readonly object _startLock = new();

    public KafkaConsumerHost(
        string busName,
        KafkaConsumerFactory consumerFactory,
        KafkaRebalanceCoordinator coordinator,
        KafkaDeadLetterWriter deadLetterWriter,
        IConsumerRegistry registry,
        IServiceScopeFactory scopeFactory,
        IConsumerDispositionResolver resolver,
        IOptionsMonitor<KafkaOptions> optionsMonitor,
        ILogger<KafkaConsumerHost> logger,
        TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(busName);
        ArgumentNullException.ThrowIfNull(consumerFactory);
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(deadLetterWriter);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(optionsMonitor);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _busName = busName;
        _consumerFactory = consumerFactory;
        _coordinator = coordinator;
        _deadLetterWriter = deadLetterWriter;
        _registry = registry;
        _scopeFactory = scopeFactory;
        _resolver = resolver;
        _optionsMonitor = optionsMonitor;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public string ProviderName => "kafka";
    public string BusName => _busName;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        lock (_startLock)
        {
            if (_runTask is not null) return Task.CompletedTask;

            var topics = _registry.Registrations.Select(r => r.Topic).Distinct(StringComparer.Ordinal).ToArray();
            if (topics.Length == 0)
            {
                LogNoRegistrations(_logger, _busName);
                return Task.CompletedTask;
            }

            _consumer = _consumerFactory.CreateFor(_busName, topics, _coordinator);
            _consumer.Subscribe(topics);

            _hostCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            // F-1: periodic commit is now driven from PollLoop itself; the
            // previous Timer-based approach violated IConsumer thread-safety.
            _lastPeriodicCommit = _timeProvider.GetUtcNow();

            _runTask = Task.Run(() => PollLoop(_hostCts.Token), _hostCts.Token);

            LogConsumerStarted(_logger, _busName, topics.Length);
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        CancellationTokenSource? cts;
        Task? runTask;
        IConsumer<byte[], byte[]>? consumer;

        lock (_startLock)
        {
            cts = _hostCts;
            runTask = _runTask;
            consumer = _consumer;
            _hostCts = null;
            _runTask = null;
            _consumer = null;
        }

        if (cts is null || runTask is null)
        {
            return;
        }

        try { cts.Cancel(); }
        catch (ObjectDisposedException) { /* already disposed */ }

        try
        {
            await runTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { /* expected */ }

        if (consumer is not null)
        {
            try { consumer.Close(); }
            catch (Exception ex) { LogConsumeError(_logger, ex, _busName); }
            consumer.Dispose();
        }

        cts.Dispose();
        LogConsumerStopped(_logger, _busName);
    }

    public void Dispose()
    {
        StopAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    // ── Poll loop ────────────────────────────────────────────────────────

    private async Task PollLoop(CancellationToken ct)
    {
        var consumer = _consumer;
        if (consumer is null) return;

        var options = _optionsMonitor.Get(_busName);
        var groupId = $"{options.GroupIdPrefix}.{_busName}";
        var pollTimeout = options.PollTimeout;

        while (!ct.IsCancellationRequested)
        {
            // F-1: periodic commit is driven on the poll thread. Reading
            // options fresh each iteration tolerates (but does not require)
            // live reconfiguration; all consumer calls remain single-threaded.
            MaybePeriodicCommit(consumer);

            ConsumeResult<byte[], byte[]>? cr = null;
            try
            {
                cr = consumer.Consume(pollTimeout);
            }
            catch (OperationCanceledException) { break; }
            catch (ConsumeException ex) when (!ex.Error.IsFatal)
            {
                LogConsumeRetriable(_logger, ex, _busName);
                continue;
            }
            catch (ConsumeException ex)
            {
                LogConsumeFatal(_logger, ex, _busName);
                throw;
            }

            if (cr is null || cr.IsPartitionEOF) continue;

            await ProcessEnvelopeAsync(consumer, cr, groupId, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Single-threaded periodic-commit pump. Called from the poll thread only;
    /// preserves Confluent's "IConsumer is not thread-safe" invariant.
    /// </summary>
    private void MaybePeriodicCommit(IConsumer<byte[], byte[]> consumer)
    {
        var options = _optionsMonitor.Get(_busName);
        if (options.CommitMode != CommitMode.Periodic) return;

        var now = _timeProvider.GetUtcNow();
        if (now - _lastPeriodicCommit < options.PeriodicCommitInterval) return;

        try
        {
            consumer.Commit();
        }
        catch (KafkaException ex)
        {
            LogConsumeRetriable(_logger, ex, _busName);
        }
        finally
        {
            _lastPeriodicCommit = now;
        }
    }

    private async Task ProcessEnvelopeAsync(
        IConsumer<byte[], byte[]> consumer,
        ConsumeResult<byte[], byte[]> cr,
        string groupId,
        CancellationToken ct)
    {
        EventEnvelope envelope;
        try
        {
            envelope = KafkaMessageMapper.FromKafkaMessage(cr);
        }
        catch (InvalidOperationException ex)
        {
            // F-3: mapper poison → DLQ then commit. Previously this path
            // silently dropped; the DLQ now preserves forensic visibility.
            LogMapperFailure(_logger, ex, cr.Topic, cr.Partition.Value, cr.Offset.Value);
            var dlqResult = await _deadLetterWriter
                .WriteRawAsync(cr, ex.Message, _busName, ct)
                .ConfigureAwait(false);
            if (dlqResult.IsSuccess)
            {
                StoreAndMaybeCommit(consumer, cr);
            }
            else
            {
                var dlqErrorCount = dlqResult.Errors?.Count ?? 0;
                LogDlqFailure(_logger, _busName, cr.Topic,
                    (dlqErrorCount > 0 ? dlqResult.Errors![0].Message : "unknown"));
            }
            return;
        }

        // F-2: any exception from DI scope creation, pipeline factory
        // resolution, activity/scope bookkeeping, disposition resolver, or
        // disposition application is captured here. The offset is retained
        // (no StoreAndMaybeCommit in the catch) so the broker redelivers on
        // the next poll; the inbox absorbs the duplicate once the transient
        // condition clears.
        try
        {
            var registration = FindRegistration(cr.Topic, envelope.Headers.MessageType);
            if (registration is null)
            {
                LogUnknownMessageType(_logger, _busName, cr.Topic, envelope.Headers.MessageType);
                StoreAndMaybeCommit(consumer, cr);
                return;
            }

            using var activity = EdaActivitySource.Source.StartActivity(
                $"{cr.Topic} receive",
                ActivityKind.Consumer,
                parentContext: ExtractParentContext(envelope.Headers));
            KafkaActivityEnrichment.EnrichConsumer(
                activity, cr.Topic, cr.Partition.Value, cr.Offset.Value, groupId, envelope.Headers.MessageId);

            using var envelopeCts = _coordinator.CreateLinkedCts(cr.TopicPartition, ct);
            using var scope = _scopeFactory.CreateScope();
            var pipeline = registration.PipelineFactory(scope.ServiceProvider);
            var context = new ConsumerContext(
                ConsumerName: registration.ConsumerName,
                BusName: _busName,
                DeliveryAttempt: envelope.Headers.DeliveryAttempt,
                DequeuedAtUtc: _timeProvider.GetUtcNow().UtcDateTime,
                Activity: activity);

            Outcome result;
            try
            {
                result = await pipeline(envelope, context, envelopeCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                LogPipelineException(_logger, ex, _busName, cr.Topic, registration.ConsumerName);
                result = Outcome.Failure(new Result.Error(
                    ErrorCatalog.CriticalUnknown, ErrorCategory.Critical, ex.Message, ex));
            }
            finally
            {
                _coordinator.ClearInFlight(cr.TopicPartition);
            }

            var disposition = _resolver.Resolve(envelope, result);
            await ApplyDispositionAsync(consumer, cr, envelope, registration, result, disposition, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Host shutdown — clean unwind.
            return;
        }
        catch (Exception ex)
        {
            LogPreDispositionException(_logger, ex, _busName, cr.Topic,
                cr.Partition.Value, cr.Offset.Value);
            // Offset retained — next poll redelivers, inbox absorbs.
        }
    }

    private async Task ApplyDispositionAsync(
        IConsumer<byte[], byte[]> consumer,
        ConsumeResult<byte[], byte[]> cr,
        EventEnvelope envelope,
        ConsumerRegistration registration,
        Outcome pipelineResult,
        ConsumerDisposition disposition,
        CancellationToken ct)
    {
        switch (disposition)
        {
            case ConsumerDisposition.Ack:
                StoreAndMaybeCommit(consumer, cr);
                break;

            case ConsumerDisposition.Retry:
                // DO NOT store / commit. Seek to the same offset so the poll
                // loop returns the same record on the next iteration.
                try
                {
                    consumer.Seek(cr.TopicPartitionOffset);
                }
                catch (KafkaException ex)
                {
                    LogConsumeRetriable(_logger, ex, _busName);
                }

                var backoff = _optionsMonitor.Get(_busName).RetryBackoff;
                if (backoff > TimeSpan.Zero)
                {
                    try { await Task.Delay(backoff, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { /* host shutting down */ }
                }
                break;

            case ConsumerDisposition.DeadLetter:
                var dlqResult = await _deadLetterWriter
                    .WriteAsync(cr, envelope, registration, pipelineResult, _busName, ct)
                    .ConfigureAwait(false);

                if (dlqResult.IsSuccess)
                {
                    StoreAndMaybeCommit(consumer, cr);
                }
                else
                {
                    // DLQ failed — do not commit so the operator can intervene.
                    var dlqErrorCount = dlqResult.Errors?.Count ?? 0;
                    LogDlqFailure(_logger, _busName, cr.Topic,
                        (dlqErrorCount > 0 ? dlqResult.Errors![0].Message : "unknown"));
                }
                break;
        }
    }

    // ── commit helpers ───────────────────────────────────────────────────

    private void StoreAndMaybeCommit(IConsumer<byte[], byte[]> consumer, ConsumeResult<byte[], byte[]> cr)
    {
        try
        {
            consumer.StoreOffset(cr);
        }
        catch (KafkaException ex)
        {
            LogConsumeRetriable(_logger, ex, _busName);
            return;
        }

        if (_optionsMonitor.Get(_busName).CommitMode == CommitMode.PerMessage)
        {
            try { consumer.Commit(cr); }
            catch (KafkaException ex) { LogConsumeRetriable(_logger, ex, _busName); }
        }
    }

    private ConsumerRegistration? FindRegistration(string topic, string messageType)
    {
        foreach (var r in _registry.Registrations)
        {
            if (string.Equals(r.Topic, topic, StringComparison.Ordinal) &&
                string.Equals(r.MessageType, messageType, StringComparison.Ordinal))
            {
                return r;
            }
        }
        return null;
    }

    private static ActivityContext ExtractParentContext(EnvelopeHeaders headers)
    {
        if (string.IsNullOrEmpty(headers.TraceParent)) return default;
        if (ActivityContext.TryParse(headers.TraceParent, headers.TraceState, out var ctx))
            return ctx;
        return default;
    }

    // ── source-generated logs ────────────────────────────────────────────

    [LoggerMessage(EventId = 303, Level = LogLevel.Information,
        Message = "Kafka[{bus}] consumer started with {topicCount} topics")]
    private static partial void LogConsumerStarted(ILogger logger, string bus, int topicCount);

    [LoggerMessage(EventId = 304, Level = LogLevel.Information,
        Message = "Kafka[{bus}] consumer stopped")]
    private static partial void LogConsumerStopped(ILogger logger, string bus);

    [LoggerMessage(EventId = 310, Level = LogLevel.Warning,
        Message = "Kafka[{bus}] unknown message type on {topic}: {messageType} (skipped)")]
    private static partial void LogUnknownMessageType(
        ILogger logger, string bus, string topic, string messageType);

    [LoggerMessage(EventId = 311, Level = LogLevel.Warning,
        Message = "Kafka[{bus}] consume retriable error")]
    private static partial void LogConsumeRetriable(ILogger logger, Exception exception, string bus);

    [LoggerMessage(EventId = 312, Level = LogLevel.Error,
        Message = "Kafka[{bus}] consume fatal error — host stopping")]
    private static partial void LogConsumeFatal(ILogger logger, Exception exception, string bus);

    [LoggerMessage(EventId = 313, Level = LogLevel.Error,
        Message = "Kafka[{bus}] pipeline exception for {topic}/{consumer}")]
    private static partial void LogPipelineException(
        ILogger logger, Exception exception, string bus, string topic, string consumer);

    [LoggerMessage(EventId = 315, Level = LogLevel.Error,
        Message = "Kafka[{bus}] DLQ publish failed for {topic}: {reason}; retaining offset")]
    private static partial void LogDlqFailure(
        ILogger logger, string bus, string topic, string reason);

    [LoggerMessage(EventId = 316, Level = LogLevel.Warning,
        Message = "Kafka[{bus}] no consumer registrations — host will not start")]
    private static partial void LogNoRegistrations(ILogger logger, string bus);

    [LoggerMessage(EventId = 317, Level = LogLevel.Error,
        Message = "Kafka mapper failure for {topic}/{partition}@{offset} — treating as poison drop")]
    private static partial void LogMapperFailure(
        ILogger logger, Exception exception, string topic, int partition, long offset);

    [LoggerMessage(EventId = 318, Level = LogLevel.Warning,
        Message = "Kafka[{bus}] consume loop error")]
    private static partial void LogConsumeError(
        ILogger logger, Exception exception, string bus);

    [LoggerMessage(EventId = 319, Level = LogLevel.Error,
        Message = "Kafka[{bus}] pre-disposition exception for {topic}/{partition}@{offset} — offset retained, redelivery expected")]
    private static partial void LogPreDispositionException(
        ILogger logger, Exception exception, string bus, string topic, int partition, long offset);
}
