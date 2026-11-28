// Dsr.Architecture.Infrastructure.Caching/Integration/ICacheableSpecification.cs
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;

namespace Dsr.Architecture.Infrastructure.Caching.Integration;

/// <summary>
/// Marker interface that enables caching on a specification.
/// When implemented, the CachedReadRepositoryDecorator will automatically cache query results.
/// </summary>
public interface ICacheableSpecification
{
    /// <summary>
    /// Whether caching is enabled for this specification.
    /// </summary>
    bool EnableCache => true;

    /// <summary>
    /// Optional named cache profile to use.
    /// If provided, the profile settings override the direct CachePolicy values.
    /// </summary>
    string? ProfileName { get; }

    /// <summary>
    /// Direct cache policy configuration. Used when ProfileName is null.
    /// </summary>
    CachePolicy CachePolicy { get; }

    /// <summary>
    /// Optional key prefix for grouping cache entries.
    /// </summary>
    string? CacheKeyPrefix { get; }
}

/// <summary>
/// Base class that makes a specification cacheable with minimal configuration.
/// </summary>
public abstract class CacheableSpecification<TId, TAggregate>
    : Specification<TId, TAggregate>, ICacheableSpecification
    where TAggregate : IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <inheritdoc />
    public virtual bool EnableCache => true;

    /// <inheritdoc />
    public virtual string? ProfileName { get; protected set; }

    /// <inheritdoc />
    public virtual CachePolicy CachePolicy { get; protected set; } = CachePolicy.Default();

    /// <inheritdoc />
    public virtual string? CacheKeyPrefix { get; protected set; }
}
