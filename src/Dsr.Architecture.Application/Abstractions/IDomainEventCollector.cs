using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Application.Abstractions;

/// <summary>
/// Scoped-lifetime collector. Repositories push raised events here; the
/// pipeline reads and clears.
/// </summary>
public interface IDomainEventCollector
{
    void Collect(IDomainEvent domainEvent);
    IReadOnlyCollection<IDomainEvent> Pending { get; }
    void Clear();
}
