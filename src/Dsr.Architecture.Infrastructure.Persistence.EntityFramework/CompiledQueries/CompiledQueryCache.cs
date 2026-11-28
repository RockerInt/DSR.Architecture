using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;

/// <summary>
/// Snapshot of <see cref="CompiledQueryCache"/> runtime statistics.
/// </summary>
public sealed record CacheStats(
    long TotalHits,
    long TotalMisses,
    long TotalEvictions,
    int EntryCount);

/// <summary>
/// Implements a cache for compiled queries. Thread-safe for concurrent access.
///
/// Two modes: ConcurrentDictionary (default, unbounded) or IMemoryCache-backed (bounded).
/// The DI layer decides which backing to use via the constructor overload.
/// </summary>
public sealed class CompiledQueryCache
{
    private readonly ConcurrentDictionary<string, Delegate>? _dictionary;
    private readonly Func<string, Func<Delegate>, Delegate>? _getOrAddFn;
    private readonly Func<string, (bool, Delegate?)>? _tryGetFn;

    private long _hits;
    private long _misses;
    private long _evictions;

    /// <summary>
    /// Creates a cache backed by an unbounded ConcurrentDictionary (default).
    /// </summary>
    public CompiledQueryCache()
    {
        _dictionary = new ConcurrentDictionary<string, Delegate>();
    }

    /// <summary>
    /// Creates a cache that delegates to an external implementation.
    /// </summary>
    internal CompiledQueryCache(
        Func<string, Func<Delegate>, Delegate> getOrAdd,
        Func<string, (bool, Delegate?)> tryGet)
    {
        _getOrAddFn = getOrAdd;
        _tryGetFn = tryGet;
    }

    /// <summary>
    /// Attempts to retrieve a compiled query without side effects.
    /// Returns true if found, false otherwise.
    /// </summary>
    public bool TryGet(string key, out Delegate? compiled)
    {
        if (_tryGetFn != null)
        {
            var (found, value) = _tryGetFn(key);
            compiled = value;
            if (found) Interlocked.Increment(ref _hits);
            else Interlocked.Increment(ref _misses);
            return found;
        }

        var result = _dictionary!.TryGetValue(key, out compiled);
        if (result) Interlocked.Increment(ref _hits);
        else Interlocked.Increment(ref _misses);
        return result;
    }

    /// <summary>
    /// Gets a compiled query or creates one via factory.
    /// </summary>
    public Delegate GetOrAdd(string key, Func<Delegate> factory)
    {
        if (_getOrAddFn != null)
            return _getOrAddFn(key, factory);

        // V12 Fix #6: Use factory-invoked flag instead of racey Count comparison
        bool factoryInvoked = false;
        var result = _dictionary!.GetOrAdd(key, _ =>
        {
            factoryInvoked = true;
            return factory();
        });

        if (factoryInvoked)
            Interlocked.Increment(ref _misses);
        else
            Interlocked.Increment(ref _hits);

        return result;
    }

    /// <summary>
    /// V14: Typed overload that ensures compile-time type safety of cached delegates.
    /// </summary>
    public Func<DbContext, TResult> GetOrAdd<TResult>(
        string key,
        Func<Func<DbContext, TResult>> factory)
    {
        var del = GetOrAdd(key, () => (Delegate)factory());
        return (Func<DbContext, TResult>)del;
    }

    /// <summary>
    /// V14: Typed overload for async compiled queries.
    /// </summary>
    public Func<DbContext, IAsyncEnumerable<TResult>> GetOrAddAsync<TResult>(
        string key,
        Func<Func<DbContext, IAsyncEnumerable<TResult>>> factory)
    {
        var del = GetOrAdd(key, () => (Delegate)factory());
        return (Func<DbContext, IAsyncEnumerable<TResult>>)del;
    }

    /// <summary>
    /// Records an eviction from a bounded external cache implementation.
    /// Call this from <see cref="BoundedCompiledQueryCache"/> post-eviction callbacks.
    /// </summary>
    internal void RecordEviction() => Interlocked.Increment(ref _evictions);

    /// <summary>
    /// Returns a snapshot of cache statistics for observability and verification jobs.
    /// </summary>
    public CacheStats GetStats() => new(
        TotalHits: Interlocked.Read(ref _hits),
        TotalMisses: Interlocked.Read(ref _misses),
        TotalEvictions: Interlocked.Read(ref _evictions),
        EntryCount: _dictionary?.Count ?? 0);
}
