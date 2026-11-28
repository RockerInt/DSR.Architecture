using System.Diagnostics;
using Dsr.Qgs.Core;

namespace Dsr.Qgs.Debt;

// Lightweight churn approximation: counts commits touching each file in a
// configurable window. Returns a normalized 0..1 score per file. Falls back to
// empty dictionary if git is unavailable, so QGS remains offline-capable.
public sealed class ChurnScorer
{
    public async Task<IReadOnlyDictionary<string, double>> ComputeAsync(
        string repoRoot, int days, CancellationToken ct)
    {
        var since = $"--since={days}.days.ago";
        var psi = new ProcessStartInfo("git",
            $"log {since} --name-only --pretty=format:")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = repoRoot
        };

        try
        {
            using var p = Process.Start(psi)!;
            var stdoutTask = p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
            if (p.ExitCode != 0) return new Dictionary<string, double>(StringComparer.Ordinal);

            var raw = await stdoutTask.ConfigureAwait(false);
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var line in raw.Split('\n'))
            {
                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;
                if (!trimmed.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) continue;

                var rel = RepoPath.Normalize(trimmed);
                counts[rel] = counts.GetValueOrDefault(rel, 0) + 1;
            }
            if (counts.Count == 0) return new Dictionary<string, double>(StringComparer.Ordinal);

            int max = counts.Values.Max();
            return counts.ToDictionary(kv => kv.Key, kv => max == 0 ? 0 : (double)kv.Value / max,
                StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, double>(StringComparer.Ordinal);
        }
    }
}
