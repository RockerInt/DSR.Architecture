using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Dsr.Architecture.Application.Abstractions;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Idempotency;

/// <summary>
/// Reference <see cref="IIdempotencyStore"/>. Reservations are backed
/// by an in-process <see cref="ConcurrentDictionary{TKey, TValue}"/>.
/// The completed <see cref="IResult"/> is retained by reference for
/// replay.
/// </summary>
public sealed class OutcomeIdempotencyStore : IIdempotencyStore
{
    private readonly ConcurrentDictionary<string, StoredEntry> _entries = new();
    private readonly TimeProvider _timeProvider;

    public OutcomeIdempotencyStore(TimeProvider? timeProvider = null)
        => _timeProvider = timeProvider ?? TimeProvider.System;

    public Task<IIdempotencyReservation> TryBeginAsync(
        string key,
        TimeSpan? ttl,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        cancellationToken.ThrowIfCancellationRequested();

        var now = _timeProvider.GetUtcNow();

        if (_entries.TryGetValue(key, out var existing))
        {
            if (existing.ExpiresAt <= now)
            {
                _entries.TryRemove(new KeyValuePair<string, StoredEntry>(key, existing));
            }
            else if (existing.Completed && existing.Result is not null)
            {
                return Task.FromResult<IIdempotencyReservation>(
                    new Reservation(key, isOwner: false, existing: existing.Result, store: this));
            }
            else
            {
                return Task.FromResult<IIdempotencyReservation>(
                    new Reservation(key, isOwner: false, existing: null, store: this));
            }
        }

        var expiresAt = now + (ttl ?? TimeSpan.FromHours(1));
        var placeholder = new StoredEntry(Completed: false, Result: null, ExpiresAt: expiresAt);
        if (_entries.TryAdd(key, placeholder))
            return Task.FromResult<IIdempotencyReservation>(
                new Reservation(key, isOwner: true, existing: null, store: this));

        return Task.FromResult<IIdempotencyReservation>(
            new Reservation(key, isOwner: false, existing: null, store: this));
    }

    private void Complete(string key, IResult result)
    {
        var now = _timeProvider.GetUtcNow();
        _entries.AddOrUpdate(
            key,
            addValueFactory: _ => new StoredEntry(true, result, now + TimeSpan.FromHours(1)),
            updateValueFactory: (_, existing) => existing with { Completed = true, Result = result });
    }

    private void Release(string key)
    {
        _entries.TryGetValue(key, out var existing);
        if (existing is { Completed: false })
            _entries.TryRemove(new KeyValuePair<string, StoredEntry>(key, existing));
    }

    /// <summary>
    /// Serializes <paramref name="result"/> via
    /// <see cref="OutcomeJsonSerializerContext"/> when the runtime type is
    /// known, otherwise falls back to reflection-based STJ.
    /// </summary>
    public static byte[] Serialize(IResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var type = result.GetType();
        var info = (JsonTypeInfo?)OutcomeJsonSerializerContext.Default.GetTypeInfo(type);
        return info is not null
            ? JsonSerializer.SerializeToUtf8Bytes(result, info)
            : JsonSerializer.SerializeToUtf8Bytes(result, type);
    }

    private readonly record struct StoredEntry(bool Completed, IResult? Result, DateTimeOffset ExpiresAt);

    private sealed class Reservation : IIdempotencyReservation
    {
        private readonly OutcomeIdempotencyStore _store;
        private bool _disposed;

        public Reservation(string key, bool isOwner, IResult? existing, OutcomeIdempotencyStore store)
        {
            Key      = key;
            IsOwner  = isOwner;
            Existing = existing;
            _store   = store;
        }

        public string   Key      { get; }
        public bool     IsOwner  { get; }
        public IResult? Existing { get; }

        public Task CompleteAsync(IResult result, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsOwner)
                throw new InvalidOperationException("Only the owner reservation may complete.");
            _store.Complete(Key, result);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            if (_disposed) return ValueTask.CompletedTask;
            _disposed = true;
            if (IsOwner) _store.Release(Key);
            return ValueTask.CompletedTask;
        }
    }
}
