using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Dsr.Architecture.Domain.Specifications.Aggregations;

/// <summary>
/// Base class for max aggregation specifications.
/// </summary>
/// <typeparam name="TId">The identifier type.</typeparam>
/// <typeparam name="TAggregate">The aggregate type.</typeparam>
/// <typeparam name="TResult">The result type.</typeparam>
public abstract class MaxSpecification<TId, TAggregate, TResult>
    : Specification<TId, TAggregate>, IAggregationSpecification<TId, TAggregate, TResult>
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <summary>
    /// Gets the selector expression that identifies the property to find the maximum of.
    /// </summary>
    protected abstract Expression<Func<TAggregate, TResult>> Selector { get; }

    /// <inheritdoc />
    public async Task<TResult> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct)
        => await query.MaxAsync(Selector, ct).ConfigureAwait(false);
}
