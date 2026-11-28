using Dsr.Architecture.Domain.Aggregates;

namespace Dsr.Architecture.Domain.Specifications.Interfaces;

/// <summary>
/// A specification that produces a single typed aggregation result.
/// Eliminates the need for reflection-based aggregation dispatch.
/// </summary>
/// <typeparam name="TId">The identifier type.</typeparam>
/// <typeparam name="TAggregate">The aggregate type.</typeparam>
/// <typeparam name="TResult">The aggregation result type (int, decimal, double, etc.).</typeparam>
public interface IAggregationSpecification<TId, TAggregate, TResult>
    : ISpecification<TId, TAggregate>
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <summary>
    /// Executes the aggregation against the given queryable.
    /// The implementation is strongly typed — no reflection required.
    /// </summary>
    Task<TResult> ExecuteAsync(IQueryable<TAggregate> query, CancellationToken ct);
}
