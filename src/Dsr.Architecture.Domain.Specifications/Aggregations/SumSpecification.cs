using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Dsr.Architecture.Domain.Specifications.Aggregations;

/// <summary>
/// Base class for sum aggregation specifications.
/// </summary>
/// <typeparam name="TId">The identifier type.</typeparam>
/// <typeparam name="TAggregate">The aggregate type.</typeparam>
/// <typeparam name="TValue">The numeric type to sum (int, long, decimal, double, float).</typeparam>
public abstract class SumSpecification<TId, TAggregate, TValue>
    : Specification<TId, TAggregate>, IAggregationSpecification<TId, TAggregate, TValue>
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
    where TValue : struct
{
    /// <summary>
    /// Gets the selector expression that identifies the property to sum.
    /// </summary>
    protected abstract Expression<Func<TAggregate, TValue>> Selector { get; }

    /// <inheritdoc />
    public async Task<TValue> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct)
    {
        // Pattern match the selector to dispatch to the correct EF Core SumAsync overload
        object result = Selector switch
        {
            Expression<Func<TAggregate, int>> s
                => await EntityFrameworkQueryableExtensions.SumAsync(query, s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, long>> s
                => await EntityFrameworkQueryableExtensions.SumAsync(query, s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, decimal>> s
                => await EntityFrameworkQueryableExtensions.SumAsync(query, s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, double>> s
                => await EntityFrameworkQueryableExtensions.SumAsync(query, s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, float>> s
                => await EntityFrameworkQueryableExtensions.SumAsync(query, s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, int?>> s
                => (object)(await EntityFrameworkQueryableExtensions.SumAsync(query, s, ct).ConfigureAwait(false) ?? 0),
            Expression<Func<TAggregate, long?>> s
                => (object)(await EntityFrameworkQueryableExtensions.SumAsync(query, s, ct).ConfigureAwait(false) ?? 0L),
            Expression<Func<TAggregate, decimal?>> s
                => (object)(await EntityFrameworkQueryableExtensions.SumAsync(query, s, ct).ConfigureAwait(false) ?? 0m),
            Expression<Func<TAggregate, double?>> s
                => (object)(await EntityFrameworkQueryableExtensions.SumAsync(query, s, ct).ConfigureAwait(false) ?? 0d),
            Expression<Func<TAggregate, float?>> s
                => (object)(await EntityFrameworkQueryableExtensions.SumAsync(query, s, ct).ConfigureAwait(false) ?? 0f),
            _ => throw new NotSupportedException(
                $"SumAsync is not supported for selector return type {typeof(TValue).Name}.")
        };
        return (TValue)result;
    }
}
