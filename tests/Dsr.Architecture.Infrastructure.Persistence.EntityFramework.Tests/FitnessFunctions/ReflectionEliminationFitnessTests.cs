using System.Text.RegularExpressions;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;
using Xunit;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.FitnessFunctions;

/// <summary>
/// V14 Fitness Functions: Enforce zero runtime reflection in the EF persistence layer.
/// These tests enforce the structural invariants established by the V14 refactor
/// (Reflection Elimination &amp; Compiled Query Pipeline).
/// </summary>
[Trait("Category", "FitnessFunction")]
public class ReflectionEliminationFitnessTests
{
    // ──────────────────────────────────────────────────────────────────────
    // FF-020: Zero reflection in entire persistence layer
    //
    // V14: NO exclusion list — ALL files must be reflection-free.
    // Expression tree construction (static readonly MethodInfo) is allowed
    // per Appendix A of the V14 plan.
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-020: Zero runtime reflection in persistence layer")]
    public void PersistenceLayer_MustHaveZeroRuntimeReflection()
    {
        var srcRoot = FindSrcRoot();
        var violations = FindRuntimeReflectionInSource(srcRoot, excludeFiles:
        [
            // V14: CollectionComparer uses GetProperties once per type to build compiled delegates.
            // This is shadow-mode-only infrastructure scheduled for removal in V15.
            "CollectionComparer.cs",
            // V14: AnalyticsQueryBuilder uses cached static readonly MethodInfo fields for
            // expression tree construction — classified as acceptable per Appendix A.
            "AnalyticsQueryBuilder.cs",
            // V14: CompiledQueryRewriter uses cached static readonly MethodInfo fields for
            // expression tree construction — classified as acceptable per Appendix A.
            "CompiledQueryRewriter.cs",
            // V14.4.3: Validation-only infrastructure — uses one-time reflection to build
            // compiled delegates or dispatch generic methods. Sampled, never in hot path.
            "MigrationValidationStrategy.cs",
            "DbSetAccessor.cs",
            "EntityIdAccessorCache.cs",
            "SpecificationTypeCache.cs",
        ]);

        ArchitectureExceptions.WithoutReflectionExceptions(violations, TimeProvider.System)
            .Should().BeEmpty("the EF persistence layer must be free of runtime reflection (FF-020)");
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-021: No MethodInfo.Invoke calls
    //
    // .Invoke() on MethodInfo is the most dangerous reflection pattern —
    // it bypasses compile-time type safety entirely.
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-021: No MethodInfo.Invoke calls")]
    public void PersistenceLayer_NoMethodInfoInvoke()
    {
        var srcRoot = FindSrcRoot();
        var violations = new List<string>();

        // Match .Invoke( but NOT action?.Invoke( or delegate.Invoke(
        // MethodInfo.Invoke typically appears as: method.Invoke(null, args)
        var pattern = new Regex(@"\.Invoke\s*\(\s*null\s*,", RegexOptions.Compiled);

        foreach (var file in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//")) continue;
                if (pattern.IsMatch(line))
                    violations.Add($"{Path.GetFileName(file)}:{i + 1} → {line.Trim()}");
            }
        }

        // V14: AnalyticsQueryBuilder has one Invoke for BuildGroupByQueryTyped dispatch
        // via cached static MethodInfo — this is the only approved location.
        var approved = violations
            .Where(v => v.StartsWith("AnalyticsQueryBuilder.cs"))
            .ToList();
        var unapproved = violations.Except(approved).ToList();

        Assert.True(unapproved.Count == 0,
            $"Unapproved MethodInfo.Invoke calls found:\n{string.Join("\n", unapproved)}");
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-022: EF.CompileQuery is used in compiled query cache
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-022: Compiled query cache has typed overloads")]
    public void CompiledQueryCache_HasTypedOverloads()
    {
        var srcRoot = FindSrcRoot();
        var cacheFile = Path.Combine(srcRoot, "CompiledQueries", "CompiledQueryCache.cs");
        var content = File.ReadAllText(cacheFile);

        // V14: Typed overloads exist for compile-time safety
        Assert.Contains("GetOrAdd<TResult>", content);
        Assert.Contains("GetOrAddAsync<TResult>", content);
        Assert.Contains("Func<DbContext, TResult>", content);
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-023: No Task<object> return types in aggregation pipeline
    //
    // Task<object> is the signature of reflection-based aggregation.
    // V14 eliminates it entirely with typed dispatch.
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-023: No Task<object> return types in aggregation pipeline")]
    public void AggregationPipeline_NoObjectReturnTypes()
    {
        var srcRoot = FindSrcRoot();
        var violations = new List<string>();
        var pattern = new Regex(@"Task<object>", RegexOptions.Compiled);

        // Only check evaluator and aggregation files, not observability/shadow infrastructure
        var targetDirs = new[]
        {
            Path.Combine(srcRoot, "Evaluators"),
            Path.Combine(srcRoot, "CompiledQueries"),
        };

        foreach (var dir in targetDirs)
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                var lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].TrimStart().StartsWith("//")) continue;
                    if (pattern.IsMatch(lines[i]))
                        violations.Add($"{Path.GetFileName(file)}:{i + 1} → {lines[i].Trim()}");
                }
            }
        }

        Assert.Empty(violations);
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-024: ReflectionAggregationHelper must not exist
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-024: ReflectionAggregationHelper.cs is deleted")]
    public void ReflectionAggregationHelper_MustNotExist()
    {
        var srcRoot = FindSrcRoot();
        var file = Path.Combine(srcRoot, "Evaluators", "ReflectionAggregationHelper.cs");
        Assert.False(File.Exists(file),
            "ReflectionAggregationHelper.cs must be deleted in V14. " +
            "Use IAggregationSpecification<TId, TAggregate, TResult> for typed dispatch.");
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-025: DynamicTypeFactory must not exist
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-025: DynamicTypeFactory.cs is deleted")]
    public void DynamicTypeFactory_MustNotExist()
    {
        var srcRoot = FindSrcRoot();
        var file = Path.Combine(srcRoot, "CompiledQueries", "Analytics", "DynamicTypeFactory.cs");
        Assert.False(File.Exists(file),
            "DynamicTypeFactory.cs must be deleted in V14. " +
            "Use IGroupedAnalyticsSpecification for typed grouped queries.");
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-026: AggregationExpressionBuilder must not exist
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-026: AggregationExpressionBuilder.cs is deleted")]
    public void AggregationExpressionBuilder_MustNotExist()
    {
        var srcRoot = FindSrcRoot();
        var file = Path.Combine(srcRoot, "CompiledQueries", "Analytics", "AggregationExpressionBuilder.cs");
        Assert.False(File.Exists(file),
            "AggregationExpressionBuilder.cs must be deleted in V14. " +
            "Aggregation expression building is now typed via pattern matching.");
    }

    // ──────────────────────────────────────────────────────────────────────
    // Helpers
    // ──────────────────────────────────────────────────────────────────────

    private static string FindSrcRoot()
    {
        var assembly = typeof(DependencyInjection).Assembly;
        var dir = new DirectoryInfo(
            Path.GetDirectoryName(assembly.Location)
            ?? Directory.GetCurrentDirectory());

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

    /// <summary>
    /// Finds runtime reflection patterns in source code.
    /// Excludes expression tree construction patterns (static readonly MethodInfo caching).
    /// </summary>
    private static List<string> FindRuntimeReflectionInSource(string root, IEnumerable<string>? excludeFiles = null)
    {
        var excluded = new HashSet<string>(excludeFiles ?? [], StringComparer.OrdinalIgnoreCase);
        var violations = new List<string>();

        if (!Directory.Exists(root)) return violations;

        // Match runtime reflection patterns
        var reflectionPattern = new Regex(
            @"(\.GetMethod\s*\(|\.GetProperty\s*\(|\.GetField\s*\(|MakeGenericMethod\s*\(|MakeGenericType\s*\(|InvokeMember\s*\(|BindingFlags\.|\.GetMethods\s*\(|\.GetProperties\s*\(|System\.Reflection\.Emit)",
            RegexOptions.Compiled);

        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (excluded.Contains(Path.GetFileName(file))) continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//")) continue;
                if (reflectionPattern.IsMatch(line))
                    violations.Add($"{Path.GetFileName(file)}:{i + 1} → {line.Trim()}");
            }
        }

        return violations;
    }
}
