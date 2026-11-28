namespace Dsr.Qgs.Core;

public sealed record TierUpgradeContext(
    Func<string, bool> HasDirectTestFile,
    Func<string, int> TestCountFor);

public interface ITierUpgrader
{
    IegFile Upgrade(IegFile file, TierUpgradeContext ctx);
}

public sealed class TierUpgrader : ITierUpgrader
{
    public IegFile Upgrade(IegFile f, TierUpgradeContext ctx)
    {
        if (!string.Equals(f.Tier, TierConstants.Low, StringComparison.Ordinal))
            return f;

        int votes = 0;
        if (f.Signals.Contains("namespace_match", StringComparer.Ordinal) ||
            f.Signals.Contains("namespace", StringComparer.Ordinal)) votes++;
        if (f.Signals.Contains("di_registration", StringComparer.Ordinal) ||
            f.Signals.Contains("E5", StringComparer.Ordinal)) votes++;
        if (ctx.HasDirectTestFile(f.Source)) votes++;
        if (ctx.TestCountFor(f.Source) >= 2) votes++;

        return votes >= 2
            ? f with { Tier = TierConstants.Medium, Confidence = Math.Max(f.Confidence, 0.55) }
            : f;
    }
}
