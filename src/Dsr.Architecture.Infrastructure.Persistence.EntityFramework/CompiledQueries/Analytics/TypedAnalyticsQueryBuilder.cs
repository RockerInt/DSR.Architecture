using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
// ReSharper disable once RedundantUsingDirective - needed for IGroupedAnalyticsSpecification

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Analytics;

/// <summary>
/// Typed analytics query builder. Instead of using reflection to dispatch
/// GroupBy with an unknown TKey, consumers must provide TKey at call sites
/// via IGroupedAnalyticsSpecification.
/// </summary>
internal static class TypedAnalyticsQueryBuilder
{
    /// <summary>
    /// Builds a grouped aggregation query with compile-time type safety.
    /// TKey is known from the specification generic parameter.
    /// </summary>
    public static IQueryable<TResult> BuildGroupedQuery<TId, TAggregate, TKey, TResult>(
        IQueryable<TAggregate> query,
        IGroupedAnalyticsSpecification<TId, TAggregate, TKey, TResult> spec)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (spec.Criteria != null)
            query = query.Where(spec.Criteria);

        var grouped = query.GroupBy(spec.GroupByExpression);
        return grouped.Select(spec.ResultProjection);
    }
}
