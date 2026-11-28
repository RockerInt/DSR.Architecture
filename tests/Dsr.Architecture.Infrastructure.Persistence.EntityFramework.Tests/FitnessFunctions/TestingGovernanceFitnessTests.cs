using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.FitnessFunctions;

/// <summary>
/// Testing Governance Fitness Functions (CLAUDE.md Section K).
///
/// These tests enforce testing invariants across ALL test projects.
/// They run in CI under the "FitnessFunction" category.
///
/// REPORT-ONLY MODE: violations are logged but do not fail the test.
/// Set <see cref="ReportOnly"/> to false to switch to enforcement mode.
/// </summary>
[Trait("Category", "FitnessFunction")]
public class TestingGovernanceFitnessTests
{
    /// <summary>
    /// When true, violations are logged but tests pass.
    /// Set to false to enforce — violations will fail the test.
    /// </summary>
    private const bool ReportOnly = true;

    private static readonly string SelfFileName = nameof(TestingGovernanceFitnessTests) + ".cs";

    private readonly ITestOutputHelper _output;

    public TestingGovernanceFitnessTests(ITestOutputHelper output)
    {
        _output = output;
    }

    // ──────────────────────────────────────────────────────────────────
    // FF-T08: Skip requires tracking issue ID
    //
    // K.2.9: No [Fact(Skip)] or [Theory(Skip)] without a tracking issue
    // ID matching pattern [A-Z]+-\d+ in the skip reason.
    // Enforcing skill: testing/governance
    //
    // Rationale: Skipped tests without a tracking issue become permanent
    // dead weight. The issue ID creates accountability for re-enabling.
    // ──────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-T08: Skip attribute must include tracking issue ID")]
    public void SkipAttribute_MustIncludeTrackingIssueId()
    {
        var testsRoot = FindTestsRoot();
        var violations = new List<string>();

        var skipPattern = new Regex(
            @"Skip\s*=\s*""([^""]*)""",
            RegexOptions.Compiled);

        var issueIdPattern = new Regex(
            @"[A-Z]+-\d+",
            RegexOptions.Compiled);

        foreach (var file in Directory.EnumerateFiles(testsRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) == SelfFileName) continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//")) continue;

                var match = skipPattern.Match(line);
                if (match.Success)
                {
                    var skipReason = match.Groups[1].Value;
                    if (!issueIdPattern.IsMatch(skipReason))
                    {
                        violations.Add(
                            $"{GetRelativePath(testsRoot, file)}:{i + 1} " +
                            $"Skip reason missing issue ID: \"{skipReason}\"");
                    }
                }
            }
        }

        ReportViolations("FF-T08", "Skip requires tracking issue ID ([A-Z]+-\\d+)", violations,
            remedy: "Add a tracking issue ID (e.g., Skip = \"DSR-42: pending Testcontainers fix\").");
    }

    // ──────────────────────────────────────────────────────────────────
    // FF-T09: No Thread.Sleep in test code
    //
    // K.5 Rule 1: No Thread.Sleep. Use Task.Delay with CancellationToken
    // or FakeTimeProvider.Advance().
    // Enforcing skill: testing/concurrency
    //
    // Rationale: Thread.Sleep blocks the thread pool, slows CI, and
    // introduces timing-dependent flakiness.
    // ──────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-T09: No Thread.Sleep in test code")]
    public void TestCode_MustNotUseThreadSleep()
    {
        var testsRoot = FindTestsRoot();
        var violations = new List<string>();

        var threadSleepPattern = new Regex(
            @"\bThread\.Sleep\s*\(",
            RegexOptions.Compiled);

        foreach (var file in Directory.EnumerateFiles(testsRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) == SelfFileName) continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//")) continue;
                if (threadSleepPattern.IsMatch(line))
                {
                    violations.Add(
                        $"{GetRelativePath(testsRoot, file)}:{i + 1} " +
                        $"{line.Trim()}");
                }
            }
        }

        ReportViolations("FF-T09", "No Thread.Sleep in test code", violations,
            remedy: "Replace with Task.Delay + CancellationToken or FakeTimeProvider.Advance().");
    }

    // ──────────────────────────────────────────────────────────────────
    // FF-T10: No DateTime.Now / DateTimeOffset.UtcNow in test code
    //
    // K.5 Rule 2: No DateTime.Now / DateTimeOffset.UtcNow. Use
    // TimeProvider for deterministic time in tests.
    // Enforcing skill: testing/concurrency
    //
    // Rationale: Real clock access makes tests non-deterministic and
    // impossible to reason about TTL, expiration, and ordering logic.
    // ──────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-T10: No DateTime.Now/DateTimeOffset.UtcNow in test code")]
    public void TestCode_MustNotUseDateTimeNow()
    {
        var testsRoot = FindTestsRoot();
        var violations = new List<string>();

        var dateTimeNowPattern = new Regex(
            @"\b(DateTime\.(Now|UtcNow)|DateTimeOffset\.(Now|UtcNow))\b",
            RegexOptions.Compiled);

        foreach (var file in Directory.EnumerateFiles(testsRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) == SelfFileName) continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//")) continue;
                if (dateTimeNowPattern.IsMatch(line))
                {
                    violations.Add(
                        $"{GetRelativePath(testsRoot, file)}:{i + 1} " +
                        $"{line.Trim()}");
                }
            }
        }

        ReportViolations("FF-T10", "No DateTime.Now/DateTimeOffset.UtcNow in test code", violations,
            remedy: "Inject TimeProvider and use FakeTimeProvider in tests for deterministic time.");
    }

    // ──────────────────────────────────────────────────────────────────
    // Report-only infrastructure
    // ──────────────────────────────────────────────────────────────────

    private void ReportViolations(string ffId, string ruleName, List<string> violations, string remedy)
    {
        _output.WriteLine($"");
        _output.WriteLine($"[{ffId}] {ruleName}");
        _output.WriteLine(new string('-', 72));

        if (violations.Count == 0)
        {
            _output.WriteLine($"  PASS — 0 violations");
            return;
        }

        _output.WriteLine($"  {violations.Count} violation(s) detected:");
        _output.WriteLine($"");
        foreach (var v in violations)
        {
            _output.WriteLine($"    {v}");
        }
        _output.WriteLine($"");
        _output.WriteLine($"  Remedy: {remedy}");
        _output.WriteLine(new string('-', 72));

        if (ReportOnly)
        {
            _output.WriteLine($"  [{ffId}] REPORT-ONLY — test passes despite violations.");
            _output.WriteLine($"  [{ffId}] Set ReportOnly = false to enforce.");
        }
        else
        {
            Assert.Fail(
                $"[{ffId}] {ruleName}: {violations.Count} violation(s).\n" +
                string.Join("\n", violations) +
                $"\n\nRemedy: {remedy}");
        }
    }

    // ──────────────────────────────────────────────────────────────────
    // Helpers
    // ──────────────────────────────────────────────────────────────────

    private static string FindTestsRoot()
    {
        var assembly = typeof(TestingGovernanceFitnessTests).Assembly;
        var dir = new DirectoryInfo(
            Path.GetDirectoryName(assembly.Location)
            ?? Directory.GetCurrentDirectory());

        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "tests");
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return Path.GetFullPath(Path.Combine(
            Directory.GetCurrentDirectory(),
            "..", "..", "..", "..", "..",
            "tests"));
    }

    private static string GetRelativePath(string root, string fullPath)
        => Path.GetRelativePath(root, fullPath);
}
