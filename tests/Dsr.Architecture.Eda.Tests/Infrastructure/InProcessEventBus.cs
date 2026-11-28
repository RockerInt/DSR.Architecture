using System.Collections.Concurrent;

// Disambiguate: the test bus fulfills the DOMAIN-layer dispatcher contract
// (IEnumerable<IDomainEvent>). The V3 Application.Abstractions version is
// outbox-only and deliberately differs.
using IDomainEventDispatcher = Dsr.Architecture.Domain.Events.IDomainEventDispatcher;

namespace Dsr.Architecture.Eda.Tests.Infrastructure;

/// <summary>
/// In-process event bus for EDA testing. No broker dependency.
/// Tracks dispatched events, delivery counts, and supports handler registration
/// with optional failure injection.
/// </summary>
internal sealed class InProcessEventBus : IDomainEventDispatcher
{
    private readonly ConcurrentDictionary<string, List<Func<IDomainEvent, CancellationToken, Task>>> _handlers = new();
    private readonly ConcurrentBag<IDomainEvent> _dispatched = [];
    private readonly ConcurrentDictionary<Guid, int> _deliveryCount = new();

    public IReadOnlyList<IDomainEvent> DispatchedEvents => [.. _dispatched];

    public int GetDeliveryCount(Guid eventId) =>
        _deliveryCount.GetValueOrDefault(eventId, 0);

    public void Subscribe<TEvent>(Func<TEvent, CancellationToken, Task> handler)
        where TEvent : IDomainEvent
    {
        var key = typeof(TEvent).Name;
        var wrapper = (IDomainEvent e, CancellationToken ct) => handler((TEvent)e, ct);
        _handlers.AddOrUpdate(key, _ => [wrapper], (_, list) => { list.Add(wrapper); return list; });
    }

    public async Task DispatchAsync(
        IEnumerable<IDomainEvent> events,
        CancellationToken cancellationToken = default)
    {
        foreach (var @event in events)
        {
            _dispatched.Add(@event);
            _deliveryCount.AddOrUpdate(@event.EventId, 1, (_, count) => count + 1);

            if (_handlers.TryGetValue(@event.EventType, out var handlers))
            {
                foreach (var handler in handlers)
                {
                    await handler(@event, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    public void Clear()
    {
        _handlers.Clear();
        _dispatched.Clear();
        _deliveryCount.Clear();
    }
}
