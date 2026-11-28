using System.Collections.Concurrent;
using System.Linq.Expressions;
using Dsr.Architecture.Domain.Entities;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation.Helpers;

/// <summary>
/// Caches compiled delegates for extracting entity IDs at runtime.
/// One delegate per entity type — built once via compiled expression tree.
/// Falls back to ToString() for types that don't implement <see cref="IEntity{TId}"/>.
///
/// V14.4.3: Replaces the generic <c>EntityIdAccessor{T}</c> from V14.4.2
/// which could not resolve element types known only at runtime (collection scenarios).
/// </summary>
internal static class EntityIdAccessorCache
{
    private static readonly ConcurrentDictionary<Type, Func<object, object?>> _cache = new();

    public static Func<object, object?> GetAccessor(Type entityType)
        => _cache.GetOrAdd(entityType, BuildAccessor);

    private static Func<object, object?> BuildAccessor(Type entityType)
    {
        // Find IEntity<TId> on the entity type
        var entityInterface = entityType.GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType
                && i.GetGenericTypeDefinition() == typeof(IEntity<>));

        if (entityInterface is null)
        {
            // Fallback: type doesn't implement IEntity<TId> — use ToString()
            return static obj => obj?.ToString();
        }

        // Build: (object o) => (object)((EntityType)o).Id
        var idProperty = entityInterface.GetProperty(nameof(IEntity<int>.Id))!;
        var param = Expression.Parameter(typeof(object), "o");
        var cast = Expression.Convert(param, entityType);
        var access = Expression.Property(cast, idProperty);
        var box = Expression.Convert(access, typeof(object));
        return Expression.Lambda<Func<object, object?>>(box, param).Compile();
    }
}
