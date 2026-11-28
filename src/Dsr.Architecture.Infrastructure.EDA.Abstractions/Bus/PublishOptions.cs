namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;

/// <summary>
/// Per-call publish overrides. All members are optional; nulls fall back to
/// the registered defaults (topic resolver, bus options, retry policy).
/// </summary>
/// <param name="Topic">Override the topic resolved from <c>MessageType</c>.</param>
/// <param name="PartitionKey">Ordering hint mapped to the broker's native partition primitive.</param>
/// <param name="ScheduledAtUtc">UTC time at which the broker should release the message (delayed delivery).</param>
/// <param name="TimeToLive">Discard the message if not delivered within this window.</param>
/// <param name="IdempotencyKey">Caller-supplied key for end-to-end deduplication.</param>
public sealed record PublishOptions(
    string? Topic = null,
    string? PartitionKey = null,
    DateTime? ScheduledAtUtc = null,
    TimeSpan? TimeToLive = null,
    string? IdempotencyKey = null);
