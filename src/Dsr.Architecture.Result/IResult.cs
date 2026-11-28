namespace Dsr.Architecture.Result;

/// <summary>
/// Result contract. Success iff <see cref="IResult.Errors"/> is empty.
/// Generic variant carries a value on success.

/// </summary>
public interface IResult
{
    /// <summary>True iff <see cref="Errors"/> is empty.</summary>
    bool IsSuccess { get; }

    /// <summary>Convenience complement of <see cref="IsSuccess"/>.</summary>
    bool IsFailure => !IsSuccess;

    /// <summary>Ordered failure collection; empty when <see cref="IsSuccess"/>.</summary>
    IReadOnlyList<Error> Errors { get; }

    /// <summary>Correlation identifier inherited at ingress; never fabricated.</summary>
    string CorrelationId { get; }

    /// <summary>
    /// Highest-precedence category across <see cref="Errors"/>; <c>null</c>
    /// when successful. Used by retry classifiers and ProblemDetails mapping
    /// to avoid walking the full error list on the hot path.
    /// </summary>
    ErrorCategory? PrimaryCategory { get; }
}

/// <summary>Generic V2 result carrying a value on success.</summary>
public interface IResult<out T> : IResult
{
    /// <summary>Present only when <see cref="IResult.IsSuccess"/>; may be <c>default</c> for value types.</summary>
    T? Value { get; }
}
