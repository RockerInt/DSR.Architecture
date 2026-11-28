namespace Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;

/// <summary>
/// EF Core entity backing the EDA outbox table. Stores the serialized
/// payload + the rest of <c>EnvelopeHeaders</c> as JSON, plus dispatcher
/// state (status, attempt count, lease/retry timestamps). Mapped via
/// <see cref="OutboxMessageConfiguration"/>.
/// </summary>
public sealed class OutboxMessageEntity
{
    /// <summary>Primary key; matches <c>EnvelopeHeaders.MessageId</c>.</summary>
    public required Guid MessageId { get; set; }

    /// <summary>URN type identifier from <c>EnvelopeHeaders.MessageType</c>.</summary>
    public required string MessageType { get; set; }

    /// <summary>Schema version of the payload shape.</summary>
    public required int SchemaVersion { get; set; }

    /// <summary>Destination topic resolved at publish time.</summary>
    public required string Topic { get; set; }

    /// <summary>Wire content type (e.g. "application/json").</summary>
    public required string ContentType { get; set; }

    /// <summary>Serialized event body bytes.</summary>
    public required byte[] Payload { get; set; }

    /// <summary>JSON-serialized <c>EnvelopeHeaders</c> (full copy for round-trip fidelity).</summary>
    public required string HeadersJson { get; set; }

    /// <summary>Dispatcher lifecycle state.</summary>
    public OutboxMessageStatus Status { get; set; } = OutboxMessageStatus.Pending;

    /// <summary>Number of dispatch attempts so far (1-based after first attempt; 0 on enqueue).</summary>
    public int DeliveryAttempt { get; set; }

    /// <summary>UTC timestamp when the row was enqueued.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>UTC timestamp of the most recent failed attempt.</summary>
    public DateTime? LastAttemptAtUtc { get; set; }

    /// <summary>UTC timestamp at which the next retry attempt becomes eligible.</summary>
    public DateTime? NextAttemptAtUtc { get; set; }

    /// <summary>UTC timestamp at which the current dispatcher lease expires.</summary>
    public DateTime? LeasedUntilUtc { get; set; }

    /// <summary>Last error message captured by <c>MarkFailedAsync</c> or <c>MoveToDeadLetterAsync</c>.</summary>
    public string? LastError { get; set; }

    /// <summary>Caller-supplied idempotency key for end-to-end deduplication.</summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>EF Core concurrency token; prevents two dispatchers from leasing the same row.</summary>
    public byte[]? RowVersion { get; set; }
}
