using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation;

/// <summary>
/// Structured report of a migration mismatch between new and legacy pipelines.
/// </summary>
public sealed record MismatchReport
{
    public required string SpecType { get; init; }
    public required QueryKind QueryKind { get; init; }
    public required ExecutionStrategy Strategy { get; init; }
    public required IReadOnlyList<string> Differences { get; init; }
    public required DateTimeOffset Timestamp { get; init; }

    public override string ToString()
        => $"[{Timestamp:O}] {SpecType} ({QueryKind}/{Strategy}): {string.Join("; ", Differences)}";
}

/// <summary>
/// Thrown when validation detects a mismatch and <c>FailOnValidationMismatch</c> is true.
/// </summary>
public sealed class MigrationMismatchException : Exception
{
    public MismatchReport Report { get; }

    public MigrationMismatchException(MismatchReport report)
        : base($"Migration mismatch detected: {report}")
    {
        Report = report;
    }
}
