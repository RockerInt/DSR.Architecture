using Dsr.Qgs.Core;

namespace Dsr.Qgs.Recommendations;

public enum RecommendationConfidence { Low, Medium, High }

public sealed record Recommendation(
    string Source,
    string Action,
    RecommendationConfidence Confidence,
    string Reason);

public sealed record RecommendationContext(
    string Source,
    string Tier,
    string? RuleId);

public interface IRecommendationEngine
{
    Recommendation? RecommendFor(RecommendationContext ctx);
    IReadOnlyList<Recommendation> RecommendForFiles(IEnumerable<RecommendationContext> ctxs);
    IReadOnlyList<Recommendation> RecommendForFailures(IReadOnlyList<IegFailure> failures);
}

// Deterministic templates only. No LLM, no probabilistic ranking. Matched by
// (tier, layer) tuple. Confidence is a fixed property of the matched template,
// not a model output.
public sealed class RecommendationEngine : IRecommendationEngine
{
    public Recommendation? RecommendFor(RecommendationContext ctx)
    {
        var className = Path.GetFileNameWithoutExtension(ctx.Source);
        var layer = ClassifyLayer(ctx.Source);

        // Tier-driven recommendations.
        switch (ctx.Tier)
        {
            case TierConstants.None:
                return layer switch
                {
                    "Domain" => new Recommendation(
                        ctx.Source,
                        $"Add unit tests for {className} in tests/Dsr.Architecture.Domain.Tests/{className}Tests.cs",
                        RecommendationConfidence.High,
                        "File in NONE tier in Domain layer (highest criticality)"),
                    "Application" => new Recommendation(
                        ctx.Source,
                        $"Add direct test for {className} in tests/Dsr.Architecture.Application.Tests/",
                        RecommendationConfidence.High,
                        "File in NONE tier in Application layer"),
                    "Domain.Specifications" => new Recommendation(
                        ctx.Source,
                        $"Add round-trip translation test for {className} (per CLAUDE.md K.6 Specifications)",
                        RecommendationConfidence.High,
                        "Specification in NONE tier — translation correctness not asserted"),
                    "Persistence.Abstractions" => new Recommendation(
                        ctx.Source,
                        $"Add cross-provider conformance coverage for {className}",
                        RecommendationConfidence.Medium,
                        "Persistence abstraction at NONE tier; parity rule (CLAUDE.md C.4) requires triple-provider coverage"),
                    "Infrastructure" => new Recommendation(
                        ctx.Source,
                        $"Add integration test for {className} via Testcontainers (per CLAUDE.md K.2.10)",
                        RecommendationConfidence.Medium,
                        "Infrastructure file at NONE tier"),
                    _ => new Recommendation(
                        ctx.Source,
                        $"Add direct tests for {className}",
                        RecommendationConfidence.Medium,
                        "File in NONE tier")
                };

            case TierConstants.Low:
                return new Recommendation(
                    ctx.Source,
                    $"Improve mapping: rename test class to {className}Tests, align namespace, or remove helper indirection",
                    RecommendationConfidence.Medium,
                    "File in LOW tier — IEG could not bind tests with high confidence");

            case TierConstants.Medium:
                return layer == "Persistence.Abstractions" || layer.StartsWith("Infrastructure", StringComparison.Ordinal)
                    ? new Recommendation(
                        ctx.Source,
                        $"Add cross-provider conformance scenario for {className}",
                        RecommendationConfidence.Medium,
                        "MEDIUM tier in a provider-relevant layer — consider parity coverage")
                    : new Recommendation(
                        ctx.Source,
                        $"Add additional scenario coverage for {className}",
                        RecommendationConfidence.Low,
                        "MEDIUM tier — coverage exists but is not yet HIGH-confidence");

            case TierConstants.UnknownNew:
                return new Recommendation(
                    ctx.Source,
                    "Re-run IEG so this newly-added file gets tier-rated; then add tests if rated NONE/LOW",
                    RecommendationConfidence.Medium,
                    "Brand-new file not yet analyzed by IEG (UNKNOWN_NEW)");

            case TierConstants.Unknown:
                return new Recommendation(
                    ctx.Source,
                    "Investigate: file existed in baseline but is missing from current IEG analysis",
                    RecommendationConfidence.High,
                    "Possible silent removal or rename — a previously-rated file disappeared from the IEG report");

            case TierConstants.High:
                return null; // No action needed.

            default:
                return null;
        }
    }

    public IReadOnlyList<Recommendation> RecommendForFiles(IEnumerable<RecommendationContext> ctxs)
        => ctxs.Select(RecommendFor).Where(r => r is not null).Cast<Recommendation>().ToList();

    public IReadOnlyList<Recommendation> RecommendForFailures(IReadOnlyList<IegFailure> failures)
    {
        var list = new List<Recommendation>();
        foreach (var f in failures)
        {
            switch (f.Kind)
            {
                case "NO_TEST_PROJECT":
                    {
                        var module = ExtractModule(f.Source);
                        list.Add(new Recommendation(
                            f.Source,
                            $"Create test project tests/{module}.Tests/ with at least one round-trip test for the module",
                            RecommendationConfidence.High,
                            "IEG reported NO_TEST_PROJECT — module has no companion test project"));
                        break;
                    }
                case "NO_MAPPING_FOUND":
                    list.Add(new Recommendation(
                        f.Source,
                        "Verify the file still exists and that test class namespace aligns; otherwise remove the source from analysis",
                        RecommendationConfidence.Medium,
                        "IEG could not map this source to any test (NO_MAPPING_FOUND)"));
                    break;
                case "AMBIGUOUS_MAPPING":
                    list.Add(new Recommendation(
                        f.Source,
                        "Disambiguate test mapping by renaming the test to {ClassName}Tests.cs in the matching test project",
                        RecommendationConfidence.Medium,
                        "IEG found multiple equally-likely test mappings (AMBIGUOUS_MAPPING)"));
                    break;
            }
        }
        // Deduplicate by (source, action) deterministically.
        return list
            .GroupBy(r => (r.Source, r.Action))
            .Select(g => g.First())
            .OrderBy(r => r.Source, StringComparer.Ordinal)
            .ToList();
    }

    public static string ClassifyLayer(string source)
    {
        // Order matters: most specific first.
        if (source.Contains("Dsr.Architecture.Domain.Specifications", StringComparison.Ordinal)) return "Domain.Specifications";
        if (source.Contains("Dsr.Architecture.Domain", StringComparison.Ordinal)) return "Domain";
        if (source.Contains("Dsr.Architecture.Application", StringComparison.Ordinal)) return "Application";
        if (source.Contains("Persistence.Abstractions", StringComparison.Ordinal)) return "Persistence.Abstractions";
        if (source.Contains("Persistence.EntityFramework", StringComparison.Ordinal)) return "Infrastructure.EF";
        if (source.Contains("Persistence.Mongo", StringComparison.Ordinal)) return "Infrastructure.Mongo";
        if (source.Contains("Persistence.Dapper", StringComparison.Ordinal)) return "Infrastructure.Dapper";
        if (source.Contains("Infrastructure", StringComparison.Ordinal)) return "Infrastructure";
        if (source.Contains("Analyzers", StringComparison.Ordinal)) return "Analyzers";
        return "Other";
    }

    private static string ExtractModule(string source)
    {
        var idx = source.IndexOf("/src/", StringComparison.Ordinal);
        if (idx < 0) return "Module";
        var tail = source[(idx + 5)..];
        var slash = tail.IndexOf('/');
        return slash < 0 ? tail : tail[..slash];
    }
}
