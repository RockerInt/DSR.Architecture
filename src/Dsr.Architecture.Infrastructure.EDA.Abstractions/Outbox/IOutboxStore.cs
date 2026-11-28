using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;

/// <summary>
/// Co-transactional outbox store. The contract is the basis of the
/// at-least-once delivery guarantee: producer-side enqueue commits with
/// the aggregate write, and the dispatcher leases-then-acks under crash-safe
/// semantics. Implementations are provider-specific (EF / Mongo / Dapper /
/// in-memory) but the contract is identical.
/// </summary>
public interface IOutboxStore
{
    Task<Outcome> EnqueueAsync(
        EventEnvelope envelope,
        CancellationToken cancellationToken = default);

    Task<Outcome<IReadOnlyList<OutboxRecord>>> LeasePendingAsync(
        int batchSize,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default);

    Task<Outcome> MarkSentAsync(
        Guid messageId,
        CancellationToken cancellationToken = default);

    Task<Outcome> MarkFailedAsync(
        Guid messageId,
        string errorMessage,
        DateTime nextAttemptAtUtc,
        CancellationToken cancellationToken = default);

    Task<Outcome> MoveToDeadLetterAsync(
        Guid messageId,
        string errorMessage,
        CancellationToken cancellationToken = default);

    Task<Outcome<int>> PurgeProcessedAsync(
        DateTime olderThanUtc,
        CancellationToken cancellationToken = default);
}
