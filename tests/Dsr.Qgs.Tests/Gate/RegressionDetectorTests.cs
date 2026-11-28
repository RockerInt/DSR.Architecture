using Dsr.Qgs.Core;
using Dsr.Qgs.Gate;
using Dsr.Qgs.Tests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace Dsr.Qgs.Tests.Gate;

public class RegressionDetectorTests
{
    private static SuppressionRegistry NoSuppress() =>
        new(Array.Empty<Suppression>(), TestData.Clock);

    [Fact]
    public void NoChange_NoRegressions()
    {
        var report = TestData.SmallReport();
        var baseline = TestData.BaselineFor(report);

        var r = new RegressionDetector().Detect(baseline, report, NoSuppress());

        r.NewNone.Should().BeEmpty();
        r.Downgrades.Should().BeEmpty();
        r.NewGenuineFailures.Should().BeEmpty();
        r.NewEnvironmentalFailures.Should().BeEmpty();
    }

    [Fact]
    public void TierDowngrade_AndNewNone_BothDetected()
    {
        var baseFiles = new[]
        {
            new IegFile("/repo/a.cs", Array.Empty<string>(), 1.0, TierConstants.High, Array.Empty<string>()),
            new IegFile("/repo/b.cs", Array.Empty<string>(), 0.6, TierConstants.Medium, Array.Empty<string>())
        };
        var baseline = TestData.BaselineFor(TestData.SmallReport(baseFiles));

        var current = TestData.SmallReport(new[]
        {
            new IegFile("/repo/a.cs", Array.Empty<string>(), 0.5, TierConstants.Low, Array.Empty<string>()),  // downgrade HIGH→LOW
            new IegFile("/repo/b.cs", Array.Empty<string>(), 0.0, TierConstants.None, Array.Empty<string>())  // newNone (and downgrade)
        });

        var r = new RegressionDetector().Detect(baseline, current, NoSuppress());

        r.NewNone.Should().BeEquivalentTo(new[] { "/repo/b.cs" });
        r.Downgrades.Should().HaveCount(2);
    }

    [Fact]
    public void EnvironmentalFailures_AreSeparated_FromGenuine()
    {
        var report = TestData.SmallReport(failures: new[]
        {
            new IegFailure("/repo/x.cs", "NO_MAPPING_FOUND", "source file not found on disk"),
            new IegFailure("/repo/y.cs", "NO_TEST_PROJECT", "no test project")
        });
        var baseline = TestData.BaselineFor(report);

        var rule = new Suppression(
            Id: "11111111-1111-4111-8111-111111111111",
            Kind: "NO_MAPPING_FOUND",
            SourcePattern: "**/*.cs",
            DetailPattern: "^source file not found on disk$",
            Reason: "test",
            CreatedAt: TestData.FixedTime,
            ExpiresAt: TestData.FixedTime.AddDays(30),
            CreatedBy: "test");
        var registry = new SuppressionRegistry(new[] { rule }, TestData.Clock);

        var r = new RegressionDetector().Detect(baseline, report, registry);

        r.NewEnvironmentalFailures.Should().HaveCount(1);
        r.NewGenuineFailures.Should().HaveCount(1);
        r.NewGenuineFailures[0].Source.Should().Be("/repo/y.cs");
    }
}
