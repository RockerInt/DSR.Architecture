using System.Globalization;
using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Dsr.Architecture.Domain.Specifications.Aggregations;

/// <summary>
/// Base class for average aggregation specifications.
/// TValue is the input type; the result type depends on the input:
/// int/long → double, decimal → decimal, double → double, float → float.
/// </summary>
/// <typeparam name="TId">The identifier type.</typeparam>
/// <typeparam name="TAggregate">The aggregate type.</typeparam>
/// <typeparam name="TValue">The input numeric type.</typeparam>
/// <typeparam name="TResult">The result type of the average operation.</typeparam>
public abstract class AvgSpecification<TId, TAggregate, TValue, TResult>
    : Specification<TId, TAggregate>, IAggregationSpecification<TId, TAggregate, TResult>
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
    where TValue : struct
    where TResult : struct
{
    /// <summary>
    /// Gets the selector expression that identifies the property to average.
    /// </summary>
    protected abstract Expression<Func<TAggregate, TValue>> Selector { get; }

    /// <inheritdoc />
    public async Task<TResult> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct)
    {
        object result = Selector switch
        {
            Expression<Func<TAggregate, int>> s
                => await EntityFrameworkQueryableExtensions.AverageAsync(query, s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, long>> s
                => await EntityFrameworkQueryableExtensions.AverageAsync(query, s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, decimal>> s
                => await EntityFrameworkQueryableExtensions.AverageAsync(query, s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, double>> s
                => await EntityFrameworkQueryableExtensions.AverageAsync(query, s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, float>> s
                => await EntityFrameworkQueryableExtensions.AverageAsync(query, s, ct).ConfigureAwait(false),
            _ => throw new NotSupportedException(
                $"AverageAsync is not supported for selector return type {typeof(TValue).Name}.")
        };
        return (TResult)Convert.ChangeType(result, typeof(TResult), CultureInfo.CurrentCulture);
    }
}
