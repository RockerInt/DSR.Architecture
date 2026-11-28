using Dsr.Ieg.Config;
using Dsr.Ieg.Execution;
using Dsr.Ieg.Io;
using Dsr.Ieg.Model;

namespace Dsr.Ieg;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            if (args.Length == 0 || args[0] != "guard")
            {
                PrintHelp();
                return 1;
            }

            var parsed = ParseArgs(args.Skip(1).ToArray(), out var repoRoot, out var baseRef, out var headRef);
            if (parsed is null) return 1;

            ChangeSet changeSet;
            if (!string.IsNullOrEmpty(parsed.ChangeSetPath) && File.Exists(parsed.ChangeSetPath))
            {
                changeSet = DiffReader.FromFile(parsed.ChangeSetPath, repoRoot);
            }
            else if (!string.IsNullOrEmpty(baseRef))
            {
                changeSet = DiffReader.FromGitRange(repoRoot, baseRef, headRef);
            }
            else
            {
                Console.Error.WriteLine("Must supply --changeset <file> or --base <ref>");
                return 1;
            }

            Console.Error.WriteLine($"[ieg] changeset: {changeSet.AddedOrModified.Count} added/modified, {changeSet.Deleted.Count} deleted");

            var guard = new ExecutionGuardV2();
            var (result, diag) = await guard.EvaluateAsync(changeSet, parsed, CancellationToken.None).ConfigureAwait(false);

            await JsonReportWriter.WriteAsync(result, diag, parsed.ReportPath, CancellationToken.None).ConfigureAwait(false);

            PrintSummary(result, diag);

            return result.Status switch
            {
                GuardStatus.PASS => 0,
                GuardStatus.WARN => 0,
                GuardStatus.FAIL => 2,
                _ => 3
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ieg] internal error: {ex.GetType().Name}: {ex.Message}");
            Console.Error.WriteLine(ex.StackTrace);
            return 3;
        }
    }

    private static GuardOptions? ParseArgs(string[] args, out string repoRoot, out string baseRef, out string headRef)
    {
        string sol = "";
        string changeset = "";
        string report = "ieg-report.json";
        bool strict = false;
        bool failOnAmb = false;
        int depth = 6;
        int timeout = 1800;
        bool skipRun = true; // default: don't execute dotnet test in validation run
        repoRoot = Directory.GetCurrentDirectory();
        baseRef = "";
        headRef = "HEAD";

        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            string Next() => (i + 1 < args.Length) ? args[++i] : throw new ArgumentException($"missing value for {a}");
            switch (a)
            {
                case "--solution": sol = Next(); break;
                case "--changeset": changeset = Next(); break;
                case "--report": report = Next(); break;
                case "--strict": strict = bool.Parse(Next()); break;
                case "--fail-on-ambiguous": failOnAmb = true; break;
                case "--max-graph-depth": depth = int.Parse(Next()); break;
                case "--test-timeout-sec": timeout = int.Parse(Next()); break;
                case "--repo-root": repoRoot = Next(); break;
                case "--base": baseRef = Next(); break;
                case "--head": headRef = Next(); break;
                case "--run-tests": skipRun = false; break;
                default:
                    Console.Error.WriteLine($"unknown flag: {a}");
                    return null;
            }
        }

        if (string.IsNullOrEmpty(sol))
        {
            Console.Error.WriteLine("--solution is required");
            return null;
        }

        return new GuardOptions
        {
            SolutionPath = Path.GetFullPath(sol),
            ChangeSetPath = changeset,
            ReportPath = report,
            StrictMode = strict,
            FailOnAmbiguous = failOnAmb,
            MaxGraphDepth = depth,
            DotnetTestTimeoutSec = timeout,
            SkipTestRun = skipRun
        };
    }

    private static void PrintHelp()
    {
        Console.Error.WriteLine("""
Dsr.Ieg v2 — Intelligent Execution Guard

Usage:
  dsr-ieg-v2 guard
    --solution <path>            required
    [--changeset <file>]         newline-delimited repo-relative paths
    [--base <ref>] [--head ref]  git range (default head=HEAD)
    [--repo-root <dir>]          defaults to cwd
    [--report <path>]            default: ieg-report.json
    [--strict true|false]        default: false
    [--fail-on-ambiguous]        default: off
    [--max-graph-depth <n>]      default: 6
    [--test-timeout-sec <n>]     default: 1800
    [--run-tests]                default: off (mapping-only run)

Exit codes: 0 PASS/WARN, 1 bad args, 2 FAIL, 3 internal error.
""");
    }

    private static void PrintSummary(GuardResult r, GuardRunDiagnostics d)
    {
        int high = 0, med = 0, low = 0, none = 0;
        foreach (var g in r.Details.GroupBy(x => x.SourceFile))
        {
            var best = g.OrderByDescending(x => x.Score).First().Tier;
            switch (best)
            {
                case ConfidenceTier.HIGH: high++; break;
                case ConfidenceTier.MEDIUM: med++; break;
                case ConfidenceTier.LOW: low++; break;
                case ConfidenceTier.NONE: none++; break;
            }
        }
        Console.WriteLine();
        Console.WriteLine($"IEG v2 verdict: {r.Status}");
        Console.WriteLine($"  summary: {r.Summary}");
        Console.WriteLine($"  changed C# files: {d.ChangedCSharpFiles}");
        Console.WriteLine($"  mapped sources   : HIGH={high} MEDIUM={med} LOW={low} NONE={none}");
        Console.WriteLine($"  failures         : {r.Failures.Count} ({string.Join(", ", r.Failures.GroupBy(f => f.Kind).Select(g => g.Key + "=" + g.Count()))})");
        Console.WriteLine($"  diagnostics      : sln={d.SolutionLoadSeconds:F1}s idx={d.SymbolIndexSeconds:F1}s di={d.DiGraphSeconds:F1}s disc={d.TestDiscoverySeconds:F1}s map={d.MappingSeconds:F1}s total={d.TotalSeconds:F1}s");
        Console.WriteLine($"  graph            : nodes={d.DiGraphNodes} edges={d.DiGraphEdges}");
        Console.WriteLine($"  tests discovered : files={d.TestFileCount} methods={d.TestMethodCount} asserted={d.AssertedTestMethodCount}");
    }
}
