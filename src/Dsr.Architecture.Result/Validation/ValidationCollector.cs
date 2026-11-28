using System.Collections.Immutable;

namespace Dsr.Architecture.Result.Validation;

/// <summary>
/// Validation collector. Accumulates errors applicatively (collects every
/// Accumulates <see cref="Error"/> records with catalog-backed
/// <see cref="ErrorCode"/>; applicative by default (collects every violation
/// instead of short-circuiting). Thread-affine — one collector per
/// validation scope; do not share across threads.
/// </summary>
public sealed class ValidationCollector
{
    private readonly ImmutableArray<Error>.Builder _errors = ImmutableArray.CreateBuilder<Error>();

    /// <summary>Fluent entry point — matches V1 <c>Against</c> ergonomics.</summary>
    public ValidationCollector Against => this;

    public bool HasErrors => _errors.Count > 0;
    public IReadOnlyList<Error> Errors => _errors.ToImmutable();

    /// <summary>
    /// Records an error using a catalog-backed code. Prefer this overload
    /// over raw <see cref="ErrorCode"/> construction in framework code —
    /// consumer assemblies are blocked from constructing <c>dsr.*</c> codes
    /// by <c>DSR_RES_001</c>.
    /// </summary>
    public ValidationCollector Add(ErrorCode code, ErrorCategory category, string message)
    {
        _errors.Add(new Error(code, category, message));
        return this;
    }

    /// <summary>Records a pre-built <see cref="Error"/>.</summary>
    public ValidationCollector Add(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        _errors.Add(error);
        return this;
    }

    /// <summary>
    /// Evaluates <paramref name="predicate"/>; on <c>false</c> records a
    /// validation error using <see cref="ErrorCatalog.ValidationFailed"/>.
    /// </summary>
    public ValidationCollector Ensure(bool predicate, string message)
    {
        if (!predicate)
            _errors.Add(new Error(ErrorCatalog.ValidationFailed, ErrorCategory.Validation, message));
        return this;
    }

    public ValidationCollector Ensure(Func<bool> predicate, string message)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return Ensure(predicate(), message);
    }

    /// <summary>
    /// Builds an <see cref="Outcome{T}"/> — success carries
    /// <paramref name="value"/>; failure carries the accumulated errors.
    /// </summary>
    public Outcome<T> ToOutcome<T>(T value, string correlationId = "")
        => HasErrors
            ? Outcome<T>.Failure(Errors, correlationId)
            : Outcome<T>.Success(value, correlationId);

    /// <summary>Non-generic outcome form — use when there is no success payload.</summary>
    public Outcome ToOutcome(string correlationId = "")
        => HasErrors
            ? Outcome.Failure(Errors, correlationId)
            : Outcome.Success(correlationId);
}
