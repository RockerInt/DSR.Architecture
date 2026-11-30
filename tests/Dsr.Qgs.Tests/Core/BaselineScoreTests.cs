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

    private static IegFile File(string source, string tier) =>
        new(source, Array.Empty<string>(), 0.0, tier, Array.Empty<string>());
}
