using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;

/// <summary>
/// Transport-facing publish API. Implemented by provider packages
/// (Kafka, RabbitMQ, In-Memory, …).
/// </summary>
public interface IEventPublisher
{
    Task<Outcome> PublishAsync(
        EventEnvelope envelope,
        CancellationToken cancellationToken = default);

    Task<Outcome> PublishBatchAsync(
        IReadOnlyCollection<EventEnvelope> envelopes,
        CancellationToken cancellationToken = default);
}
