using System.Reflection;
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Results;
using Dsr.Architecture.Application.Telemetry;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Persistence.Abstractions.Exceptions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Application.Behaviors;

/// <summary>
/// Transaction behavior. Commits iff the handler's response
/// <see cref="IResult.IsSuccess"/>; otherwise rolls back, carrying the
/// concrete failure response across the UoW boundary via a typed signal so
/// the pipeline never sees <c>default(TResponse)</c>.
/// </summary>
public sealed class TransactionBehavior<TRequest, TResponse>(
    ITransactionalUnitOfWork unitOfWork,
    IDomainEventCollector domainEventCollector,
    ApplicationTelemetry telemetry,
    ICorrelationContext correlation,
    ILogger<TransactionBehavior<TRequest, TResponse>> logger)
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
        try
        {
            TResponse response = default!;
            bool responseAssigned = false;

            await unitOfWork.ExecuteInTransactionAsync(async innerCt =>
            {
                response = await next(innerCt).ConfigureAwait(false);
                responseAssigned = true;
                if (!response!.IsSuccess)
                    throw new TransactionRollbackSignal(response!);
            }, cancellationToken).ConfigureAwait(false);

            if (!responseAssigned)
            {
                logger.LogError(
                    "Transaction for {Request} completed without invoking the handler.",
                    typeof(TRequest).Name);
                return OutcomeResponseFactory.Failure<TResponse>(
                    new Error(ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                        "Transaction completed without invoking the handler."));
            }

            return response!;
        }
        catch (TransactionRollbackSignal signal)
        {
            return HandleRollback(signal);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            domainEventCollector.Clear();
            throw;
        }
        catch (ConcurrencyConflictException ex)
        {
            domainEventCollector.Clear();
            logger.LogWarning(ex, "Concurrency conflict for {Request}.", typeof(TRequest).Name);
            return OutcomeResponseFactory.Failure<TResponse>(
                new Error(ErrorCatalog.PersistenceConcurrency, ErrorCategory.Concurrency,
                    "Concurrency conflict. Please retry.", ex));
        }
        catch (Exception ex)
        {
            if (TryExtract<TransactionRollbackSignal>(ex, out var signal))
                return HandleRollback(signal!);
            if (TryExtract<ConcurrencyConflictException>(ex, out var conflict))
            {
                domainEventCollector.Clear();
                return OutcomeResponseFactory.Failure<TResponse>(
                    new Error(ErrorCatalog.PersistenceConcurrency, ErrorCategory.Concurrency,
                        "Concurrency conflict. Please retry.", conflict!));
            }

            domainEventCollector.Clear();
            logger.LogError(ex, "Transaction failed for {Request}.", typeof(TRequest).Name);
            return OutcomeResponseFactory.Failure<TResponse>(
                new Error(ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                    "Failed to persist changes.", ex));
        }
    }

    private TResponse HandleRollback(TransactionRollbackSignal signal)
    {
        domainEventCollector.Clear();
        telemetry.PipelineRollbacks.Add(1,
            new KeyValuePair<string, object?>("request",       typeof(TRequest).Name),
            new KeyValuePair<string, object?>("correlationId", correlation.CorrelationId ?? string.Empty));
        return (TResponse)signal.Response;
    }

    private static bool TryExtract<TException>(Exception? ex, out TException? match)
        where TException : Exception
    {
        const int MaxDepth = 8;
        for (var depth = 0; ex is not null && depth < MaxDepth; depth++)
        {
            if (ex is TException direct) { match = direct; return true; }
            if (ex is AggregateException agg)
            {
                foreach (var inner in agg.InnerExceptions)
                    if (TryExtract(inner, out match)) return true;
            }
            ex = ex is TargetInvocationException tie ? tie.InnerException : ex.InnerException;
        }
        match = null;
        return false;
    }

    private sealed class TransactionRollbackSignal(object response) : Exception("Handler returned failure; rolling back.")
    {
        public object Response { get; } = response;
    }
}
