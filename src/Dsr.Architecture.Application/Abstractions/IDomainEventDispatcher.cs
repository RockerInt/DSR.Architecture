using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Dispatches collected domain events into the transactional outbox ONLY.
/// No external publish. No broker call. No HTTP. No scheduler.
/// </summary>
public interface IDomainEventDispatcher
{
    Task DispatchAsync(
        IReadOnlyCollection<IDomainEvent> events,
        CancellationToken cancellationToken = default);
}
