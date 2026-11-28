using System.Diagnostics;
using Dsr.Qgs.Core;

namespace Dsr.Qgs.Diff;

public interface IDiffSizeProvider
{
    // Returns lines changed (added + deleted) per repo-relative file path. Files
    // missing from the result default to 1 line at the call site → log2(2)=1
    // → diff-size multiplier of 1.0 (penalty unchanged).
    Task<IReadOnlyDictionary<string, int>> LinesChangedAsync(
        string baseRef, string? headRef, string repoRoot, CancellationToken ct);
}

public sealed class GitDiffSizeProvider : IDiffSizeProvider
{
    public async Task<IReadOnlyDictionary<string, int>> LinesChangedAsync(
        string baseRef, string? headRef, string repoRoot, CancellationToken ct)
    {
        var range = headRef is null ? baseRef : $"{baseRef}...{headRef}";
        var (stdout, exit) = await RunAsync("git", $"diff --numstat {range}", repoRoot, ct).ConfigureAwait(false);
        if (exit != 0 && headRef is not null)
        {
            (stdout, exit) = await RunAsync("git", $"diff --numstat {baseRef}..{headRef}", repoRoot, ct).ConfigureAwait(false);
        }
        if (exit != 0) return new Dictionary<string, int>(StringComparer.Ordinal);

        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in stdout.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            // numstat format: "<added>\t<deleted>\t<path>". Binary files show "-\t-\t<path>".
            var parts = line.Split('\t');
            if (parts.Length < 3) continue;
            if (!parts[2].EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) continue;

            int added = int.TryParse(parts[0], out var a) ? a : 0;
            int deleted = int.TryParse(parts[1], out var d) ? d : 0;
            result[RepoPath.Normalize(parts[2])] = added + deleted;
        }
        return result;
    }

    private static async Task<(string Stdout, int ExitCode)> RunAsync(
        string fileName, string args, string workingDir, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(fileName, args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workingDir
        };
        using var p = Process.Start(psi)!;
        var stdoutTask = p.StandardOutput.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct).ConfigureAwait(false);
        return (await stdoutTask.ConfigureAwait(false), p.ExitCode);
    }
}
