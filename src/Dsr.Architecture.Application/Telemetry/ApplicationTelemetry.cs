using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Dsr.Architecture.Application.Telemetry;

/// <summary>
/// Singleton holder for the Application-layer diagnostics primitives.
/// Disposed only at host shutdown.
/// </summary>
public sealed class ApplicationTelemetry : IDisposable
{
    public const string SourceName = "Dsr.Architecture.Application";

    public ActivitySource Source { get; }
    public Meter          Meter  { get; }

    public Counter<long>     UseCaseExecutions       { get; }
    public Histogram<double> UseCaseDurationMs       { get; }
    public Counter<long>     IdempotencyReplays      { get; }
    public Counter<long>     IdempotencyContention   { get; }
    public Counter<long>     DomainEventsDispatched  { get; }

    /// <summary>
    /// Count of handler-driven rollbacks that traversed the
    /// <c>TransactionRollbackSignal</c> path. Tagged by request name and
    /// correlation id.
    /// </summary>
    public Counter<long>     PipelineRollbacks       { get; }

    /// <summary>
    /// Count of exceptions that reached <c>ExceptionHandlingBehavior</c>.
    /// Tagged by request name, exception type, and error category.
    /// </summary>
    public Counter<long>     PipelineExceptions      { get; }

    /// <summary>
    /// Distribution of outbox write batch sizes per request. Emitted when
    /// <c>DomainEventDispatchBehavior</c> flushes collected events.
    /// </summary>
    public Histogram<int>    OutboxWriteBatchSize    { get; }


    public ApplicationTelemetry()
    {
        Source = new ActivitySource(SourceName);
        Meter  = new Meter(SourceName);

        UseCaseExecutions      = Meter.CreateCounter<long>(
            "usecase.executions_total",
            unit: "{count}",
            description: "Total use-case executions, tagged by name and status.");

        UseCaseDurationMs      = Meter.CreateHistogram<double>(
            "usecase.duration_ms",
            unit: "ms",
            description: "Use-case execution duration in milliseconds.");

        IdempotencyReplays     = Meter.CreateCounter<long>(
            "idempotency.replays_total",
            unit: "{count}",
            description: "Idempotent replays served from the store.");

        IdempotencyContention  = Meter.CreateCounter<long>(
            "idempotency.contention_total",
            unit: "{count}",
            description: "Idempotency in-flight retries due to concurrent reservation holders.");

        DomainEventsDispatched = Meter.CreateCounter<long>(
            "domain_events.dispatched_total",
            unit: "{count}",
            description: "Domain events dispatched to the outbox per request.");

        PipelineRollbacks = Meter.CreateCounter<long>(
            "pipeline.rollbacks_total",
            unit: "{count}",
            description: "Handler-driven rollbacks through TransactionBehavior, tagged by request.");

        PipelineExceptions = Meter.CreateCounter<long>(
            "pipeline.exceptions_total",
            unit: "{count}",
            description: "Exceptions captured by ExceptionHandlingBehavior, tagged by request, exception type, and category.");

        OutboxWriteBatchSize = Meter.CreateHistogram<int>(
            "outbox.write_batch_size",
            unit: "{events}",
            description: "Number of domain events dispatched to the outbox per request.");
    }

    public void Dispose()
    {
        Source.Dispose();
        Meter.Dispose();
    }
}
