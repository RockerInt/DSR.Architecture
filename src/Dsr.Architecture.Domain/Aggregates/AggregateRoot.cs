using Dsr.Architecture.Result;
using Dsr.Architecture.Result.Validation;
using Dsr.Architecture.Domain.Entities;
using Dsr.Architecture.Domain.Events;

namespace Dsr.Architecture.Domain.Aggregates;

/// <summary>
/// Root of an aggregate in the domain model. Responsible for invariant
/// preservation, domain-event collection, optimistic concurrency versioning,
/// and applicative validation via <see cref="ValidationCollector"/>.
/// </summary>
public abstract class AggregateRoot<TId>(TId id) : Entity<TId>(id), IAggregateRoot<TId>
    where TId : IEquatable<TId>, IComparable<TId>
{
    private readonly List<IDomainEvent> _domainEvents = [];

    /// <summary>
    /// Monotonic version for optimistic concurrency. Incremented via
    /// <see cref="IncrementVersion"/>.
    /// </summary>
    public int Version { get; protected set; }

    /// <summary>Read-only view over the pending domain events.</summary>
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    /// <summary>
    /// Applicative validation collector. Accumulates catalog-backed
    /// <see cref="Error"/> records; command methods project it to the
    /// terminal <see cref="Outcome"/> via
    /// <see cref="ValidationCollector.ToOutcome{T}(T, string)"/> or
    /// <see cref="ValidationCollector.ToOutcome(string)"/>.
    /// </summary>
    public ValidationCollector Validator { get; private set; } = new();

    /// <summary>
    /// Builds a non-generic <see cref="Outcome"/> from the accumulated
    /// validation errors — success iff no errors have been recorded.
    /// </summary>
    public Outcome Validate() => Validator.ToOutcome();

    /// <summary>Records a domain event for later dispatch by the outbox pipeline.</summary>
    public void AddDomainEvent(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

    /// <summary>Clears the pending domain events — called after successful dispatch.</summary>
    public void ClearDomainEvents() => _domainEvents.Clear();

    /// <summary>Increments the concurrency version.</summary>
    protected void IncrementVersion() => Version++;
}
