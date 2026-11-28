using System.Diagnostics;
using Dsr.Ieg.Config;
using Dsr.Ieg.Model;

namespace Dsr.Ieg.Execution;

public static class DotnetTestRunner
{
    /// <summary>Execute `dotnet test` against the solution with a --filter.
    /// Returns a summary; in this reference run, we skip execution when
    /// <see cref="GuardOptions.SkipTestRun"/> is true.</summary>
    public static async Task<TestRunSummary?> RunAsync(GuardOptions options, IReadOnlyList<string> filters, CancellationToken ct)
    {
        if (options.SkipTestRun)
        {
            return new TestRunSummary { Total = 0, Passed = 0, Failed = 0, Skipped = 0, DurationSeconds = 0, Filters = filters };
        }

        var sw = Stopwatch.StartNew();
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("test");
        psi.ArgumentList.Add(options.SolutionPath);
        psi.ArgumentList.Add("--nologo");
        psi.ArgumentList.Add("--no-build");
        if (filters.Count > 0)
        {
            psi.ArgumentList.Add("--filter");
            psi.ArgumentList.Add(string.Join("|", filters));
        }

        try
        {
            using var p = Process.Start(psi);
            if (p is null) return null;
            var stdoutTask = p.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = p.StandardError.ReadToEndAsync(ct);
            var exited = await Task.Run(() => p.WaitForExit(TimeSpan.FromSeconds(options.DotnetTestTimeoutSec)), ct).ConfigureAwait(false);
            if (!exited) { try { p.Kill(true); } catch { } return null; }
            var stdout = await stdoutTask.ConfigureAwait(false);
            _ = await stderrTask.ConfigureAwait(false);
            sw.Stop();

            int passed = 0, failed = 0, skipped = 0, total = 0;
            // Very simple parser: look for "Passed: X", "Failed: X", "Skipped: X", "Total: X"
            foreach (var token in new[] { "Passed", "Failed", "Skipped", "Total" })
            {
                var idx = stdout.LastIndexOf(token + ":", StringComparison.Ordinal);
                if (idx < 0) continue;
                var end = stdout.IndexOfAny(new[] { ',', '\n', ' ' }, idx + token.Length + 2);
                if (end < 0) end = stdout.Length;
                var num = stdout.Substring(idx + token.Length + 1, end - (idx + token.Length + 1)).Trim().TrimEnd(',');
                if (int.TryParse(num, out var n))
                {
                    switch (token)
                    {
                        case "Passed": passed = n; break;
                        case "Failed": failed = n; break;
                        case "Skipped": skipped = n; break;
                        case "Total": total = n; break;
                    }
                }
            }

            return new TestRunSummary
            {
                Total = total,
                Passed = passed,
                Failed = failed,
                Skipped = skipped,
                DurationSeconds = sw.Elapsed.TotalSeconds,
                Filters = filters
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ieg] dotnet test failed to launch: {ex.Message}");
            return null;
        }
    }
}
