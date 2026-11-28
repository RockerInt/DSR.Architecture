using System.Text;
using System.Text.Json;
using Dsr.Qgs.Core;

namespace Dsr.Qgs.Trend;

public sealed class DashboardBuilder
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IClock _clock;

    public DashboardBuilder(IClock clock) => _clock = clock;

    public async Task BuildAsync(
        string outputDir, IegReport current, IReadOnlyList<TrendRecord> trend, CancellationToken ct)
    {
        Directory.CreateDirectory(outputDir);

        // Tier distribution overall.
        var counts = IegCountsExtensions.Tally(current.Files, current.Failures.Count);

        // Per-project rollup based on directory after src/.
        var perProject = current.Files
            .GroupBy(f => GetProject(f.Source))
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                int h = g.Count(x => x.Tier == TierConstants.High);
                int m = g.Count(x => x.Tier == TierConstants.Medium);
                int l = g.Count(x => x.Tier == TierConstants.Low);
                int n = g.Count(x => x.Tier == TierConstants.None);
                return new { project = g.Key, high = h, medium = m, low = l, none = n };
            })
            .ToList();

        var hotspots = current.Files
            .Where(f => f.Tier is TierConstants.None or TierConstants.Low)
            .OrderBy(f => f.Tier, StringComparer.Ordinal)
            .ThenBy(f => f.Source, StringComparer.Ordinal)
            .Take(50)
            .Select(f => new { source = f.Source, tier = f.Tier, confidence = f.Confidence })
            .ToList();

        var jsonPayload = new
        {
            schemaVersion = 1,
            generatedAt = _clock.UtcNow.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            counts = new { high = counts.High, medium = counts.Medium, low = counts.Low, none = counts.None, failures = counts.Failures },
            timeSeries = trend.Select(r => new
            {
                date = r.Timestamp.UtcDateTime.ToString("yyyy-MM-dd"),
                sha = r.Sha,
                high = r.Counts.High,
                medium = r.Counts.Medium,
                low = r.Counts.Low,
                none = r.Counts.None,
                failures = r.Counts.Failures,
                gate = r.Gate.ToString().ToUpperInvariant()
            }).ToList(),
            perProject,
            hotspots
        };

        var jsonPath = Path.Combine(outputDir, "dashboard.json");
        await File.WriteAllTextAsync(jsonPath, JsonSerializer.Serialize(jsonPayload, JsonOptions), ct).ConfigureAwait(false);

        // Markdown sibling.
        var sb = new StringBuilder();
        sb.AppendLine("# QGS Dashboard");
        sb.AppendLine();
        sb.AppendLine($"_Generated: {_clock.UtcNow:u}_");
        sb.AppendLine();
        int total = counts.High + counts.Medium + counts.Low + counts.None;
        sb.AppendLine("## Tier distribution");
        sb.AppendLine();
        sb.AppendLine("| Tier | Count | % |");
        sb.AppendLine("|------|------:|--:|");
        sb.AppendLine($"| HIGH   | {counts.High} | {Pct(counts.High, total):F1}% |");
        sb.AppendLine($"| MEDIUM | {counts.Medium} | {Pct(counts.Medium, total):F1}% |");
        sb.AppendLine($"| LOW    | {counts.Low} | {Pct(counts.Low, total):F1}% |");
        sb.AppendLine($"| NONE   | {counts.None} | {Pct(counts.None, total):F1}% |");
        sb.AppendLine($"| Failures | {counts.Failures} | — |");
        sb.AppendLine();

        sb.AppendLine("## Per-project rollup");
        sb.AppendLine();
        sb.AppendLine("| Project | HIGH | MEDIUM | LOW | NONE |");
        sb.AppendLine("|---------|-----:|-------:|----:|-----:|");
        foreach (var p in perProject)
            sb.AppendLine($"| {p.project} | {p.high} | {p.medium} | {p.low} | {p.none} |");

        sb.AppendLine();
        sb.AppendLine("## Trend snapshot (most recent first)");
        sb.AppendLine();
        if (trend.Count == 0)
        {
            sb.AppendLine("_No trend data yet._");
        }
        else
        {
            sb.AppendLine("| Date | SHA | Gate | HIGH | MEDIUM | LOW | NONE | Failures |");
            sb.AppendLine("|------|-----|------|-----:|-------:|----:|-----:|---------:|");
            foreach (var r in trend.OrderByDescending(r => r.Timestamp).Take(20))
            {
                sb.AppendLine($"| {r.Timestamp:yyyy-MM-dd} | `{Trim(r.Sha)}` | {r.Gate.ToString().ToUpperInvariant()} | {r.Counts.High} | {r.Counts.Medium} | {r.Counts.Low} | {r.Counts.None} | {r.Counts.Failures} |");
            }
        }

        await File.WriteAllTextAsync(Path.Combine(outputDir, "dashboard.md"), sb.ToString(), ct).ConfigureAwait(false);
    }

    private static string GetProject(string source)
    {
        source = "/" + source.TrimStart('/'); // repo-relative and absolute alike
        var idx = source.IndexOf("/src/", StringComparison.Ordinal);
        if (idx < 0) idx = source.IndexOf("/tests/", StringComparison.Ordinal);
        if (idx < 0) return "(other)";
        var tail = source[(idx + 1)..]; // strip leading /
        var parts = tail.Split('/');
        return parts.Length >= 2 ? parts[1] : "(other)";
    }

    private static double Pct(int v, int total) => total == 0 ? 0 : 100.0 * v / total;
    private static string Trim(string s) => s.Length <= 8 ? s : s[..8];
}
