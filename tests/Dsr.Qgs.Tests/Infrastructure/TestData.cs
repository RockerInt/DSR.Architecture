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
}
