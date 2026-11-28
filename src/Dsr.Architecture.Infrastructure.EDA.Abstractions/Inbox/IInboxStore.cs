using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Inbox;

/// <summary>
/// Receiver-side deduplication store. Composes with at-least-once transport
/// delivery to provide effective exactly-once handler invocation per
/// (consumer, messageId) pair.
/// </summary>
public interface IInboxStore
{
    Task<Outcome<bool>> TryRecordProcessedAsync(
        Guid messageId,
        string consumerName,
        CancellationToken cancellationToken = default);

    Task<Outcome<int>> PurgeOlderThanAsync(
        DateTime olderThanUtc,
        CancellationToken cancellationToken = default);
}
