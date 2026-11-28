using System.Globalization;
using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Entities;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Domain.Specifications.Enums;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Extensions;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;

/// <summary>
/// Central specification evaluator that unifies query execution.
/// Phase 4: This is a thin wrapper around the existing pipeline.
/// It will be enhanced in later phases with cardinality enforcement,
/// direct scalar aggregation, and simplified analytics.
///
/// Currently delegates to the existing SpecificationQueryBuilder and
/// compiled query infrastructure — zero behavioral change until Phase 5+.
/// </summary>
internal sealed class SpecificationEvaluator : ISpecificationEvaluator
{
    private readonly CompiledQueries.CompiledQueryCache _cache;
    private readonly SpecificationAnalysisCache _analysisCache;
    private readonly ISpecificationComplexityAnalyzer _analyzer;
    private readonly Observability.PersistenceFeatureFlags _flags;
    private readonly ILogger<SpecificationEvaluator> _logger;

    public SpecificationEvaluator(
        CompiledQueries.CompiledQueryCache cache,
        SpecificationAnalysisCache analysisCache,
        ISpecificationComplexityAnalyzer analyzer,
        Observability.PersistenceFeatureFlags flags,
        ILogger<SpecificationEvaluator> logger)
    {
        _cache = cache;
        _analysisCache = analysisCache;
        _analyzer = analyzer;
        _flags = flags;
        _logger = logger;
    }

    public IQueryable<TAggregate> Apply<TId, TAggregate>(
        IQueryable<TAggregate> source,
        ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var query = source;

        // Apply criteria
        if (spec.Criteria != null)
            query = query.Where(spec.Criteria);

        // Apply includes
        foreach (var include in spec.Includes)
            query = query.Include(include);

        foreach (var include in spec.IncludeStrings)
            query = query.Include(include);

        // Apply ordering (EF Core: OrderBy must come first)
        if (spec.OrderByExpression != null)
            query = query.OrderBy(spec.OrderByExpression);
        else if (spec.OrderByDescendingExpression != null)
            query = query.OrderByDescending(spec.OrderByDescendingExpression);

        // Apply paging
        if (spec.Skip.HasValue)
            query = query.Skip(spec.Skip.Value);
        if (spec.Take.HasValue)
            query = query.Take(spec.Take.Value);

        // V12 Fix #9: Warn and apply fallback ordering when Skip/Take used without OrderBy
        // V14: Use expression tree construction instead of reflection — no BindingFlags
        if ((spec.Skip.HasValue || spec.Take.HasValue)
            && spec.OrderByExpression == null
            && spec.OrderByDescendingExpression == null)
        {
            _logger.LogWarning(
                "Specification {SpecType} for {AggregateType} uses Skip/Take without OrderBy. " +
                "Results may be non-deterministic across pages. Applying fallback Id ordering.",
                spec.GetType().Name, typeof(TAggregate).Name);

            // V14: Use the IEntity<TId>.Id property via expression — no reflection.
            // TAggregate : AggregateRoot<TId> which implements IEntity<TId>,
            // so the Id property is guaranteed at compile time.
            var param = Expression.Parameter(typeof(TAggregate), "e");
            var idAccess = Expression.Property(param, nameof(IEntity<TId>.Id));
            var converted = Expression.Convert(idAccess, typeof(object));
            var lambda = Expression.Lambda<Func<TAggregate, object>>(converted, param);
            query = query.OrderBy(lambda);
        }

        // Apply tracking
        if (spec.NoTracking)
            query = query.AsNoTracking();

        if (spec.SplitQuery)
            query = query.AsSplitQuery();

        return query;
    }

    public async Task<IReadOnlyList<TAggregate>> ExecuteListAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        // V12 Fix #14: Include tracking state in cache key to prevent wrong-tracking hits
        var key = BuildCacheKey(spec, spec.GenerateKey());

        // Decide: compiled vs dynamic (same logic as AutoCompiledSpecificationExecutor)
        if (!ShouldCompile(key, spec))
        {
            return await context.BuildQuery(spec).ToListAsync(ct).ConfigureAwait(false);
        }

        var compiled = _cache.GetOrAdd(key, () => spec.Create()) as Func<DbContext, Task<List<TAggregate>>>
            ?? throw new InvalidOperationException($"Compiled query for key {key} is not a valid delegate type.");

        return await compiled(context).ConfigureAwait(false);
    }

    public async Task<TProjected?> ExecuteProjectedAsync<TId, TAggregate, TProjected>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        // V12 Fix #14: Include tracking state in cache key
        var key = BuildCacheKey(spec, spec.GenerateKey(projection));

        if (!ShouldCompile(key, spec))
        {
            var result = await context.BuildQuery(spec, projection).ToListAsync(ct).ConfigureAwait(false);
            return result.FirstOrDefault();
        }

        var compiled = _cache.GetOrAdd(key, () => spec.Create(projection)) as Func<DbContext, Task<List<TProjected>>>
            ?? throw new InvalidOperationException($"Compiled projection for key {key} is not a valid delegate type.");

        var results = await compiled(context).ConfigureAwait(false);
        return results.FirstOrDefault();
    }

    public async Task<TAggregate?> ExecuteSingleAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        // Phase 4: Always uses FirstOrDefault (safe default)
        // Phase 5+: Will enforce SpecCardinality when EnforceSpecCardinality is true
        if (_flags.EnforceSpecCardinality)
        {
            return spec.SpecCardinality switch
            {
                SpecificationResultCardinality.First => await GetFirstAsync(context, spec, ct).ConfigureAwait(false),
                SpecificationResultCardinality.FirstOrDefault => await GetFirstOrDefaultAsync(context, spec, ct).ConfigureAwait(false),
                SpecificationResultCardinality.Single => await GetSingleAsync(context, spec, ct).ConfigureAwait(false),
                SpecificationResultCardinality.SingleOrDefault => await GetSingleOrDefaultAsync(context, spec, ct).ConfigureAwait(false),
                _ => await GetFirstOrDefaultAsync(context, spec, ct).ConfigureAwait(false),
            };
        }

        return await GetFirstOrDefaultAsync(context, spec, ct).ConfigureAwait(false);
    }

    public async Task<T> ExecuteScalarAsync<T, TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default)
        where T : struct
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        // V14: If the spec implements IAggregationSpecification<TId, TAggregate, T>,
        // execute it directly — zero reflection.
        if (spec is IAggregationSpecification<TId, TAggregate, T> typedAgg)
        {
            var query = context.Set<TAggregate>().AsQueryable();
            if (spec.Criteria != null)
                query = query.Where(spec.Criteria);
            if (spec.NoTracking)
                query = query.AsNoTracking();

            return await typedAgg.ExecuteAsync(query, ct).ConfigureAwait(false);
        }

        // Legacy fallback: old IAnalyticsSpecification path
        // Marked [Obsolete] — will be removed in V15
        if (spec is IAnalyticsSpecification<TId, TAggregate> analytics)
        {
            var query = context.Set<TAggregate>().AsQueryable();
            if (spec.Criteria != null)
                query = query.Where(spec.Criteria);
            if (spec.NoTracking)
                query = query.AsNoTracking();

            var aggregation = analytics.Aggregations.FirstOrDefault();
            if (aggregation == null)
                throw new InvalidOperationException("AnalyticsSpecification must have at least one aggregation.");

            #pragma warning disable CS0618 // Obsolete legacy path — retained for backward compatibility
            return aggregation.Type switch
            {
                AggregationType.Count => (T)(object)await query.CountAsync(ct).ConfigureAwait(false),
                AggregationType.Sum => await ExecuteSum<T, TAggregate>(query, aggregation.Selector, ct).ConfigureAwait(false),
                AggregationType.Avg => await ExecuteAvg<T, TAggregate>(query, aggregation.Selector, ct).ConfigureAwait(false),
                AggregationType.Max => await ExecuteMax<T, TAggregate>(query, aggregation.Selector, ct).ConfigureAwait(false),
                AggregationType.Min => await ExecuteMin<T, TAggregate>(query, aggregation.Selector, ct).ConfigureAwait(false),
                _ => throw new NotSupportedException($"Aggregation type {aggregation.Type} is not supported.")
            };
            #pragma warning restore CS0618
        }

        throw new InvalidOperationException(
            "ExecuteScalarAsync requires IAggregationSpecification<TId, TAggregate, T> or IAnalyticsSpecification.");
    }

    public async Task<IReadOnlyList<dynamic>> ExecuteAnalyticsAsync<TId, TAggregate>(
        DbContext context,
        ISpecification<TId, TAggregate> spec,
        CancellationToken ct = default)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (spec is not IAnalyticsSpecification<TId, TAggregate> analytics)
        {
            // Non-analytics spec: treat as regular list query
            return (await ExecuteListAsync(context, spec, ct).ConfigureAwait(false)).Cast<dynamic>().ToList();
        }

        // No GroupBy + no aggregations: empty result
        if (analytics.GroupByExpression == null && analytics.Aggregations.Count == 0)
        {
            return Array.Empty<dynamic>();
        }

        // Scalar aggregations (no GroupBy)
        if (analytics.GroupByExpression == null)
        {
            // Execute each aggregation and wrap in a dictionary-like dynamic
            var query = context.Set<TAggregate>().AsQueryable();
            if (spec.Criteria != null) query = query.Where(spec.Criteria);
            if (spec.NoTracking) query = query.AsNoTracking();

            var results = new List<dynamic>();
            var item = new Dictionary<string, object?>();

            foreach (var agg in analytics.Aggregations)
            {
                item[agg.Alias] = agg.Type switch
                {
                    AggregationType.Count => await query.CountAsync(ct).ConfigureAwait(false),
                    AggregationType.Sum => await ExecuteSumInternal<long, TAggregate>(query, agg.Selector, ct).ConfigureAwait(false),
                    AggregationType.Avg => await ExecuteAvgInternal<double, TAggregate>(query, agg.Selector, ct).ConfigureAwait(false),
                    AggregationType.Max => await ExecuteMaxInternal<object?, TAggregate>(query, agg.Selector, ct).ConfigureAwait(false),
                    AggregationType.Min => await ExecuteMinInternal<object?, TAggregate>(query, agg.Selector, ct).ConfigureAwait(false),
                    _ => throw new NotSupportedException()
                };
            }

            results.Add(item);
            return results;
        }

        // GroupBy path: delegate to existing AnalyticsQueryBuilder
        var query2 = context.Set<TAggregate>().BuildAnalyticsQuery(analytics);
        var results2 = await query2.Cast<object>().ToListAsync(ct).ConfigureAwait(false);
        return results2.Cast<dynamic>().ToList();
    }

    /// <summary>
    /// V12 Fix #14: Appends tracking state to cache key to ensure compiled queries
    /// with different tracking configurations are cached separately.
    /// </summary>
    private static string BuildCacheKey<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec, string baseKey)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var suffix = spec.NoTracking ? ":nt" : ":t";
        if (spec.SplitQuery) suffix += ":sq";
        return baseKey + suffix;
    }

    private bool ShouldCompile<TId, TAggregate>(string key, ISpecification<TId, TAggregate> spec)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => _analysisCache.GetOrAdd(key, () => _analyzer.Analyze(spec)).ShouldUseCompiledQuery;

    // ===== Terminal operation helpers =====

    private async Task<TAggregate?> GetFirstOrDefaultAsync<TId, TAggregate>(
        DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => await Apply(context.Set<TAggregate>(), spec).FirstOrDefaultAsync(ct).ConfigureAwait(false);

    private async Task<TAggregate> GetFirstAsync<TId, TAggregate>(
        DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
        => await Apply(context.Set<TAggregate>(), spec).FirstAsync(ct).ConfigureAwait(false);

    private async Task<TAggregate?> GetSingleAsync<TId, TAggregate>(
        DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var query = Apply(context.Set<TAggregate>(), spec);
        var results = await query.ToListAsync(ct).ConfigureAwait(false);
        return results switch
        {
            [] => throw new InvalidOperationException("Sequence contains no matching element."),
            [var single] => single,
            _ => throw new InvalidOperationException("Sequence contains more than one matching element.")
        };
    }

    private async Task<TAggregate?> GetSingleOrDefaultAsync<TId, TAggregate>(
        DbContext context, ISpecification<TId, TAggregate> spec, CancellationToken ct)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var query = Apply(context.Set<TAggregate>(), spec);
        var results = await query.ToListAsync(ct).ConfigureAwait(false);
        if (results.Count > 1)
            throw new InvalidOperationException("Sequence contains more than one matching element.");
        return results.Count == 0 ? default : results[0];
    }

    // ===== Aggregation helpers =====
    // V14: Replaced ReflectionAggregationHelper with typed dispatch via LambdaExpression pattern matching.
    // These helpers are only used by the legacy IAnalyticsSpecification fallback path.

    private static async Task<T> ExecuteSum<T, TAggregate>(IQueryable<TAggregate> query, LambdaExpression selector, CancellationToken ct)
        where T : struct
    {
        object result = selector switch
        {
            Expression<Func<TAggregate, int>> s => await query.SumAsync(s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, long>> s => await query.SumAsync(s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, decimal>> s => await query.SumAsync(s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, double>> s => await query.SumAsync(s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, float>> s => await query.SumAsync(s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, int?>> s => (object)(await query.SumAsync(s, ct).ConfigureAwait(false) ?? 0),
            Expression<Func<TAggregate, long?>> s => (object)(await query.SumAsync(s, ct).ConfigureAwait(false) ?? 0L),
            Expression<Func<TAggregate, decimal?>> s => (object)(await query.SumAsync(s, ct).ConfigureAwait(false) ?? 0m),
            Expression<Func<TAggregate, double?>> s => (object)(await query.SumAsync(s, ct).ConfigureAwait(false) ?? 0d),
            Expression<Func<TAggregate, float?>> s => (object)(await query.SumAsync(s, ct).ConfigureAwait(false) ?? 0f),
            _ => throw new NotSupportedException($"SumAsync is not supported for selector return type {selector.ReturnType.Name}.")
        };
        return (T)Convert.ChangeType(result, typeof(T), CultureInfo.CurrentCulture);
    }

    private static async Task<T> ExecuteAvg<T, TAggregate>(IQueryable<TAggregate> query, LambdaExpression selector, CancellationToken ct)
        where T : struct
    {
        object result = selector switch
        {
            Expression<Func<TAggregate, int>> s => await query.AverageAsync(s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, long>> s => await query.AverageAsync(s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, decimal>> s => await query.AverageAsync(s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, double>> s => await query.AverageAsync(s, ct).ConfigureAwait(false),
            Expression<Func<TAggregate, float>> s => await query.AverageAsync(s, ct).ConfigureAwait(false),
            _ => throw new NotSupportedException($"AverageAsync is not supported for selector return type {selector.ReturnType.Name}.")
        };
        return (T)Convert.ChangeType(result, typeof(T), CultureInfo.CurrentCulture);
    }

    private static async Task<T> ExecuteMax<T, TAggregate>(IQueryable<TAggregate> query, LambdaExpression selector, CancellationToken ct)
        where T : struct
    {
        // Max/Min use 2-generic-arg overloads: MaxAsync<TSource, TResult>
        // Pattern match to get the correctly typed selector
        if (selector is Expression<Func<TAggregate, T>> typedSelector)
        {
            return await query.MaxAsync(typedSelector, ct).ConfigureAwait(false);
        }
        throw new NotSupportedException($"MaxAsync is not supported for selector return type {selector.ReturnType.Name} with result type {typeof(T).Name}.");
    }

    private static async Task<T> ExecuteMin<T, TAggregate>(IQueryable<TAggregate> query, LambdaExpression selector, CancellationToken ct)
        where T : struct
    {
        if (selector is Expression<Func<TAggregate, T>> typedSelector)
        {
            return await query.MinAsync(typedSelector, ct).ConfigureAwait(false);
        }
        throw new NotSupportedException($"MinAsync is not supported for selector return type {selector.ReturnType.Name} with result type {typeof(T).Name}.");
    }

    private static async Task<T> ExecuteSumInternal<T, TAggregate>(IQueryable<TAggregate> query, LambdaExpression selector, CancellationToken ct)
        where T : struct
        => await ExecuteSum<T, TAggregate>(query, selector, ct).ConfigureAwait(false);

    private static async Task<T> ExecuteAvgInternal<T, TAggregate>(IQueryable<TAggregate> query, LambdaExpression selector, CancellationToken ct)
        where T : struct
        => await ExecuteAvg<T, TAggregate>(query, selector, ct).ConfigureAwait(false);

    private static async Task<object?> ExecuteMaxInternal<T, TAggregate>(IQueryable<TAggregate> query, LambdaExpression selector, CancellationToken ct)
    {
        // Use dynamic dispatch for legacy path where T is object?
        object? result = selector.ReturnType.Name switch
        {
            "Int32" => await query.MaxAsync((Expression<Func<TAggregate, int>>)selector, ct).ConfigureAwait(false),
            "Int64" => await query.MaxAsync((Expression<Func<TAggregate, long>>)selector, ct).ConfigureAwait(false),
            "Decimal" => await query.MaxAsync((Expression<Func<TAggregate, decimal>>)selector, ct).ConfigureAwait(false),
            "Double" => await query.MaxAsync((Expression<Func<TAggregate, double>>)selector, ct).ConfigureAwait(false),
            "Single" => await query.MaxAsync((Expression<Func<TAggregate, float>>)selector, ct).ConfigureAwait(false),
            _ => throw new NotSupportedException($"MaxAsync is not supported for selector return type {selector.ReturnType.Name}.")
        };
        return result;
    }

    private static async Task<object?> ExecuteMinInternal<T, TAggregate>(IQueryable<TAggregate> query, LambdaExpression selector, CancellationToken ct)
    {
        object? result = selector.ReturnType.Name switch
        {
            "Int32" => await query.MinAsync((Expression<Func<TAggregate, int>>)selector, ct).ConfigureAwait(false),
            "Int64" => await query.MinAsync((Expression<Func<TAggregate, long>>)selector, ct).ConfigureAwait(false),
            "Decimal" => await query.MinAsync((Expression<Func<TAggregate, decimal>>)selector, ct).ConfigureAwait(false),
            "Double" => await query.MinAsync((Expression<Func<TAggregate, double>>)selector, ct).ConfigureAwait(false),
            "Single" => await query.MinAsync((Expression<Func<TAggregate, float>>)selector, ct).ConfigureAwait(false),
            _ => throw new NotSupportedException($"MinAsync is not supported for selector return type {selector.ReturnType.Name}.")
        };
        return result;
    }
}
