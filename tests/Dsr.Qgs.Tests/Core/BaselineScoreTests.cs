using Dsr.Qgs.Core;
using Dsr.Qgs.Tests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace Dsr.Qgs.Tests.Core;

// FS-QGS-FORMULA: the ratchet's single score is the unweighted tier mean,
// independent of layer (unlike the impact-weighted PR score).
public class BaselineScoreTests
{
    [Fact]
    public void SelfScore_ShouldBeUnweightedTierMean()
    {
        // (1.0 + 0.6 + 0.3 + 0) / 4 = 47.50
        BaselineScore.SelfScore(TestData.SmallReport().Files).Should().Be(47.50);
    }

    [Fact]
    public void SelfScore_ShouldIgnoreLayer_WhenTiersAreMixedAcrossDomainApplicationInfrastructure()
    {
        var files = new[]
        {
            File("src/Dsr.Architecture.Domain/Order.cs", TierConstants.None),
            File("src/Dsr.Architecture.Domain/Money.cs", TierConstants.None),
            File("src/Dsr.Architecture.Application/Transaction.cs", TierConstants.Low),
            File("src/Dsr.Architecture.Application/Logging.cs", TierConstants.Medium),
            File("src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/Repo.cs", TierConstants.High),
            File("src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/Ctx.cs", TierConstants.High),
        };

        // (0 + 0 + 0.3 + 0.6 + 1.0 + 1.0) / 6 = 48.33
        BaselineScore.SelfScore(files).Should().Be(48.33);
    }

    [Fact]
    public void SelfScore_ShouldBe100_WhenNoFiles()
    {
        BaselineScore.SelfScore(Array.Empty<IegFile>()).Should().Be(100.0);
    }

    [Theory]
    [InlineData(TierConstants.High, 10)]
    [InlineData(TierConstants.Medium, 6)]
    [InlineData(TierConstants.Low, 3)]
    [InlineData(TierConstants.None, 0)]
    [InlineData(TierConstants.Unknown, 0)]
    [InlineData(TierConstants.UnknownNew, 0)]
    public void TenthsOf_ShouldReturnTheSingleWeightDefinition(string tier, int expected)
    {
        BaselineScore.TenthsOf(tier).Should().Be(expected);
    }

    [Theory]
    [InlineData(TierConstants.High, 1.0)]
    [InlineData(TierConstants.Medium, 0.6)]
    [InlineData(TierConstants.Low, 0.3)]
    public void SelfScore_ShouldDeriveEachWeightFromTheTenths_ForASingleFile(string tier, double weight)
    {
        BaselineScore.SelfScore(new[] { File("src/x.cs", tier) }).Should().Be(Math.Round(weight * 100.0, 2));
    }

    [Theory]
    [InlineData(1311, 359, 1311, 359, false)] // identical intersection: equality is not a drop, no tolerance
    [InlineData(1311, 359, 1398, 359, false)] // improvement
    [InlineData(1311, 359, 1310, 359, true)]  // one tenth lower
    [InlineData(10, 2, 15, 3, false)]         // 5.0 vs 5.0 across different counts: equal
    [InlineData(10, 2, 14, 3, true)]          // 5.0 vs 4.67
    [InlineData(10, 2, 16, 3, false)]         // 5.0 vs 5.33
    public void HasDropped_ShouldCompareMeansByCrossMultiplication(
        long priorSum, long priorCount, long proposedSum, long proposedCount, bool expected)
    {
        BaselineScore.HasDropped(priorSum, priorCount, proposedSum, proposedCount).Should().Be(expected);
    }

    [Theory]
    [InlineData(1311, 359, 36.52)]
    [InlineData(1398, 359, 38.94)]
    [InlineData(0, 0, 100.0)]
    public void DisplayScore_ShouldRoundTheIntegerMeanToTwoDecimals(long sumTenths, long count, double expected)
    {
        BaselineScore.DisplayScore(sumTenths, count).Should().Be(expected);
    }

    private static IegFile File(string source, string tier) =>
        new(source, Array.Empty<string>(), 0.0, tier, Array.Empty<string>());
}
