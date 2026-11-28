using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;

namespace Dsr.Architecture.Domain.Specifications.Interfaces;

/// <summary>
/// A specification for grouped analytics queries where both the grouping key
/// and the result type are known at compile time.
/// </summary>
/// <typeparam name="TId">The identifier type.</typeparam>
/// <typeparam name="TAggregate">The aggregate type.</typeparam>
/// <typeparam name="TKey">The grouping key type.</typeparam>
/// <typeparam name="TResult">The result type.</typeparam>
public interface IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult>
    : ISpecification<TId, TAggregate>
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <summary>
    /// Gets the expression used to group aggregates by a key.
    /// </summary>
    Expression<Func<TAggregate, TKey>> GroupByExpression { get; }

    /// <summary>
    /// Gets the expression used to project grouped results.
    /// </summary>
    Expression<Func<IGrouping<TKey, TAggregate>, TResult>> ResultProjection { get; }
}
