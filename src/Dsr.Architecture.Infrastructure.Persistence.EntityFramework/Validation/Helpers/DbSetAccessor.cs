using System.Collections.Concurrent;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation.Helpers;

/// <summary>
/// Provides cached access to <c>DbContext.Set{TAggregate}()</c> when the aggregate type
/// is only known at runtime. Compiles a delegate once per aggregate type.
///
/// V14.4.3: Used by <see cref="MigrationValidationStrategy{TContext}"/> to obtain
/// a DbSet from the isolated DbContext for legacy evaluator re-execution.
/// </summary>
internal static class DbSetAccessor
{
    private static readonly ConcurrentDictionary<Type, Func<DbContext, object>> _cache = new();

    /// <summary>
    /// Calls <c>context.Set{TAgg}()</c> and returns the result as object (IQueryable{TAgg}).
    /// The delegate is compiled once per aggregate type.
    /// </summary>
    public static object GetDbSet(DbContext context, Type aggregateType)
    {
        var accessor = _cache.GetOrAdd(aggregateType, BuildAccessor);
        return accessor(context);
    }

    private static Func<DbContext, object> BuildAccessor(Type aggregateType)
    {
        // Build: (DbContext ctx) => (object)ctx.Set<TAgg>()
        var setMethod = typeof(DbContext)
            .GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!
            .MakeGenericMethod(aggregateType);

        var param = Expression.Parameter(typeof(DbContext), "ctx");
        var call = Expression.Call(param, setMethod);
        var box = Expression.Convert(call, typeof(object));

        return Expression.Lambda<Func<DbContext, object>>(box, param).Compile();
    }
}
