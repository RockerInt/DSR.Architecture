using Dsr.Architecture.Domain.Aggregates;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Concurrency;

/// <summary>
/// A fail-fast concurrency strategy that immediately throws an exception on conflict.
/// This is the default strategy and is appropriate for most scenarios where
/// optimistic concurrency should be strictly enforced.
/// </summary>
public class FailFastConcurrencyStrategy : IConcurrencyStrategy
{
    /// <summary>
    /// Resolves a concurrency conflict by throwing a ConcurrencyConflictException.
    /// This strategy does not attempt to merge or resolve conflicts automatically.
    /// </summary>
    /// <typeparam name="TId">The type of the entity identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <param name="current">The current state of the entity from the database.</param>
    /// <param name="proposed">The proposed state of the entity being saved.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>This method always throws and never completes successfully.</returns>
    /// <exception cref="ConcurrencyConflictException">Always thrown to indicate the concurrency conflict.</exception>
    public Task ResolveConflictAsync<TId, TAggregate>(
        TAggregate current,
        TAggregate proposed,
        CancellationToken cancellationToken = default)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        throw new ConcurrencyConflictException(
            $"Concurrency conflict detected for {typeof(TAggregate).Name} with ID {current.Id}. " +
            "The entity was modified by another process. Please reload and retry.",
            current.Id,
            typeof(TAggregate));
    }
}
