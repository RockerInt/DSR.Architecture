using Dsr.Qgs.Core;
using Dsr.Qgs.Diff;
using Dsr.Qgs.Gate;
using Dsr.Qgs.Tests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace Dsr.Qgs.Tests.Diff;

public class PrScoringEngineTests
{
    private static readonly RegressionReport NoRegression =
        new(Array.Empty<string>(), Array.Empty<TierDowngrade>(),
            Array.Empty<IegFailure>(), Array.Empty<IegFailure>());

    private static readonly ImpactSignals NeutralSignals =
        new(new Dictionary<string, double>(StringComparer.Ordinal),
            new Dictionary<string, double>(StringComparer.Ordinal));

    private static readonly IReadOnlyDictionary<string, int> NoLines =
        new Dictionary<string, int>(StringComparer.Ordinal);

    [Fact]
    public void EmptyDiff_ScoresPerfect_AndIsSafe()
    {
        var report = TestData.SmallReport();
        var engine = new PrScoringEngine();

        var pr = engine.Score(Array.Empty<string>(), report, baseline: null,
                              NoRegression, NoLines, NeutralSignals);

        pr.ScoreOutOf100.Should().Be(100.0);
        pr.Risk.Should().Be(PrRisk.Safe);
    }

    [Fact]
    public void UnknownNew_ReceivesNeutralWeight_NotZero()
    {
        // File is in the diff but not in the IEG report and not in baseline → UNKNOWN_NEW
        var report = TestData.SmallReport();
        var baseline = TestData.BaselineFor(report);
        var engine = new PrScoringEngine();

        var changed = new[] { "/repo/src/A/NewFile.cs" }; // not in report, not in baseline

        var pr = engine.Score(changed, report, baseline, NoRegression, NoLines, NeutralSignals);

        pr.Files.Should().HaveCount(1);
        pr.Files[0].Tier.Should().Be(TierConstants.UnknownNew);
        pr.Files[0].Weight.Should().Be(0.5);
        pr.TierHistogram[TierConstants.UnknownNew].Should().Be(1);
        // Neutral weight + no penalty → score = 50; that lands in WARN, not BLOCK.
        pr.Risk.Should().Be(PrRisk.Warn);
    }

    [Fact]
    public void Unknown_BaselineFileMissingFromCurrent_ReceivesZeroWeight_AndPenalty()
    {
        // File is in the diff and in baseline but not in current IEG report → UNKNOWN.
        var report = TestData.SmallReport();
        var baseline = TestData.BaselineFor(report);
        // Add a phantom file to the baseline so it counts as "in baseline".
        var dict = baseline.TierByFile.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        dict["/repo/src/A/Removed.cs"] = TierConstants.Medium;
        baseline = baseline with { TierByFile = dict };

        var engine = new PrScoringEngine();
        var pr = engine.Score(new[] { "/repo/src/A/Removed.cs" }, report, baseline,
                              NoRegression, NoLines, NeutralSignals);

        pr.Files[0].Tier.Should().Be(TierConstants.Unknown);
        pr.Files[0].Weight.Should().Be(0.0);
        pr.Files[0].Penalty.Should().BeGreaterThan(0);
    }

    [Fact]
    public void DiffSize_AmplifiesPenalty_LogarithmicallyAndDeterministically()
    {
        // Use the genuine-failure penalty path so the file gets a 0.5 base
        // penalty WITHOUT changing tier semantics. Tier MEDIUM (weight 0.6)
        // leaves headroom to observe the score drop.
        var report = TestData.SmallReport();
        var baseline = TestData.BaselineFor(report);
        var engine = new PrScoringEngine();

        var src = "/repo/src/A/Bar.cs"; // MEDIUM in TestData
        var changed = new[] { src };

        var failure = new IegFailure(src, "NO_TEST_PROJECT", "synthesized");
        var regressions = new RegressionReport(
            Array.Empty<string>(), Array.Empty<TierDowngrade>(),
            new[] { failure }, Array.Empty<IegFailure>());

        // 1-line diff → multiplier log2(2)=1 → penalty = 0.5 * 1 = 0.5
        var prSmall = engine.Score(changed, report, baseline, regressions,
            new Dictionary<string, int>(StringComparer.Ordinal) { [src] = 1 }, NeutralSignals);

        // 7-line diff → multiplier log2(8)=3 → penalty = 0.5 * 3 = 1.5
        var prLarge = engine.Score(changed, report, baseline, regressions,
            new Dictionary<string, int>(StringComparer.Ordinal) { [src] = 7 }, NeutralSignals);

        prSmall.Files[0].Penalty.Should().Be(0.5);
        prLarge.Files[0].Penalty.Should().Be(1.5);
        // weight 0.6, penalty 0.5 → fileScore 0.1 ; weight 0.6, penalty 1.5 → 0
        prLarge.ScoreOutOf100.Should().BeLessThan(prSmall.ScoreOutOf100);
    }

    [Fact]
    public void HighUnknownRatio_EmitsWarning()
    {
        // 4 changed files, 2 are UNKNOWN_NEW → ratio = 0.5 ≥ threshold (0.30).
        var report = TestData.SmallReport();
        var engine = new PrScoringEngine();

        var changed = new[]
        {
            "/repo/src/A/Foo.cs",       // HIGH
            "/repo/src/A/Bar.cs",       // MEDIUM
            "/repo/src/A/NewOne.cs",    // UNKNOWN_NEW
            "/repo/src/A/NewTwo.cs"     // UNKNOWN_NEW
        };

        var pr = engine.Score(changed, report, baseline: null, NoRegression, NoLines, NeutralSignals);

        pr.Warnings.Should().Contain(w => w.StartsWith("High UNKNOWN ratio"));
    }

    [Fact]
    public void LayerCriticality_IsDeterministic_PerCanonicalPath()
    {
        PrScoringEngine.LayerCriticality("/repo/src/Dsr.Architecture.Domain/X.cs").Should().Be(1.0);
        PrScoringEngine.LayerCriticality("/repo/src/Dsr.Architecture.Application/X.cs").Should().Be(0.8);
        PrScoringEngine.LayerCriticality("/repo/src/Dsr.Architecture.Infrastructure.Caching/X.cs").Should().Be(0.6);
        PrScoringEngine.LayerCriticality("/repo/src/Dsr.Architecture.Result/X.cs").Should().Be(0.4);
    }
}
