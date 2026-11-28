namespace Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;

/// <summary>
/// Persistence-layer status for an outbox row. Stored as <c>int</c>;
/// values are wire-stable additive only — never renumber.
/// </summary>
public enum OutboxMessageStatus
{
    /// <summary>Newly enqueued; eligible for the next dispatcher lease.</summary>
    Pending = 0,

    /// <summary>Currently leased by a dispatcher; hidden from other dispatchers until <c>LeasedUntilUtc</c>.</summary>
    InProgress = 1,

    /// <summary>Successfully published; eligible for purge.</summary>
    Completed = 2,

    /// <summary>Transient failure; <c>NextAttemptAtUtc</c> set for retry.</summary>
    Failed = 3,

    /// <summary>Retries exhausted or poison-classified; operator action required.</summary>
    DeadLetter = 4,
}
