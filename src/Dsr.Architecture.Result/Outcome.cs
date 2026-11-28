using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Dsr.Architecture.Result;

/// <summary>
/// Value-type carrier for a V2 outcome. Either succeeds with a <typeparamref name="T"/> value
/// or carries an ordered, non-empty list of <see cref="Error"/>.
/// Satisfies the <c>IsSuccess ^ IsFailure</c> invariant by construction —
/// constructors are private and routed through <see cref="Success"/> /
/// <see cref="Failure(Error)"/> / <see cref="Failure(IReadOnlyList{Error})"/>.
/// </summary>
public readonly record struct Outcome<T> : IResult<T>
{
    // Sentinel initialization flag. default(Outcome<T>) has _initialized = false
    // and is therefore NEVER considered success — closes the silent-success hole.
    private readonly bool _initialized;

    [JsonInclude]
    public T? Value { get; }

    [JsonInclude]
    public IReadOnlyList<Error> Errors { get; }

    [JsonInclude]
    public string CorrelationId { get; }

    [JsonIgnore]
    public bool IsSuccess => _initialized && Errors is not null && Errors.Count == 0;

    [JsonIgnore]
    public bool IsFailure => !IsSuccess;

    [JsonIgnore]
    public ErrorCategory? PrimaryCategory =>
        !_initialized ? ErrorCategory.Critical
        : Errors is null || Errors.Count == 0 ? null
        : ErrorCategoryPrecedence.HighestPrecedence(Errors);

    // Record-struct parameterless ctor for serializer round-trip.
    public Outcome()
    {
        _initialized  = true;
        Value         = default;
        Errors        = ImmutableArray<Error>.Empty;
        CorrelationId = string.Empty;
    }

    private Outcome(T? value, IReadOnlyList<Error> errors, string correlationId)
    {
        _initialized  = true;
        Value         = value;
        Errors        = errors;
        CorrelationId = correlationId;
    }

    public static Outcome<T> Success(T value, string correlationId = "")
        => new(value, ImmutableArray<Error>.Empty, correlationId);

    public static Outcome<T> Failure(Error error, string correlationId = "")
        => new(default, ImmutableArray.Create(error ?? throw new ArgumentNullException(nameof(error))), correlationId);

    public static Outcome<T> Failure(IReadOnlyList<Error> errors, string correlationId = "")
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Count == 0)
            throw new ArgumentException("Failure requires at least one Error.", nameof(errors));
        return new(default, errors, correlationId);
    }

    /// <summary>
    /// Throws if <see cref="IsSuccess"/> is false; returns <see cref="Value"/> otherwise.
    /// Preferred over implicit conversions for forced unwrapping (replaces V1
    /// implicit <c>Result&lt;T&gt;→T?</c>).
    /// </summary>
    public T GetValueOrThrow()
    {
        if (!IsSuccess)
            throw new InvalidOperationException(
                $"Outcome<{typeof(T).Name}> is a failure with {Errors.Count} error(s); cannot unwrap.");
        return Value!;
    }
}
