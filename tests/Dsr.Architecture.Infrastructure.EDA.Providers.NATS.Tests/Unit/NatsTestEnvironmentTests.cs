using System.Text.RegularExpressions;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Infrastructure;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Unit;

/// <summary>
/// Unit tests for the <see cref="NatsTestEnvironment"/> contract: the local
/// skip reason carries a tracking id that resolves to a backlog heading, and
/// the skip/fail decision table. No Docker is used.
/// </summary>
public sealed class NatsTestEnvironmentTests
{
    private const string BacklogFileName = "ARCHITECTURE_BACKLOG.md";
    private static readonly Regex TrackingIdPattern = new(@"[A-Z]+-\d+", RegexOptions.CultureInvariant);

    [Fact]
    [Trait("Category", "Unit")]
    public void LocalSkipReason_ShouldContainTrackingId_WhenRead()
    {
        TrackingIdPattern.IsMatch(NatsTestEnvironment.LocalSkipReason)
            .Should().BeTrue("a skip reason needs a tracking id matching [A-Z]+-\\d+");
        NatsTestEnvironment.LocalSkipReason.Should().Contain(NatsTestEnvironment.TrackingId);
        NatsTestEnvironment.TrackingId.Should().MatchRegex(@"^[A-Z]+(-[A-Z]+)*-\d+$");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TrackingId_ShouldResolveToBacklogHeading_WhenBacklogIsRead()
    {
        var backlog = File.ReadAllText(LocateBacklog());

        backlog.Should().MatchRegex(
            "(?m)^### " + Regex.Escape(NatsTestEnvironment.TrackingId) + ":",
            "the tracking id must resolve to a '### " + NatsTestEnvironment.TrackingId + ":' heading in " + BacklogFileName);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TrackingId_ShouldBeTestingEnv001_WhenRead()
    {
        NatsTestEnvironment.TrackingId.Should().Be("TESTING-ENV-001");
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(false, true, "Start")]
    [InlineData(true, true, "Start")]
    [InlineData(false, false, "SkipLocally")]
    [InlineData(true, false, "FailDockerMissingInCi")]
    public void Decide_ShouldFollowDecisionTable_WhenGivenCiAndDockerState(
        bool isCi, bool isDockerAvailable, string expectedName)
    {
        // Enum is internal; the public Theory signature carries its name (avoids CS0051).
        var expected = Enum.Parse<NatsTestEnvironmentDecision>(expectedName);
        NatsTestEnvironment.Decide(isCi, isDockerAvailable).Should().Be(expected);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CiMissingDockerMessage_ShouldContainTrackingId_WhenRead()
    {
        NatsTestEnvironment.CiMissingDockerMessage.Should().Contain(NatsTestEnvironment.TrackingId);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildCiMissingDockerMessage_ShouldContainTypeMessageAndTrackingId_WhenGivenException()
    {
        var message = NatsTestEnvironment.BuildCiMissingDockerMessage(new HttpRequestException("refused"));

        message.Should().Contain(typeof(HttpRequestException).FullName!);
        message.Should().Contain("refused");
        message.Should().Contain(NatsTestEnvironment.TrackingId);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildCiMissingDockerMessage_ShouldContainNoEndpointCauseAndTrackingId_WhenGivenNull()
    {
        var message = NatsTestEnvironment.BuildCiMissingDockerMessage(null);

        message.Should().Contain("no Docker endpoint could be resolved");
        message.Should().Contain(NatsTestEnvironment.TrackingId);
    }

    private static string LocateBacklog()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, BacklogFileName);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException(
            "Could not locate " + BacklogFileName + " above the test output directory.", BacklogFileName);
    }
}
