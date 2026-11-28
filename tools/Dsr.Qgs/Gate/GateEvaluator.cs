using Dsr.Qgs.Core;

namespace Dsr.Qgs.Gate;

public interface IGateEvaluator
{
    GateDecision Evaluate(RegressionReport regressions, GateMode mode, IegReport current);
}

public sealed class GateEvaluator : IGateEvaluator
{
    public GateDecision Evaluate(RegressionReport r, GateMode mode, IegReport current)
    {
        var reasons = new List<string>();
        GateOutcome outcome = GateOutcome.Pass;

        void Fail(string why)
        {
            reasons.Add("FAIL: " + why);
            outcome = GateOutcome.Fail;
        }

        void Warn(string why)
        {
            reasons.Add("WARN: " + why);
            if (outcome != GateOutcome.Fail) outcome = GateOutcome.Warn;
        }

        if (mode == GateMode.Strict)
        {
            if (r.NewNone.Count > 0) Fail($"{r.NewNone.Count} new NONE vs baseline");
            if (r.Downgrades.Count > 0) Fail($"{r.Downgrades.Count} tier downgrade(s)");
            if (r.NewGenuineFailures.Count > 0) Fail($"{r.NewGenuineFailures.Count} new genuine failure(s)");
            if (r.NewEnvironmentalFailures.Count > 0)
                Warn($"{r.NewEnvironmentalFailures.Count} environmental failure(s) (suppressed)");
        }
        else
        {
            if (r.NewGenuineFailures.Count > 0) Fail($"{r.NewGenuineFailures.Count} new genuine failure(s)");
            if (r.NewNone.Count > 0) Warn($"{r.NewNone.Count} new NONE file(s)");
            if (r.Downgrades.Count > 0) Warn($"{r.Downgrades.Count} tier downgrade(s)");
            if (r.NewEnvironmentalFailures.Count > 0)
                Warn($"{r.NewEnvironmentalFailures.Count} environmental failure(s) (suppressed)");
        }

        if (reasons.Count == 0) reasons.Add("PASS: no regressions vs baseline");

        return new GateDecision(outcome, mode, reasons, r);
    }
}
