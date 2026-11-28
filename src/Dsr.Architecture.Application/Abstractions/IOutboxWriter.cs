using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Transactional sink for domain/integration events. Implementations persist
/// envelopes to the outbox table on the *current* <c>ITransactionalUnitOfWork</c>
/// session, never to an external broker. No network I/O. No threads.
/// </summary>
/// <remarks>
/// Critical fix #1: the outbox writer is the ONLY surface invoked inside a
/// transaction. External publication is the job of
/// <see cref="IEventPublisher"/>, which runs post-commit (outbox relay).
/// </remarks>
public interface IOutboxWriter
{
    Task WriteAsync(
        IReadOnlyCollection<IDomainEvent> events,
        CancellationToken cancellationToken = default);
}
