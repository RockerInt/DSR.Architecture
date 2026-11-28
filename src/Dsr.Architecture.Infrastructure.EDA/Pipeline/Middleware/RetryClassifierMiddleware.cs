using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Pipeline;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability.V2;
using Dsr.Architecture.Infrastructure.EDA.Telemetry;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Pipeline.Middleware;

/// <summary>
/// Mandatory final middleware (innermost before the handler). Maps the
/// handler's <see cref="Outcome"/> to a host-actionable disposition: ack,
/// retry, or DLQ. Consults <see cref="IPoisonClassifier"/> for intrinsic
/// poison, then <see cref="IConsumerRetryPolicy"/> for category-driven
/// attempt-count decisions.
/// </summary>
internal sealed class RetryClassifierMiddleware(
    IConsumerRetryPolicy retryPolicy,
    IPoisonClassifier poisonClassifier) : IConsumerMiddleware
{
    private readonly IConsumerRetryPolicy _retryPolicy = retryPolicy
        ?? throw new ArgumentNullException(nameof(retryPolicy));
    private readonly IPoisonClassifier _poisonClassifier = poisonClassifier
        ?? throw new ArgumentNullException(nameof(poisonClassifier));

    public async Task<Outcome> InvokeAsync(
        EventEnvelope envelope,
        ConsumerContext context,
        ConsumerDelegate next,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var outcome = await next(envelope, context, cancellationToken).ConfigureAwait(false);
        if (outcome.IsSuccess) return outcome;

        var topicTag = new KeyValuePair<string, object?>("topic", envelope.Headers.Topic);
        var consumerTag = new KeyValuePair<string, object?>("consumer", context.ConsumerName);

        var poison = _poisonClassifier.Classify(envelope, exception: null, outcome);
        if (poison.IsPoison)
        {
            EdaMeters.DeadLetters.Add(1, topicTag, consumerTag,
                new KeyValuePair<string, object?>("reason", poison.Reason ?? "poison"));
            return MarkAsPoison(poison.Reason ?? "poison", outcome);
        }

        var decision = _retryPolicy.Classify(outcome, context.DeliveryAttempt);
        switch (decision.Action)
        {
            case RetryAction.DeadLetter:
            case RetryAction.DoNotRetry:
                EdaMeters.DeadLetters.Add(1, topicTag, consumerTag,
                    new KeyValuePair<string, object?>("reason", decision.Reason ?? "exhausted"));
                return MarkAsPoison(decision.Reason ?? "exhausted", outcome);

            case RetryAction.RetryWithBackoff:
            default:
                EdaMeters.Retries.Add(1, topicTag, consumerTag);
                return outcome;
        }
    }

    /// <summary>
    /// Projects the outcome into a terminal failure using
    /// <see cref="ErrorCategory.BusinessRule"/>, which the default
    /// <c>ConsumerDispositionResolver</c> classifies as DLQ. The retained
    /// original error (if any) becomes the cause.
    /// </summary>
    private static Outcome MarkAsPoison(string reason, Outcome original)
    {
        var count = original.Errors?.Count ?? 0;
        var originalMessage = count > 0 ? original.Errors![0].Message : null;
        var combined = string.IsNullOrEmpty(originalMessage)
            ? $"POISON: {reason}"
            : $"POISON: {reason} | {originalMessage}";

        return Outcome.Failure(new Error(
            ErrorCatalog.BusinessRuleViolated,
            ErrorCategory.BusinessRule,
            combined,
            count > 0 ? original.Errors![0].Cause : null));
    }
}
