using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Post-commit, async publisher. NEVER invoked inside a transaction.
/// Implemented by the EDA outbox relay (Kafka / in-memory / etc.).
/// </summary>
/// <remarks>
/// The Application layer does not call this directly. It is surfaced here so
/// Infrastructure hosts can bind a single contract. Enforcement: analyzer
/// DSR0005 forbids <see cref="IEventPublisher"/> usage inside any type
/// decorated as a pipeline behavior or called from
/// <c>IDomainEventDispatcher</c>.
/// </remarks>
public interface IEventPublisher
{
    Task PublishAsync(
        IIntegrationEvent integrationEvent,
        CancellationToken cancellationToken = default);
}
