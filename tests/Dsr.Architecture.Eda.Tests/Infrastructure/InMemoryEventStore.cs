using System.Collections.Concurrent;
using Dsr.Architecture.Domain.EventSourcing;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Eda.Tests.Infrastructure;

/// <summary>
/// In-memory event store for testing event sourcing patterns without a real store.
/// Supports optimistic concurrency via expected version checks.
/// </summary>
internal sealed class InMemoryEventStore : IEventStore
{
    private readonly ConcurrentDictionary<Guid, List<IDomainEvent>> _streams = new();
    private readonly ConcurrentDictionary<Guid, int> _versions = new();
    private readonly object _lock = new();

    public int GetStreamVersion(Guid aggregateId) =>
        _versions.GetValueOrDefault(aggregateId, 0);

    public Task<Outcome<IReadOnlyCollection<IDomainEvent>>> LoadAsync(
        Guid aggregateId,
        CancellationToken cancellationToken = default)
    {
        if (_streams.TryGetValue(aggregateId, out var events))
        {
            IReadOnlyCollection<IDomainEvent> snapshot;
            lock (_lock)
            {
                snapshot = events.ToList().AsReadOnly();
            }
            return Task.FromResult(Outcome<IReadOnlyCollection<IDomainEvent>>.Success(snapshot));
        }

        return Task.FromResult(
            Outcome<IReadOnlyCollection<IDomainEvent>>.Success(
                Array.Empty<IDomainEvent>()));
    }

    public Task<Outcome> AppendAsync(
        Guid aggregateId,
        IEnumerable<IDomainEvent> events,
        int expectedVersion,
        CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var currentVersion = _versions.GetValueOrDefault(aggregateId, 0);
            if (currentVersion != expectedVersion)
            {
                return Task.FromResult(
                    Outcome.Failure(new Error(
                        ErrorCatalog.PersistenceConcurrency,
                        ErrorCategory.Concurrency,
                        $"Concurrency conflict: expected version {expectedVersion}, actual {currentVersion}")));
            }

            var eventList = events.ToList();
            _streams.AddOrUpdate(
                aggregateId,
                eventList,
                (_, existing) => { existing.AddRange(eventList); return existing; });

            _versions[aggregateId] = currentVersion + eventList.Count;

            return Task.FromResult(Outcome.Success());
        }
    }
}
