namespace Dsr.Ieg.Model;

public sealed class MappingEvidence
{
    public required string SourceFile { get; init; }
    public required string TestFile { get; init; }
    public required double Score { get; init; }
    public required ConfidenceTier Tier { get; init; }
    public required IReadOnlyList<string> Signals { get; init; }
}
