using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.FitnessFunctions;

/// <summary>
/// Phase 4 — Hard Enforcement Fitness Functions (CLAUDE.md §K, Testing-Governance-Plan §8.4).
///
/// These tests enforce testing architecture invariants at build time.
/// Violations FAIL the test immediately. There is no report-only mode.
///
/// Phase scope:
///   FF-T01 — No public types in test infrastructure   (K.2.3 → testing/harness, Tier 1)
///   FF-T07 — No static mutable fields in test classes (K.2.6 → testing/concurrency, Tier 0)
///   FF-T06 — Unique database per test method          (K.2.5 → testing/persistence, Tier 0)
///
/// Scan root: the `tests/` directory discovered at runtime by walking up from the
/// test assembly location. All *.cs files are included; `obj/` trees are excluded.
/// </summary>
[Trait("Category", "FitnessFunction")]
public class TestingGovernancePhase4Tests
{
    private static readonly string SelfFileName =
        nameof(TestingGovernancePhase4Tests) + ".cs";

    private readonly ITestOutputHelper _output;

    public TestingGovernancePhase4Tests(ITestOutputHelper output)
    {
        _output = output;
    }

    // ──────────────────────────────────────────────────────────────────────────
    // FF-T01: No public types in test infrastructure
    //
    // Rule K.2.3 (Tier 1, REJECT unless justified):
    //   "Test infrastructure types are `internal` or `private`. Public test
    //    helpers leak outside the test project and become accidental contracts."
    //
    // Scanned locations: every `Infrastructure/` subdirectory inside `tests/`.
    // Detected: any `public [modifiers] class|record|struct|interface|enum|delegate`
    //            declaration in those directories.
    //
    // Exemption: types implementing `IAsyncLifetime` are xUnit test fixtures
    //   consumed via `IClassFixture<T>`. C# accessibility rules (CS0051) require
    //   the fixture type to be at least as accessible as the test class, and
    //   xUnit analyzer xUnit1000 requires test classes to be `public`. Therefore
    //   fixture types in Infrastructure/ are structurally required to be `public`.
    //
    // Exemption: a type whose immediately preceding non-blank line starts with
    //   `[CollectionDefinition` (xUnit1027: collection definitions must be public).
    //
    // Fix: change `public` → `internal` for non-fixture types.
    // ──────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-T01: No public types in test infrastructure (K.2.3 / testing/harness)")]
    public void TestInfrastructure_MustNotContainPublicTypes()
    {
        var testsRoot = FindTestsRoot();
        var violations = new List<string>();

        // Matches `public [modifier*] class|record|struct|interface|enum|delegate`
        // Handles all valid modifier combinations: abstract, sealed, partial, static,
        // readonly (readonly struct), new (shadowing), unsafe.
        var publicTypeDecl = new Regex(
            @"^\s*public\s+(?:(?:abstract|sealed|partial|static|readonly|new|unsafe)\s+)*" +
            @"(?:class|record|struct|interface|enum|delegate)\b",
            RegexOptions.Compiled);

        // Exemption: xUnit fixture types implementing IAsyncLifetime must be public
        // because they are consumed via IClassFixture<T> on public test classes.
        var asyncLifetimeImpl = new Regex(
            @":\s*.*\bIAsyncLifetime\b",
            RegexOptions.Compiled);

        foreach (var infraDir in Directory.EnumerateDirectories(
                     testsRoot, "Infrastructure", SearchOption.AllDirectories))
        {
            if (IsInObjDirectory(infraDir)) continue;

            foreach (var file in Directory.EnumerateFiles(infraDir, "*.cs", SearchOption.AllDirectories))
            {
                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if (line.TrimStart().StartsWith("//")) continue;

                    if (publicTypeDecl.IsMatch(line))
                    {
                        // Exempt xUnit fixture types (IAsyncLifetime implementors)
                        if (asyncLifetimeImpl.IsMatch(line)) continue;

                        // Exempt xUnit collection definitions (xUnit1027 requires public):
                        // the attribute must be the immediately preceding non-blank line.
                        var previous = i - 1;
                        while (previous >= 0 && string.IsNullOrWhiteSpace(lines[previous])) previous--;
                        if (previous >= 0 &&
                            lines[previous].Trim().StartsWith("[CollectionDefinition", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        violations.Add(
                            $"{GetRelPath(testsRoot, file)}:{i + 1}  →  {line.Trim()}");
                    }
                }
            }
        }

        Enforce("FF-T01",
            "No public types in test infrastructure",
            violations,
            rule: "CLAUDE.md §K.2 Constraint 3 — testing/harness",
            remedy:
                "Change 'public' to 'internal' for each listed declaration.\n" +
                "xUnit resolves fixtures, factories, and helpers within the same assembly;\n" +
                "they do not need to be public. Public visibility creates accidental contracts\n" +
                "and enables cross-project imports that violate K structural rule §K.7.\n" +
                "Exception: types implementing IAsyncLifetime (xUnit fixtures) may be public\n" +
                "when consumed via IClassFixture<T> on public test classes (CS0051 / xUnit1000).\n" +
                "Exception: a type directly below a [CollectionDefinition] attribute may be public (xUnit1027).");
    }

    // ──────────────────────────────────────────────────────────────────────────
    // FF-T07: No static mutable fields in test classes
    //
    // Rule K.2.6 (Tier 0, REJECT):
    //   "No `static` mutable fields in test classes.
    //    Permitted: `readonly`, `const`, fixture references."
    //
    // Static mutable fields are shared across all test methods in a class.
    // Under xUnit's parallel-by-default execution model this produces
    // non-deterministic failures and cross-test state contamination.
    //
    // Detection strategy (line-level heuristic):
    //   INCLUDE: line has `static`, lacks `readonly`/`const`, has no nested-type
    //            keywords (class/record/…), no `(` before `;` (method guard),
    //            no `{` (body guard), no `=>` (expression-body guard), ends with `;`.
    //   EXCLUDE: `using static X;` / `global using static X;` directives (anchored on
    //            the trimmed line); they are imports, not fields.
    //
    // Known limitation: fields initialized via constructor calls — e.g.
    //   `private static Foo _f = new Foo(arg);`
    // — are NOT detected because `(` in `new Foo(arg)` triggers the method guard.
    // These require manual review. The limitation is documented; severity is
    // acceptable because most mutable static fields in test code are uninitialized
    // or initialised with literals, nulls, or default().
    // ──────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-T07: No static mutable fields in test classes (K.2.6 / testing/concurrency)")]
    public void TestClasses_MustNotHaveStaticMutableFields()
    {
        var testsRoot = FindTestsRoot();
        var violations = new List<string>();

        foreach (var file in Directory.EnumerateFiles(testsRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) == SelfFileName) continue;
            if (IsInObjDirectory(file)) continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];

                if (!IsStaticMutableFieldLine(line)) continue;

                var trimmed = line.TrimStart();
                violations.Add($"{GetRelPath(testsRoot, file)}:{i + 1}  →  {trimmed}");
            }
        }

        Enforce("FF-T07",
            "No static mutable fields in test classes",
            violations,
            rule: "CLAUDE.md §K.2.6 — testing/concurrency",
            remedy:
                "Add 'readonly' to each field, convert to 'const' if the value is a\n" +
                "compile-time constant, or convert to an instance field.\n" +
                "Static mutable state is shared across parallel test runs and causes\n" +
                "non-deterministic failures. See CLAUDE.md §K.1.2 (Isolation of Shared State).");
    }

    private static readonly Regex StaticKw   = new(@"\bstatic\b",   RegexOptions.Compiled);
    private static readonly Regex ReadonlyKw = new(@"\breadonly\b", RegexOptions.Compiled);
    private static readonly Regex ConstKw    = new(@"\bconst\b",    RegexOptions.Compiled);
    private static readonly Regex UsingStaticDirective =
        new(@"^(global\s+)?using\s+static\s+[^;]+;", RegexOptions.Compiled);
    private static readonly Regex TypeKw     = new(@"\b(class|record|struct|interface|enum|delegate)\b", RegexOptions.Compiled);

    /// <summary>The FF-T07 line heuristic: true when the line looks like a static mutable field.</summary>
    internal static bool IsStaticMutableFieldLine(string line)
    {
        var trimmed = line.TrimStart();

        if (trimmed.Length == 0 || trimmed.StartsWith("//")) return false;

        // `using static X;` / `global using static X;` directives are not fields
        if (UsingStaticDirective.IsMatch(trimmed.TrimEnd())) return false;

        // Must have `static` keyword
        if (!StaticKw.IsMatch(line)) return false;

        // `readonly` and `const` produce immutable state — permitted
        if (ReadonlyKw.IsMatch(line)) return false;
        if (ConstKw.IsMatch(line))    return false;

        // Type declarations (`static class`, `static record`, …) are not fields
        if (TypeKw.IsMatch(line)) return false;

        // Method / delegate / lambda-initialiser guard:
        // A `(` that appears before the first `;` indicates a parameter list,
        // not a field declaration.
        var semiIdx  = line.IndexOf(';');
        var parenIdx = line.IndexOf('(');
        if (parenIdx >= 0 && (semiIdx < 0 || parenIdx < semiIdx)) return false;

        // Property / method body guard: `{` indicates a body, not a field
        if (line.Contains('{')) return false;

        // Expression-body guard: `=>` indicates a computed property or method
        if (line.Contains("=>")) return false;

        // Must end with `;` — the field declaration terminator
        return trimmed.EndsWith(";");
    }

    [Theory(DisplayName = "FF-T07 matcher: using static directives are not static mutable fields")]
    [InlineData("using static Some.Namespace.SomeType;")]
    [InlineData("global using static Some.Namespace.SomeType;")]
    public void StaticMutableFieldMatcher_DoesNotFlagUsingStaticDirectives(string line)
    {
        IsStaticMutableFieldLine(line).Should().BeFalse();
    }

    [Fact(DisplayName = "FF-T07 matcher: a private static mutable field is flagged")]
    public void StaticMutableFieldMatcher_FlagsStaticMutableField()
    {
        IsStaticMutableFieldLine("    private static int _counter;").Should().BeTrue();
    }

    // ──────────────────────────────────────────────────────────────────────────
    // FF-T06: Unique database per test method
    //
    // Rule K.2.5 (Tier 0, REJECT):
    //   "Unique database per test method for persistence tests.
    //    Mechanism: Guid suffix (EF / Dapper) or CreateUniqueDatabase() (Mongo)."
    //
    // Hardcoded string literals produce a shared database name across all test
    // methods and parallel test workers. Violations cause cross-test state
    // contamination and non-deterministic failures.
    //
    // Detection:
    //   (1) UseInMemoryDatabase("literal") — the entire argument is a plain string
    //       literal (not interpolated, not a variable). Interpolated $"..." strings
    //       and variable arguments are correctly excluded.
    //   (2) .GetDatabase("literal") — non-system hardcoded name in Mongo tests.
    //       System databases (admin, config, local) and probe databases (__*) are
    //       excluded from detection.
    //
    // Known limitation: `UseInMemoryDatabase("prefix_" + variable)` triggers a
    // false positive because the regex matches the `"prefix_"` fragment. This
    // pattern should be rewritten as `$"prefix_{variable}"` regardless.
    // ──────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-T06: Unique database per test — no hardcoded names (K.2.5 / testing/persistence)")]
    public void PersistenceTests_MustUseUniqueDbNames()
    {
        var testsRoot = FindTestsRoot();
        var violations = new List<string>();

        // Matches: UseInMemoryDatabase("literal")
        // The full argument must be a plain string literal followed immediately
        // by `)` or `,`. Interpolated strings ($"…") and variable arguments are
        // NOT matched because `$"` and identifier tokens do not start with `"`.
        var inMemoryWithLiteral = new Regex(
            @"\bUseInMemoryDatabase\s*\(\s*""[^""]*""\s*[),]",
            RegexOptions.Compiled);

        // Matches: .GetDatabase("literal")
        // Excludes known system and probe databases:
        //   admin, config, local  — MongoDB system databases
        //   __ prefix             — internal probe databases (e.g. __write_readiness_probe)
        var getDbWithLiteral = new Regex(
            @"\.GetDatabase\s*\(\s*""(?!admin\b|config\b|local\b|__)[^""]*""\s*[),]",
            RegexOptions.Compiled);

        foreach (var file in Directory.EnumerateFiles(testsRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) == SelfFileName) continue;
            if (IsInObjDirectory(file)) continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//")) continue;

                if (inMemoryWithLiteral.IsMatch(line))
                {
                    violations.Add(
                        $"{GetRelPath(testsRoot, file)}:{i + 1} [UseInMemoryDatabase]  →  {line.Trim()}");
                    continue;
                }

                if (getDbWithLiteral.IsMatch(line))
                {
                    violations.Add(
                        $"{GetRelPath(testsRoot, file)}:{i + 1} [GetDatabase]  →  {line.Trim()}");
                }
            }
        }

        Enforce("FF-T06",
            "Unique database per test — no hardcoded names",
            violations,
            rule: "CLAUDE.md §K.2.5 — testing/persistence",
            remedy:
                "Replace string literals with Guid-based unique names:\n" +
                "  EF / InMemory : var dbName = $\"test_{Guid.NewGuid():N}\";\n" +
                "                  .UseInMemoryDatabase(dbName)\n" +
                "  EF / SqlServer: fixture.CreateDbContextOptions() already generates Guid names.\n" +
                "  Mongo         : var db = _fixture.CreateUniqueDatabase();\n" +
                "Hardcoded names are shared across parallel test methods and workers.");
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Enforcement engine — Phase 4 has no report-only mode
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Logs all violations then unconditionally fails the test if any are present.
    /// Unlike the Phase 1–3 fitness functions, there is no <c>ReportOnly</c> escape hatch.
    /// </summary>
    private void Enforce(
        string ffId,
        string ruleName,
        IReadOnlyList<string> violations,
        string rule,
        string remedy)
    {
        _output.WriteLine("");
        _output.WriteLine($"[{ffId}] {ruleName}");
        _output.WriteLine(new string('─', 72));

        if (violations.Count == 0)
        {
            _output.WriteLine($"  PASS — 0 violations");
            return;
        }

        _output.WriteLine($"  FAIL — {violations.Count} violation(s):");
        _output.WriteLine("");
        foreach (var v in violations)
            _output.WriteLine($"    {v}");
        _output.WriteLine("");
        _output.WriteLine($"  Rule:    {rule}");
        _output.WriteLine($"  Remedy:  {remedy.ReplaceLineEndings("\n           ")}");
        _output.WriteLine(new string('─', 72));

        Assert.Fail(
            $"[{ffId}] {ruleName}: {violations.Count} violation(s).\n\n" +
            string.Join("\n", violations) +
            $"\n\nRule: {rule}" +
            $"\nRemedy:\n  {remedy.ReplaceLineEndings("\n  ")}");
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Helpers
    // ──────────────────────────────────────────────────────────────────────────

    private static string FindTestsRoot()
    {
        var assembly = typeof(TestingGovernancePhase4Tests).Assembly;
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

    private static bool IsInObjDirectory(string path) =>
        path.Contains(
            $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
            StringComparison.Ordinal);

    private static string GetRelPath(string root, string full) =>
        Path.GetRelativePath(root, full);
}
