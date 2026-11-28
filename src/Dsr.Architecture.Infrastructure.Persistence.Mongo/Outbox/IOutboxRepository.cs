using Dsr.Architecture.Result;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Outbox;

/// <summary>
/// Defines the repository interface for outbox message persistence.
/// </summary>
public interface IOutboxRepository
{
    /// <summary>
    /// Adds a new message to the outbox.
    /// </summary>
    Task<Outcome> AddAsync(
        OutboxMessage message,
        IClientSessionHandle? session = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves pending outbox messages for processing.
    /// </summary>
    Task<Outcome<IReadOnlyList<OutboxMessage>>> GetPendingAsync(
        int maxCount,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a message as completed.
    /// </summary>
    Task<Outcome> MarkCompletedAsync(ObjectId messageId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a message as failed with an error message and schedules its next retry.
    /// </summary>
    Task<Outcome> MarkFailedAsync(
        ObjectId messageId,
        string error,
        DateTime scheduledAt,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves a message to the dead letter queue after exceeding retry attempts.
    /// </summary>
    Task<Outcome> MarkDeadLetterAsync(ObjectId messageId, string error, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes processed messages older than the specified date.
    /// </summary>
    Task<Outcome<int>> DeleteProcessedAsync(DateTime olderThan, CancellationToken cancellationToken = default);
}
