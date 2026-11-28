using System.Text.Json;
using Dsr.Ieg.Execution;
using Dsr.Ieg.Model;

namespace Dsr.Ieg.Io;

public static class JsonReportWriter
{
    public static async Task WriteAsync(GuardResult r, GuardRunDiagnostics d, string path, CancellationToken ct)
    {
        var dto = new
        {
            status = r.Status.ToString(),
            summary = r.Summary,
            details = r.Details.GroupBy(x => x.SourceFile).Select(g => new
            {
                source = g.Key,
                tests = g.Select(x => x.TestFile).Distinct().ToArray(),
                confidence = Math.Round(g.Max(x => x.Score), 4),
                tier = g.OrderByDescending(x => x.Score).First().Tier.ToString(),
                signals = g.SelectMany(x => x.Signals).Distinct().ToArray()
            }).ToArray(),
            failures = r.Failures.Select(f => new
            {
                source = f.SourceFile,
                kind = f.Kind.ToString(),
                detail = f.Detail
            }).ToArray(),
            testRun = r.TestRun is null ? null : new
            {
                total = r.TestRun.Total,
                passed = r.TestRun.Passed,
                failed = r.TestRun.Failed,
                skipped = r.TestRun.Skipped,
                durationSeconds = Math.Round(r.TestRun.DurationSeconds, 3),
                filters = r.TestRun.Filters
            },
            diagnostics = new
            {
                totalSeconds = Math.Round(d.TotalSeconds, 3),
                solutionLoadSeconds = Math.Round(d.SolutionLoadSeconds, 3),
                symbolIndexSeconds = Math.Round(d.SymbolIndexSeconds, 3),
                diGraphSeconds = Math.Round(d.DiGraphSeconds, 3),
                testDiscoverySeconds = Math.Round(d.TestDiscoverySeconds, 3),
                mappingSeconds = Math.Round(d.MappingSeconds, 3),
                projectCount = d.ProjectCount,
                documentCount = d.DocumentCount,
                diGraphNodes = d.DiGraphNodes,
                diGraphEdges = d.DiGraphEdges,
                testFileCount = d.TestFileCount,
                testMethodCount = d.TestMethodCount,
                assertedTestMethodCount = d.AssertedTestMethodCount,
                changedCSharpFiles = d.ChangedCSharpFiles
            }
        };

        var opts = new JsonSerializerOptions { WriteIndented = true };
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(dto, opts), ct).ConfigureAwait(false);
    }
}
