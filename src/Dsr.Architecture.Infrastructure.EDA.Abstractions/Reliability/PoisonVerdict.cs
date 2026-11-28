namespace Dsr.Architecture.Infrastructure.EDA.Abstractions.Reliability;

/// <summary>
/// Outcome of consulting an <see cref="IPoisonClassifier"/>. When
/// <see cref="IsPoison"/> is true the message MUST be dead-lettered and
/// the retry policy is bypassed; <see cref="Reason"/> is logged for
/// operator triage.
/// </summary>
/// <param name="IsPoison">True when retrying is futile and the message MUST go to DLQ.</param>
/// <param name="Reason">Optional human-readable classification reason for telemetry and audit.</param>
public sealed record PoisonVerdict(bool IsPoison, string? Reason);
