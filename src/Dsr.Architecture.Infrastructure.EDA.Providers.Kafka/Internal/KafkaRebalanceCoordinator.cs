using System.Collections.Concurrent;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Internal;

/// <summary>
/// Owns the per-<see cref="TopicPartition"/> <see cref="CancellationTokenSource"/>
/// map that lets the consumer host cancel an in-flight envelope when its
/// partition is revoked or lost (§6 of <c>KafkaPlan2.md</c>). Trivial callbacks
/// only — no pipeline invocation (I4).
/// </summary>
internal sealed partial class KafkaRebalanceCoordinator
{
    private readonly ILogger<KafkaRebalanceCoordinator> _logger;
    private readonly ConcurrentDictionary<TopicPartition, CancellationTokenSource> _inFlight = new();

    public KafkaRebalanceCoordinator(ILogger<KafkaRebalanceCoordinator> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    /// <summary>
    /// Creates a linked CTS covering the supplied host cancellation token AND
    /// a per-<paramref name="partition"/> cancellation source that
    /// <see cref="CancelInFlight"/> can trip on a rebalance.
    /// </summary>
    public CancellationTokenSource CreateLinkedCts(TopicPartition partition, CancellationToken hostToken)
    {
        ArgumentNullException.ThrowIfNull(partition);

        var perPartition = new CancellationTokenSource();
        _inFlight[partition] = perPartition;
        return CancellationTokenSource.CreateLinkedTokenSource(hostToken, perPartition.Token);
    }

    /// <summary>Clears the in-flight CTS for a partition after processing completes.</summary>
    public void ClearInFlight(TopicPartition partition)
    {
        if (_inFlight.TryRemove(partition, out var cts))
        {
            try { cts.Dispose(); } catch (ObjectDisposedException) { /* benign */ }
        }
    }

    /// <summary>Cancels in-flight CTS for each partition in <paramref name="partitions"/>. Safe to call concurrently with poll loop.</summary>
    public void CancelInFlight(IEnumerable<TopicPartition> partitions)
    {
        ArgumentNullException.ThrowIfNull(partitions);

        foreach (var tp in partitions)
        {
            if (_inFlight.TryGetValue(tp, out var cts))
            {
                try { cts.Cancel(); }
                catch (ObjectDisposedException) { /* benign — already disposed */ }
            }
        }
    }

    /// <summary>
    /// §6.2 handler. Logs assignment and returns it unchanged (broker uses
    /// committed offsets — restart from committed matches at-least-once and
    /// avoids skipping). Clears stale per-partition CTS entries for
    /// partitions NOT in the new assignment.
    /// </summary>
    public IEnumerable<TopicPartitionOffset> OnAssigned(
        IConsumer<byte[], byte[]> _,
        List<TopicPartition> assignment,
        string busName)
    {
        ArgumentNullException.ThrowIfNull(assignment);

        LogPartitionsAssigned(_logger, busName, FormatPartitions(assignment));

        var keep = new HashSet<TopicPartition>(assignment);
        foreach (var tp in _inFlight.Keys)
        {
            if (!keep.Contains(tp))
            {
                ClearInFlight(tp);
            }
        }

        return assignment.Select(tp => new TopicPartitionOffset(tp, Offset.Unset));
    }

    /// <summary>
    /// §6.3 handler. Commits the supplied revoked offsets synchronously then
    /// cancels the per-partition CTS so the in-flight envelope unwinds
    /// before the driver releases the partitions.
    /// </summary>
    public void OnRevoked(
        IConsumer<byte[], byte[]> consumer,
        List<TopicPartitionOffset> revoked,
        string busName)
    {
        ArgumentNullException.ThrowIfNull(consumer);
        ArgumentNullException.ThrowIfNull(revoked);

        LogPartitionsRevoked(_logger, busName, FormatPartitions(revoked.Select(r => r.TopicPartition)));

        if (revoked.Count > 0)
        {
            try
            {
                consumer.Commit(revoked);
            }
            catch (KafkaException ex)
            {
                LogRevokeCommitFailed(_logger, ex, busName);
            }
        }

        CancelInFlight(revoked.Select(r => r.TopicPartition));
    }

    /// <summary>§6.4 handler. Do NOT commit — the broker has already reassigned. Cancel in-flight and rely on Inbox dedup (I3).</summary>
    public void OnLost(
        IConsumer<byte[], byte[]> _,
        List<TopicPartitionOffset> lost,
        string busName)
    {
        ArgumentNullException.ThrowIfNull(lost);

        LogPartitionsLost(_logger, busName, FormatPartitions(lost.Select(r => r.TopicPartition)));
        CancelInFlight(lost.Select(r => r.TopicPartition));
    }

    private static string FormatPartitions(IEnumerable<TopicPartition> partitions)
    {
        var list = partitions.Select(tp => $"{tp.Topic}[{tp.Partition.Value}]");
        return string.Join(',', list);
    }

    [LoggerMessage(EventId = 305, Level = LogLevel.Information,
        Message = "Kafka[{bus}] partitions assigned: {partitions}")]
    private static partial void LogPartitionsAssigned(ILogger logger, string bus, string partitions);

    [LoggerMessage(EventId = 306, Level = LogLevel.Information,
        Message = "Kafka[{bus}] partitions revoked: {partitions}")]
    private static partial void LogPartitionsRevoked(ILogger logger, string bus, string partitions);

    [LoggerMessage(EventId = 307, Level = LogLevel.Warning,
        Message = "Kafka[{bus}] revoke commit failed")]
    private static partial void LogRevokeCommitFailed(ILogger logger, Exception exception, string bus);

    [LoggerMessage(EventId = 308, Level = LogLevel.Warning,
        Message = "Kafka[{bus}] partitions lost: {partitions}")]
    private static partial void LogPartitionsLost(ILogger logger, string bus, string partitions);
}
