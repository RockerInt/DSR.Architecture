using Dsr.Qgs.Core;
using Dsr.Qgs.Tests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace Dsr.Qgs.Tests.Core;

public class BaselineDriftRuleTests
{
    private static BaselineMeta Meta(double score) =>
        new(BaselineMetaIo.CurrentSchemaVersion, TestData.FixedSha,
            TestData.FixedTime, score, 1, 1, 1, 1, 0);

    [Fact]
    public void Allow_WhenNoRegressions_AndScoreEqualOrBetter()
    {
        var d = BaselineDriftRule.Evaluate(Meta(50.0), 0, 0, 0, 60.0);
        d.Allow.Should().BeTrue();
    }

    [Fact]
    public void Refuse_WhenNewNoneCount_GreaterThanZero()
    {
        var d = BaselineDriftRule.Evaluate(Meta(50.0), newNoneCount: 1, downgradeCount: 0, newGenuineFailureCount: 0, proposedScore: 99.0);
        d.Allow.Should().BeFalse();
        d.Reasons.Should().Contain(r => r.Contains("new NONE"));
    }

    [Fact]
    public void Refuse_WhenDowngrades_GreaterThanZero()
    {
        var d = BaselineDriftRule.Evaluate(Meta(50.0), newNoneCount: 0, downgradeCount: 3, newGenuineFailureCount: 0, proposedScore: 99.0);
        d.Allow.Should().BeFalse();
        d.Reasons.Should().Contain(r => r.Contains("tier downgrade"));
    }

    private static ScoredSetMembership Membership(
        int intersection, long priorTenths, long proposedTenths, bool bootstrap = false,
        int priorScored = 0, int proposedScored = 0, int entering = 0, int leaving = 0) =>
        new(
            Intersection: Enumerable.Range(0, intersection).Select(i => $"src/c{i}.cs").ToList(),
            Entering: Enumerable.Range(0, entering).Select(i => $"src/n{i}.cs").ToList(),
            Leaving: Enumerable.Range(0, leaving).Select(i => new LeavingFile($"src/l{i}.cs", LeavingCause.Deleted)).ToList(),
            PriorScoredCount: priorScored,
            ProposedScoredCount: proposedScored,
            EnteringNoneCount: 0,
            PriorIntersectionTenths: priorTenths,
            ProposedIntersectionTenths: proposedTenths,
            IsBootstrap: bootstrap);

    [Fact]
    public void Refuse_WhenLikeForLikeScore_DropsBelowPrior()
    {
        // Fed directly as integer sums: the downgrade refusal is not bypassed, it is simply not triggered here.
        var d = BaselineDriftRule.Evaluate(Meta(80.0), 0, 0, 0, proposedScore: 99.0, Membership(359, 1311, 1310));

        d.Allow.Should().BeFalse();
        d.Reasons.Should().Equal("refusing update: like-for-like score dropped (proposed 36.49 < prior 36.52 over 359 common file(s))");
    }

    [Fact]
    public void Allow_WhenGlobalScoreDrops_ButLikeForLikeHolds()
    {
        var d = BaselineDriftRule.Evaluate(Meta(36.52), 0, 0, 0, proposedScore: 34.82, Membership(359, 1311, 1398));

        d.Allow.Should().BeTrue();
        d.Reasons.Should().Equal("allow update: no regressions vs prior baseline (like-for-like proposed 38.94 >= prior 36.52 over 359 common file(s))");
    }

    [Fact]
    public void Allow_WhenLikeForLikeIsEqual()
    {
        var d = BaselineDriftRule.Evaluate(Meta(50.0), 0, 0, 0, 10.0, Membership(4, 190, 190));
        d.Allow.Should().BeTrue();
    }

    [Fact]
    public void Refuse_WhenIntersectionIsEmpty_AndPriorIsNotBootstrap()
    {
        var d = BaselineDriftRule.Evaluate(Meta(50.0), 0, 0, 0, 99.0,
            Membership(0, 0, 0, bootstrap: false, priorScored: 4, proposedScored: 2, entering: 2, leaving: 4));

        d.Allow.Should().BeFalse();
        d.Reasons.Should().Equal("refusing update: no comparable files (prior scored 4, proposed scored 2, entering 2, leaving 4)");
    }

    [Fact]
    public void Allow_WhenIntersectionIsEmpty_AndPriorIsBootstrap()
    {
        var d = BaselineDriftRule.Evaluate(Meta(50.0), 0, 0, 0, 99.0,
            Membership(0, 0, 0, bootstrap: true, priorScored: 0, proposedScored: 4, entering: 4));

        d.Allow.Should().BeTrue();
    }

    [Fact]
    public void Refuse_ShouldReportReasonsInOrder_ComparabilityDowngradeNewNoneNewGenuine()
    {
        var d = BaselineDriftRule.Evaluate(Meta(50.0), newNoneCount: 2, downgradeCount: 3, newGenuineFailureCount: 4, 99.0,
            Membership(0, 0, 0, bootstrap: false, priorScored: 1, proposedScored: 1, entering: 1, leaving: 1));

        d.Allow.Should().BeFalse();
        d.Reasons.Should().Equal(
            "refusing update: no comparable files (prior scored 1, proposed scored 1, entering 1, leaving 1)",
            "refusing update: 3 tier downgrade(s) vs baseline",
            "refusing update: 2 new NONE file(s) vs baseline",
            "refusing update: 4 new genuine failure(s) vs baseline");
    }

    [Fact]
    public void Refuse_ShouldPutLikeForLikeLast_WhenDowngradesAreAlsoPresent()
    {
        var d = BaselineDriftRule.Evaluate(Meta(50.0), 0, downgradeCount: 1, 0, 99.0, Membership(10, 100, 90));

        d.Reasons.Should().HaveCount(2);
        d.Reasons[0].Should().Be("refusing update: 1 tier downgrade(s) vs baseline");
        d.Reasons[1].Should().StartWith("refusing update: like-for-like score dropped");
    }

    [Fact]
    public void Evaluate_ShouldNotCompareAgainstPriorLastScore_WhenMembershipIsGiven()
    {
        var d = BaselineDriftRule.Evaluate(Meta(100.0), 0, 0, 0, proposedScore: 1.0, Membership(5, 30, 30));
        d.Allow.Should().BeTrue();
    }

    [Fact]
    public void Allow_WhenPriorMissing_AndOtherChecksPass()
    {
        var d = BaselineDriftRule.Evaluate(prior: null, 0, 0, 0, 1.0);
        d.Allow.Should().BeTrue();
    }

    [Fact]
    public void Refuse_WhenOneNewGenuineFailure_EvenIfScoreImproves()
    {
        var d = BaselineDriftRule.Evaluate(Meta(50.0), newNoneCount: 0, downgradeCount: 0, newGenuineFailureCount: 1, proposedScore: 99.0);
        d.Allow.Should().BeFalse();
        d.Reasons.Should().Contain("refusing update: 1 new genuine failure(s) vs baseline");
    }

    [Fact]
    public void Allow_WhenZeroNewGenuineFailures_AndScoreEqual()
    {
        var d = BaselineDriftRule.Evaluate(Meta(50.0), newNoneCount: 0, downgradeCount: 0, newGenuineFailureCount: 0, proposedScore: 50.0);
        d.Allow.Should().BeTrue();
    }
}
