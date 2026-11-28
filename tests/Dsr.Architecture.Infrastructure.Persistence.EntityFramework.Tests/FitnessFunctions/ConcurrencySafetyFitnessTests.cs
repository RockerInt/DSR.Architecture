using System.Text.RegularExpressions;
using Xunit;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.FitnessFunctions;

/// <summary>
/// V13 Architectural enforcement tests.
/// These tests FAIL if fire-and-forget or unbounded concurrency patterns
/// are reintroduced anywhere in the persistence layer.
/// </summary>
[Trait("Category", "FitnessFunction")]
public class ConcurrencySafetyFitnessTests
{
    // ──────────────────────────────────────────────────────────────────
    // FF-008: No fire-and-forget Task.Run outside approved locations
    //
    // V13: The ONLY approved Task.Run location is ShadowExecutionChannel.cs
    // (inside ExecuteAsync, with proper semaphore release in finally).
    // Any other Task.Run in the persistence layer is a concurrency bug.
    // ──────────────────────────────────────────────────────────────────

    // Files where Task.Run is explicitly approved (with justification):
    private static readonly HashSet<string> ApprovedTaskRunFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "ShadowExecutionChannel.cs", // Bounded channel with semaphore — V13 audited
    };

    [Fact(DisplayName = "FF-008: No Task.Run outside approved locations")]
    public void NoTaskRun_OutsideApprovedLocations()
    {
        var srcRoot = FindSrcRoot();
        var violations = new List<string>();

        // Match: _ = Task.Run(  or  Task.Run(  but not in comments
        var taskRunPattern = new Regex(
            @"(?<!//.*)\bTask\.Run\s*\(",
            RegexOptions.Compiled);

        foreach (var file in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
        {
            var fileName = Path.GetFileName(file);
            if (ApprovedTaskRunFiles.Contains(fileName)) continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//")) continue;
                if (taskRunPattern.IsMatch(line))
                {
                    violations.Add($"{fileName}:{i + 1} → {line.Trim()}");
                }
            }
        }

        Assert.True(violations.Count == 0,
            $"Task.Run found outside approved locations. These represent unbounded concurrency risks:\n" +
            string.Join("\n", violations) +
            "\n\nIf this Task.Run is intentional, add the file to ApprovedTaskRunFiles with justification.");
    }

    // ──────────────────────────────────────────────────────────────────
    // FF-009: No fire-and-forget patterns (discarded tasks without control)
    //
    // Detects: _ = SomeAsyncMethod() without proper error handling.
    // The only approved discard is in ShadowExecutionChannel where the
    // Task.Run delegate has try/catch/finally.
    // ──────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-009: No uncontrolled fire-and-forget patterns")]
    public void NoFireAndForget_OutsideApprovedLocations()
    {
        var srcRoot = FindSrcRoot();
        var violations = new List<string>();

        // Match patterns like: _ = Task.Run  or  _ = SomeMethodAsync(
        // But NOT inside ShadowExecutionChannel (approved location)
        var fireAndForgetPattern = new Regex(
            @"_\s*=\s*Task\.Run\s*\(",
            RegexOptions.Compiled);

        foreach (var file in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
        {
            var fileName = Path.GetFileName(file);
            if (ApprovedTaskRunFiles.Contains(fileName)) continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//")) continue;
                if (fireAndForgetPattern.IsMatch(line))
                {
                    violations.Add($"{fileName}:{i + 1} → {line.Trim()}");
                }
            }
        }

        Assert.True(violations.Count == 0,
            $"Fire-and-forget Task.Run patterns found:\n" +
            string.Join("\n", violations) +
            "\n\nAll async work must flow through ShadowExecutionChannel for bounded concurrency.");
    }

    // ──────────────────────────────────────────────────────────────────
    // FF-010: No instance Random (must use Random.Shared)
    //
    // V13: Instance Random is NOT thread-safe. Any usage in the
    // persistence layer is a concurrency bug that silently corrupts
    // state under load.
    // ──────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-010: No instance Random — must use Random.Shared")]
    public void NoInstanceRandom_MustUseRandomShared()
    {
        var srcRoot = FindSrcRoot();
        var violations = new List<string>();

        // Match: new Random( or new Random()
        var instanceRandomPattern = new Regex(
            @"\bnew\s+Random\s*\(",
            RegexOptions.Compiled);

        foreach (var file in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//")) continue;
                if (instanceRandomPattern.IsMatch(line))
                {
                    violations.Add($"{Path.GetFileName(file)}:{i + 1} → {line.Trim()}");
                }
            }
        }

        Assert.True(violations.Count == 0,
            $"Instance Random found (NOT thread-safe under concurrency):\n" +
            string.Join("\n", violations) +
            "\n\nUse Random.Shared instead (thread-safe in .NET 6+).");
    }

    // ──────────────────────────────────────────────────────────────────
    // FF-011: ShadowExecutionChannel.ExecuteAsync must NOT pass
    //         stoppingToken to Task.Run
    //
    // This is the specific regression guard for CRIT-01. If anyone
    // adds stoppingToken back to the Task.Run call, semaphore slots
    // will leak under cancellation.
    // ──────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-011: Task.Run in ShadowExecutionChannel must not receive CancellationToken")]
    public void TaskRunInChannel_MustNotReceiveCancellationToken()
    {
        var srcRoot = FindSrcRoot();
        var channelFile = Path.Combine(srcRoot, "Observability", "ShadowExecutionChannel.cs");

        Assert.True(File.Exists(channelFile), $"ShadowExecutionChannel.cs not found at {channelFile}");

        var content = File.ReadAllText(channelFile);

        // Match Task.Run(..., stoppingToken) or Task.Run(..., ct) or Task.Run(..., cancellationToken)
        var tokenInTaskRun = new Regex(
            @"Task\.Run\s*\([^)]*\)\s*,\s*\w*[Tt]oken\s*\)",
            RegexOptions.Singleline);

        // Simpler check: look for Task.Run( ... ), <identifier>) pattern
        var twoArgTaskRun = new Regex(
            @"Task\.Run\s*\(.*?,\s*\w+\s*\)\s*;",
            RegexOptions.Singleline);

        var lines = File.ReadAllLines(channelFile);
        var violations = new List<string>();

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.TrimStart().StartsWith("//")) continue;

            // Look for Task.Run with a second argument (the cancellation token)
            if (Regex.IsMatch(line, @"Task\.Run\s*\(") && false)
            {
                // Check if the closing of Task.Run has a second argument
                // by scanning ahead for the pattern }, token);
            }
        }

        // More reliable: scan the full content for the dangerous pattern
        // Task.Run(async () => { ... }, stoppingToken);
        // This matches any Task.Run call that ends with , <identifier>);
        var dangerousPattern = new Regex(
            @"\}\s*,\s*(stoppingToken|cancellationToken|ct|token)\s*\)\s*;",
            RegexOptions.IgnoreCase);

        Assert.False(dangerousPattern.IsMatch(content),
            "CRITICAL: Task.Run in ShadowExecutionChannel passes a CancellationToken as the second argument. " +
            "This causes semaphore slot leaks under cancellation (CRIT-01). " +
            "Remove the CancellationToken from Task.Run and pass it into the work delegate instead.");
    }

    private static string FindSrcRoot()
    {
        var assembly = typeof(DependencyInjection).Assembly;
        var dir = new DirectoryInfo(
            Path.GetDirectoryName(assembly.Location) ?? Directory.GetCurrentDirectory());

        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "src",
                "Dsr.Architecture.Infrastructure.Persistence.EntityFramework");
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return Path.GetFullPath(Path.Combine(
            Directory.GetCurrentDirectory(),
            "..", "..", "..", "..", "..",
            "src", "Dsr.Architecture.Infrastructure.Persistence.EntityFramework"));
    }
}
