using System.Diagnostics.CodeAnalysis;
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
    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Public surface: renaming or reshaping this member is an L3 break (CLAUDE.md §B, §C.3). Existing instance only; new code is still checked.")]
    Task<Outcome> MarkFailedAsync(
        ObjectId messageId,
        string error,
        DateTime scheduledAt,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves a message to the dead letter queue after exceeding retry attempts.
    /// </summary>
    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Public surface: renaming or reshaping this member is an L3 break (CLAUDE.md §B, §C.3). Existing instance only; new code is still checked.")]
    Task<Outcome> MarkDeadLetterAsync(ObjectId messageId, string error, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes processed messages older than the specified date.
    /// </summary>
    Task<Outcome<int>> DeleteProcessedAsync(DateTime olderThan, CancellationToken cancellationToken = default);
}
