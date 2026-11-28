using System.Collections.Concurrent;
using Dsr.Architecture.Domain.Specifications.Interfaces;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation.Helpers;

/// <summary>
/// Caches the mapping from a specification's concrete type to its aggregate type.
/// One-time reflection per spec type, cached forever — no per-call cost.
/// </summary>
internal static class SpecificationTypeCache
{
    private static readonly ConcurrentDictionary<Type, Type> _aggregateTypeCache = new();

    /// <summary>
    /// Extracts the TAggregate type argument from <c>ISpecification{TId, TAggregate}</c>
    /// implemented by the given spec type.
    /// </summary>
    public static Type GetAggregateType(Type specType)
        => _aggregateTypeCache.GetOrAdd(specType, static type =>
        {
            var specInterface = type.GetInterfaces()
                .FirstOrDefault(i => i.IsGenericType
                    && i.GetGenericTypeDefinition() == typeof(ISpecification<,>));

            if (specInterface is null)
                throw new InvalidOperationException(
                    $"Type {type.Name} does not implement ISpecification<TId, TAggregate>.");

            // ISpecification<TId, TAggregate> — TAggregate is the second generic argument
            return specInterface.GetGenericArguments()[1];
        });

    /// <summary>
    /// Extracts the TId type argument from <c>ISpecification{TId, TAggregate}</c>
    /// implemented by the given spec type.
    /// </summary>
    public static Type GetIdType(Type specType)
    {
        var specInterface = specType.GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType
                && i.GetGenericTypeDefinition() == typeof(ISpecification<,>));

        if (specInterface is null)
            throw new InvalidOperationException(
                $"Type {specType.Name} does not implement ISpecification<TId, TAggregate>.");

        return specInterface.GetGenericArguments()[0];
    }
}
