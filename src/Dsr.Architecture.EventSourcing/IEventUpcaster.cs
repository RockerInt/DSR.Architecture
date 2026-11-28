using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Domain.EventSourcing;

/// <summary>
/// Defines a contract for an event upcaster, which is responsible for transforming older versions of events into their current versions. 
/// This is particularly useful in event sourcing scenarios where the structure of events may evolve over time. 
/// An event upcaster allows the system to maintain compatibility with older events while still being able to process them using the latest event definitions. 
/// The upcaster should implement logic to identify the version of an event and perform the necessary transformations to convert it to the current version, 
/// ensuring that the event can be properly handled by the system's event processing mechanisms.
/// </summary>
public interface IEventUpcaster
{   
    /// <summary>
    /// Upcasts an event to its current version. This method takes an event as input and returns the upcasted event, 
    /// which may be the same as the input event if it is already in the current version, or a new event instance if it has been transformed. 
    /// The upcaster should implement the necessary logic to determine the version of the input event and perform any required 
    /// transformations to ensure that the output event is compatible with the current event definitions used by the system. 
    /// This allows the system to handle events that were created with older versions of the event schema without losing any information or functionality.
    /// </summary>
    /// <param name="oldEvent"></param>
    /// <returns></returns>
    IDomainEvent Upcast(IDomainEvent oldEvent);
}