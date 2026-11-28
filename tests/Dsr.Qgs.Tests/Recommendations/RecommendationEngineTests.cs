using Dsr.Qgs.Core;
using Dsr.Qgs.Recommendations;
using FluentAssertions;
using Xunit;

namespace Dsr.Qgs.Tests.Recommendations;

public class RecommendationEngineTests
{
    private readonly RecommendationEngine _engine = new();

    [Fact]
    public void NoneTier_DomainLayer_ProducesHighConfidenceAction()
    {
        var rec = _engine.RecommendFor(new RecommendationContext(
            "/repo/src/Dsr.Architecture.Domain/Aggregates/AggregateRoot.cs",
            TierConstants.None, RuleId: null));

        rec.Should().NotBeNull();
        rec!.Confidence.Should().Be(RecommendationConfidence.High);
        rec.Action.Should().Contain("AggregateRootTests.cs");
    }

    [Fact]
    public void HighTier_ReturnsNoRecommendation()
    {
        var rec = _engine.RecommendFor(new RecommendationContext(
            "/repo/src/Dsr.Architecture.Domain/X.cs", TierConstants.High, RuleId: null));
        rec.Should().BeNull();
    }

    [Fact]
    public void UnknownNew_RecommendsRerunningIeg()
    {
        var rec = _engine.RecommendFor(new RecommendationContext(
            "/repo/src/Dsr.Architecture.Application/X.cs", TierConstants.UnknownNew, RuleId: null));
        rec.Should().NotBeNull();
        rec!.Action.Should().Contain("Re-run IEG");
    }

    [Fact]
    public void Failures_NoTestProject_RecommendsCreatingTestProject()
    {
        var failures = new[]
        {
            new IegFailure("/repo/src/Dsr.Architecture.Infrastructure.X/Y.cs", "NO_TEST_PROJECT", "no test project"),
        };
        var recs = _engine.RecommendForFailures(failures);
        recs.Should().HaveCount(1);
        recs[0].Action.Should().Contain("test project");
        recs[0].Confidence.Should().Be(RecommendationConfidence.High);
    }

    [Fact]
    public void Recommendations_AreDeterministic_AcrossInvocations()
    {
        var ctx = new[]
        {
            new RecommendationContext("/repo/src/Dsr.Architecture.Application/A.cs", TierConstants.None, null),
            new RecommendationContext("/repo/src/Dsr.Architecture.Domain/B.cs", TierConstants.None, null),
            new RecommendationContext("/repo/src/Dsr.Architecture.Application/C.cs", TierConstants.Low, null),
        };

        var r1 = _engine.RecommendForFiles(ctx);
        var r2 = _engine.RecommendForFiles(ctx);

        r1.Select(x => x.Action).Should().Equal(r2.Select(x => x.Action));
    }
}
