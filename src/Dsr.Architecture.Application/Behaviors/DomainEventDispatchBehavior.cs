using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

/// <summary>
/// Domain-event dispatch behavior. Dispatches collected events after a
/// successful commit only — failure outcomes never emit events. Wraps the
/// handler, not the transaction, so it executes AFTER rollback on failure.
/// </summary>
public sealed class DomainEventDispatchBehavior<TRequest, TResponse>(
    IDomainEventCollector collector,
    IDomainEventDispatcher dispatcher,
    ApplicationTelemetry telemetry,
    ICorrelationContext correlation,
    ILogger<DomainEventDispatchBehavior<TRequest, TResponse>> logger)
    : IUseCaseBehavior<TRequest, TResponse>
    where TRequest  : ICommand<TResponse>
    where TResponse : IResult
{
    /// <inheritdoc />
    public async Task<TResponse> HandleAsync(
        TRequest useCase,
        Func<CancellationToken, Task<TResponse>> next,
        CancellationToken cancellationToken)
    {
        var response = await next(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccess)
            return response;

        var pending = collector.Pending;
        if (pending.Count == 0)
            return response;

        var batchSize = pending.Count;
        var requestName = typeof(TRequest).Name;
        var correlationId = correlation.CorrelationId ?? string.Empty;

        await dispatcher.DispatchAsync(pending, cancellationToken).ConfigureAwait(false);

        telemetry.DomainEventsDispatched.Add(batchSize,
            new KeyValuePair<string, object?>("request",       requestName),
            new KeyValuePair<string, object?>("correlationId", correlationId));

        telemetry.OutboxWriteBatchSize.Record(batchSize,
            new KeyValuePair<string, object?>("request",       requestName),
            new KeyValuePair<string, object?>("correlationId", correlationId));

        if (logger.IsEnabled(LogLevel.Debug))
            logger.LogDebug("Dispatched {Count} domain events for {Request}.",
                batchSize, requestName);

        collector.Clear();
        return response;
    }
}
