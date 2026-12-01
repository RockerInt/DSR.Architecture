using Dsr.Qgs.Core;

namespace Dsr.Qgs.Tests.Infrastructure;

internal static class TestData
{
    // K.2 compliance:
    //  • All time values come from FixedClock instances supplied by the test.
    //  • No randomness, no Guid.NewGuid, no DateTime.Now, no Thread.Sleep.
    //  • All paths are stable strings — no per-test temp churn except where
    //    a test explicitly creates a unique tmp dir.

    public const string FixedSha = "abc1234567890abcdef1234567890abcdef12345";
    public static DateTimeOffset FixedTime { get; } = new(2026, 4, 20, 10, 0, 0, TimeSpan.Zero);
    public static FixedClock Clock { get; } = new(FixedTime);

    public static IegReport SmallReport(
        IReadOnlyList<IegFile>? files = null,
        IReadOnlyList<IegFailure>? failures = null) =>
        new(
            Status: "FAIL",
            Summary: "test",
            Files: files ?? new[]
            {
                new IegFile("/repo/src/A/Foo.cs", new[] { "/repo/tests/A.Tests/FooTests.cs" }, 0.9, TierConstants.High, new[] { "namespace_match" }),
                new IegFile("/repo/src/A/Bar.cs", new[] { "/repo/tests/A.Tests/BarTests.cs" }, 0.6, TierConstants.Medium, new[] { "E5" }),
                new IegFile("/repo/src/A/Baz.cs", new[] { "/repo/tests/A.Tests/X.cs" }, 0.3, TierConstants.Low, Array.Empty<string>()),
                new IegFile("/repo/src/A/Qux.cs", Array.Empty<string>(), 0.0, TierConstants.None, Array.Empty<string>())
            },
            Failures: failures ?? Array.Empty<IegFailure>(),
            Diagnostics: new IegDiagnostics(1, 4, 0, 0, 1, 0, 0),
            Sha: FixedSha,
            GeneratedAt: FixedTime);

    public static Baseline BaselineFor(
        IegReport report,
        IReadOnlyList<IegFailure>? genuine = null,
        IReadOnlyList<IegFailure>? suppressed = null) =>
        new(
            SchemaVersion: BaselineStore.CurrentSchemaVersion,
            Sha: FixedSha,
            CapturedAt: FixedTime,
            TierByFile: report.Files.ToDictionary(f => f.Source, f => f.Tier, StringComparer.Ordinal),
            ConfidenceByFile: report.Files.ToDictionary(f => f.Source, f => f.Confidence, StringComparer.Ordinal),
            SuppressedFailures: suppressed ?? Array.Empty<IegFailure>(),
            GenuineFailures: genuine ?? Array.Empty<IegFailure>(),
            Counts: IegCountsExtensions.Tally(report.Files, (genuine?.Count ?? 0) + (suppressed?.Count ?? 0)));

    // FS-QGS-RATCHET main case (the executed composition that the retired global comparison refused):
    // prior 359 scored files (like-for-like tenths 1311), proposed 411 (intersection tenths 1398 over the
    // same 359, 21 upgrades, 0 downgrades), entering 52 (41 from prior genuine failures, 11 from formerly
    // suppressed failures; 46 at NONE, 5 MEDIUM, 1 LOW), leaving 0. 7 proposed failures, all in the prior
    // genuine set. Global self-score 36.52 -> 34.82. Stable generated paths only (K.2.1).
    public const string RatchetEnvironmentalKind = "NO_MAPPING_FOUND";
    public const string RatchetEnvironmentalSourcePattern = "src/Env/**/*.cs";
    public const string RatchetGenuineKind = "NO_TEST_PROJECT";

    internal sealed record RatchetMainCase(
        IegReport Prior,
        IegReport Proposed,
        IReadOnlyList<IegFailure> PriorGenuine,
        IReadOnlyList<IegFailure> PriorSuppressed);

    public static Suppression RatchetEnvironmentalRule { get; } = new(
        Id: "ratchet-env",
        Kind: RatchetEnvironmentalKind,
        SourcePattern: RatchetEnvironmentalSourcePattern,
        DetailPattern: ".*",
        Reason: "test",
        CreatedAt: FixedTime,
        ExpiresAt: new DateTimeOffset(2099, 1, 1, 0, 0, 0, TimeSpan.Zero),
        CreatedBy: "test");

    public static RatchetMainCase BuildRatchetMainCase()
    {
        var prior = new List<IegFile>();
        var proposed = new List<IegFile>();
        void Both(string source, string priorTier, string proposedTier)
        {
            prior.Add(RatchetFile(source, priorTier));
            proposed.Add(RatchetFile(source, proposedTier));
        }

        // 42 HIGH, 100 MEDIUM, 76 LOW, 120 NONE unchanged (218 + 120 = 338 files).
        for (var i = 0; i < 338; i++)
        {
            var tier = i < 42 ? TierConstants.High
                : i < 142 ? TierConstants.Medium
                : i < 218 ? TierConstants.Low
                : TierConstants.None;
            Both($"src/Core/F{i:D3}.cs", tier, tier);
        }
        // 21 upgrades from LOW: 15 to MEDIUM (+3 tenths), 6 to HIGH (+7 tenths) = +87 tenths.
        for (var i = 338; i < 359; i++)
            Both($"src/Core/F{i:D3}.cs", TierConstants.Low, i < 353 ? TierConstants.Medium : TierConstants.High);

        // 52 entering files: 5 MEDIUM + 1 LOW (33 tenths) + 46 NONE. E00-E40 had a genuine failure in the
        // prior report, E41-E51 (under src/Env) had a suppressed one.
        for (var i = 0; i < 52; i++)
        {
            var tier = i < 5 ? TierConstants.Medium : i == 5 ? TierConstants.Low : TierConstants.None;
            proposed.Add(RatchetFile(i < 41 ? $"src/Enter/E{i:D2}.cs" : $"src/Env/E{i:D2}.cs", tier));
        }

        var genuine = new List<IegFailure>();
        for (var i = 0; i < 41; i++)
            genuine.Add(new IegFailure($"src/Enter/E{i:D2}.cs", RatchetGenuineKind, "x"));
        var stillFailing = new List<IegFailure>();
        for (var j = 0; j < 7; j++)
            stillFailing.Add(new IegFailure($"src/Still/S{j}.cs", RatchetGenuineKind, "x"));
        genuine.AddRange(stillFailing);

        var suppressed = new List<IegFailure>();
        for (var i = 41; i < 52; i++)
            suppressed.Add(new IegFailure($"src/Env/E{i:D2}.cs", RatchetEnvironmentalKind, "x"));

        return new RatchetMainCase(
            Prior: RatchetReport(prior, genuine.Concat(suppressed).ToList()),
            Proposed: RatchetReport(proposed, stillFailing),
            PriorGenuine: genuine,
            PriorSuppressed: suppressed);
    }

    private static IegFile RatchetFile(string source, string tier) =>
        new(source, Array.Empty<string>(), 0.5, tier, Array.Empty<string>());

    private static IegReport RatchetReport(IReadOnlyList<IegFile> files, IReadOnlyList<IegFailure> failures) =>
        SmallReport(files, failures);
}
