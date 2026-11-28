using Dsr.Qgs.Core;

namespace Dsr.Qgs.Gate;

public sealed record RegressionReport(
    IReadOnlyList<string> NewNone,
    IReadOnlyList<TierDowngrade> Downgrades,
    IReadOnlyList<IegFailure> NewGenuineFailures,
    IReadOnlyList<IegFailure> NewEnvironmentalFailures);

public sealed record TierDowngrade(string Source, string From, string To);

public enum GateMode { Strict, NonStrict }

public enum GateOutcome { Pass, Warn, Fail }

public sealed record GateDecision(
    GateOutcome Outcome,
    GateMode Mode,
    IReadOnlyList<string> Reasons,
    RegressionReport Regressions);

public static class ExitCodeMapper
{
    // PASS=0, WARN=0, FAIL=2. Configuration errors → exit 3 from Program (ExitConfigError).
    public static int Map(GateOutcome outcome) => outcome switch
    {
        GateOutcome.Pass => 0,
        GateOutcome.Warn => 0,
        GateOutcome.Fail => 2,
        _ => 2
    };
}
