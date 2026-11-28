using System.Diagnostics;

namespace Dsr.Architecture.ExecutionGuard;

/// <summary>
/// Stage 1 — discover the changed file set from git.
///
/// CORRECTION: spec §5.2.1 says inputs are from `git diff --name-only`
/// against an unspecified base. Without a defined base ref the same
/// commit hash can yield different change sets, breaking the §2
/// Decision 6 caching guarantee. We therefore require an explicit
/// base ref (defaulting to merge-base with origin/main) and refuse
/// to operate on a dirty working tree by default.
///
/// Also: filtering only `src/**/*.cs` (per spec) silently drops
/// test-only changes (which by §K still need quality validation) and
/// generated files (which legitimately have no SUT). We split the
/// change set into (sutChanges, testChanges, otherChanges) and surface
/// each.
/// </summary>
public sealed class ChangeDetector
{
    private readonly string _repoRoot;

    public ChangeDetector(string repoRoot) => _repoRoot = repoRoot;

    public ChangeSet Detect(string baseRef, bool allowDirty)
    {
        if (!allowDirty && IsDirty())
        {
            // Fail-closed: undefined base + uncommitted changes ⇒ caller must opt in.
            throw new InvalidOperationException(
                "Working tree is dirty. Pass --allow-dirty to include uncommitted changes.");
        }

        var commit = RunGit("rev-parse HEAD").Trim();
        var raw = RunGit($"diff --name-only {baseRef}...HEAD");
        var working = allowDirty ? RunGit("diff --name-only HEAD") : string.Empty;

        var all = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Concat(working.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => s, StringComparer.Ordinal) // determinism
            .ToList();

        // Sort separates concerns — spec §5.2.1 conflated them.
        var sut    = all.Where(p => p.StartsWith("src/", StringComparison.Ordinal) && p.EndsWith(".cs", StringComparison.Ordinal)).ToList();
        var tests  = all.Where(p => p.StartsWith("tests/", StringComparison.Ordinal) && p.EndsWith(".cs", StringComparison.Ordinal)).ToList();
        var other  = all.Except(sut).Except(tests).ToList();

        return new ChangeSet(commit, baseRef, sut, tests, other);
    }

    private bool IsDirty()
    {
        var status = RunGit("status --porcelain").Trim();
        return status.Length > 0;
    }

    private string RunGit(string args)
    {
        var psi = new ProcessStartInfo("git", args)
        {
            WorkingDirectory = _repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {args} exit={p.ExitCode}: {p.StandardError.ReadToEnd()}");
        }
        return stdout;
    }
}

public sealed record ChangeSet(
    string CommitHash,
    string BaseRef,
    IReadOnlyList<string> SutFiles,
    IReadOnlyList<string> TestFiles,
    IReadOnlyList<string> OtherFiles);
