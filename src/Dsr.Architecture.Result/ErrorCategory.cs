namespace Dsr.Architecture.Result;

/// <summary>
/// Closed catalog of failure categories. New values require an ADR and a
/// bump of the outcome telemetry schema version (see
/// <c>docs/Observability/OutcomeTelemetrySchema.md</c>). Drives retry
/// classification, ProblemDetails mapping, and metric cardinality.
/// </summary>
public enum ErrorCategory
{
    /// <summary>Caller-supplied input failed validation; caller can fix and retry.</summary>
    Validation,

    /// <summary>Domain invariant was violated; non-transient, caller-facing.</summary>
    BusinessRule,

    /// <summary>Requested state transition collides with current state.</summary>
    Conflict,

    /// <summary>Requested resource does not exist.</summary>
    NotFound,

    /// <summary>Authentication is missing, expired, or invalid.</summary>
    Unauthorized,

    /// <summary>Authenticated principal is not permitted to perform the action.</summary>
    Forbidden,

    /// <summary>Optimistic or pessimistic concurrency collision.</summary>
    Concurrency,

    /// <summary>Upstream dependency returned an error; may be transient.</summary>
    Integration,

    /// <summary>Transient failure; retry with backoff.</summary>
    Unavailable,

    /// <summary>Unexpected failure — typically an exception translated by IErrorPolicy.</summary>
    Critical
}

/// <summary>
/// Ranks <see cref="ErrorCategory"/> values for <c>PrimaryCategory</c>
/// resolution. Higher rank = higher precedence. Order-independent — the
/// highest-precedence category across an error list wins, regardless of
/// insertion order.
/// </summary>
internal static class ErrorCategoryPrecedence
{
    /// <summary>Returns the precedence rank for <paramref name="category"/>. Higher wins.</summary>
    internal static int Rank(ErrorCategory category) => category switch
    {
        ErrorCategory.Critical     => 100,
        ErrorCategory.Concurrency  => 90,
        ErrorCategory.Conflict     => 80,
        ErrorCategory.Integration  => 70,
        ErrorCategory.Unavailable  => 60,
        ErrorCategory.BusinessRule => 50,
        ErrorCategory.Validation   => 40,
        ErrorCategory.NotFound     => 30,
        ErrorCategory.Forbidden    => 20,
        ErrorCategory.Unauthorized => 10,
        _                          => 0,
    };

    /// <summary>
    /// Returns the highest-precedence <see cref="ErrorCategory"/> across
    /// <paramref name="errors"/>. Caller guarantees <paramref name="errors"/>
    /// is non-null and non-empty.
    /// </summary>
    internal static ErrorCategory HighestPrecedence(IReadOnlyList<Error> errors)
    {
        var best      = errors[0].Category;
        var bestRank  = Rank(best);
        for (var i = 1; i < errors.Count; i++)
        {
            var r = Rank(errors[i].Category);
            if (r > bestRank) { best = errors[i].Category; bestRank = r; }
        }
        return best;
    }
}
