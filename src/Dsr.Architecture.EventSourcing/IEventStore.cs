using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Domain.EventSourcing;

/// <summary>
/// Defines a contract for an event store, which is responsible for persisting and retrieving domain events for aggregates. 
/// The event store allows loading the event history of an aggregate and appending new events to it, 
/// ensuring consistency through optimistic concurrency control.
/// </summary>
public interface IEventStore
{
    /// <summary>
    /// Loads the event history for a given aggregate ID. This method retrieves all events associated with the specified aggregate,
    /// allowing the reconstruction of the aggregate's state by replaying these events. 
    /// The result includes a collection of domain events or an error if the loading process fails, 
    /// such as when the aggregate does not exist or there is a database issue.
    /// </summary>
    /// <param name="aggregateId"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    Task<Outcome<IReadOnlyCollection<IDomainEvent>>> LoadAsync(
        Guid aggregateId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Appends new events to the event store for a given aggregate ID. This method takes a collection of domain events to be persisted,
    /// along with the expected version of the aggregate to ensure optimistic concurrency control.
    /// If the expected version does not match the current version of the aggregate in the event store, 
    /// the append operation will fail, preventing concurrent modifications and ensuring data integrity. 
    /// The result indicates the success or failure of the append operation, allowing the caller to 
    /// handle any concurrency conflicts or other issues that may arise during the event persistence process.
    /// </summary>
    /// <param name="aggregateId"></param>
    /// <param name="events"></param>
    /// <param name="expectedVersion"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    Task<Outcome> AppendAsync(
        Guid aggregateId,
        IEnumerable<IDomainEvent> events,
        int expectedVersion,
        CancellationToken cancellationToken = default);
}