using Dsr.Qgs.Core;
using Dsr.Qgs.Tests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace Dsr.Qgs.Tests.Core;

// FS-QGS-FORMULA: GlobalSuppressions.cs is excluded at the single read point, by exact
// file name only. Each test uses its own temp dir.
public class IegReportExclusionTests
{
    private const string Report = """
        {
          "status": "FAIL",
          "details": [
            { "source": "src/A/Foo.cs",                       "tier": "HIGH", "confidence": 0.9 },
            { "source": "src/A/GlobalSuppressions.cs",        "tier": "NONE", "confidence": 0.0 },
            { "source": "src/B/Nested/GlobalSuppressions.cs", "tier": "NONE", "confidence": 0.0 },
            { "source": "src/A/GlobalSuppressionsHelper.cs",  "tier": "NONE", "confidence": 0.0 },
            { "source": "src/A/Suppressions.cs",              "tier": "NONE", "confidence": 0.0 },
            { "source": "src/A/globalsuppressions.cs",        "tier": "NONE", "confidence": 0.0 }
          ],
          "failures": [
            { "source": "src/A/GlobalSuppressions.cs", "kind": "NO_TEST_PROJECT", "detail": "x" },
            { "source": "src/A/Suppressions.cs",       "kind": "NO_TEST_PROJECT", "detail": "x" }
          ]
        }
        """;

    [Fact]
    public async Task ReadAsync_ShouldDropGlobalSuppressionsCs_FromDetailsAndFailures()
    {
        var report = await ReadAsync();

        report.Files.Select(f => f.Source).Should().BeEquivalentTo(
            "src/A/Foo.cs",
            "src/A/GlobalSuppressionsHelper.cs",
            "src/A/Suppressions.cs",
            "src/A/globalsuppressions.cs");
        report.Failures.Select(f => f.Source).Should().Equal("src/A/Suppressions.cs");
    }

    [Theory]
    [InlineData("src/A/GlobalSuppressionsHelper.cs")]
    [InlineData("src/A/Suppressions.cs")]
    [InlineData("src/A/globalsuppressions.cs")]
    public async Task ReadAsync_ShouldKeep_FilesWhoseNameIsNotExactlyGlobalSuppressionsCs(string source)
    {
        var report = await ReadAsync();

        report.Files.Should().Contain(f => f.Source == source);
    }

    private static async Task<IegReport> ReadAsync()
    {
        var dir = Directory.CreateTempSubdirectory("qgs-excl-").FullName;
        try
        {
            var path = Path.Combine(dir, "ieg.json");
            await File.WriteAllTextAsync(path, Report);
            return await new IegReportReader(TestData.Clock, dir).ReadAsync(path, CancellationToken.None);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
