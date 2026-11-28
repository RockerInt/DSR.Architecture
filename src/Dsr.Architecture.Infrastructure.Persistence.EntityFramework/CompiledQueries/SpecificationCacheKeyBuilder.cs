using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Extensions;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;

/// <summary>
/// Deterministic cache key generation for specifications.
/// V14: Extends existing key generation with aggregation-specific suffixes.
/// </summary>
internal static class SpecificationCacheKeyBuilder
{
    /// <summary>
    /// Generates a deterministic key from a specification that differentiates
    /// filter predicates, include paths, ordering, paging, and tracking mode.
    /// </summary>
    public static string GenerateKey<TId, TAggregate>(
        ISpecification<TId, TAggregate> spec)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var baseKey = spec.GenerateKey();
        var suffix = spec.NoTracking ? ":nt" : ":t";
        if (spec.SplitQuery) suffix += ":sq";
        return $"{typeof(TAggregate).Name}:{baseKey}{suffix}";
    }

    /// <summary>
    /// Key for aggregation specifications includes the result type
    /// to prevent cache collisions between different aggregation types
    /// on the same entity/filter.
    /// </summary>
    public static string GenerateKey<TId, TAggregate, TResult>(
        IAggregationSpecification<TId, TAggregate, TResult> spec)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var baseKey = GenerateKey<TId, TAggregate>(spec);
        return $"{baseKey}:agg:{typeof(TResult).Name}";
    }
}
