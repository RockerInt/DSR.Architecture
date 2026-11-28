using System.Diagnostics;
using Dsr.Ieg.Model;

namespace Dsr.Ieg.Io;

public static class DiffReader
{
    /// <summary>Reads changeset from a newline-delimited file.
    /// Each line is a repo-relative path.</summary>
    public static ChangeSet FromFile(string path, string repoRoot)
    {
        var added = new List<string>();
        var deleted = new List<string>();
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
            added.Add(Path.GetFullPath(Path.Combine(repoRoot, line)));
        }
        return new ChangeSet { AddedOrModified = added, Deleted = deleted };
    }

    /// <summary>Compute changeset by running git diff --name-status between two refs.</summary>
    public static ChangeSet FromGitRange(string repoRoot, string baseRef, string headRef)
    {
        var added = new List<string>();
        var deleted = new List<string>();

        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add("diff");
        psi.ArgumentList.Add("--name-status");
        psi.ArgumentList.Add($"{baseRef}..{headRef}");

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("git failed to start");
        var stdout = p.StandardOutput.ReadToEnd();
        p.WaitForExit();

        foreach (var raw in stdout.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var parts = line.Split('\t');
            if (parts.Length < 2) continue;
            var status = parts[0];
            var file = parts[^1];
            var abs = Path.GetFullPath(Path.Combine(repoRoot, file));
            if (status.StartsWith("D", StringComparison.Ordinal))
                deleted.Add(abs);
            else
                added.Add(abs);
        }

        return new ChangeSet { AddedOrModified = added, Deleted = deleted };
    }
}
