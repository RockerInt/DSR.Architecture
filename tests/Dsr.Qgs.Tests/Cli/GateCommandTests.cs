using FluentAssertions;
using Xunit;

namespace Dsr.Qgs.Tests.Cli;

// End-to-end through Program.Main: exit-code contract and the read-only gate mode.
// Each test uses its own temp repo dir; no suppressions, so the system clock is irrelevant.
public class GateCommandTests
{
    private const string Report = """
        {
          "status": "FAIL",
          "details": [ { "source": "src/A/Foo.cs", "tier": "HIGH", "confidence": 0.9 } ],
          "failures": [ { "source": "src/A/Foo.cs", "kind": "NO_TEST_PROJECT", "detail": "x" } ]
        }
        """;

    private const string BaselineWithFailure = """
        {
          "schemaVersion": 1, "sha": "abc", "capturedAt": "2026-04-20T10:00:00Z",
          "counts": { "high": 1, "medium": 0, "low": 0, "none": 0, "failures": 1 },
          "tiers": { "src/A/Foo.cs": "HIGH" }, "confidence": { "src/A/Foo.cs": 0.9 },
          "failures": { "genuine": [ { "source": "src/A/Foo.cs", "kind": "NO_TEST_PROJECT", "detail": "x" } ], "suppressed": [] }
        }
        """;

    private const string BaselineWithoutFailure = """
        {
          "schemaVersion": 1, "sha": "abc", "capturedAt": "2026-04-20T10:00:00Z",
          "counts": { "high": 1, "medium": 0, "low": 0, "none": 0, "failures": 0 },
          "tiers": { "src/A/Foo.cs": "HIGH" }, "confidence": { "src/A/Foo.cs": 0.9 },
          "failures": { "genuine": [], "suppressed": [] }
        }
        """;

    [Fact]
    public async Task Gate_ShouldExit0_WhenNoRegressions()
    {
        using var repo = new TempRepo(BaselineWithFailure);
        (await repo.GateAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Gate_ShouldExit2_WhenNewGenuineFailure()
    {
        using var repo = new TempRepo(BaselineWithoutFailure);
        (await repo.GateAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Gate_ShouldExit3_WhenBaselineMissing()
    {
        using var repo = new TempRepo(baseline: null);
        (await repo.GateAsync()).Should().Be(3);
    }

    [Fact]
    public async Task Gate_ShouldExit3_WhenReportMissing()
    {
        using var repo = new TempRepo(BaselineWithFailure);
        File.Delete(repo.ReportPath);
        (await repo.GateAsync()).Should().Be(3);
    }

    [Fact]
    public async Task Main_ShouldExit3_WhenVerbUnknown()
    {
        (await Program.Main(new[] { "no-such-verb" })).Should().Be(3);
    }

    [Fact]
    public async Task Gate_ShouldWriteTrendAndGateJson_WhenPersistDefault()
    {
        using var repo = new TempRepo(BaselineWithFailure);
        await repo.GateAsync();
        File.Exists(Path.Combine(repo.QgsDir, "trend.jsonl")).Should().BeTrue();
        File.Exists(Path.Combine(repo.QgsDir, "reports", "gate.json")).Should().BeTrue();
    }

    [Fact]
    public async Task Gate_ShouldWriteNothing_WhenNoPersist()
    {
        using var repo = new TempRepo(BaselineWithoutFailure);
        var before = repo.Snapshot();

        var exit = await repo.GateAsync("--no-persist", "--json");

        exit.Should().Be(2, "no-persist must not change the verdict");
        repo.Snapshot().Should().Equal(before);
    }

    private sealed class TempRepo : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("qgs-cli-").FullName;
        public string QgsDir => Path.Combine(Root, ".qgs");
        public string ReportPath => Path.Combine(Root, "ieg.json");

        public TempRepo(string? baseline)
        {
            Directory.CreateDirectory(QgsDir);
            File.WriteAllText(ReportPath, Report);
            if (baseline is not null) File.WriteAllText(Path.Combine(QgsDir, "baseline.json"), baseline);
        }

        public Task<int> GateAsync(params string[] extra) =>
            Program.Main(new[] { "gate", "--mode", "strict", "--repo-root", Root, "--report", ReportPath, "--qgs-dir", QgsDir }
                .Concat(extra).ToArray());

        public IReadOnlyList<string> Snapshot() =>
            Directory.GetFiles(Root, "*", SearchOption.AllDirectories)
                .Select(f => $"{Path.GetRelativePath(Root, f)}:{File.ReadAllText(f).GetHashCode(StringComparison.Ordinal)}")
                .OrderBy(s => s, StringComparer.Ordinal)
                .ToList();

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
