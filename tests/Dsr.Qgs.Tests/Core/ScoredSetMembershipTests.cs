using Dsr.Qgs.Core;
using Dsr.Qgs.Tests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace Dsr.Qgs.Tests.Core;

// FS-QGS-RATCHET: pure partition of the prior scored set against the proposed one.
public class ScoredSetMembershipTests
{
    private static ISuppressionRegistry NoRules() =>
        new SuppressionRegistry(Array.Empty<Suppression>(), TestData.Clock);

    private static ISuppressionRegistry EnvRule(string kind, string pattern) =>
        new SuppressionRegistry(new[]
        {
            TestData.RatchetEnvironmentalRule with { Kind = kind, SourcePattern = pattern }
        }, TestData.Clock);

    private static IegFile F(string source, string tier) =>
        new(source, Array.Empty<string>(), 0.5, tier, Array.Empty<string>());

    private static Baseline PriorOf(params IegFile[] files) =>
        TestData.BaselineFor(TestData.SmallReport(files));

    private static IegReport ProposedOf(IReadOnlyList<IegFile> files, params IegFailure[] failures) =>
        TestData.SmallReport(files, failures);

    [Fact]
    public void Compute_ShouldReproduceTheMainCaseCounts()
    {
        var c = TestData.BuildRatchetMainCase();
        var prior = TestData.BaselineFor(c.Prior, c.PriorGenuine, c.PriorSuppressed);

        var m = ScoredSetMembership.Compute(prior, c.Proposed, NoRules());

        m.PriorScoredCount.Should().Be(359);
        m.ProposedScoredCount.Should().Be(411);
        m.IntersectionCount.Should().Be(359);
        m.EnteringCount.Should().Be(52);
        m.EnteringNoneCount.Should().Be(46);
        m.LeavingCount.Should().Be(0);
        m.NetGrowth.Should().Be(52);
        m.PriorIntersectionTenths.Should().Be(1311);
        m.ProposedIntersectionTenths.Should().Be(1398);
        m.IsBootstrap.Should().BeFalse();
        BaselineScore.DisplayScore(m.PriorIntersectionTenths, m.IntersectionCount).Should().Be(36.52);
        BaselineScore.DisplayScore(m.ProposedIntersectionTenths, m.IntersectionCount).Should().Be(38.94);
        BaselineScore.SelfScore(c.Prior.Files).Should().Be(36.52);
        BaselineScore.SelfScore(c.Proposed.Files).Should().Be(34.82);
    }

    [Fact]
    public void Compute_ShouldPartitionIntoSortedIntersectionEnteringAndLeaving()
    {
        var prior = PriorOf(F("src/z.cs", TierConstants.Low), F("src/b.cs", TierConstants.Low),
            F("src/gone2.cs", TierConstants.High), F("src/gone1.cs", TierConstants.High));
        var proposed = ProposedOf(new[]
        {
            F("src/z.cs", TierConstants.Medium), F("src/new2.cs", TierConstants.None),
            F("src/b.cs", TierConstants.Low), F("src/new1.cs", TierConstants.High)
        });

        var m = ScoredSetMembership.Compute(prior, proposed, NoRules());

        m.Intersection.Should().Equal("src/b.cs", "src/z.cs");
        m.Entering.Should().Equal("src/new1.cs", "src/new2.cs");
        m.Leaving.Select(l => l.Source).Should().Equal("src/gone1.cs", "src/gone2.cs");
        m.EnteringNoneCount.Should().Be(1);
        m.NetGrowth.Should().Be(0, "entering 2 minus leaving 2");
        m.PriorIntersectionTenths.Should().Be(6);
        m.ProposedIntersectionTenths.Should().Be(9);
    }

    [Fact]
    public void Compute_ShouldClassifyLeavingAsDeleted_WhenNoProposedFailureForTheSource()
    {
        var prior = PriorOf(F("src/a.cs", TierConstants.High), F("src/b.cs", TierConstants.Low));
        var proposed = ProposedOf(new[] { F("src/a.cs", TierConstants.High) });

        var m = ScoredSetMembership.Compute(prior, proposed, NoRules());

        m.Leaving.Should().Equal(new LeavingFile("src/b.cs", LeavingCause.Deleted));
    }

    [Fact]
    public void Compute_ShouldClassifyLeavingAsSuppressed_WhenAllItsFailuresAreEnvironmental()
    {
        var prior = PriorOf(F("src/a.cs", TierConstants.High), F("src/b.cs", TierConstants.Low));
        var proposed = ProposedOf(new[] { F("src/a.cs", TierConstants.High) },
            new IegFailure("src/b.cs", "NO_TEST_PROJECT", "x"));

        var m = ScoredSetMembership.Compute(prior, proposed, EnvRule("NO_TEST_PROJECT", "src/*.cs"));

        m.Leaving.Should().Equal(new LeavingFile("src/b.cs", LeavingCause.Suppressed));
    }

    [Fact]
    public void Compute_ShouldClassifyLeavingAsBecameFailure_WhenAnyFailureIsGenuine()
    {
        var prior = PriorOf(F("src/a.cs", TierConstants.High), F("src/b.cs", TierConstants.Low),
            F("src/c.cs", TierConstants.Low));
        var proposed = ProposedOf(new[] { F("src/a.cs", TierConstants.High) },
            new IegFailure("src/b.cs", "NO_TEST_PROJECT", "x"),
            // c has one environmental and one genuine failure: still a failure.
            new IegFailure("src/c.cs", "NO_TEST_PROJECT", "x"),
            new IegFailure("src/c.cs", "OTHER_KIND", "x"));

        var m = ScoredSetMembership.Compute(prior, proposed, EnvRule("NO_TEST_PROJECT", "src/c.cs"));

        m.Leaving.Should().Equal(
            new LeavingFile("src/b.cs", LeavingCause.BecameFailure),
            new LeavingFile("src/c.cs", LeavingCause.BecameFailure));
    }

    [Fact]
    public void Compute_ShouldFlagBootstrap_WhenPriorHasNoScoredFiles()
    {
        var m = ScoredSetMembership.Compute(null, TestData.SmallReport(), NoRules());
        var emptyPrior = ScoredSetMembership.Compute(
            TestData.BaselineFor(TestData.SmallReport(Array.Empty<IegFile>())), TestData.SmallReport(), NoRules());

        m.IsBootstrap.Should().BeTrue();
        m.IntersectionCount.Should().Be(0);
        m.EnteringCount.Should().Be(4);
        emptyPrior.IsBootstrap.Should().BeTrue();
    }

    [Fact]
    public void Compute_ShouldNotBeBootstrap_WhenPriorHasFilesButNoneInCommon()
    {
        var prior = PriorOf(F("src/a.cs", TierConstants.High));
        var proposed = ProposedOf(new[] { F("src/other.cs", TierConstants.High) });

        var m = ScoredSetMembership.Compute(prior, proposed, NoRules());

        m.IsBootstrap.Should().BeFalse();
        m.IntersectionCount.Should().Be(0);
    }
}
