using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Dsr.Architecture.Result.Paging;

/// <summary>Paging metadata carried alongside a <see cref="PagedOutcome{T}"/>.</summary>
public sealed record PageInfo(int Page, int PageSize, long TotalCount);

/// <summary>
/// Paginated outcome. Composition over inheritance — pairs an
/// <see cref="Outcome{T}"/> with <see cref="PageInfo"/> so covariance is
/// preserved by composition.
/// </summary>
public readonly record struct PagedOutcome<T> : IResult<IReadOnlyList<T>>
{
    // Sentinel initialization flag. default(PagedOutcome<T>) has _initialized = false
    // and is therefore NEVER considered success — closes the silent-success hole.
    private readonly bool _initialized;

    [JsonInclude]
    public IReadOnlyList<T> Items { get; }

    [JsonInclude]
    public PageInfo? Page { get; }

    [JsonInclude]
    public IReadOnlyList<Error> Errors { get; }

    [JsonInclude]
    public string CorrelationId { get; }

    [JsonIgnore]
    public bool IsSuccess => _initialized && Errors is not null && Errors.Count == 0;

    [JsonIgnore]
    public IReadOnlyList<T>? Value => IsSuccess ? Items : null;

    [JsonIgnore]
    public ErrorCategory? PrimaryCategory =>
        !_initialized ? ErrorCategory.Critical
        : Errors is null || Errors.Count == 0 ? null
        : ErrorCategoryPrecedence.HighestPrecedence(Errors);

    public PagedOutcome()
    {
        _initialized  = true;
        Items         = ImmutableArray<T>.Empty;
        Page          = null;
        Errors        = ImmutableArray<Error>.Empty;
        CorrelationId = string.Empty;
    }

    private PagedOutcome(IReadOnlyList<T> items, PageInfo? page, IReadOnlyList<Error> errors, string correlationId)
    {
        _initialized  = true;
        Items         = items;
        Page          = page;
        Errors        = errors;
        CorrelationId = correlationId;
    }

    public static PagedOutcome<T> Success(IReadOnlyList<T> items, PageInfo page, string correlationId = "")
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(page);
        return new(items, page, ImmutableArray<Error>.Empty, correlationId);
    }

    public static PagedOutcome<T> Failure(Error error, string correlationId = "")
        => new([], null,
               [error ?? throw new ArgumentNullException(nameof(error))],
               correlationId);
}
