using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Persistence.Abstractions;

/// <summary>
/// Defines a repository interface for event-sourced aggregates.
/// </summary>
/// <typeparam name="T"></typeparam>
/// <typeparam name="TId"></typeparam>
public interface IEventSourcedRepository<T, TId>
    where T : AggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    /// <summary>
    /// Loads an aggregate from the event store by its identifier.
    /// </summary>
    Task<Outcome<T>> LoadAsync(
        TId aggregateId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves an aggregate to the event store, along with its uncommitted events.
    /// </summary>
    /// <remarks>
    /// The <paramref name="expectedVersion"/> parameter is used for optimistic concurrency control.
    /// If the version does not match the current version in the store, the operation fails.
    /// </remarks>
    Task<Outcome> SaveAsync(
        T aggregate,
        int expectedVersion,
        CancellationToken cancellationToken = default);
}
