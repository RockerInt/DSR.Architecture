using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;

/// <summary>
/// Application-facing publish API. The single supported entry point for
/// emitting integration events; routes through validation, envelope
/// construction, and the outbox before reaching any transport.
/// </summary>
public interface IEventBus
{
    Task<Outcome> PublishAsync<TEvent>(
        TEvent integrationEvent,
        PublishOptions? options = null,
        CancellationToken cancellationToken = default)
        where TEvent : IIntegrationEvent;

    Task<Outcome> PublishBatchAsync<TEvent>(
        IReadOnlyCollection<TEvent> integrationEvents,
        PublishOptions? options = null,
        CancellationToken cancellationToken = default)
        where TEvent : IIntegrationEvent;
}
