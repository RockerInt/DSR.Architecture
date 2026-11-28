using System.Text;
using System.Text.Json;
using Dsr.Qgs.Core;
using Dsr.Qgs.Diff;
using Dsr.Qgs.Gate;
using Dsr.Qgs.Recommendations;

namespace Dsr.Qgs.Cli;

internal static class ReportRenderer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static string ToJson(object payload) => JsonSerializer.Serialize(payload, JsonOptions);

    public static string PrJson(PrReport pr, string baseRef, string headSha, DateTimeOffset now,
                                IReadOnlyList<Recommendation> recommendations)
        => ToJson(new
        {
            schemaVersion = 2,                      // v1.1 bumped: UNKNOWN_NEW + impactWeight + warnings + recommendations
            generatedAt = now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            baseRef,
            headSha,
            scoreOutOf100 = pr.ScoreOutOf100,
            risk = pr.Risk.ToString().ToUpperInvariant(),
            tierHistogram = pr.TierHistogram,
            warnings = pr.Warnings,
            penalties = pr.Penalties,
            files = pr.Files.Select(f => new
            {
                source = f.Source,
                tier = f.Tier,
                weight = f.Weight,
                penalty = f.Penalty,
                linesChanged = f.LinesChanged,
                impactWeight = f.ImpactWeight
            }),
            regressions = new
            {
                newNone = pr.Regressions.NewNone,
                downgrades = pr.Regressions.Downgrades.Select(d => new { source = d.Source, from = d.From, to = d.To }),
                newGenuineFailures = pr.Regressions.NewGenuineFailures
                    .Select(f => new { source = f.Source, kind = f.Kind, detail = f.Detail }),
                newEnvironmentalFailures = pr.Regressions.NewEnvironmentalFailures
                    .Select(f => new { source = f.Source, kind = f.Kind, detail = f.Detail })
            },
            recommendations = recommendations
                .OrderBy(r => r.Source, StringComparer.Ordinal)
                .Select(r => new
                {
                    source = r.Source,
                    action = r.Action,
                    confidence = r.Confidence.ToString().ToUpperInvariant(),
                    reason = r.Reason
                })
        });

    public static string PrMarkdown(PrReport pr, string baseRef, string headSha, GateMode mode,
                                    IReadOnlyList<Recommendation> recommendations)
    {
        var sb = new StringBuilder();
        var risk = pr.Risk switch
        {
            PrRisk.Safe => "PASS",
            PrRisk.Warn => "WARN",
            _ => "BLOCK"
        };

        sb.AppendLine("## QGS PR Report");
        sb.AppendLine();
        sb.AppendLine($"**Score:** {pr.ScoreOutOf100} / 100 — **Risk:** `{risk}`");
        sb.AppendLine($"**Base:** `{baseRef}`  •  **Head:** `{headSha}`  •  **Mode:** `{mode}`");
        sb.AppendLine();

        if (pr.Warnings.Count > 0)
        {
            sb.AppendLine("### Warnings");
            sb.AppendLine();
            foreach (var w in pr.Warnings) sb.AppendLine($"- ⚠ {w}");
            sb.AppendLine();
        }

        // v1.1: UNKNOWN_NEW broken out + ratio summary.
        int total = pr.Files.Count;
        int unknownNew = pr.TierHistogram.GetValueOrDefault("UNKNOWN_NEW");
        int unknown = pr.TierHistogram.GetValueOrDefault("UNKNOWN");
        double pctUnknown = total == 0 ? 0 : 100.0 * (unknownNew + unknown) / total;

        sb.AppendLine("### Tier histogram (changed files)");
        sb.AppendLine();
        sb.AppendLine("| HIGH | MEDIUM | LOW | NONE | UNKNOWN | UNKNOWN_NEW | %UNKNOWN |");
        sb.AppendLine("|-----:|-------:|----:|-----:|--------:|------------:|---------:|");
        sb.AppendLine($"| {pr.TierHistogram.GetValueOrDefault("HIGH")} | {pr.TierHistogram.GetValueOrDefault("MEDIUM")} | {pr.TierHistogram.GetValueOrDefault("LOW")} | {pr.TierHistogram.GetValueOrDefault("NONE")} | {unknown} | {unknownNew} | {pctUnknown:F1}% |");
        sb.AppendLine();

        sb.AppendLine("### Per-file");
        sb.AppendLine();
        if (pr.Files.Count == 0) sb.AppendLine("_No `.cs` files changed._");
        else
        {
            sb.AppendLine("| File | Tier | Weight | Penalty | LinesΔ | ImpactW |");
            sb.AppendLine("|------|------|------:|-------:|------:|-------:|");
            foreach (var f in pr.Files.OrderBy(f => f.Source, StringComparer.Ordinal))
                sb.AppendLine($"| `{Rel(f.Source)}` | {f.Tier} | {f.Weight:F2} | {f.Penalty:F2} | {f.LinesChanged} | {f.ImpactWeight:F2} |");
        }

        sb.AppendLine();
        sb.AppendLine("### Regressions");
        sb.AppendLine();
        sb.AppendLine($"- new NONE: {pr.Regressions.NewNone.Count}");
        sb.AppendLine($"- tier downgrades: {pr.Regressions.Downgrades.Count}");
        sb.AppendLine($"- new genuine failures: {pr.Regressions.NewGenuineFailures.Count}");
        sb.AppendLine($"- environmental failures (suppressed): {pr.Regressions.NewEnvironmentalFailures.Count}");

        if (pr.Penalties.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### Penalties");
            foreach (var p in pr.Penalties.Take(20)) sb.AppendLine($"- {p}");
        }

        if (recommendations.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### Recommendations (deterministic)");
            sb.AppendLine();
            sb.AppendLine("| File | Confidence | Action | Reason |");
            sb.AppendLine("|------|------------|--------|--------|");
            foreach (var r in recommendations.OrderBy(r => r.Source, StringComparer.Ordinal).Take(30))
                sb.AppendLine($"| `{Rel(r.Source)}` | {r.Confidence.ToString().ToUpperInvariant()} | {r.Action} | {r.Reason} |");
        }

        sb.AppendLine();
        sb.AppendLine("_Generated by Dsr.Qgs v1.1._");
        return sb.ToString();
    }

    public static string GateJson(GateDecision g, IegReport current)
        => ToJson(new
        {
            outcome = g.Outcome.ToString().ToUpperInvariant(),
            mode = g.Mode == GateMode.Strict ? "strict" : "non-strict",
            reasons = g.Reasons,
            counts = new
            {
                high = current.Files.Count(f => f.Tier == TierConstants.High),
                medium = current.Files.Count(f => f.Tier == TierConstants.Medium),
                low = current.Files.Count(f => f.Tier == TierConstants.Low),
                none = current.Files.Count(f => f.Tier == TierConstants.None),
                failures = current.Failures.Count
            },
            regressions = new
            {
                newNone = g.Regressions.NewNone,
                downgrades = g.Regressions.Downgrades.Select(d => new { source = d.Source, from = d.From, to = d.To }),
                newGenuineFailures = g.Regressions.NewGenuineFailures.Select(f => new { source = f.Source, kind = f.Kind, detail = f.Detail }),
                newEnvironmentalFailures = g.Regressions.NewEnvironmentalFailures.Select(f => new { source = f.Source, kind = f.Kind, detail = f.Detail })
            }
        });

    public static string Rel(string abs)
    {
        if (!abs.StartsWith('/') && !Path.IsPathRooted(abs)) return abs; // already repo-relative
        var idx = abs.IndexOf("/src/", StringComparison.Ordinal);
        if (idx >= 0) return abs[(idx + 1)..];
        idx = abs.IndexOf("/tests/", StringComparison.Ordinal);
        if (idx >= 0) return abs[(idx + 1)..];
        return Path.GetFileName(abs);
    }
}
