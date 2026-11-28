using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability.V2;

/// <summary>
/// Classifies a V2 failure <see cref="IResult"/> into a
/// <see cref="RetryDecision"/> based on the outcome's
/// <see cref="IResult.PrimaryCategory"/>. Policy is ratified in
/// <c>docs/Refactors/Application/ResultPhase1Ratification.md §2</c>.
/// </summary>
public interface IConsumerRetryPolicy
{
    /// <summary>
    /// Examines <paramref name="outcome"/> (must be a failure) and the
    /// current <paramref name="attempt"/> (1-based) and returns what the
    /// consumer should do next.
    /// </summary>
    RetryDecision Classify(IResult outcome, int attempt);
}
