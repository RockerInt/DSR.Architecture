using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Persistence.Abstractions;

/// <summary>
/// Defines a generic repository interface for common data access write operations on aggregates.
/// Provides methods for inserting, updating, and deleting aggregates.
/// </summary>
/// <typeparam name="TId">The type of the aggregate's unique identifier.</typeparam>
/// <typeparam name="TAggregate">The type of the aggregate managed by this repository.</typeparam>
public interface IWriteRepository<TId, TAggregate>
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : IAggregateRoot<TId>
{
    /// <summary>
    /// Asynchronously adds a new aggregate to the repository.
    /// </summary>
    Task<Outcome<TAggregate>> AddAsync(
        TAggregate aggregate,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asynchronously adds multiple new aggregates to the repository.
    /// </summary>
    Task<Outcome<ICollection<TAggregate>>> AddRangeAsync(
        ICollection<TAggregate> aggregates,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asynchronously updates an existing aggregate in the repository.
    /// </summary>
    Task<Outcome<TAggregate>> UpdateAsync(
        TAggregate aggregate,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asynchronously removes aggregates from the repository based on a specification.
    /// </summary>
    Task<Outcome> RemoveAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asynchronously removes an aggregate from the repository by its unique identifier.
    /// </summary>
    Task<Outcome> RemoveByIdAsync(
        TId id,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asynchronously removes multiple aggregates from the repository based on a specification.
    /// </summary>
    Task<Outcome> RemoveRangeAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default);
}
