using Dsr.Qgs.Core;
using Dsr.Qgs.Gate;
using Dsr.Qgs.Tests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace Dsr.Qgs.Tests.Core;

public class RepoPathTests
{
    [Theory]
    [InlineData("/home/runner/work/r/src/A/Foo.cs", "/home/runner/work/r", "src/A/Foo.cs")]
    [InlineData("/home/runner/work/r/src/A/Foo.cs", "/home/runner/work/r/", "src/A/Foo.cs")]
    [InlineData("/old/checkout/Repo/src/A/Foo.cs", "/new/place/Repo", "src/A/Foo.cs")]
    [InlineData("/old/checkout/Repo/tests/A.Tests/FooTests.cs", null, "tests/A.Tests/FooTests.cs")]
    [InlineData("src/A/Foo.cs", "/any", "src/A/Foo.cs")]
    [InlineData("./src/A/Foo.cs", null, "src/A/Foo.cs")]
    [InlineData("src\\A\\Foo.cs", null, "src/A/Foo.cs")]
    [InlineData("/elsewhere/Foo.cs", "/repo", "/elsewhere/Foo.cs")]
    public void Normalize_ProducesRepoRelativeForwardSlashPath(string input, string? root, string expected)
    {
        RepoPath.Normalize(input, root).Should().Be(expected);
    }

    [Fact]
    public async Task LegacyAbsoluteBaseline_MatchesReportFromAnotherCheckout()
    {
        // Arrange: baseline written on one machine, report produced on another.
        var dir = Directory.CreateTempSubdirectory("qgs-repopath-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir, "baseline.json"), """
                {
                  "schemaVersion": 1, "sha": "abc", "capturedAt": "2026-04-20T10:00:00Z",
                  "counts": { "high": 1, "medium": 1, "low": 0, "none": 0, "failures": 1 },
                  "tiers": { "/old/Repo/src/A/Foo.cs": "HIGH", "/old/Repo/src/A/Bar.cs": "MEDIUM" },
                  "confidence": { "/old/Repo/src/A/Foo.cs": 0.9, "/old/Repo/src/A/Bar.cs": 0.6 },
                  "failures": {
                    "genuine": [ { "source": "/old/Repo/src/A/Bar.cs", "kind": "NO_TEST_PROJECT", "detail": "x" } ],
                    "suppressed": []
                  }
                }
                """);
            var reportPath = Path.Combine(dir, "ieg.json");
            await File.WriteAllTextAsync(reportPath, """
                {
                  "status": "FAIL",
                  "details": [
                    { "source": "/ci/work/Repo/src/A/Foo.cs", "tier": "LOW", "confidence": 0.3 },
                    { "source": "/ci/work/Repo/src/A/Bar.cs", "tier": "MEDIUM", "confidence": 0.6 }
                  ],
                  "failures": [ { "source": "/ci/work/Repo/src/A/Bar.cs", "kind": "NO_TEST_PROJECT", "detail": "x" } ]
                }
                """);

            // Act
            var baseline = await new BaselineStore().LoadAsync(dir, CancellationToken.None);
            var report = await new IegReportReader(TestData.Clock, "/ci/work/Repo").ReadAsync(reportPath, CancellationToken.None);
            var r = new RegressionDetector().Detect(baseline!, report,
                new SuppressionRegistry(Array.Empty<Suppression>(), TestData.Clock));

            // Assert: the known failure is not "new", and the real downgrade is visible.
            r.NewGenuineFailures.Should().BeEmpty();
            r.Downgrades.Should().ContainSingle(d => d.Source == "src/A/Foo.cs" && d.From == "HIGH" && d.To == "LOW");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
