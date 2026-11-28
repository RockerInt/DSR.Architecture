using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Dsr.Architecture.Domain.Specifications.Aggregations;

/// <summary>
/// Base class for existence check specifications. Returns true if any matching entity exists.
/// </summary>
/// <typeparam name="TId">The identifier type.</typeparam>
/// <typeparam name="TAggregate">The aggregate type.</typeparam>
public abstract class AnySpecification<TId, TAggregate>
    : Specification<TId, TAggregate>, IAggregationSpecification<TId, TAggregate, bool>
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <inheritdoc />
    public async Task<bool> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct)
        => await query.AnyAsync(ct).ConfigureAwait(false);
}
