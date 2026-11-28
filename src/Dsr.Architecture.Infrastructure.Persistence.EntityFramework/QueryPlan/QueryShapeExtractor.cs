using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;

/// <summary>
/// Extracts <see cref="QueryShape"/> and <see cref="QueryShapeKey"/> from a specification.
/// Stateless utility — all methods are static.
/// </summary>
internal static class QueryShapeExtractor
{
    public static QueryShapeKey ExtractKey<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec,
        QueryKind kind)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var shape = ExtractShape(spec);

        return new QueryShapeKey
        {
            AggregateType = typeof(TAggregate),
            SpecificationType = spec.GetType(),
            Kind = kind,
            TrackingEnabled = !spec.NoTracking,
            Shape = shape,
            FingerprintVersion = ExpressionFingerprintVisitor.FingerprintVersion
        };
    }

    public static QueryShape ExtractShape<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var fingerprint = ComputeFingerprint(spec);

        var aggregationCount = 0;
        var hasGroupBy = false;
        var hasProjection = false;

        if (spec is IAnalyticsSpecification<TId, TAggregate> analytics)
        {
            aggregationCount = analytics.Aggregations.Count;
            hasGroupBy = analytics.GroupByExpression is not null;
            hasProjection = analytics.Projection is not null;
        }

        return new QueryShape
        {
            HasCriteria = spec.Criteria is not null,
            IncludeCount = spec.Includes.Count + spec.IncludeStrings.Count,
            HasOrderBy = spec.OrderByExpression is not null || spec.OrderByDescendingExpression is not null,
            HasPaging = spec.Skip.HasValue || spec.Take.HasValue,
            HasGroupBy = hasGroupBy,
            AggregationCount = aggregationCount,
            HasProjection = hasProjection,
            ExpressionFingerprint = fingerprint
        };
    }

    private static long ComputeFingerprint<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (spec.Criteria is null)
            return 0;

        var visitor = new ExpressionFingerprintVisitor();
        var normalized = visitor.Visit(spec.Criteria);
        return normalized.ToString().GetHashCode(StringComparison.Ordinal);
    }
}
