using Dsr.Architecture.Infrastructure.Persistence.Mongo.Abstractions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Outbox;

/// <summary>
/// Represents a message in the outbox for reliable event publishing.
/// The outbox pattern ensures events are not lost if the publisher fails.
/// <para>
/// BUG-07 FIX: <see cref="IdempotencyKey"/> now defaults to a new UUID instead of
/// <see cref="string.Empty"/>.  The unique index on <c>idempotencyKey</c> would previously
/// reject all second-and-subsequent messages whose key was not explicitly set, because every
/// unset key resolved to the same value <c>""</c>.
/// </para>
/// <para>
/// BUG-07 FIX: The idempotency index is also marked as Sparse so that null values (from
/// messages created before this fix) are excluded from the unique constraint.
/// </para>
/// </summary>
[BsonCollection("outbox")]
[MongoIndex("status", Name = "idx_outbox_status")]
[MongoIndex("createdAt", Name = "idx_outbox_createdAt")]
[MongoIndex("scheduledAt", Name = "idx_outbox_scheduledAt")]
[MongoIndex("idempotencyKey", Unique = true, Sparse = true, Name = "idx_outbox_idempotency")]
public class OutboxMessage : MongoEntity
{
    /// <summary>
    /// Gets or sets the message type (fully qualified type name).
    /// Used to route the message to the appropriate handler.
    /// </summary>
    [BsonElement("messageType")]
    public string MessageType { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the serialized message payload (JSON).
    /// </summary>
    [BsonElement("payload")]
    public string Payload { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the idempotency key for deduplication.
    /// Prevents processing the same message multiple times.
    /// BUG-07 FIX: defaults to a new UUID so the unique index is never violated by
    /// messages that do not need an explicit deduplication key.
    /// </summary>
    [BsonElement("idempotencyKey")]
    public string IdempotencyKey { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// Gets or sets the processing status of the message.
    /// </summary>
    [BsonElement("status")]
    public OutboxMessageStatus Status { get; set; } = OutboxMessageStatus.Pending;

    /// <summary>
    /// Gets or sets the number of retry attempts.
    /// </summary>
    [BsonElement("retryCount")]
    public int RetryCount { get; set; }

    /// <summary>
    /// Gets or sets the timestamp of the last processing attempt.
    /// </summary>
    [BsonElement("lastAttemptAt")]
    public DateTime? LastAttemptAt { get; set; }

    /// <summary>
    /// Gets or sets the error message from the last failed attempt.
    /// </summary>
    [BsonElement("lastError")]
    public string? LastError { get; set; }

    /// <summary>
    /// Gets or sets the correlation ID for tracing across services.
    /// </summary>
    [BsonElement("correlationId")]
    public string? CorrelationId { get; set; }

    /// <summary>
    /// Gets or sets the ID of the aggregate that produced this message.
    /// </summary>
    [BsonElement("aggregateId")]
    public string? AggregateId { get; set; }

    /// <summary>
    /// Gets or sets the type of the aggregate that produced this message.
    /// </summary>
    [BsonElement("aggregateType")]
    public string? AggregateType { get; set; }

    /// <summary>
    /// Gets or sets the scheduled time for processing (used for exponential-backoff retry).
    /// </summary>
    [BsonElement("scheduledAt")]
    public DateTime? ScheduledAt { get; set; }
}
