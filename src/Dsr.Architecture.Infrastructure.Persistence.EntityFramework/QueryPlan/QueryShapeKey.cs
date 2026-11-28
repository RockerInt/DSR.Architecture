namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;

/// <summary>
/// Composite cache key for query plans and compiled delegates.
/// Two specifications with identical shape keys are guaranteed to produce
/// structurally identical SQL, regardless of parameter values.
/// </summary>
public readonly record struct QueryShapeKey
{
    public required Type AggregateType { get; init; }
    public required Type SpecificationType { get; init; }
    public required QueryKind Kind { get; init; }
    public required bool TrackingEnabled { get; init; }
    public required QueryShape Shape { get; init; }

    /// <summary>
    /// Version of the fingerprinting algorithm used to compute Shape.ExpressionFingerprint.
    /// Included in the key to auto-invalidate cached entries when the algorithm changes.
    /// </summary>
    public required int FingerprintVersion { get; init; }
}
