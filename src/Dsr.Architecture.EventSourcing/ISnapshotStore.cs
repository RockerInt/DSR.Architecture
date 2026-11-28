namespace Dsr.Architecture.Domain.EventSourcing;

/// <summary>
/// Defines a contract for a snapshot store, which is responsible for saving and retrieving snapshots of aggregate state in an event-sourced system. 
/// A snapshot represents the state of an aggregate at a specific point in time, allowing for faster reconstruction of the aggregate by avoiding the need to replay the entire event history. 
/// The snapshot store provides methods for saving a snapshot for a given aggregate ID and retrieving the latest snapshot for an aggregate, if it exists.
/// </summary>
/// <typeparam name="T"></typeparam>
public interface ISnapshotStore<T>
{
    /// <summary>
    /// Saves a snapshot of the aggregate state for a given aggregate ID. This method takes the aggregate ID and the snapshot data to be persisted,
    /// allowing the snapshot store to save the state of the aggregate at a specific point in time. 
    /// The snapshot can then be used to quickly reconstruct the aggregate's state without needing to replay all events from the beginning of the event history. 
    /// The implementation of this method should ensure that the snapshot is stored in a way that allows for 
    /// efficient retrieval and management of snapshots, such as using a database or file system. 
    /// Additionally, the method should handle any necessary serialization of the snapshot data to ensure it can be stored and retrieved correctly.
    /// </summary>
    /// <param name="aggregateId"></param>
    /// <param name="snapshot"></param>
    /// <returns></returns>
    Task SaveSnapshotAsync(Guid aggregateId, T snapshot);
    /// <summary>
    /// Retrieves the latest snapshot for a given aggregate ID. This method takes the aggregate ID as input and returns the most recent snapshot associated with that aggregate, if it exists.
    /// If a snapshot is found for the specified aggregate ID, it is returned to the caller, allowing for faster reconstruction of the aggregate's state. 
    /// If no snapshot exists for the given aggregate ID, the method should return null or an appropriate indication that no snapshot is available. 
    /// The implementation of this method should ensure efficient retrieval of snapshots, such as querying a database or file system where snapshots are stored. 
    /// Additionally, the method should handle any necessary deserialization of the snapshot data to ensure it can be returned in the correct format for use in reconstructing the aggregate's state.
    /// </summary>
    /// <param name="aggregateId"></param>
    /// <returns></returns>
    Task<T?> GetSnapshotAsync(Guid aggregateId);
}