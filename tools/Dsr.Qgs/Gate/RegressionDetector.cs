using Dsr.Qgs.Core;

namespace Dsr.Qgs.Gate;

public interface IRegressionDetector
{
    RegressionReport Detect(Baseline baseline, IegReport current, ISuppressionRegistry suppressions);
}

public sealed class RegressionDetector : IRegressionDetector
{
    public RegressionReport Detect(Baseline baseline, IegReport current, ISuppressionRegistry suppressions)
    {
        // Build deterministic dictionaries; ordinal compare on file paths.
        var currentTier = current.Files
            .GroupBy(f => f.Source, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Tier, StringComparer.Ordinal);

        // newNone: file is NONE now and was something else in baseline.
        var newNone = currentTier
            .Where(kv =>
                string.Equals(kv.Value, TierConstants.None, StringComparison.Ordinal)
                && baseline.TierByFile.TryGetValue(kv.Key, out var prev)
                && !string.Equals(prev, TierConstants.None, StringComparison.Ordinal))
            .Select(kv => kv.Key)
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();

        // downgrades: rank dropped relative to baseline (excluding cases caught by NewNone — they
        // are a STRICT-only superset signal, so we include them in downgrades too for completeness).
        var downgrades = currentTier
            .Where(kv =>
                baseline.TierByFile.TryGetValue(kv.Key, out var prev)
                && TierConstants.RankOf(kv.Value) < TierConstants.RankOf(prev))
            .Select(kv => new TierDowngrade(kv.Key, baseline.TierByFile[kv.Key], kv.Value))
            .OrderBy(d => d.Source, StringComparer.Ordinal)
            .ToList();

        var baselineGenuine = baseline.GenuineFailures
            .Select(f => (f.Source, f.Kind))
            .ToHashSet();

        var newGenuine = new List<IegFailure>();
        var newEnv = new List<IegFailure>();

        foreach (var f in current.Failures)
        {
            var verdict = suppressions.Classify(f);
            if (verdict == SuppressionVerdict.Environmental)
            {
                newEnv.Add(f);
                continue;
            }
            if (!baselineGenuine.Contains((f.Source, f.Kind)))
                newGenuine.Add(f);
        }

        newGenuine = newGenuine
            .OrderBy(f => f.Source, StringComparer.Ordinal)
            .ThenBy(f => f.Kind, StringComparer.Ordinal)
            .ToList();
        newEnv = newEnv
            .OrderBy(f => f.Source, StringComparer.Ordinal)
            .ThenBy(f => f.Kind, StringComparer.Ordinal)
            .ToList();

        return new RegressionReport(newNone, downgrades, newGenuine, newEnv);
    }
}
