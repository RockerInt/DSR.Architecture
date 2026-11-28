using System.Linq.Expressions;
using System.Reflection;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Domain.Specifications.Enums;
using Dsr.Architecture.Domain.Specifications.Interfaces;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Analytics;

/// <summary>
/// Provides extension methods for building Entity Framework queries from analytics specifications.
/// Handles GroupBy, Aggregations, Having clauses, and Projections.
///
/// V14: All MethodInfo lookups are cached as static readonly fields — these are expression tree
/// construction, not runtime reflection. They run once at type initialization, not per query.
/// See Plan V14, Appendix A for the classification.
/// </summary>
#pragma warning disable CS0618 // IAnalyticsSpecification is Obsolete — this builder is the legacy bridge
public static class AnalyticsQueryBuilder
{
    // ===== Cached MethodInfo for expression tree construction (static init, not per-query) =====
    private static readonly MethodInfo EnumerableCountMethod = typeof(Enumerable)
        .GetMethods().First(m => m.Name == "Count" && m.GetParameters().Length == 1);

    private static readonly MethodInfo QueryableSelectMethod = typeof(Queryable)
        .GetMethods().First(m => m.Name == "Select" && m.GetParameters().Length == 2);

    private static readonly MethodInfo QueryableWhereMethod = typeof(Queryable)
        .GetMethods().First(m => m.Name == "Where" && m.GetParameters().Length == 2);

    private static readonly MethodInfo BuildGroupByTypedMethod = typeof(AnalyticsQueryBuilder)
        .GetMethod(nameof(BuildGroupByQueryTyped), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static MethodInfo GetEnumerableMethod(string name) => typeof(Enumerable)
        .GetMethods().First(m => m.Name == name && m.GetParameters().Length == 2);

    // Cache per aggregation method name
    private static readonly MethodInfo EnumerableSumMethod = GetEnumerableMethod("Sum");
    private static readonly MethodInfo EnumerableAverageMethod = GetEnumerableMethod("Average");
    private static readonly MethodInfo EnumerableMaxMethod = GetEnumerableMethod("Max");
    private static readonly MethodInfo EnumerableMinMethod = GetEnumerableMethod("Min");

    /// <summary>
    /// Builds an IQueryable from an analytics specification, supporting GroupBy and Aggregations.
    /// Returns dynamic results for grouped queries or scalar aggregations.
    /// </summary>
    public static IQueryable<dynamic> BuildAnalyticsQuery<TId, TAggregate>(
        this IQueryable<TAggregate> query,
        IAnalyticsSpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (spec.Criteria != null)
            query = query.Where(spec.Criteria);

        if (spec.GroupByExpression == null)
        {
            return new ScalarAggregationWrapper<TAggregate>(query, spec.Aggregations);
        }

        return BuildGroupByQueryInternal(query, spec);
    }

    private static IQueryable<dynamic> BuildGroupByQueryInternal<TId, TAggregate>(
        IQueryable<TAggregate> query,
        IAnalyticsSpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var groupByExpr = spec.GroupByExpression!;
        var keyType = groupByExpr.ReturnType;

        // Dispatch to typed method — MethodInfo is cached in static field
        var method = BuildGroupByTypedMethod.MakeGenericMethod(typeof(TId), typeof(TAggregate), keyType);
        return (IQueryable<dynamic>)method.Invoke(null, [query, spec, groupByExpr])!;
    }

    private static IQueryable<dynamic> BuildGroupByQueryTyped<TId, TAggregate, TKey>(
        IQueryable<TAggregate> query,
        IAnalyticsSpecification<TId, TAggregate> spec,
        LambdaExpression groupByExpr)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var typedGroupBy = (Expression<Func<TAggregate, TKey>>)groupByExpr;
        var grouped = query.GroupBy(typedGroupBy);

        var param = Expression.Parameter(typeof(IGrouping<TKey, TAggregate>), "g");

        // Build anonymous-style projection using Dictionary for reflection-free result type
        var dictType = typeof(Dictionary<string, object?>);
        var dictCtor = dictType.GetConstructor(Type.EmptyTypes)!;
        var addMethod = dictType.GetMethod("Add")!;

        // Build: new Dictionary<string, object?> { { "Key", g.Key }, { alias1, agg1 }, ... }
        var initExprs = new List<ElementInit>();

        // Add Key
        initExprs.Add(Expression.ElementInit(addMethod,
            Expression.Constant("Key"),
            Expression.Convert(Expression.Property(param, "Key"), typeof(object))));

        // Add aggregations
        foreach (var agg in spec.Aggregations)
        {
            var aggExpr = BuildAggregationExpression(param, agg, typeof(TAggregate));
            initExprs.Add(Expression.ElementInit(addMethod,
                Expression.Constant(agg.Alias),
                Expression.Convert(aggExpr, typeof(object))));
        }

        var newDict = Expression.New(dictCtor);
        var dictInit = Expression.ListInit(newDict, initExprs);
        var selectLambda = Expression.Lambda<Func<IGrouping<TKey, TAggregate>, Dictionary<string, object?>>>(dictInit, param);

        var projected = grouped.Select(selectLambda);
        return projected.Cast<object>();
    }

    private static MethodCallExpression BuildAggregationExpression(
        ParameterExpression groupingParam,
        AggregationDefinition aggregation,
        Type elementType)
    {
        return aggregation.Type switch
        {
            AggregationType.Count => BuildCountExpression(groupingParam, elementType),
            AggregationType.Sum => BuildAggregationWithSelector(groupingParam, aggregation, EnumerableSumMethod, elementType),
            AggregationType.Avg => BuildAggregationWithSelector(groupingParam, aggregation, EnumerableAverageMethod, elementType),
            AggregationType.Max => BuildAggregationWithSelector(groupingParam, aggregation, EnumerableMaxMethod, elementType),
            AggregationType.Min => BuildAggregationWithSelector(groupingParam, aggregation, EnumerableMinMethod, elementType),
            _ => throw new NotSupportedException($"Aggregation type {aggregation.Type} is not supported.")
        };
    }

    private static MethodCallExpression BuildCountExpression(ParameterExpression groupingParam, Type elementType)
    {
        var genericMethod = EnumerableCountMethod.MakeGenericMethod(elementType);
        return Expression.Call(null, genericMethod, groupingParam);
    }

    private static MethodCallExpression BuildAggregationWithSelector(
        ParameterExpression groupingParam,
        AggregationDefinition aggregation,
        MethodInfo cachedMethod,
        Type elementType)
    {
        var selectorLambda = (LambdaExpression)aggregation.Selector;
        var elementParam = Expression.Parameter(elementType, "x");

        var visitor = new ParameterReplacementVisitor(selectorLambda.Parameters[0], elementParam);
        var newSelectorBody = visitor.Visit(selectorLambda.Body);
        var newSelector = Expression.Lambda(newSelectorBody!, elementParam);

        var genericMethod = cachedMethod.MakeGenericMethod(elementType);
        return Expression.Call(null, genericMethod, groupingParam, newSelector);
    }
}
#pragma warning restore CS0618

/// <summary>
/// Wrapper for scalar aggregation results that implements IQueryable of dynamic.
/// V14: Replaced reflection-based ExecuteAggregationWithSelector with pattern-matching dispatch.
/// </summary>
internal class ScalarAggregationWrapper<T> : IQueryable<object>
{
    private readonly IQueryable<T> _innerQuery;
    private readonly IReadOnlyList<AggregationDefinition> _aggregations;

    public ScalarAggregationWrapper(IQueryable<T> query, IReadOnlyList<AggregationDefinition> aggregations)
    {
        _innerQuery = query;
        _aggregations = aggregations;
        ElementType = typeof(object);
        Expression = query.Expression;
        Provider = new ScalarAggregationQueryProvider<T>(query.Provider, aggregations);
    }

    public Type ElementType { get; }
    public Expression Expression { get; }
    public IQueryProvider Provider { get; }

    public IEnumerator<dynamic> GetEnumerator()
    {
        var result = ExecuteScalar(_innerQuery, _aggregations[0]);
        yield return result;
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    private static object ExecuteScalar(IQueryable<T> query, AggregationDefinition aggregation)
    {
        return aggregation.Type switch
        {
            AggregationType.Count => query.Count(),
            AggregationType.Sum => ExecuteSumScalar(query, aggregation),
            AggregationType.Avg => ExecuteAvgScalar(query, aggregation),
            AggregationType.Max => ExecuteMaxScalar(query, aggregation),
            AggregationType.Min => ExecuteMinScalar(query, aggregation),
            _ => throw new NotSupportedException($"Aggregation type {aggregation.Type} is not supported.")
        };
    }

    private static object ExecuteSumScalar(IQueryable<T> query, AggregationDefinition aggregation)
    {
        var selector = aggregation.Selector;
        return selector switch
        {
            Expression<Func<T, int>> s => (object)query.Sum(s),
            Expression<Func<T, long>> s => (object)query.Sum(s),
            Expression<Func<T, decimal>> s => (object)query.Sum(s),
            Expression<Func<T, double>> s => (object)query.Sum(s),
            Expression<Func<T, float>> s => (object)query.Sum(s),
            _ => throw new NotSupportedException($"Sum is not supported for {selector.ReturnType.Name}.")
        };
    }

    private static object ExecuteAvgScalar(IQueryable<T> query, AggregationDefinition aggregation)
    {
        var selector = aggregation.Selector;
        return selector switch
        {
            Expression<Func<T, int>> s => (object)query.Average(s),
            Expression<Func<T, long>> s => (object)query.Average(s),
            Expression<Func<T, decimal>> s => (object)query.Average(s),
            Expression<Func<T, double>> s => (object)query.Average(s),
            Expression<Func<T, float>> s => (object)query.Average(s),
            _ => throw new NotSupportedException($"Average is not supported for {selector.ReturnType.Name}.")
        };
    }

    private static object ExecuteMaxScalar(IQueryable<T> query, AggregationDefinition aggregation)
    {
        var selector = aggregation.Selector;
        return selector switch
        {
            Expression<Func<T, int>> s => (object)query.Max(s),
            Expression<Func<T, long>> s => (object)query.Max(s),
            Expression<Func<T, decimal>> s => (object)query.Max(s),
            Expression<Func<T, double>> s => (object)query.Max(s),
            Expression<Func<T, float>> s => (object)query.Max(s),
            _ => throw new NotSupportedException($"Max is not supported for {selector.ReturnType.Name}.")
        };
    }

    private static object ExecuteMinScalar(IQueryable<T> query, AggregationDefinition aggregation)
    {
        var selector = aggregation.Selector;
        return selector switch
        {
            Expression<Func<T, int>> s => (object)query.Min(s),
            Expression<Func<T, long>> s => (object)query.Min(s),
            Expression<Func<T, decimal>> s => (object)query.Min(s),
            Expression<Func<T, double>> s => (object)query.Min(s),
            Expression<Func<T, float>> s => (object)query.Min(s),
            _ => throw new NotSupportedException($"Min is not supported for {selector.ReturnType.Name}.")
        };
    }
}

/// <summary>
/// Visitor to replace parameter expressions in expression trees.
/// </summary>
internal sealed class ParameterReplacementVisitor : ExpressionVisitor
{
    private readonly ParameterExpression _from;
    private readonly ParameterExpression _to;

    public ParameterReplacementVisitor(ParameterExpression from, ParameterExpression to)
    {
        _from = from;
        _to = to;
    }

    protected override Expression VisitParameter(ParameterExpression node)
        => node == _from ? _to : base.VisitParameter(node);
}

internal class ScalarAggregationQueryProvider<T> : IQueryProvider
{
    public ScalarAggregationQueryProvider(IQueryProvider innerProvider, IReadOnlyList<AggregationDefinition> aggregations) { }

    public IQueryable CreateQuery(Expression expression) => throw new NotSupportedException();
    public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => throw new NotSupportedException();
    public object Execute(Expression expression) => throw new NotSupportedException();
    public TResult Execute<TResult>(Expression expression) => throw new NotSupportedException();
}
