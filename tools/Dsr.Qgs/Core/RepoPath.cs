namespace Dsr.Qgs.Core;

// Canonical QGS path form: repo-relative, forward slashes ("src/Proj/File.cs").
// IEG writes absolute paths and the checkout location differs per machine/runner,
// so every path that enters QGS (IEG report, baseline, git output) goes through here.
public static class RepoPath
{
    public static string Normalize(string path, string? repoRoot = null)
    {
        if (string.IsNullOrEmpty(path)) return path;
        var p = path.Replace('\\', '/');

        if (!string.IsNullOrEmpty(repoRoot))
        {
            var root = repoRoot.Replace('\\', '/').TrimEnd('/') + "/";
            if (p.StartsWith(root, StringComparison.Ordinal)) return p[root.Length..];
        }

        if (!Path.IsPathRooted(p) && !p.StartsWith('/'))
            return p.StartsWith("./", StringComparison.Ordinal) ? p[2..] : p;

        // Legacy absolute path from another checkout: keep the tail from the first
        // top-level repo folder. ponytail: assumes the checkout path itself contains
        // no "/src/" or "/tests/" segment; pass repoRoot to avoid relying on this.
        var idx = FirstSegment(p);
        return idx >= 0 ? p[(idx + 1)..] : p;
    }

    private static int FirstSegment(string p)
    {
        var s = p.IndexOf("/src/", StringComparison.Ordinal);
        var t = p.IndexOf("/tests/", StringComparison.Ordinal);
        if (s < 0) return t;
        if (t < 0) return s;
        return Math.Min(s, t);
    }
}
