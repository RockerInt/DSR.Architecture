namespace Dsr.Qgs.Core;

public sealed record Baseline(
    int SchemaVersion,
    string Sha,
    DateTimeOffset CapturedAt,
    IReadOnlyDictionary<string, string> TierByFile,
    IReadOnlyDictionary<string, double> ConfidenceByFile,
    IReadOnlyList<IegFailure> SuppressedFailures,
    IReadOnlyList<IegFailure> GenuineFailures,
    IegCounts Counts);

public sealed record IegCounts(int High, int Medium, int Low, int None, int Failures);

public static class IegCountsExtensions
{
    public static IegCounts Tally(IEnumerable<IegFile> files, int failures)
    {
        int h = 0, m = 0, l = 0, n = 0;
        foreach (var f in files)
        {
            switch (f.Tier)
            {
                case TierConstants.High: h++; break;
                case TierConstants.Medium: m++; break;
                case TierConstants.Low: l++; break;
                case TierConstants.None: n++; break;
            }
        }
        return new IegCounts(h, m, l, n, failures);
    }
}
