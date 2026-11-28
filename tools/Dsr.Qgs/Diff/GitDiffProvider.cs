using System.Diagnostics;
using Dsr.Qgs.Core;

namespace Dsr.Qgs.Diff;

public interface IGitDiffProvider
{
    Task<IReadOnlyList<string>> ChangedCSharpFilesAsync(string baseRef, string? headRef, string repoRoot, CancellationToken ct);
    Task<string> CurrentShaAsync(string repoRoot, CancellationToken ct);
}

public sealed class GitDiffProvider : IGitDiffProvider
{
    public async Task<IReadOnlyList<string>> ChangedCSharpFilesAsync(
        string baseRef, string? headRef, string repoRoot, CancellationToken ct)
    {
        // 'git diff --name-only baseRef...headRef' shows files changed on the
        // headRef branch since it diverged from baseRef. Falls back to two-dot if
        // three-dot fails (shallow clone scenario).
        var range = headRef is null ? baseRef : $"{baseRef}...{headRef}";
        var args = $"diff --name-only --diff-filter=ACMR {range}";

        var (stdout, exit) = await RunAsync("git", args, repoRoot, ct).ConfigureAwait(false);
        if (exit != 0 && headRef is not null)
        {
            (stdout, exit) = await RunAsync("git", $"diff --name-only --diff-filter=ACMR {baseRef}..{headRef}", repoRoot, ct).ConfigureAwait(false);
        }
        if (exit != 0)
            return Array.Empty<string>();

        var files = stdout
            .Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Select(l => RepoPath.Normalize(l.Trim()))
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();
        return files;
    }

    public async Task<string> CurrentShaAsync(string repoRoot, CancellationToken ct)
    {
        var (stdout, exit) = await RunAsync("git", "rev-parse HEAD", repoRoot, ct).ConfigureAwait(false);
        return exit == 0 ? stdout.Trim() : "";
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
