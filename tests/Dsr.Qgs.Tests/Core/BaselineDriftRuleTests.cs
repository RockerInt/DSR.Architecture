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

    [Fact]
    public void Refuse_WhenScore_DegradesBelowPrior()
    {
        var d = BaselineDriftRule.Evaluate(Meta(80.0), 0, 0, 0, proposedScore: 79.99);
        d.Allow.Should().BeFalse();
        d.Reasons.Should().Contain(r => r.Contains("proposed score"));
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
