using System.Collections.Concurrent;
using System.Threading.Channels;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Infrastructure.EDA.InMemory;

/// <summary>
/// In-process broker that backs <see cref="InMemoryPublisher"/> and the
/// in-memory consumer host. One unbounded <see cref="Channel{T}"/> per
/// topic, created on first access. Carries the canonical transport
/// <see cref="EventEnvelope"/> (binary body + headers) — never a typed
/// envelope. Intended for unit and integration tests; never use in
/// production.
/// </summary>
public sealed class InMemoryBroker
{
    private readonly ConcurrentDictionary<string, Channel<EventEnvelope>> _channels =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Returns the writer for <paramref name="topic"/>. The channel is
    /// created on first access. Multiple writers and readers are
    /// supported concurrently.
    /// </summary>
    public ChannelWriter<EventEnvelope> WriterFor(string topic)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topic);
        return GetOrCreate(topic).Writer;
    }

    /// <summary>
    /// Returns the reader for <paramref name="topic"/>. The channel is
    /// created on first access. Multiple readers split messages
    /// (round-robin per Channel semantics).
    /// </summary>
    public ChannelReader<EventEnvelope> ReaderFor(string topic)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topic);
        return GetOrCreate(topic).Reader;
    }

    /// <summary>Snapshot of topics that have ever been published or read.</summary>
    public IReadOnlyCollection<string> KnownTopics => [.. _channels.Keys];

    private Channel<EventEnvelope> GetOrCreate(string topic)
        => _channels.GetOrAdd(topic, _ =>
            Channel.CreateUnbounded<EventEnvelope>(
                new UnboundedChannelOptions
                {
                    SingleWriter = false,
                    SingleReader = false,
                }));
}
