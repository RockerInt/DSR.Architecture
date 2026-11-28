using System.Diagnostics;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;
using Dsr.Architecture.Infrastructure.EDA.Telemetry;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Pipeline.Middleware;

/// <summary>
/// Consumer-side observability middleware. Records the OTEL Consumer span
/// (parented on the producer's <c>TraceParent</c> when present), the
/// <c>Consumed</c> counter, the <c>ConsumeDuration</c> histogram, and the
/// end-to-end <c>ConsumerLag</c> histogram. Sits inside
/// <see cref="InboxIdempotencyMiddleware"/> (dedup-skips do not count as
/// "consumed") and outside <see cref="RetryClassifierMiddleware"/> (records
/// the classified final result, not the raw handler result).
/// </summary>
/// <remarks>
/// <para>
/// Tag cardinality (RULE — bounded): topic, consumer, result. NO user/tenant
/// tags. NO message_type — for shared topics (Kafka pattern) message_type is
/// unbounded and would explode time series.
/// </para>
/// <para>
/// Trace continuity: <c>EnvelopeHeaders.TraceParent</c> is parsed via
/// <see cref="ActivityContext.TryParse(string, string, out ActivityContext)"/>;
/// when present the consumer span is started with the producer's context as
/// parent so distributed traces stitch end-to-end. When absent the span
/// starts a new trace (untraced producers remain visible as orphans).
/// </para>
/// </remarks>
internal sealed class ConsumerObservabilityMiddleware(TimeProvider timeProvider) : IConsumerMiddleware
{
    private readonly TimeProvider _timeProvider = timeProvider
        ?? throw new ArgumentNullException(nameof(timeProvider));

    public async Task<Outcome> InvokeAsync(
        EventEnvelope envelope,
        ConsumerContext context,
        ConsumerDelegate next,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var headers = envelope.Headers;

        // Trace continuity — parent on producer's W3C context if present.
        Activity? activity;
        if (!string.IsNullOrEmpty(headers.TraceParent)
            && ActivityContext.TryParse(headers.TraceParent, headers.TraceState, out var parentContext))
        {
            activity = EdaActivitySource.Source.StartActivity(
                $"{headers.Topic} process",
                ActivityKind.Consumer,
                parentContext);
        }
        else
        {
            activity = EdaActivitySource.Source.StartActivity(
                $"{headers.Topic} process",
                ActivityKind.Consumer);
        }

        if (activity is not null)
        {
            activity.SetTag("messaging.system", "dsr-eda");
            activity.SetTag("messaging.operation", "process");
            activity.SetTag("messaging.destination.name", headers.Topic);
            activity.SetTag("messaging.message.id", headers.MessageId);
            activity.SetTag("messaging.message.conversation_id", headers.CorrelationId);
            activity.SetTag("messaging.consumer.id", context.ConsumerName);
            activity.SetTag("dsr.message.type", headers.MessageType);
            activity.SetTag("dsr.message.schema_version", headers.SchemaVersion);
            activity.SetTag("dsr.message.delivery_attempt", context.DeliveryAttempt);
            activity.SetTag("dsr.bus", context.BusName);
        }

        var topicTag = new KeyValuePair<string, object?>("topic", headers.Topic);
        var consumerTag = new KeyValuePair<string, object?>("consumer", context.ConsumerName);

        // Producer→consumer lag (event-time-based, not enqueue-time).
        var lagSeconds = (context.DequeuedAtUtc - headers.OccurredAtUtc).TotalSeconds;
        if (lagSeconds > 0)
        {
            EdaMeters.ConsumerLag.Record(lagSeconds, topicTag, consumerTag);
        }

        var startTimestamp = Stopwatch.GetTimestamp();
        Outcome result;
        try
        {
            result = await next(envelope, context, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Record duration + counter even on throw so dashboards see the failure.
            var elapsedOnThrow = Stopwatch.GetElapsedTime(startTimestamp);
            var throwResultTag = new KeyValuePair<string, object?>("result", "exception");
            EdaMeters.Consumed.Add(1, topicTag, consumerTag, throwResultTag);
            EdaMeters.ConsumeDuration.Record(elapsedOnThrow.TotalSeconds, topicTag, consumerTag, throwResultTag);
            activity?.SetStatus(ActivityStatusCode.Error, "exception");
            activity?.Dispose();
            throw;
        }

        var elapsed = Stopwatch.GetElapsedTime(startTimestamp);
        var resultTag = new KeyValuePair<string, object?>(
            "result", result.IsSuccess ? "ok" : "error");

        EdaMeters.Consumed.Add(1, topicTag, consumerTag, resultTag);
        EdaMeters.ConsumeDuration.Record(elapsed.TotalSeconds, topicTag, consumerTag, resultTag);

        if (activity is not null)
        {
            var errorCount = result.Errors?.Count ?? 0;
            activity.SetStatus(
                result.IsSuccess ? ActivityStatusCode.Ok : ActivityStatusCode.Error,
                result.IsSuccess ? null : (errorCount > 0 ? result.Errors![0].Message : null));
            activity.Dispose();
        }

        // Touch _timeProvider so future toggles can switch to TimeProvider-backed
        // timestamps without changing the middleware contract. Currently we
        // use Stopwatch (monotonic) for duration and Headers.OccurredAtUtc
        // (event-time) + ConsumerContext.DequeuedAtUtc (host-supplied) for lag.
        _ = _timeProvider;
        return result;
    }
}
