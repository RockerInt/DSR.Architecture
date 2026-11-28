namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Outbox;

/// <summary>
/// Represents the processing status of an outbox message.
/// </summary>
public enum OutboxMessageStatus
{
    /// <summary>
    /// The message is pending processing.
    /// </summary>
    Pending = 0,

    /// <summary>
    /// The message is currently being processed.
    /// </summary>
    InProgress = 1,

    /// <summary>
    /// The message was successfully processed.
    /// </summary>
    Completed = 2,

    /// <summary>
    /// The message processing failed.
    /// </summary>
    Failed = 3,

    /// <summary>
    /// The message exceeded retry attempts and moved to dead letter.
    /// </summary>
    DeadLetter = 4
}
