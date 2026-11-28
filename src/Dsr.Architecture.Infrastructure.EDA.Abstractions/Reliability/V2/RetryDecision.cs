namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability.V2;

/// <summary>Action the consumer should take after a V2 failure outcome.</summary>
public enum RetryAction
{
    /// <summary>Do not retry. The failure is caller-facing / non-transient.</summary>
    DoNotRetry,

    /// <summary>Retry with exponential backoff; bounded attempts.</summary>
    RetryWithBackoff,

    /// <summary>Abandon. Send to the dead-letter queue.</summary>
    DeadLetter,
}

/// <summary>Decision returned by <see cref="IConsumerRetryPolicy.Classify"/>.</summary>
/// <param name="Action">What the consumer should do next.</param>
/// <param name="DelayHint">Optional backoff hint; null means "let the broker decide".</param>
/// <param name="Reason">Short, stable reason string for telemetry / logs.</param>
public readonly record struct RetryDecision(RetryAction Action, TimeSpan? DelayHint, string Reason)
{
    public static readonly RetryDecision Stop       = new(RetryAction.DoNotRetry,       null, "non-retryable");
    public static readonly RetryDecision DeadLetter = new(RetryAction.DeadLetter,       null, "dead-letter");

    public static RetryDecision Retry(TimeSpan delay, string reason) =>
        new(RetryAction.RetryWithBackoff, delay, reason);
}
