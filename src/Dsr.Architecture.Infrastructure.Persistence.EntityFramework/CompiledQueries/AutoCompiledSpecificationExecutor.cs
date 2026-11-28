using System.Globalization;
using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Domain.Specifications.Enums;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Extensions;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;

/// <summary>
/// An implementation of ICompiledSpecificationExecutor that automatically decides whether to use a compiled query based on the complexity of the specification. 
/// This executor analyzes the specification using the ISpecificationComplexityAnalyzer and caches the analysis results to avoid redundant analysis. 
/// If the specification is deemed suitable for compilation, it retrieves or creates a compiled query from the CompiledQueryCache and executes it. 
/// Otherwise, it executes the query directly against the DbContext without compilation. 
/// This approach optimizes performance by leveraging compiled queries for complex specifications while avoiding unnecessary overhead for simpler ones.
/// </summary>
/// <param name="cache">The cache for compiled queries.</param>
/// <param name="analysisCache">The cache for specification complexity analysis results.</param>
/// <param name="analyzer">The analyzer used to determine specification complexity.</param>
public sealed class AutoCompiledSpecificationExecutor(
    CompiledQueryCache cache,
    SpecificationAnalysisCache analysisCache,
    ISpecificationComplexityAnalyzer analyzer)
        : ICompiledSpecificationExecutor
{
    private readonly CompiledQueryCache _cache = cache;
    private readonly SpecificationAnalysisCache _analysisCache = analysisCache;
    private readonly ISpecificationComplexityAnalyzer _analyzer = analyzer;

    /// <summary>
    /// Executes a specification against the provided DbContext, automatically determining whether to use a compiled query based on the complexity of the specification.
    /// </summary>
    /// <typeparam name="TId">The type of the aggregate's unique identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <param name="context">The DbContext to execute the query against.</param>
    /// <param name="specification">The specification to execute.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation, containing the list of matching aggregates.</returns>
    public async Task<List<TAggregate>> ExecuteAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var key = specification.GenerateKey();

        if (!AnalyzeSpecification(key, specification))
        {
            var _query = context.BuildQuery(specification);
            return await _query.ToListAsync(cancellationToken).ConfigureAwait(false);
        }

        var compiled = _cache.GetOrAdd(key, () => specification.Create());

        var query = (Func<DbContext, Task<List<TAggregate>>>)compiled;

        return await query(context).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes a specification against the provided DbContext, automatically determining whether to use a compiled query based on the complexity of the specification, and projects the results.
    /// </summary>
    /// <typeparam name="TId">The type of the aggregate's unique identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <typeparam name="TProjected">The type of the projected results.</typeparam>
    /// <param name="context">The DbContext to execute the query against.</param>
    /// <param name="specification">The specification to execute.</param>
    /// <param name="projection">The projection expression.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation, containing the list of projected results.</returns>
    public async Task<List<TProjected>> ExecuteAsync<TId, TAggregate, TProjected>(
        DbContext context,
        ISpecification<TId, TAggregate> specification,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken cancellationToken)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var key = specification.GenerateKey(projection);

        if (!AnalyzeSpecification(key, specification))
        {
            var _query = context.BuildQuery(specification, projection);
            return await _query.ToListAsync(cancellationToken).ConfigureAwait(false);
        }

        var compiled = _cache.GetOrAdd(key, () => specification.Create(projection));

        var query = (Func<DbContext, Task<List<TProjected>>>)compiled;

        return await query(context).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes an analytics specification and returns a list of dynamic results.
    /// Supports GroupBy with aggregations.
    /// </summary>
    /// <typeparam name="TId">The type of the aggregate's unique identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <param name="context">The DbContext to execute the query against.</param>
    /// <param name="specification">The analytics specification to execute.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation, containing a list of dynamic results.</returns>
    public async Task<List<dynamic>> ExecuteDynamicAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken)
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    {
        if (specification is not IAnalyticsSpecification<TId, TAggregate> analyticsSpec)
        {
            throw new InvalidOperationException("ExecuteDynamicAsync requires an AnalyticsSpecification with GroupBy and/or Aggregations.");
        }

        var key = analyticsSpec.GenerateAnalyticsKey();
        if (!AnalyzeSpecification(key, specification))
        {
            var query = context.Set<TAggregate>().BuildAnalyticsQuery(analyticsSpec);
            var results = await query.Cast<object>().ToListAsync(cancellationToken).ConfigureAwait(false);
            return results.Cast<dynamic>().ToList();
        }

        var analyticsQuery = context.Set<TAggregate>().BuildAnalyticsQuery(analyticsSpec);
        var results2 = await analyticsQuery.Cast<object>().ToListAsync(cancellationToken).ConfigureAwait(false);
        return results2.Cast<dynamic>().ToList();
    }

    /// <summary>
    /// Executes an analytics specification and returns a single dynamic result.
    /// </summary>
    /// <typeparam name="TId">The type of the aggregate's unique identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <param name="context">The DbContext to execute the query against.</param>
    /// <param name="specification">The analytics specification to execute.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation, containing a single dynamic result.</returns>
    public async Task<dynamic> ExecuteDynamicSingleAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken)
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    {
        var results = await ExecuteDynamicAsync(context, specification, cancellationToken).ConfigureAwait(false);
        return results.FirstOrDefault()!;
    }

    /// <summary>
    /// Executes a specification and returns a scalar value (e.g., Count, Sum, Avg).
    /// For scalar aggregations without GroupBy.
    /// </summary>
    /// <typeparam name="T">The type of the scalar value to return.</typeparam>
    /// <typeparam name="TId">The type of the aggregate's unique identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <param name="context">The DbContext to execute the query against.</param>
    /// <param name="specification">The specification to execute.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation, containing the scalar value.</returns>
    public async Task<T> ExecuteScalarAsync<T, TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken)
        where T : struct
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    {
        // V14: Prefer typed IAggregationSpecification path — zero reflection
        if (specification is IAggregationSpecification<TId, TAggregate, T> typedAgg)
        {
            var typedQuery = context.Set<TAggregate>().AsQueryable();
            if (specification.Criteria != null)
                typedQuery = typedQuery.Where(specification.Criteria);
            if (specification.NoTracking)
                typedQuery = typedQuery.AsNoTracking();

            return await typedAgg.ExecuteAsync(typedQuery, cancellationToken).ConfigureAwait(false);
        }

        // Legacy fallback: old IAnalyticsSpecification path
        if (specification is not IAnalyticsSpecification<TId, TAggregate> analyticsSpec)
        {
            throw new InvalidOperationException(
                "ExecuteScalarAsync requires IAggregationSpecification<TId, TAggregate, T> or IAnalyticsSpecification.");
        }

        var query = context.Set<TAggregate>().AsQueryable();

        // Apply base criteria
        if (specification.Criteria != null)
            query = query.Where(specification.Criteria);

        // Apply NoTracking
        if (specification.NoTracking)
            query = query.AsNoTracking();

        // Get the aggregation definition
        var aggregation = analyticsSpec.Aggregations.FirstOrDefault();
        if (aggregation == null)
        {
            throw new InvalidOperationException("AnalyticsSpecification must have at least one aggregation for ExecuteScalarAsync.");
        }

        // Execute the appropriate aggregation
        #pragma warning disable CS0618 // Obsolete legacy path — retained for backward compatibility
        return aggregation.Type switch
        {
            AggregationType.Count => await ExecuteCountAsync<T, TId, TAggregate>(query, cancellationToken).ConfigureAwait(false),
            AggregationType.Sum => await ExecuteSumAsync<T, TId, TAggregate>(query, aggregation, cancellationToken).ConfigureAwait(false),
            AggregationType.Avg => await ExecuteAverageAsync<T, TId, TAggregate>(query, aggregation, cancellationToken).ConfigureAwait(false),
            AggregationType.Max => await ExecuteMaxAsync<T, TId, TAggregate>(query, aggregation, cancellationToken).ConfigureAwait(false),
            AggregationType.Min => await ExecuteMinAsync<T, TId, TAggregate>(query, aggregation, cancellationToken).ConfigureAwait(false),
            _ => throw new NotSupportedException($"Aggregation type {aggregation.Type} is not supported for ExecuteScalarAsync.")
        };
        #pragma warning restore CS0618
    }

    /// <summary>
    /// Executes a specification and returns a single aggregate.
    /// </summary>
    /// <typeparam name="TId">The type of the aggregate's unique identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <param name="context">The DbContext to execute the query against.</param>
    /// <param name="specification">The specification to execute.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation, containing a single aggregate or null.</returns>
    public async Task<TAggregate?> ExecuteSingleAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken)
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    {
        var results = await ExecuteAsync(context, specification, cancellationToken).ConfigureAwait(false);
        return results.FirstOrDefault();
    }

    /// <summary>
    /// Executes a specification and returns a single projected aggregate.
    /// </summary>
    /// <typeparam name="TId">The type of the aggregate's unique identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <typeparam name="TProjected">The type of the projected result.</typeparam>
    /// <param name="context">The DbContext to execute the query against.</param>
    /// <param name="specification">The specification to execute.</param>
    /// <param name="projection">The projection expression.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation, containing a single projected result.</returns>
    public async Task<TProjected> ExecuteSingleAsync<TId, TAggregate, TProjected>(
        DbContext context,
        ISpecification<TId, TAggregate> specification,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken cancellationToken)
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    {
        var results = await ExecuteAsync(context, specification, projection, cancellationToken).ConfigureAwait(false);
        return results.FirstOrDefault()!;
    }


    // V14: Replaced ReflectionAggregationHelper with typed dispatch via LambdaExpression pattern matching.
    // These helpers are only used by the legacy IAnalyticsSpecification fallback path.

    private static async Task<T> ExecuteCountAsync<T, TId, TAggregate>(
        IQueryable<TAggregate> query,
        CancellationToken cancellationToken)
        where T : struct
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    {
        var count = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        return (T)(object)count;
    }

    private static async Task<T> ExecuteSumAsync<T, TId, TAggregate>(
        IQueryable<TAggregate> query,
        AggregationDefinition aggregation,
        CancellationToken cancellationToken)
        where T : struct
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    {
        var selector = aggregation.Selector;
        object result = selector switch
        {
            Expression<Func<TAggregate, int>> s => await query.SumAsync(s, cancellationToken).ConfigureAwait(false),
            Expression<Func<TAggregate, long>> s => await query.SumAsync(s, cancellationToken).ConfigureAwait(false),
            Expression<Func<TAggregate, decimal>> s => await query.SumAsync(s, cancellationToken).ConfigureAwait(false),
            Expression<Func<TAggregate, double>> s => await query.SumAsync(s, cancellationToken).ConfigureAwait(false),
            Expression<Func<TAggregate, float>> s => await query.SumAsync(s, cancellationToken).ConfigureAwait(false),
            _ => throw new NotSupportedException($"SumAsync is not supported for selector return type {selector.ReturnType.Name}.")
        };
        return (T)Convert.ChangeType(result, typeof(T), CultureInfo.CurrentCulture);
    }

    private static async Task<T> ExecuteAverageAsync<T, TId, TAggregate>(
        IQueryable<TAggregate> query,
        AggregationDefinition aggregation,
        CancellationToken cancellationToken)
        where T : struct
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    {
        var selector = aggregation.Selector;
        object result = selector switch
        {
            Expression<Func<TAggregate, int>> s => await query.AverageAsync(s, cancellationToken).ConfigureAwait(false),
            Expression<Func<TAggregate, long>> s => await query.AverageAsync(s, cancellationToken).ConfigureAwait(false),
            Expression<Func<TAggregate, decimal>> s => await query.AverageAsync(s, cancellationToken).ConfigureAwait(false),
            Expression<Func<TAggregate, double>> s => await query.AverageAsync(s, cancellationToken).ConfigureAwait(false),
            Expression<Func<TAggregate, float>> s => await query.AverageAsync(s, cancellationToken).ConfigureAwait(false),
            _ => throw new NotSupportedException($"AverageAsync is not supported for selector return type {selector.ReturnType.Name}.")
        };
        return (T)Convert.ChangeType(result, typeof(T), CultureInfo.CurrentCulture);
    }

    private static async Task<T> ExecuteMaxAsync<T, TId, TAggregate>(
        IQueryable<TAggregate> query,
        AggregationDefinition aggregation,
        CancellationToken cancellationToken)
        where T : struct
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    {
        var selector = aggregation.Selector;
        if (selector is Expression<Func<TAggregate, T>> typedSelector)
        {
            return await query.MaxAsync(typedSelector, cancellationToken).ConfigureAwait(false);
        }
        throw new NotSupportedException($"MaxAsync is not supported for selector return type {selector.ReturnType.Name} with result type {typeof(T).Name}.");
    }

    private static async Task<T> ExecuteMinAsync<T, TId, TAggregate>(
        IQueryable<TAggregate> query,
        AggregationDefinition aggregation,
        CancellationToken cancellationToken)
        where T : struct
        where TId : IEquatable<TId>, IComparable<TId>
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
    {
        var selector = aggregation.Selector;
        if (selector is Expression<Func<TAggregate, T>> typedSelector)
        {
            return await query.MinAsync(typedSelector, cancellationToken).ConfigureAwait(false);
        }
        throw new NotSupportedException($"MinAsync is not supported for selector return type {selector.ReturnType.Name} with result type {typeof(T).Name}.");
    }


    /// <summary>
    /// Analyzes the specification to determine if it is suitable for compilation.
    /// This method uses the ISpecificationComplexityAnalyzer to analyze the specification and caches the results in the SpecificationAnalysisCache to avoid redundant analysis for the same specification shape. 
    /// The key for caching is generated from the specification's shape, which includes the type of aggregate, criteria, includes, ordering, and other properties that affect the structure of the query. 
    /// By caching the analysis results, this method ensures that the complexity analysis is performed only once for each unique specification shape, improving the performance of subsequent executions of specifications with the same shape.
    /// </summary>
    /// <typeparam name="TId">The type of the aggregate's unique identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <param name="key">The cache key generated for the specification.</param>
    /// <param name="specification">The specification to analyze.</param>
    /// <returns>True if the specification should use a compiled query; otherwise, false.</returns>
    private bool AnalyzeSpecification<TId, TAggregate>(string key, ISpecification<TId, TAggregate> specification)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => _analysisCache.GetOrAdd(key, () => _analyzer.Analyze(specification)).ShouldUseCompiledQuery;
}