namespace Dsr.Qgs.Core;

public sealed record IegReport(
    string Status,
    string Summary,
    IReadOnlyList<IegFile> Files,
    IReadOnlyList<IegFailure> Failures,
    IegDiagnostics Diagnostics,
    string Sha,
    DateTimeOffset GeneratedAt);

public sealed record IegFile(
    string Source,
    IReadOnlyList<string> Tests,
    double Confidence,
    string Tier,
    IReadOnlyList<string> Signals);

public sealed record IegFailure(
    string Source,
    string Kind,
    string Detail);

public sealed record IegDiagnostics(
    int ProjectCount,
    int DocumentCount,
    int DiGraphNodes,
    int DiGraphEdges,
    int TestFileCount,
    int TestMethodCount,
    int AssertedTestMethodCount);

public static class TierConstants
{
    public const string High = "HIGH";
    public const string Medium = "MEDIUM";
    public const string Low = "LOW";
    public const string None = "NONE";
    public const string Unknown = "UNKNOWN";
    // v1.1: separates "file is brand-new and not yet rated by IEG" from
    // "file existed in baseline but is now missing from IEG analysis".
    public const string UnknownNew = "UNKNOWN_NEW";

    public static readonly IReadOnlyDictionary<string, int> Rank =
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [High] = 3,
            [Medium] = 2,
            [Low] = 1,
            [None] = 0,
            [Unknown] = -1,
            [UnknownNew] = -1
        };

    public static int RankOf(string tier) => Rank.TryGetValue(tier, out var r) ? r : -1;
}
