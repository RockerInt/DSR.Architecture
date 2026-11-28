using System.Collections.Concurrent;
using System.Diagnostics;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;

/// <summary>
/// Analyzes specifications and builds immutable <see cref="QueryPlan"/> instances.
/// Thread-safe, singleton lifetime.
///
/// V14.4.3: Plan cache is only active when <see cref="PersistenceFeatureFlags.UseNewSpecificationEvaluator"/>
/// is true (Phase 2+). In Phase 1, plans are built fresh every time for easier debugging.
/// </summary>
internal sealed class QueryPlanBuilder
{
    private readonly ConcurrentDictionary<QueryShapeKey, QueryPlan>? _planCache;
    private readonly ISpecificationComplexityAnalyzer _analyzer;
    private readonly bool _diagnosticsEnabled;

    /// <summary>Maximum complexity score for compiled query strategy.</summary>
    private const int CompiledThreshold = 4;

    /// <summary>Maximum complexity score for compiled-if-safe strategy.</summary>
    private const int CompiledIfSafeThreshold = 6;

    public QueryPlanBuilder(
        PersistenceFeatureFlags flags,
        ISpecificationComplexityAnalyzer analyzer)
    {
        _analyzer = analyzer;

        // V14.4.3: Plan cache is only active when the new evaluator is wired (Phase 2+).
        // Phase 1: UseNewSpecificationEvaluator = false -> no caching -> easier debugging.
        _planCache = flags.UseNewSpecificationEvaluator
            ? new ConcurrentDictionary<QueryShapeKey, QueryPlan>()
            : null;

        _diagnosticsEnabled = flags.ShadowModeEnabled || flags.EnableValidationMode;
    }

    public QueryPlan BuildForList<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => BuildPlan(spec, QueryKind.List);

    public QueryPlan BuildForSingle<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => BuildPlan(spec, QueryKind.Single);

    public QueryPlan BuildForScalar<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => BuildPlan(spec, QueryKind.Scalar);

    public QueryPlan BuildForProjected<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => BuildPlan(spec, QueryKind.Projected);

    public QueryPlan BuildForGrouped<TId, TAggregate>(ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => BuildPlan(spec, QueryKind.Grouped);

    private QueryPlan BuildPlan<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec,
        QueryKind kind)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var shapeKey = QueryShapeExtractor.ExtractKey(spec, kind);

        // Only check cache if cache is active (Phase 2+)
        if (_planCache is not null && _planCache.TryGetValue(shapeKey, out var cachedPlan))
        {
            return cachedPlan with
            {
                OriginatingSpecification = spec,
                SpecificationType = spec.GetType(),
                Diagnostics = _diagnosticsEnabled
                    ? new QueryPlanDiagnostics { PlanBuildTime = TimeSpan.Zero, FromPlanCache = true }
                    : null
            };
        }

        var sw = _diagnosticsEnabled ? Stopwatch.StartNew() : null;

        var complexity = _analyzer.Analyze(spec);
        var (strategy, reason) = SelectStrategy(complexity);
        var materialization = kind == QueryKind.List
            ? MaterializationStrategy.Buffered
            : MaterializationStrategy.Buffered;

        var plan = new QueryPlan
        {
            CacheKey = shapeKey,
            Kind = kind,
            Strategy = strategy,
            Materialization = materialization,
            Shape = shapeKey.Shape,
            StrategyReason = reason,
            OriginatingSpecification = spec,
            SpecificationType = spec.GetType(),
            Aggregation = BuildAggregationPlan(spec),
            Grouping = BuildGroupingPlan(spec),
            Diagnostics = _diagnosticsEnabled && sw is not null
                ? new QueryPlanDiagnostics
                {
                    PlanBuildTime = sw.Elapsed,
                    FromPlanCache = false
                }
                : null
        };

        // Only store in cache if cache is active
        _planCache?.TryAdd(shapeKey, plan);

        return plan;
    }

    private static (ExecutionStrategy strategy, string reason) SelectStrategy(
        SpecificationComplexityResult complexity)
    {
        if (complexity.Score <= CompiledThreshold)
            return (ExecutionStrategy.Compiled,
                $"Score {complexity.Score} <= {CompiledThreshold}: low complexity, safe for full compilation");

        if (complexity.Score <= CompiledIfSafeThreshold && complexity.ShouldUseCompiledQuery)
            return (ExecutionStrategy.CompiledIfSafe,
                $"Score {complexity.Score} <= {CompiledIfSafeThreshold} and analysis confirms safety");

        return (ExecutionStrategy.Dynamic,
            $"Score {complexity.Score} > {CompiledIfSafeThreshold}: too complex for compilation");
    }

    private static AggregationPlan? BuildAggregationPlan<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (spec is not IAnalyticsSpecification<TId, TAggregate> analytics)
            return null;

        var firstAgg = analytics.Aggregations.FirstOrDefault();
        if (firstAgg is null)
            return null;

        return new AggregationPlan
        {
            AggregationType = firstAgg.Type,
            ResultType = firstAgg.Selector?.ReturnType ?? typeof(int)
        };
    }

    private static GroupingPlan? BuildGroupingPlan<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (spec is not IAnalyticsSpecification<TId, TAggregate> analytics)
            return null;

        if (analytics.GroupByExpression is null)
            return null;

        return new GroupingPlan
        {
            KeyType = analytics.GroupByExpression.ReturnType,
            ResultType = analytics.Projection?.ReturnType ?? typeof(object)
        };
    }
}
