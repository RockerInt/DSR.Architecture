using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Dsr.Architecture.Domain.Specifications.Aggregations;

/// <summary>
/// Base class for count aggregation specifications. Returns the count of matching entities.
/// </summary>
/// <typeparam name="TId">The identifier type.</typeparam>
/// <typeparam name="TAggregate">The aggregate type.</typeparam>
public abstract class CountSpecification<TId, TAggregate>
    : Specification<TId, TAggregate>, IAggregationSpecification<TId, TAggregate, int>
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <inheritdoc />
    public async Task<int> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct)
        => await query.CountAsync(ct).ConfigureAwait(false);
}
