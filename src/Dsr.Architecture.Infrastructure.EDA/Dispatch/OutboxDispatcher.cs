using System.Diagnostics;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability.V2;
using Dsr.Architecture.Infrastructure.EDA.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Infrastructure.EDA.Dispatch;

/// <summary>
/// Polls the outbox, leases pending records, sends each via
/// <see cref="IEventPublisher"/>, then marks sent / failed / dead-lettered
/// according to the registered <see cref="IConsumerRetryPolicy"/>. One
/// instance per hosted process; multiple instances coordinate through the
/// lease.
/// </summary>
internal sealed partial class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<OutboxDispatcherOptions> options,
    ILogger<OutboxDispatcher> logger,
    TimeProvider timeProvider) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarting(logger);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessBatchAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogIterationFailed(logger, ex);
            }

            try
            {
                await Task.Delay(options.CurrentValue.PollInterval, timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
        LogStopped(logger);
    }

    private async Task ProcessBatchAsync(CancellationToken cancellationToken)
    {
        var opts = options.CurrentValue;
        using var scope = scopeFactory.CreateScope();
        var sp = scope.ServiceProvider;
        var store = sp.GetRequiredService<IOutboxStore>();
        var publisher = sp.GetRequiredService<IEventPublisher>();
        var retry = sp.GetRequiredService<IConsumerRetryPolicy>();

        var leaseResult = await store
            .LeasePendingAsync(opts.BatchSize, opts.LeaseDuration, cancellationToken)
            .ConfigureAwait(false);

        if (!leaseResult.IsSuccess || leaseResult.Value is null)
        {
            var leaseErrorCount = leaseResult.Errors?.Count ?? 0;
            LogLeaseFailed(logger, leaseErrorCount > 0 ? leaseResult.Errors![0].Message : "unknown");
            return;
        }

        // Step 43: surface batch utilization for ops tuning of BatchSize.
        // Recorded for every iteration including empty leases so the
        // distribution captures both saturation and idle periods.
        EdaMeters.LeasedBatchSize.Record(leaseResult.Value.Count);

        if (leaseResult.Value.Count == 0) return;

        foreach (var record in leaseResult.Value)
        {
            await DispatchOneAsync(record, store, publisher, retry, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task DispatchOneAsync(
        OutboxRecord record,
        IOutboxStore store,
        IEventPublisher publisher,
        IConsumerRetryPolicy retry,
        CancellationToken cancellationToken)
    {
        var headers = record.Envelope.Headers;
        using var activity = EdaActivitySource.Source.StartActivity(
            $"{headers.Topic} dispatch",
            ActivityKind.Producer);
        if (activity is not null)
        {
            activity.SetTag("messaging.system", "outbox-dispatcher");
            activity.SetTag("messaging.destination.name", headers.Topic);
            activity.SetTag("messaging.operation", "publish");
            activity.SetTag("messaging.message.id", headers.MessageId);
            activity.SetTag("messaging.message.conversation_id", headers.CorrelationId);
            activity.SetTag("dsr.message.type", headers.MessageType);
            activity.SetTag("dsr.message.schema_version", headers.SchemaVersion);
            activity.SetTag("dsr.message.delivery_attempt", record.DeliveryAttempt);
        }

        var startTimestamp = Stopwatch.GetTimestamp();
        var publishResult = await publisher.PublishAsync(record.Envelope, cancellationToken).ConfigureAwait(false);
        var elapsed = Stopwatch.GetElapsedTime(startTimestamp);

        var topicTag = new KeyValuePair<string, object?>("topic", headers.Topic);
        var typeTag = new KeyValuePair<string, object?>("message_type", headers.MessageType);
        var resultTag = new KeyValuePair<string, object?>(
            "result", publishResult.IsSuccess ? "ok" : "error");

        EdaMeters.Published.Add(1, topicTag, typeTag, resultTag);
        EdaMeters.PublishDuration.Record(elapsed.TotalSeconds, topicTag, typeTag, resultTag);

        if (publishResult.IsSuccess)
        {
            var markResult = await store
                .MarkSentAsync(record.MessageId, cancellationToken)
                .ConfigureAwait(false);

            var lagSeconds = (timeProvider.GetUtcNow().UtcDateTime - record.CreatedAtUtc).TotalSeconds;
            if (lagSeconds > 0) EdaMeters.OutboxLag.Record(lagSeconds, topicTag);

            activity?.SetStatus(ActivityStatusCode.Ok);
            LogDispatched(logger, headers.MessageType, headers.MessageId, headers.Topic);

            if (!markResult.IsSuccess)
            {
                var markErrorCount = markResult.Errors?.Count ?? 0;
                LogMarkSentFailed(logger, headers.MessageId,
                    markErrorCount > 0 ? markResult.Errors![0].Message : "unknown");
            }
            return;
        }

        var publishErrorCount = publishResult.Errors?.Count ?? 0;
        var failureReason = publishErrorCount > 0 ? publishResult.Errors![0].Message : "unknown";
        var decision = retry.Classify(publishResult, record.DeliveryAttempt);
        activity?.SetStatus(ActivityStatusCode.Error, failureReason);

        if (decision.Action == RetryAction.DeadLetter || decision.Action == RetryAction.DoNotRetry)
        {
            await store
                .MoveToDeadLetterAsync(record.MessageId, decision.Reason ?? failureReason, cancellationToken)
                .ConfigureAwait(false);
            EdaMeters.DeadLetters.Add(1, topicTag,
                new KeyValuePair<string, object?>("reason", decision.Reason ?? "exhausted"));
            LogDeadLettered(logger, headers.MessageType, headers.MessageId,
                decision.Reason ?? failureReason);
        }
        else
        {
            var delay = decision.DelayHint ?? TimeSpan.Zero;
            var nextAttempt = timeProvider.GetUtcNow().UtcDateTime + delay;
            await store
                .MarkFailedAsync(record.MessageId, failureReason, nextAttempt, cancellationToken)
                .ConfigureAwait(false);
            EdaMeters.Retries.Add(1, topicTag);
            LogRetryScheduled(logger, headers.MessageType, headers.MessageId, delay);
        }
    }

    [LoggerMessage(EventId = 100, Level = LogLevel.Information,
        Message = "EDA outbox dispatcher starting")]
    private static partial void LogStarting(ILogger logger);

    [LoggerMessage(EventId = 101, Level = LogLevel.Information,
        Message = "EDA outbox dispatcher stopped")]
    private static partial void LogStopped(ILogger logger);

    [LoggerMessage(EventId = 102, Level = LogLevel.Error,
        Message = "EDA outbox dispatcher iteration failed")]
    private static partial void LogIterationFailed(ILogger logger, Exception ex);

    [LoggerMessage(EventId = 103, Level = LogLevel.Warning,
        Message = "EDA outbox lease failed: {reason}")]
    private static partial void LogLeaseFailed(ILogger logger, string reason);

    [LoggerMessage(EventId = 104, Level = LogLevel.Debug,
        Message = "EDA dispatched {messageType} {messageId} -> {topic}")]
    private static partial void LogDispatched(
        ILogger logger, string messageType, Guid messageId, string topic);

    [LoggerMessage(EventId = 105, Level = LogLevel.Warning,
        Message = "EDA mark-sent failed for {messageId}: {reason}")]
    private static partial void LogMarkSentFailed(
        ILogger logger, Guid messageId, string reason);

    [LoggerMessage(EventId = 106, Level = LogLevel.Warning,
        Message = "EDA retry scheduled for {messageType} {messageId} in {delay}")]
    private static partial void LogRetryScheduled(
        ILogger logger, string messageType, Guid messageId, TimeSpan delay);

    [LoggerMessage(EventId = 107, Level = LogLevel.Error,
        Message = "EDA dead-lettered {messageType} {messageId}: {reason}")]
    private static partial void LogDeadLettered(
        ILogger logger, string messageType, Guid messageId, string reason);
}
