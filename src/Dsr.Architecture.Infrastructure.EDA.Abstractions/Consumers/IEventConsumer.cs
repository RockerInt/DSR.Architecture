using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;

/// <summary>
/// Handles a single integration event type. Implementers MUST be idempotent.
/// </summary>
/// <typeparam name="TEvent">The integration event type this consumer handles.</typeparam>
public interface IEventConsumer<TEvent>
    where TEvent : IIntegrationEvent
{
    Task<Outcome> HandleAsync(
        EventEnvelope<TEvent> envelope,
        ConsumerContext context,
        CancellationToken cancellationToken);
}
