using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability.V2;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Retry.V2;

/// <summary>
/// Default <see cref="IConsumerRetryPolicy"/>. Classification follows the
/// ratified table in
/// <c>docs/Refactors/Application/ResultPhase1Ratification.md §2</c> —
/// any change to the mapping is a T3 because downstream retry topology
/// pivots on it.
/// </summary>
public sealed class DefaultConsumerRetryPolicy : IConsumerRetryPolicy
{
    /// <summary>Maximum retry attempts before forcing <see cref="RetryAction.DeadLetter"/>.</summary>
    public const int MaxAttempts = 5;

    private static readonly TimeSpan BaseDelay = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan MaxDelay  = TimeSpan.FromSeconds(30);

    public RetryDecision Classify(IResult outcome, int attempt)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (outcome.IsSuccess)
            throw new InvalidOperationException(
                "IConsumerRetryPolicy.Classify invoked on a successful outcome.");
        if (attempt < 1)
            throw new ArgumentOutOfRangeException(nameof(attempt), attempt,
                "attempt is 1-based.");

        var category = outcome.PrimaryCategory!.Value;

        // Non-retryable categories — exhaust immediately.
        if (category is ErrorCategory.Validation
                     or ErrorCategory.BusinessRule
                     or ErrorCategory.NotFound
                     or ErrorCategory.Unauthorized
                     or ErrorCategory.Forbidden)
            return RetryDecision.Stop with { Reason = $"non-retryable:{category}" };

        // Critical — dead-letter without retry.
        if (category == ErrorCategory.Critical)
            return RetryDecision.DeadLetter with { Reason = "critical" };

        // Retryable bucket: Conflict / Concurrency / Integration / Unavailable.
        if (attempt >= MaxAttempts)
            return RetryDecision.DeadLetter with { Reason = $"exhausted:{category}" };

        return RetryDecision.Retry(ComputeBackoff(attempt), $"retry:{category}");
    }

    private static TimeSpan ComputeBackoff(int attempt)
    {
        // Exponential: 200ms, 400ms, 800ms, 1.6s, 3.2s ... capped at MaxDelay.
        var ticks = BaseDelay.Ticks * (1L << (attempt - 1));
        return TimeSpan.FromTicks(Math.Min(ticks, MaxDelay.Ticks));
    }
}
