// Dsr.Architecture.Infrastructure.Caching/Abstractions/ICacheKeyStrategy.cs
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;

namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Defines a strategy for generating cache keys from specifications and entities.
/// </summary>
public interface ICacheKeyStrategy
{
    /// <summary>
    /// Generates a cache key for a specific entity.
    /// </summary>
    /// <typeparam name="TId">The type of the entity identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate root.</typeparam>
    /// <param name="aggregateType">The type of the aggregate.</param>
    /// <param name="id">The entity identifier.</param>
    /// <param name="suffix">Optional suffix for the key (e.g., for specific fields).</param>
    /// <returns>The generated cache key.</returns>
    string GenerateKey<TId, TAggregate>(
        TId id,
        string? suffix = null)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Generates a cache key for a specification result.
    /// </summary>
    /// <typeparam name="TId">The type of the entity identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate root.</typeparam>
    /// <param name="specification">The specification used for the query.</param>
    /// <param name="suffix">Optional suffix for the key.</param>
    /// <returns>The generated cache key.</returns>
    string GenerateKey<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification,
        string? suffix = null)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Generates a pattern for invalidating multiple keys.
    /// </summary>
    /// <typeparam name="TId">The type of the entity identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate root.</typeparam>
    /// <param name="suffix">Optional suffix for the key.</param>
    /// <returns>The pattern for matching multiple keys.</returns>
    string GeneratePattern<TId, TAggregate>(string? suffix = null)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Extracts the aggregate type from a cache key.
    /// </summary>
    /// <param name="key">The cache key.</param>
    /// <returns>The aggregate type if extractable; otherwise, null.</returns>
    string? ExtractAggregateType(string key);

    /// <summary>
    /// Extracts the entity ID from a cache key.
    /// </summary>
    /// <param name="key">The cache key.</param>
    /// <returns>The entity ID if extractable; otherwise, null.</returns>
    string? ExtractEntityId(string key);
}
