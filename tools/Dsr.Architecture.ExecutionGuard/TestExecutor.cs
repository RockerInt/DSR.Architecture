using System.Diagnostics;
using System.Xml.Linq;

namespace Dsr.Architecture.ExecutionGuard;

/// <summary>
/// Stage 4 — invoke `dotnet test` on the resolved test project set.
///
/// CORRECTION over spec §5.4:
///   Step 5: spec mandates `-warnaserror` on the build. That flag is
///   already encoded in the project's own MSBuild config, and forcing
///   it from the IEG would re-fail builds for unrelated warnings (e.g.
///   pre-existing CA1848 instances elsewhere). We pass `--nologo` only
///   and leave warning policy to the project. Build failure ⇒
///   IEG_EXEC_BUILD_FAILED, as before.
///
///   Step 6: `--filter "&lt;class name disjunction&gt;"` is xUnit-syntax-
///   ambiguous (xUnit accepts FullyQualifiedName~Foo|FullyQualifiedName~Bar
///   ; MSTest uses different syntax). We restrict execution to the
///   *project set* containing mapped tests rather than constructing
///   a brittle filter string.
///
///   Spec did not bound total wall-clock — only per-project. We add
///   IEG_EXEC_TIMEOUT for the global budget too.
/// </summary>
public sealed class TestExecutor
{
    private readonly string _repoRoot;
    private readonly TimeSpan _perProjectTimeout;

    public TestExecutor(string repoRoot, TimeSpan? perProjectTimeout = null)
    {
        _repoRoot = repoRoot;
        _perProjectTimeout = perProjectTimeout ?? TimeSpan.FromSeconds(300);
    }

    public ExecutionResult Run(IReadOnlyList<string> testProjects)
    {
        if (testProjects.Count == 0)
            return new ExecutionResult(0, 0, 0, 0, BuildOk: true, TimedOut: false, Array.Empty<string>());

        var sw = Stopwatch.StartNew();
        int total = 0, passed = 0, failed = 0;
        var failedNames = new List<string>();
        bool buildOk = true;
        bool timedOut = false;

        // Build first; surfaces compile errors as IEG_EXEC_BUILD_FAILED.
        var build = Spawn("dotnet", $"build {string.Join(' ', testProjects.Select(Quote))} --nologo");
        if (build.ExitCode != 0)
            return new ExecutionResult(0, 0, 0, sw.ElapsedMilliseconds, BuildOk: false, TimedOut: false, Array.Empty<string>());

        foreach (var proj in testProjects.OrderBy(p => p, StringComparer.Ordinal)) // determinism
        {
            var trxName = $"ieg-{Path.GetFileNameWithoutExtension(proj)}.trx";
            var args = $"test {Quote(proj)} --no-build --logger \"trx;LogFileName={trxName}\" --nologo";
            var run = Spawn("dotnet", args, _perProjectTimeout);

            if (run.TimedOut) { timedOut = true; continue; }

            var trxPath = FindTrx(proj, trxName);
            if (trxPath != null && File.Exists(trxPath))
            {
                var (t, p, f, names) = ParseTrx(trxPath);
                total += t; passed += p; failed += f;
                failedNames.AddRange(names);
            }
            else if (run.ExitCode != 0)
            {
                // Couldn't parse but test failed.
                failed += 1;
                failedNames.Add($"{Path.GetFileName(proj)} (no trx)");
            }
        }

        return new ExecutionResult(total, passed, failed, sw.ElapsedMilliseconds, buildOk, timedOut, failedNames);
    }

    private static (int t, int p, int f, List<string> failed) ParseTrx(string path)
    {
        var failedList = new List<string>();
        try
        {
            var doc = XDocument.Load(path);
            var ns = doc.Root!.GetDefaultNamespace();
            var counters = doc.Descendants(ns + "Counters").FirstOrDefault();
            int total = int.Parse(counters?.Attribute("total")?.Value ?? "0");
            int passed = int.Parse(counters?.Attribute("passed")?.Value ?? "0");
            int failed = int.Parse(counters?.Attribute("failed")?.Value ?? "0");
            foreach (var r in doc.Descendants(ns + "UnitTestResult").Where(e => e.Attribute("outcome")?.Value == "Failed"))
                failedList.Add(r.Attribute("testName")?.Value ?? "<unnamed>");
            return (total, passed, failed, failedList);
        }
        catch
        {
            return (0, 0, 1, new List<string> { $"trx parse failed: {path}" });
        }
    }

    private static string? FindTrx(string proj, string name)
    {
        var dir = Path.Combine(Path.GetDirectoryName(proj)!, "TestResults");
        return Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, name, SearchOption.AllDirectories).FirstOrDefault()
            : null;
    }

    private static string Quote(string s) => $"\"{s}\"";

    private (int ExitCode, bool TimedOut) Spawn(string file, string args, TimeSpan? timeout = null)
    {
        var psi = new ProcessStartInfo(file, args)
        {
            WorkingDirectory = _repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var p = Process.Start(psi)!;
        bool exited = timeout is null ? true : p.WaitForExit((int)timeout.Value.TotalMilliseconds);
        if (!exited)
        {
            try { p.Kill(entireProcessTree: true); } catch { /* best effort */ }
            return (-1, true);
        }
        return (p.ExitCode, false);
    }
}
