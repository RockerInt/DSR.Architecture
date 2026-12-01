namespace Dsr.Qgs.Core;

public enum LeavingCause { Deleted, Suppressed, BecameFailure }

public sealed record LeavingFile(string Source, LeavingCause Cause);

// Pure partition of the prior scored set (Baseline.TierByFile) against the proposed scored set
// (IegReport.Files). Membership never refuses: refusal stays in BaselineDriftRule and in the
// unchanged RegressionDetector. The integer like-for-like sums (tenths, see BaselineScore) are
// taken over the intersection only, with the prior ratings on one side and the proposed on the other.
public sealed record ScoredSetMembership(
    IReadOnlyList<string> Intersection,
    IReadOnlyList<string> Entering,
    IReadOnlyList<LeavingFile> Leaving,
    int PriorScoredCount,
    int ProposedScoredCount,
    int EnteringNoneCount,
    long PriorIntersectionTenths,
    long ProposedIntersectionTenths,
    bool IsBootstrap)
{
    public int IntersectionCount => Intersection.Count;
    public int EnteringCount => Entering.Count;
    public int LeavingCount => Leaving.Count;
    public int NetGrowth => EnteringCount - LeavingCount;

    public static ScoredSetMembership Compute(Baseline? prior, IegReport proposed, ISuppressionRegistry suppressions)
    {
        var priorTiers = prior?.TierByFile
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var proposedTiers = proposed.Files
            .GroupBy(f => f.Source, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Tier, StringComparer.Ordinal);

        var intersection = proposedTiers.Keys.Where(priorTiers.ContainsKey)
            .OrderBy(s => s, StringComparer.Ordinal).ToList();
        var entering = proposedTiers.Keys.Where(s => !priorTiers.ContainsKey(s))
            .OrderBy(s => s, StringComparer.Ordinal).ToList();
        var leaving = priorTiers.Keys.Where(s => !proposedTiers.ContainsKey(s))
            .OrderBy(s => s, StringComparer.Ordinal)
            .Select(s => new LeavingFile(s, Classify(s, proposed, suppressions)))
            .ToList();

        long priorSum = 0, proposedSum = 0;
        foreach (var s in intersection)
        {
            priorSum += BaselineScore.TenthsOf(priorTiers[s]);
            proposedSum += BaselineScore.TenthsOf(proposedTiers[s]);
        }

        return new ScoredSetMembership(
            intersection,
            entering,
            leaving,
            PriorScoredCount: priorTiers.Count,
            ProposedScoredCount: proposedTiers.Count,
            EnteringNoneCount: entering.Count(s => string.Equals(proposedTiers[s], TierConstants.None, StringComparison.Ordinal)),
            PriorIntersectionTenths: priorSum,
            ProposedIntersectionTenths: proposedSum,
            IsBootstrap: priorTiers.Count == 0);
    }

    private static LeavingCause Classify(string source, IegReport proposed, ISuppressionRegistry suppressions)
    {
        var failures = proposed.Failures.Where(f => string.Equals(f.Source, source, StringComparison.Ordinal)).ToList();
        if (failures.Count == 0) return LeavingCause.Deleted;
        return failures.Any(f => suppressions.Classify(f) == SuppressionVerdict.Genuine)
            ? LeavingCause.BecameFailure
            : LeavingCause.Suppressed;
    }
}
