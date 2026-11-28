using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Dsr.Architecture.Result;

/// <summary>
/// Non-generic outcome — used when the operation has no success payload.
/// </summary>
public readonly record struct Outcome : IResult
{
    // Sentinel initialization flag. default(Outcome) has _initialized = false
    // and is therefore NEVER considered success — closes the silent-success hole.
    private readonly bool _initialized;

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

    public Outcome()
    {
        _initialized  = true;
        Errors        = ImmutableArray<Error>.Empty;
        CorrelationId = string.Empty;
    }

    private Outcome(IReadOnlyList<Error> errors, string correlationId)
    {
        _initialized  = true;
        Errors        = errors;
        CorrelationId = correlationId;
    }

    public static Outcome Success(string correlationId = "")
        => new(ImmutableArray<Error>.Empty, correlationId);

    public static Outcome Failure(Error error, string correlationId = "")
        => new(ImmutableArray.Create(error ?? throw new ArgumentNullException(nameof(error))), correlationId);

    public static Outcome Failure(IReadOnlyList<Error> errors, string correlationId = "")
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Count == 0)
            throw new ArgumentException("Failure requires at least one Error.", nameof(errors));
        return new(errors, correlationId);
    }
}
