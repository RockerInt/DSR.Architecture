using Dsr.Qgs.Core;

namespace Dsr.Qgs.Debt;

public sealed record DebtSignals(
    IReadOnlyDictionary<string, double> Centrality,
    IReadOnlyDictionary<string, double> Criticality,
    IReadOnlyDictionary<string, double> Churn);

public sealed record DebtItem(
    string Source,
    string Tier,
    double Score,
    string SuggestedAction,
    DebtBreakdown Breakdown);

public sealed record DebtBreakdown(double TierWeight, double Criticality, double Centrality, double Churn);

public interface IDebtPrioritizer
{
    IReadOnlyList<DebtItem> Rank(IegReport current, DebtSignals signals, int topN);
}

public sealed class DebtPrioritizer : IDebtPrioritizer
{
    public IReadOnlyList<DebtItem> Rank(IegReport report, DebtSignals s, int topN)
    {
        var items = report.Files.Select(f =>
        {
            double tierW = TierWeight(f.Tier);
            double central = s.Centrality.GetValueOrDefault(f.Source, 0.0);
            double crit = s.Criticality.GetValueOrDefault(f.Source, CriticalityFor(f.Source));
            double churn = s.Churn.GetValueOrDefault(f.Source, 0.0);

            double score = (0.45 * tierW) + (0.25 * crit) + (0.20 * central) + (0.10 * churn);

            var action = f.Tier switch
            {
                TierConstants.None => "Add direct tests",
                TierConstants.Low => "Improve mapping (rename/move test, align namespace)",
                TierConstants.Medium => "Add conformance coverage",
                TierConstants.High => "Maintain",
                _ => "Investigate"
            };

            return new DebtItem(f.Source, f.Tier, Math.Round(score, 4), action,
                new DebtBreakdown(tierW, crit, central, churn));
        })
        .OrderByDescending(d => d.Score)
        .ThenBy(d => d.Source, StringComparer.Ordinal) // stable tiebreaker → deterministic
        .Take(topN)
        .ToList();

        return items;
    }

    public static double TierWeight(string t) => t switch
    {
        TierConstants.None => 1.0,
        TierConstants.Low => 0.7,
        TierConstants.Medium => 0.3,
        TierConstants.High => 0.0,
        _ => 0.5
    };

    // Default criticality based on layer name. Used when no signal is supplied.
    public static double CriticalityFor(string source)
    {
        if (source.Contains("Dsr.Architecture.Domain", StringComparison.Ordinal)) return 1.0;
        if (source.Contains("Dsr.Architecture.Application", StringComparison.Ordinal)) return 0.9;
        if (source.Contains("Persistence.Abstractions", StringComparison.Ordinal)) return 0.8;
        if (source.Contains("Persistence.EfCore", StringComparison.Ordinal)
            || source.Contains("Persistence.Mongo", StringComparison.Ordinal)
            || source.Contains("Persistence.Dapper", StringComparison.Ordinal)) return 0.6;
        if (source.Contains("Infrastructure", StringComparison.Ordinal)) return 0.5;
        if (source.Contains("Analyzers", StringComparison.Ordinal)) return 0.4;
        if (source.Contains("samples", StringComparison.Ordinal)
            || source.Contains("tools", StringComparison.Ordinal)) return 0.2;
        return 0.5;
    }
}
