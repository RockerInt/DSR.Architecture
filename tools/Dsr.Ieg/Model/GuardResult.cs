namespace Dsr.Ieg.Model;

public enum GuardStatus { PASS, WARN, FAIL }

public sealed class TestRunSummary
{
    public required int Total { get; init; }
    public required int Passed { get; init; }
    public required int Failed { get; init; }
    public required int Skipped { get; init; }
    public required double DurationSeconds { get; init; }
    public IReadOnlyList<string> Filters { get; init; } = Array.Empty<string>();
}

public sealed class GuardResult
{
    public required GuardStatus Status { get; init; }
    public required string Summary { get; init; }
    public required IReadOnlyList<MappingEvidence> Details { get; init; }
    public required IReadOnlyList<MappingFailure> Failures { get; init; }
    public required TestRunSummary? TestRun { get; init; }
}
