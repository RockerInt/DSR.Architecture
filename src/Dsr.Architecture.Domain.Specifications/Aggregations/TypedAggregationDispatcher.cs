using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace Dsr.Architecture.Domain.Specifications.Aggregations;

/// <summary>
/// Strongly-typed aggregation dispatch. Zero reflection.
/// Each method directly calls the correct EF Core extension method overload.
/// </summary>
public static class TypedAggregationDispatcher
{
    // ===== SumAsync overloads =====

    public static async Task<int> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, int>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct).ConfigureAwait(false);

    public static async Task<long> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, long>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct).ConfigureAwait(false);

    public static async Task<decimal> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, decimal>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct).ConfigureAwait(false);

    public static async Task<double> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, double>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct).ConfigureAwait(false);

    public static async Task<float> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, float>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct).ConfigureAwait(false);

    // Nullable SumAsync overloads
    public static async Task<int?> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, int?>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct).ConfigureAwait(false);

    public static async Task<long?> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, long?>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct).ConfigureAwait(false);

    public static async Task<decimal?> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, decimal?>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct).ConfigureAwait(false);

    public static async Task<double?> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, double?>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct).ConfigureAwait(false);

    public static async Task<float?> SumAsync<TAggregate>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, float?>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.SumAsync(query, selector, ct).ConfigureAwait(false);

    // ===== AverageAsync overloads =====
    // Note: AverageAsync return types vary by input:
    //   int → double, long → double, decimal → decimal, double → double, float → float

    public static async Task<TResult> AverageAsync<TAggregate, TValue, TResult>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, TValue>> selector,
        CancellationToken ct)
        where TValue : struct
        where TResult : struct
    {
        // Dispatch to the correct overload based on TValue
        object result = selector switch
        {
            Expression<Func<TAggregate, int>> intSel
                => await EntityFrameworkQueryableExtensions.AverageAsync(query, intSel, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, long>> longSel
                => await EntityFrameworkQueryableExtensions.AverageAsync(query, longSel, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, decimal>> decSel
                => await EntityFrameworkQueryableExtensions.AverageAsync(query, decSel, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, double>> dblSel
                => await EntityFrameworkQueryableExtensions.AverageAsync(query, dblSel, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, float>> fltSel
                => await EntityFrameworkQueryableExtensions.AverageAsync(query, fltSel, ct).ConfigureAwait(false),
            _ => throw new NotSupportedException(
                $"AverageAsync is not supported for selector return type {typeof(TValue).Name}.")
        };
        return (TResult)Convert.ChangeType(result, typeof(TResult), CultureInfo.CurrentCulture);
    }

    // ===== MaxAsync / MinAsync =====

    public static async Task<TResult> MaxAsync<TAggregate, TResult>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, TResult>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.MaxAsync(query, selector, ct).ConfigureAwait(false);

    public static async Task<TResult> MinAsync<TAggregate, TResult>(
        IQueryable<TAggregate> query,
        Expression<Func<TAggregate, TResult>> selector,
        CancellationToken ct)
        => await EntityFrameworkQueryableExtensions.MinAsync(query, selector, ct).ConfigureAwait(false);
}
