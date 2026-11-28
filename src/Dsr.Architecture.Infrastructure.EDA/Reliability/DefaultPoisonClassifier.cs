using System.Net.Http;
using System.Text.Json;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Reliability;

/// <summary>
/// Default <see cref="IPoisonClassifier"/>. Terminal exception types and
/// validation / not-found / forbidden / unauthorized categories are poison;
/// transient exceptions and unavailable / concurrency categories are
/// retryable; ambiguous results fail-closed (retryable).
/// </summary>
internal sealed class DefaultPoisonClassifier : IPoisonClassifier
{
    public PoisonVerdict Classify(
        EventEnvelope envelope,
        Exception? exception,
        Outcome? outcome)
    {
        if (exception is JsonException
            or InvalidCastException
            or NotSupportedException
            or ArgumentException)
        {
            return new PoisonVerdict(true, $"Non-recoverable exception: {exception.GetType().Name}");
        }

        if (exception is TimeoutException
            or HttpRequestException
            or OperationCanceledException)
        {
            return new PoisonVerdict(false, "Transient exception");
        }

        if (exception is not null)
        {
            return new PoisonVerdict(false, $"Unclassified exception: {exception.GetType().Name}");
        }

        if (outcome is null || outcome.Value.IsSuccess)
        {
            return new PoisonVerdict(false, "No failure signal");
        }

        var category = outcome.Value.PrimaryCategory!.Value;

        return category switch
        {
            ErrorCategory.Validation   => new PoisonVerdict(true,  "Validation failure"),
            ErrorCategory.NotFound     => new PoisonVerdict(true,  "Target not found"),
            ErrorCategory.Forbidden    => new PoisonVerdict(true,  "Forbidden"),
            ErrorCategory.Unauthorized => new PoisonVerdict(true,  "Unauthorized"),
            ErrorCategory.BusinessRule => new PoisonVerdict(true,  "Business rule violated"),
            ErrorCategory.Conflict     => new PoisonVerdict(false, "Conflict (retryable)"),
            ErrorCategory.Concurrency  => new PoisonVerdict(false, "Concurrency conflict (retryable)"),
            ErrorCategory.Unavailable  => new PoisonVerdict(false, "Service unavailable"),
            ErrorCategory.Integration  => new PoisonVerdict(false, "Integration failure (retryable)"),
            ErrorCategory.Critical     => new PoisonVerdict(false, "Critical error (retryable)"),
            _                           => new PoisonVerdict(false, "Default fail-closed retryable"),
        };
    }
}
