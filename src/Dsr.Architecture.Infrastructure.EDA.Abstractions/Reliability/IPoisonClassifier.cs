using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability;

/// <summary>
/// Classifies a failed delivery as poison (terminal — go to DLQ) or as
/// retryable (consult the consumer retry policy). Either
/// <paramref name="exception"/> or <paramref name="outcome"/> may be
/// non-null. Implementations MUST fail-closed (treat ambiguous cases as
/// retryable, never silently DLQ).
/// </summary>
public interface IPoisonClassifier
{
    PoisonVerdict Classify(
        EventEnvelope envelope,
        Exception? exception,
        Outcome? outcome);
}
