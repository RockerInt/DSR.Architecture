using Dsr.Qgs.Core;
using Dsr.Qgs.Gate;

namespace Dsr.Qgs.Diff;

public sealed record PrReport(
    double ScoreOutOf100,
    PrRisk Risk,
    IReadOnlyList<FileScore> Files,
    IReadOnlyList<string> Penalties,
    IReadOnlyDictionary<string, int> TierHistogram,
    RegressionReport Regressions,
    IReadOnlyList<string> Warnings);

// v1.1: per-file score now exposes diff-size + impact signal so reports
// can show "why did this file weigh X". Backward compatible additions only;
// older readers ignore extras.
public sealed record FileScore(
    string Source,
    string Tier,
    double Weight,
    double Penalty,
    int LinesChanged,
    double ImpactWeight);

public enum PrRisk { Safe, Warn, Block }

// Inputs for impact-aware scoring (v1.1). Centrality and Churn are 0..1 maps
// keyed by absolute source path; missing keys fall back to neutral values.
public sealed record ImpactSignals(
    IReadOnlyDictionary<string, double> Centrality,
    IReadOnlyDictionary<string, double> Churn);

public interface IPrScoringEngine
{
    PrReport Score(
        IReadOnlyList<string> changedFiles,
        IegReport current,
        Baseline? baseline,
        RegressionReport regressions,
        IReadOnlyDictionary<string, int> linesChangedByFile,
        ImpactSignals impact);
}

public sealed class PrScoringEngine : IPrScoringEngine
{
    // v1.1: UNKNOWN now distinguishes "in baseline but missing from current
    // IEG analysis" (tier=UNKNOWN, weight 0.0 — silent regression suspect)
    // from "brand-new file not yet rated" (tier=UNKNOWN_NEW, weight 0.5 —
    // neutral; a refactor that adds files should not collapse the score).
    private static readonly IReadOnlyDictionary<string, double> Weights =
        new Dictionary<string, double>(StringComparer.Ordinal)
        {
            [TierConstants.High] = 1.0,
            [TierConstants.Medium] = 0.6,
            [TierConstants.Low] = 0.3,
            [TierConstants.None] = 0.0,
            [TierConstants.Unknown] = 0.0,
            [TierConstants.UnknownNew] = 0.5
        };

    // Threshold above which the report emits the
    // "High UNKNOWN ratio — consider re-running IEG" warning.
    public const double HighUnknownRatioThreshold = 0.30;

    public PrReport Score(
        IReadOnlyList<string> changed,
        IegReport current,
        Baseline? baseline,
        RegressionReport regressions,
        IReadOnlyDictionary<string, int> linesChangedByFile,
        ImpactSignals impact)
    {
        var tierByFile = current.Files
            .GroupBy(f => f.Source, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Tier, StringComparer.Ordinal);

        var prevTier = baseline?.TierByFile ?? new Dictionary<string, string>(StringComparer.Ordinal);

        var newGenuineSources = regressions.NewGenuineFailures
            .Select(f => f.Source)
            .ToHashSet(StringComparer.Ordinal);

        var fileScores = new List<FileScore>(changed.Count);
        var penalties = new List<string>();
        var hist = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [TierConstants.High] = 0,
            [TierConstants.Medium] = 0,
            [TierConstants.Low] = 0,
            [TierConstants.None] = 0,
            [TierConstants.Unknown] = 0,
            [TierConstants.UnknownNew] = 0
        };

        // Numerator/denominator for the impact-weighted score.
        double weightedNum = 0;
        double weightedDen = 0;

        foreach (var src in changed)
        {
            string tier;
            if (tierByFile.TryGetValue(src, out var t))
            {
                tier = t;
            }
            else
            {
                // Not in current IEG analysis. v1.1 split:
                //   in baseline → UNKNOWN     (file disappeared; suspect)
                //   not in base → UNKNOWN_NEW (brand-new; neutral)
                tier = prevTier.ContainsKey(src) ? TierConstants.Unknown : TierConstants.UnknownNew;
            }

            double weight = Weights.TryGetValue(tier, out var w) ? w : 0.0;

            int linesChanged = linesChangedByFile.TryGetValue(src, out var lc) ? lc : 1;
            // log2(1 + lines): 1 line → 1.0, 3 → 2.0, 7 → 3.0, 1023 → 10.0
            double diffSizeMultiplier = Math.Log2(1 + Math.Max(0, linesChanged));
            if (diffSizeMultiplier <= 0) diffSizeMultiplier = 1.0; // floor for 0-line edge cases

            double basePenalty = 0;

            // Penalty: file is now NONE and was something else (or unknown) in baseline.
            if (string.Equals(tier, TierConstants.None, StringComparison.Ordinal))
            {
                if (!prevTier.TryGetValue(src, out var p) ||
                    !string.Equals(p, TierConstants.None, StringComparison.Ordinal))
                {
                    basePenalty += 0.5;
                    penalties.Add($"new NONE: {src}");
                }
            }

            // Penalty: file is in newGenuine failures.
            if (newGenuineSources.Contains(src))
            {
                basePenalty += 0.5;
                penalties.Add($"new genuine failure: {src}");
            }

            // Penalty: file was in baseline but is now UNKNOWN (silent removal).
            if (string.Equals(tier, TierConstants.Unknown, StringComparison.Ordinal))
            {
                basePenalty += 0.25;
                penalties.Add($"baseline file no longer in IEG analysis: {src}");
            }

            double penalty = basePenalty * diffSizeMultiplier;
            double fileScore = Math.Max(0, weight - penalty);

            // impactWeight = 0.5 * layerCriticality + 0.3 * centrality + 0.2 * churn
            double layerCrit = LayerCriticality(src);
            double centrality = impact.Centrality.GetValueOrDefault(src, 0.5); // neutral fallback per spec
            double churn = impact.Churn.GetValueOrDefault(src, 0.0);
            double impactWeight = (0.5 * layerCrit) + (0.3 * centrality) + (0.2 * churn);

            // Floor impactWeight so an "unknown impact" file still contributes.
            if (impactWeight <= 0) impactWeight = 0.1;

            weightedNum += fileScore * impactWeight;
            weightedDen += impactWeight;

            fileScores.Add(new FileScore(src, tier, weight, Math.Round(penalty, 4),
                                         linesChanged, Math.Round(impactWeight, 4)));
            hist[tier] = hist.GetValueOrDefault(tier) + 1;
        }

        double raw = weightedDen <= 0 ? 1.0 : weightedNum / weightedDen;
        double score = Math.Round(raw * 100.0, 2);

        PrRisk risk = score switch
        {
            >= 75 => PrRisk.Safe,
            >= 45 => PrRisk.Warn,
            _ => PrRisk.Block
        };

        // Warnings: high UNKNOWN ratio prompts an IEG re-run suggestion.
        var warnings = new List<string>();
        if (changed.Count > 0)
        {
            int unknownNew = hist[TierConstants.UnknownNew];
            int unknown = hist[TierConstants.Unknown];
            double unknownTotalRatio = (double)(unknownNew + unknown) / changed.Count;
            if (unknownTotalRatio >= HighUnknownRatioThreshold)
            {
                warnings.Add($"High UNKNOWN ratio ({unknownTotalRatio:P0}) — consider re-running IEG to refresh tier mapping.");
            }
        }

        return new PrReport(score, risk, fileScores, penalties, hist, regressions, warnings);
    }

    // Layer criticality per v1.1 spec:
    // Domain=1.0, Application=0.8, Infrastructure=0.6, others=0.4.
    public static double LayerCriticality(string source)
    {
        // Order matters: more specific patterns first.
        if (source.Contains("Dsr.Architecture.Domain", StringComparison.Ordinal)) return 1.0;
        if (source.Contains("Dsr.Architecture.Application", StringComparison.Ordinal)) return 0.8;
        if (source.Contains("Infrastructure", StringComparison.Ordinal)) return 0.6;
        return 0.4;
    }
}
