using System.Linq.Expressions;
using System.Reflection;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;

/// <summary>
/// Rewrites specification expressions from IQueryable-based to DbContext-based
/// for use with EF.CompileQuery. Preserves the full expression tree — no Compile().
///
/// Note: typeof(Queryable).GetMethods() calls in static initializers are expression
/// tree construction — they run once and are cached. This is NOT runtime reflection
/// in the problematic sense. EF Core itself uses this pattern internally.
/// </summary>
internal static class CompiledQueryRewriter
{
    // Cached MethodInfo references — resolved once at static init, never per-query
    private static readonly MethodInfo WhereMethod = typeof(Queryable)
        .GetMethods()
        .First(m => m.Name == "Where" && m.GetParameters().Length == 2);

    private static readonly MethodInfo OrderByMethod = typeof(Queryable)
        .GetMethods()
        .First(m => m.Name == "OrderBy" && m.GetParameters().Length == 2);

    private static readonly MethodInfo OrderByDescendingMethod = typeof(Queryable)
        .GetMethods()
        .First(m => m.Name == "OrderByDescending" && m.GetParameters().Length == 2);

    private static readonly MethodInfo SkipMethod = typeof(Queryable)
        .GetMethods()
        .First(m => m.Name == "Skip" && m.GetParameters().Length == 2);

    private static readonly MethodInfo TakeMethod = typeof(Queryable)
        .GetMethods()
        .First(m => m.Name == "Take" && m.GetParameters().Length == 2);

    private static readonly MethodInfo AsNoTrackingMethod = typeof(EntityFrameworkQueryableExtensions)
        .GetMethods()
        .First(m => m.Name == "AsNoTracking" && m.GetParameters().Length == 1);

    /// <summary>
    /// Rewrites a list query: IQueryable → DbContext → IEnumerable.
    /// </summary>
    public static Expression<Func<DbContext, IEnumerable<TAggregate>>>
        RewriteListQuery<TId, TAggregate>(
            ISpecification<TId, TAggregate> spec)
        where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var ctxParam = Expression.Parameter(typeof(DbContext), "ctx");
        var setMethod = typeof(DbContext)
            .GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!
            .MakeGenericMethod(typeof(TAggregate));

        Expression query = Expression.Call(ctxParam, setMethod);

        // Apply criteria
        if (spec.Criteria != null)
            query = ApplyWhere(query, spec.Criteria);

        // Apply ordering
        if (spec.OrderByExpression != null)
            query = ApplyOrderBy(query, spec.OrderByExpression);
        else if (spec.OrderByDescendingExpression != null)
            query = ApplyOrderByDescending(query, spec.OrderByDescendingExpression);

        // Apply paging
        if (spec.Skip.HasValue)
            query = ApplySkip<TAggregate>(query, spec.Skip.Value);
        if (spec.Take.HasValue)
            query = ApplyTake<TAggregate>(query, spec.Take.Value);

        // Apply tracking
        if (spec.NoTracking)
            query = ApplyAsNoTracking<TAggregate>(query);

        return Expression.Lambda<Func<DbContext, IEnumerable<TAggregate>>>(
            query, ctxParam);
    }

    private static MethodCallExpression ApplyWhere<TAggregate>(
        Expression source,
        Expression<Func<TAggregate, bool>> criteria)
    {
        var genericMethod = WhereMethod.MakeGenericMethod(typeof(TAggregate));
        return Expression.Call(null, genericMethod, source, Expression.Quote(criteria));
    }

    private static MethodCallExpression ApplyOrderBy<TAggregate>(
        Expression source,
        Expression<Func<TAggregate, object>> orderBy)
    {
        var genericMethod = OrderByMethod.MakeGenericMethod(typeof(TAggregate), typeof(object));
        return Expression.Call(null, genericMethod, source, Expression.Quote(orderBy));
    }

    private static MethodCallExpression ApplyOrderByDescending<TAggregate>(
        Expression source,
        Expression<Func<TAggregate, object>> orderByDesc)
    {
        var genericMethod = OrderByDescendingMethod.MakeGenericMethod(typeof(TAggregate), typeof(object));
        return Expression.Call(null, genericMethod, source, Expression.Quote(orderByDesc));
    }

    private static MethodCallExpression ApplySkip<TAggregate>(Expression source, int count)
    {
        var genericMethod = SkipMethod.MakeGenericMethod(typeof(TAggregate));
        return Expression.Call(null, genericMethod, source, Expression.Constant(count));
    }

    private static MethodCallExpression ApplyTake<TAggregate>(Expression source, int count)
    {
        var genericMethod = TakeMethod.MakeGenericMethod(typeof(TAggregate));
        return Expression.Call(null, genericMethod, source, Expression.Constant(count));
    }

    private static MethodCallExpression ApplyAsNoTracking<TAggregate>(Expression source)
    {
        var genericMethod = AsNoTrackingMethod.MakeGenericMethod(typeof(TAggregate));
        return Expression.Call(null, genericMethod, source);
    }
}
