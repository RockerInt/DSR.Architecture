using Dsr.Ieg.Config;
using Dsr.Ieg.Model;

namespace Dsr.Ieg.Execution;

public static class VerdictAggregator
{
    public static GuardResult Preflight(
        IReadOnlyList<MappingEvidence> evidences,
        IReadOnlyList<MappingFailure> failures,
        GuardOptions options)
    {
        bool hardFail = failures.Any(f =>
            f.Kind != MappingFailureKind.AMBIGUOUS_MAPPING ||
            options.FailOnAmbiguous);

        if (hardFail)
            return Fail("One or more sources have no traceable tests.", evidences, failures);

        // Only evidences present; per-source best-tier. NONE → fail.
        var bestPerSource = evidences
            .GroupBy(e => e.SourceFile)
            .Select(g => (source: g.Key, tier: g.Min(e => e.Tier)));
        if (bestPerSource.Any(b => b.tier == ConfidenceTier.NONE))
            return Fail("Some mappings scored below LOW threshold.", evidences, failures);

        return new GuardResult
        {
            Status = GuardStatus.PASS,
            Summary = "Preflight OK.",
            Details = evidences,
            Failures = failures,
            TestRun = null
        };
    }

    public static GuardResult Finalize(
        IReadOnlyList<MappingEvidence> evidences,
        IReadOnlyList<MappingFailure> failures,
        TestRunSummary? testRun,
        GuardOptions options)
    {
        if (testRun is not null && testRun.Failed > 0)
            return Fail($"{testRun.Failed} test(s) failed.", evidences, failures, testRun);

        bool hasLow = evidences
            .GroupBy(e => e.SourceFile)
            .Any(g => g.Max(e => e.Score) < ConfidenceModelThresholds.Medium
                   && g.Max(e => e.Score) >= ConfidenceModelThresholds.Low);

        if (hasLow)
        {
            return options.StrictMode
                ? Fail("Strict mode: LOW-confidence mappings present.", evidences, failures, testRun)
                : new GuardResult
                {
                    Status = GuardStatus.WARN,
                    Summary = "LOW-confidence mappings present.",
                    Details = evidences,
                    Failures = failures,
                    TestRun = testRun
                };
        }

        return new GuardResult
        {
            Status = GuardStatus.PASS,
            Summary = testRun is null
                ? "All mappings at MEDIUM+. Tests not executed."
                : "All mappings at MEDIUM+ and tests passed.",
            Details = evidences,
            Failures = failures,
            TestRun = testRun
        };
    }

    private static GuardResult Fail(string msg, IReadOnlyList<MappingEvidence> ev,
        IReadOnlyList<MappingFailure> fs, TestRunSummary? tr = null) =>
        new() { Status = GuardStatus.FAIL, Summary = msg, Details = ev, Failures = fs, TestRun = tr };
}

internal static class ConfidenceModelThresholds
{
    public const double Low = Dsr.Ieg.Mapping.ConfidenceModel.T_Low;
    public const double Medium = Dsr.Ieg.Mapping.ConfidenceModel.T_Medium;
}
