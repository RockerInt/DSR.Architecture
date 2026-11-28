using Dsr.Architecture.Domain.Aggregates;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Concurrency;

/// <summary>
/// Defines a strategy for resolving concurrency conflicts.
/// Implementations can choose different approaches: fail-fast, merge, last-write-wins, etc.
/// </summary>
public interface IConcurrencyStrategy
{
    /// <summary>
    /// Resolves a concurrency conflict between the current and proposed entity states.
    /// </summary>
    /// <typeparam name="TId">The type of the entity identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <param name="current">The current state of the entity from the database.</param>
    /// <param name="proposed">The proposed state of the entity being saved.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    /// <exception cref="ConcurrencyConflictException">Thrown when the conflict cannot be resolved.</exception>
    Task ResolveConflictAsync<TId, TAggregate>(
        TAggregate current,
        TAggregate proposed,
        CancellationToken cancellationToken = default)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;
}
