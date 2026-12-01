using System.Text.Json;
using System.Globalization;
using Dsr.Qgs.Core;
using Dsr.Qgs.Tests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace Dsr.Qgs.Tests.Cli;

// FS-QGS-FORMULA. End-to-end through Program.Main: 'baseline create' writes the meta,
// 'baseline update' decides against it. Console output is captured, so this class runs
// in a non-parallel collection. Each test uses its own temp repo dir (not a git repo).
[Collection(ConsoleCaptureCollection.Name)]
public class BaselineUpdateCommandTests
{
    // Same layer only: the stored and compared scores already agreed here before the fix.
    private const string SingleLayerDetails = """
        { "source": "src/A/Foo.cs", "tier": "HIGH",   "confidence": 0.9 },
        { "source": "src/A/Bar.cs", "tier": "MEDIUM", "confidence": 0.6 },
        { "source": "src/A/Baz.cs", "tier": "LOW",    "confidence": 0.3 },
        { "source": "src/A/Qux.cs", "tier": "NONE",   "confidence": 0.0 }
        """;

    // Mixed tiers across Domain / Application / Infrastructure: the impact-weighted
    // engine (Domain weighs most) scores this below the unweighted self-score, the
    // shape of the real refusal on main (engine 35.36 vs stored 36.45 on the same tiers).
    private const string MixedLayerDetails = """
        { "source": "src/Dsr.Architecture.Domain/Order.cs",                       "tier": "NONE",   "confidence": 0.0 },
        { "source": "src/Dsr.Architecture.Domain/Money.cs",                       "tier": "NONE",   "confidence": 0.0 },
        { "source": "src/Dsr.Architecture.Application/Behaviors/Transaction.cs",  "tier": "LOW",    "confidence": 0.3 },
        { "source": "src/Dsr.Architecture.Application/Behaviors/Logging.cs",      "tier": "MEDIUM", "confidence": 0.6 },
        { "source": "src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/Repo.cs", "tier": "HIGH", "confidence": 0.9 },
        { "source": "src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/Ctx.cs",  "tier": "HIGH", "confidence": 0.9 }
        """;

    public static TheoryData<string, double, int> IdenticalReports => new()
    {
        // (1.0 + 0.6 + 0.3 + 0) / 4 = 47.50
        { SingleLayerDetails, 47.50, 4 },
        // (0 + 0 + 0.3 + 0.6 + 1.0 + 1.0) / 6 = 48.33
        { MixedLayerDetails, 48.33, 6 },
    };

    [Theory]
    [MemberData(nameof(IdenticalReports))]
    public async Task Update_ShouldAllow_WhenReportIsIdenticalToTheBaselineWrittenByCreate(string details, double expectedSelfScore, int fileCount)
    {
        using var repo = new TempRepo(Report(details));
        (await repo.RunAsync("baseline", "create")).Exit.Should().Be(0);
        repo.MetaLastScore().Should().Be(expectedSelfScore);

        var update = await repo.RunAsync("baseline", "update");

        update.Exit.Should().Be(0, "an unchanged report can never be a ratchet regression; stderr: {0}", update.Err);
        update.Out.Should().Contain("anti-drift checks passed");
        var score = expectedSelfScore.ToString("F2", CultureInfo.InvariantCulture);
        update.Out.Should().Contain($"global score prior {score} -> proposed {score}",
            "the global score is printed from the same formula as the stored one");
        update.Out.Should().Contain($"like-for-like score prior {score} -> proposed {score} over {fileCount} common file(s)",
            "an identical report is equal on the intersection, with no tolerance");
        update.Out.Should().Contain($"like-for-like proposed {score} >= prior {score} over {fileCount} common file(s)");
        repo.MetaLastScore().Should().Be(expectedSelfScore);
    }

    [Fact]
    public async Task Update_ShouldRefuse_WhenReportHasOneNewGenuineFailure()
    {
        using var repo = new TempRepo(Report(SingleLayerDetails));
        (await repo.RunAsync("baseline", "create")).Exit.Should().Be(0);
        repo.WriteReport(Report(SingleLayerDetails,
            """{ "source": "src/A/Foo.cs", "kind": "NO_TEST_PROJECT", "detail": "x" }"""));

        var update = await repo.RunAsync("baseline", "update");

        update.Exit.Should().Be(2);
        update.Err.Should().Contain("refusing update: 1 new genuine failure(s) vs baseline");
    }

    [Fact]
    public async Task Update_ShouldAllow_WhenOnlyNewEnvironmentalFailures()
    {
        using var repo = new TempRepo(Report(SingleLayerDetails));
        (await repo.RunAsync("baseline", "create")).Exit.Should().Be(0);
        repo.WriteSuppression(kind: "NO_TEST_PROJECT", sourcePattern: "src/A/**/*.cs");
        repo.WriteReport(Report(SingleLayerDetails,
            """{ "source": "src/A/Foo.cs", "kind": "NO_TEST_PROJECT", "detail": "x" }"""));

        var update = await repo.RunAsync("baseline", "update");

        update.Exit.Should().Be(0, "suppressed (environmental) failures are not ratchet regressions; stderr: {0}", update.Err);
        update.Out.Should().Contain("anti-drift checks passed");
    }

    [Fact]
    public async Task BaselineCreate_ShouldExcludeGlobalSuppressionsCs_AndPrintTheExcludedCount()
    {
        using var repo = new TempRepo(Report(
            SingleLayerDetails + """
            ,
            { "source": "src/A/GlobalSuppressions.cs",       "tier": "NONE", "confidence": 0.0 },
            { "source": "src/A/GlobalSuppressionsHelper.cs", "tier": "NONE", "confidence": 0.0 }
            """,
            """{ "source": "src/A/GlobalSuppressions.cs", "kind": "NO_TEST_PROJECT", "detail": "x" }"""));

        var create = await repo.RunAsync("baseline", "create");

        create.Exit.Should().Be(0);
        create.Out.Should().Contain("excluded: 1 file entries, 1 failures (GlobalSuppressions.cs)");
        var tiers = repo.BaselineTierKeys();
        tiers.Should().NotContain("src/A/GlobalSuppressions.cs");
        tiers.Should().Contain("src/A/GlobalSuppressionsHelper.cs");
        repo.MetaLastScore().Should().Be(38.00, "(1.0 + 0.6 + 0.3 + 0 + 0) / 5 = 38.00");
    }

    [Fact]
    public async Task Gate_ShouldPrintTheExcludedCount()
    {
        using var repo = new TempRepo(Report(
            SingleLayerDetails + """
            ,
            { "source": "src/B/GlobalSuppressions.cs", "tier": "NONE", "confidence": 0.0 }
            """));
        (await repo.RunAsync("baseline", "create")).Exit.Should().Be(0);

        var gate = await repo.RunAsync("gate", "--mode", "strict", "--no-persist");

        gate.Exit.Should().Be(0);
        gate.Out.Should().Contain("excluded: 1 file entries, 0 failures (GlobalSuppressions.cs)");
    }

    // ---- FS-QGS-RATCHET ----

    private static string ToIegJson(IegReport r) => System.Text.Json.JsonSerializer.Serialize(new
    {
        status = "FAIL",
        details = r.Files.Select(f => new { source = f.Source, tier = f.Tier, confidence = f.Confidence }),
        failures = r.Failures.Select(f => new { source = f.Source, kind = f.Kind, detail = f.Detail })
    });

    [Fact]
    public async Task Update_ShouldAccept_TheMainCaseWithoutForce()
    {
        var c = TestData.BuildRatchetMainCase();
        using var repo = new TempRepo(ToIegJson(c.Prior));
        repo.WriteSuppression(TestData.RatchetEnvironmentalKind, TestData.RatchetEnvironmentalSourcePattern);
        var create = await repo.RunAsync("baseline", "create");
        create.Exit.Should().Be(0, "stderr: {0}", create.Err);
        repo.MetaLastScore().Should().Be(36.52);
        repo.MetaValue("likeForLikeScore").ValueKind.Should().Be(JsonValueKind.Null);
        // The 11 formerly suppressed failures are no longer suppressed, and the 7 remaining failures are
        // all in the prior genuine set.
        repo.DeleteSuppression();
        repo.WriteReport(ToIegJson(c.Proposed));

        var update = await repo.RunAsync("baseline", "update");

        update.Exit.Should().Be(0, "the ratchet must accept the main case without --force; stderr: {0}", update.Err);
        update.Err.Should().NotContain("refusing update");
        update.Out.Should().Contain("global score prior 36.52 -> proposed 34.82");
        update.Out.Should().Contain("like-for-like score prior 36.52 -> proposed 38.94 over 359 common file(s)");
        update.Out.Should().Contain("scored set prior 359, proposed 411, intersection 359, entering 52 (NONE 46), leaving 0, net growth 52");
        update.Out.Should().Contain("anti-drift checks passed");
        update.Out.Should().Contain("like-for-like proposed 38.94 >= prior 36.52 over 359 common file(s)");
        repo.MetaLastScore().Should().Be(34.82);
        repo.MetaValue("likeForLikeScore").GetDouble().Should().Be(38.94);
        repo.MetaValue("enteringCount").GetInt32().Should().Be(52);
        repo.MetaValue("leavingCount").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task Update_ShouldRefuse_ARealTierDowngrade()
    {
        using var repo = new TempRepo(Report(SingleLayerDetails));
        (await repo.RunAsync("baseline", "create")).Exit.Should().Be(0);
        repo.WriteReport(Report(SingleLayerDetails.Replace(
            """{ "source": "src/A/Foo.cs", "tier": "HIGH",   "confidence": 0.9 }""",
            """{ "source": "src/A/Foo.cs", "tier": "MEDIUM", "confidence": 0.6 }""")));

        var update = await repo.RunAsync("baseline", "update");

        update.Exit.Should().Be(2);
        update.Err.Should().Contain("refusing update: 1 tier downgrade(s) vs baseline");
        repo.MetaLastScore().Should().Be(47.50, "a refused update must not rewrite the sidecar");
    }

    [Fact]
    public async Task Update_ShouldReportAndAccept_AFileLeavingBecauseItWasDeleted()
    {
        using var repo = new TempRepo(Report(SingleLayerDetails));
        (await repo.RunAsync("baseline", "create")).Exit.Should().Be(0);
        repo.WriteReport(Report(WithoutQux()));

        var update = await repo.RunAsync("baseline", "update");

        update.Exit.Should().Be(0, "stderr: {0}", update.Err);
        update.Out.Should().Contain("leaving 1, net growth -1");
        update.Out.Should().Contain("  leaving: src/A/Qux.cs (deleted)");
        repo.MetaValue("leavingCount").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Update_ShouldReportAndAccept_AFileLeavingBecauseItWasSuppressed()
    {
        using var repo = new TempRepo(Report(SingleLayerDetails));
        (await repo.RunAsync("baseline", "create")).Exit.Should().Be(0);
        repo.WriteSuppression(kind: "NO_TEST_PROJECT", sourcePattern: "src/A/**/*.cs");
        repo.WriteReport(Report(WithoutQux(),
            """{ "source": "src/A/Qux.cs", "kind": "NO_TEST_PROJECT", "detail": "x" }"""));

        var update = await repo.RunAsync("baseline", "update");

        update.Exit.Should().Be(0, "stderr: {0}", update.Err);
        update.Out.Should().Contain("  leaving: src/A/Qux.cs (suppressed)");
    }

    [Fact]
    public async Task Update_ShouldReportAndRefuse_AFileLeavingBecauseItBecameAGenuineFailure()
    {
        using var repo = new TempRepo(Report(SingleLayerDetails));
        (await repo.RunAsync("baseline", "create")).Exit.Should().Be(0);
        repo.WriteReport(Report(WithoutQux(),
            """{ "source": "src/A/Qux.cs", "kind": "NO_TEST_PROJECT", "detail": "x" }"""));

        var update = await repo.RunAsync("baseline", "update");

        update.Exit.Should().Be(2);
        update.Out.Should().Contain("  leaving: src/A/Qux.cs (became a failure)");
        update.Err.Should().Contain("refusing update: 1 new genuine failure(s) vs baseline");
    }

    [Fact]
    public async Task Update_ShouldRefuse_WhenThereAreNoComparableFiles_AndThePriorIsNotBootstrap()
    {
        using var repo = new TempRepo(Report(SingleLayerDetails));
        (await repo.RunAsync("baseline", "create")).Exit.Should().Be(0);
        repo.WriteReport(Report("""
            { "source": "src/B/One.cs", "tier": "HIGH",   "confidence": 0.9 },
            { "source": "src/B/Two.cs", "tier": "MEDIUM", "confidence": 0.6 }
            """));

        var update = await repo.RunAsync("baseline", "update");

        update.Exit.Should().Be(2);
        update.Err.Should().Contain("refusing update: no comparable files (prior scored 4, proposed scored 2, entering 2, leaving 4)");
    }

    [Fact]
    public async Task Update_ShouldAccept_WhenTheBaselineHasNoScoredFiles()
    {
        using var repo = new TempRepo(Report(""));
        (await repo.RunAsync("baseline", "create")).Exit.Should().Be(0);
        repo.WriteReport(Report(SingleLayerDetails));

        var update = await repo.RunAsync("baseline", "update");

        update.Exit.Should().Be(0, "an empty prior is the bootstrap exception; stderr: {0}", update.Err);
        update.Out.Should().Contain("entering 4 (NONE 1), leaving 0");
        repo.MetaValue("likeForLikeScore").ValueKind.Should().Be(JsonValueKind.Null);
        repo.MetaValue("enteringCount").GetInt32().Should().Be(4);
    }

    private static string WithoutQux() =>
        string.Join("\n", SingleLayerDetails.Split('\n').Where(l => !l.Contains("Qux.cs")))
            .TrimEnd().TrimEnd(',');

    private static string Report(string details, string failures = "") => $$"""
        {
          "status": "FAIL",
          "details": [ {{details}} ],
          "failures": [ {{failures}} ]
        }
        """;

    private sealed record RunResult(int Exit, string Out, string Err);

    private sealed class TempRepo : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("qgs-baseline-").FullName;
        public string QgsDir => Path.Combine(Root, ".qgs");
        public string ReportPath => Path.Combine(Root, "ieg.json");

        public TempRepo(string report)
        {
            Directory.CreateDirectory(QgsDir);
            WriteReport(report);
        }

        public void WriteReport(string report) => File.WriteAllText(ReportPath, report);

        public void WriteSuppression(string kind, string sourcePattern) =>
            File.WriteAllText(Path.Combine(QgsDir, "suppressions.json"), $$"""
                {
                  "schemaVersion": 1,
                  "rules": [ {
                    "id": "test-rule", "kind": "{{kind}}", "sourcePattern": "{{sourcePattern}}",
                    "detailPattern": ".*", "reason": "test", "createdAt": "2026-01-01T00:00:00Z",
                    "expiresAt": "2099-01-01T00:00:00Z", "createdBy": "test"
                  } ]
                }
                """);

        public void DeleteSuppression() => File.Delete(Path.Combine(QgsDir, "suppressions.json"));

        public JsonElement MetaValue(string property)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(QgsDir, "baseline.meta.json")));
            return doc.RootElement.GetProperty(property).Clone();
        }

        public async Task<RunResult> RunAsync(params string[] args)
        {
            var full = args.Concat(new[] { "--repo-root", Root, "--report", ReportPath, "--qgs-dir", QgsDir }).ToArray();
            var (origOut, origErr) = (Console.Out, Console.Error);
            using var outW = new StringWriter();
            using var errW = new StringWriter();
            Console.SetOut(outW);
            Console.SetError(errW);
            try
            {
                var exit = await Program.Main(full);
                return new RunResult(exit, outW.ToString(), errW.ToString());
            }
            finally
            {
                Console.SetOut(origOut);
                Console.SetError(origErr);
            }
        }

        public double MetaLastScore()
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(QgsDir, "baseline.meta.json")));
            return doc.RootElement.GetProperty("lastScore").GetDouble();
        }

        public IReadOnlyList<string> BaselineTierKeys()
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(QgsDir, "baseline.json")));
            return doc.RootElement.GetProperty("tiers").EnumerateObject().Select(p => p.Name).ToList();
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
