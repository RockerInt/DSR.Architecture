using Microsoft.Extensions.Logging;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Application.Messaging;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability.V2;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Consumers;

/// <summary>
/// Translates a decoded EDA envelope into a use case sent through <see cref="IUseCaseDispatcher"/>. The only bridge
/// between transport and Application. No direct handler invocation.
/// Failure outcomes are routed through <see cref="IConsumerRetryPolicy"/> —
/// the dispatcher never bypasses retry classification.
/// </summary>
public sealed class UseCaseConsumerDispatcher(
    IUseCaseDispatcher dispatcher,
    ICorrelationContextInitializer correlation,
    IConsumerRetryPolicy retryPolicy,
    ILogger<UseCaseConsumerDispatcher> logger)
{
    /// <summary>Wraps the decoded message in an envelope, sends it through the use case dispatcher and maps the outcome to a <see cref="MessageDispatchResult"/>.</summary>
    public async Task<MessageDispatchResult> DispatchAsync<TMessage>(
        TMessage message,
        IMessageContext context,
        CancellationToken cancellationToken)
        where TMessage : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(context);

        correlation.Set(context.CorrelationId);

        var envelope = new MessageEnvelope<TMessage>(message, context);

        Outcome<MessageDispatchResult> outcome;
        try
        {
            outcome = await dispatcher.SendAsync(envelope, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "Use case dispatch threw for {MessageType} id={MessageId}.",
                typeof(TMessage).Name, context.MessageId);

            // Surface the exception as a Critical failure outcome and route
            // through the retry policy — no direct DLQ bypass even on throw.
            var thrownFailure = Outcome<MessageDispatchResult>.Failure(
                new Error(ErrorCatalog.CriticalUnknown, ErrorCategory.Critical,
                    "Unhandled dispatch exception.", ex));
            return ClassifyFailure(thrownFailure, context, ex);
        }

        if (outcome.IsSuccess && outcome.Value is { } value)
            return value;

        return ClassifyFailure(outcome, context, exception: null);
    }

    /// <summary>
    /// Routes a failure outcome through <see cref="IConsumerRetryPolicy"/>
    /// and translates the resulting <see cref="RetryDecision"/> into a
    /// <see cref="MessageDispatchResult"/>. Preserves the exact mapping used
    /// by <c>RetryClassifierMiddleware</c>:
    /// RetryWithBackoff → RetryLater, DoNotRetry → DeadLetter, DeadLetter → DeadLetter.
    /// </summary>
    private MessageDispatchResult ClassifyFailure(
        Outcome<MessageDispatchResult> outcome,
        IMessageContext context,
        Exception? exception)
    {
        var errorCount = outcome.Errors?.Count ?? 0;
        var baseReason = errorCount > 0
            ? $"Pipeline returned {outcome.Errors![0].Code} ({outcome.Errors![0].Category})."
            : "Pipeline returned failure with no errors.";

        var attempt = context.DeliveryAttempt <= 0 ? 1 : context.DeliveryAttempt;
        var decision = retryPolicy.Classify(outcome, attempt);
        var reason   = string.IsNullOrEmpty(decision.Reason)
            ? baseReason
            : $"{baseReason} [{decision.Reason}]";

        return decision.Action switch
        {
            RetryAction.RetryWithBackoff =>
                MessageDispatchResult.RetryLater(decision.DelayHint ?? TimeSpan.Zero, reason, exception),
            RetryAction.DoNotRetry =>
                MessageDispatchResult.DeadLetter(reason, exception),
            RetryAction.DeadLetter =>
                MessageDispatchResult.DeadLetter(reason, exception),
            _ =>
                MessageDispatchResult.DeadLetter(reason, exception),
        };
    }
}
