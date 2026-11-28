using System.Collections.Concurrent;

namespace Dsr.Architecture.Eda.Tests.Infrastructure;

/// <summary>
/// In-memory V3 idempotency store for testing the <c>IdempotencyBehavior</c>
/// pipeline. Atomic reserve-or-observe via <see cref="ConcurrentDictionary{TKey,TValue}"/>.
/// No durability. Thread-safe.
/// </summary>
internal sealed class InMemoryIdempotencyStore : IIdempotencyStore
{
    private readonly ConcurrentDictionary<string, IResult> _committed = new();

    public int Count => _committed.Count;

    public bool ContainsKey(string key) => _committed.ContainsKey(key);

    public Task<IIdempotencyReservation> TryBeginAsync(
        string key,
        TimeSpan? ttl,
        CancellationToken cancellationToken = default)
    {
        if (_committed.TryGetValue(key, out var existing))
        {
            return Task.FromResult<IIdempotencyReservation>(
                new Reservation(this, key, isOwner: false, existing: existing));
        }

        return Task.FromResult<IIdempotencyReservation>(
            new Reservation(this, key, isOwner: true, existing: null));
    }

    private sealed class Reservation : IIdempotencyReservation
    {
        private readonly InMemoryIdempotencyStore _store;
        private bool _disposed;

        public Reservation(InMemoryIdempotencyStore store, string key, bool isOwner, IResult? existing)
        {
            _store   = store;
            Key      = key;
            IsOwner  = isOwner;
            Existing = existing;
        }

        public string Key { get; }
        public bool IsOwner { get; }
        public IResult? Existing { get; }

        public Task CompleteAsync(IResult result, CancellationToken cancellationToken = default)
        {
            _store._committed[Key] = result;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            _disposed = true;
            return ValueTask.CompletedTask;
        }

        public bool Disposed => _disposed;
    }
}
