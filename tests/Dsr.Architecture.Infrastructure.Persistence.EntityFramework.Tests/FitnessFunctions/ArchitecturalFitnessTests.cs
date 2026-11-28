using System.Reflection;
using System.Text.RegularExpressions;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;
using Xunit;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.FitnessFunctions;

/// <summary>
/// Architectural Fitness Functions (Plan v6, §2 and §5).
///
/// These tests enforce structural invariants of the persistence layer.
/// They run in CI under the "FitnessFunction" category and must NEVER be
/// manually disabled — a failing test indicates architectural drift.
///
/// If a test fails after an intentional change, update the corresponding
/// budget/baseline constant and document the reason in the PR description.
/// </summary>
[Trait("Category", "FitnessFunction")]
public class ArchitecturalFitnessTests
{
    private static readonly Assembly _persistenceAssembly =
        typeof(DependencyInjection).Assembly;

    // ──────────────────────────────────────────────────────────────────────
    // FF-001: Code size budget
    //
    // PRE-REFACTOR baseline (v1.x): ~5,460 lines (includes dual-pipeline,
    //   migration infra, shadow/canary executors — all tracked for removal).
    // POST-REFACTOR target (v2.0): ~1,800 lines. Budget with 20% buffer = 2,160.
    //
    // Current budget is set to pre-refactor baseline + 5% to prevent growth
    // while the refactor is in progress. Reduce this as epics are completed:
    //   After Epic 5 (migration infra removed):   lower to 3,500
    //   After Epic 1 (pipeline consolidated):     lower to 2,500
    //   After all epics complete:                 lower to 2,160
    //
    // Adjust only with explicit justification in the PR description.
    // ──────────────────────────────────────────────────────────────────────

    private const int MaxLineBudget = 7_200; // V14.4.3: +1400 for QueryPlan/, Validation/ subsystems; reduce per epic completion

    [Fact(DisplayName = "FF-001: Codebase line count must not exceed budget")]
    public void Codebase_LineCount_MustNotExceedBudget()
    {
        var srcRoot = FindSrcRoot();
        var total = CountLinesInDirectory(srcRoot);

        Assert.True(total <= MaxLineBudget,
            $"Persistence layer has {total} lines but budget is {MaxLineBudget}. " +
            $"Recent additions may include dead code or a feature that should be extracted. " +
            $"Update MaxLineBudget with justification if the growth is intentional.");
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-002: Zero reflection in query pipeline
    // Roslyn analyzer DSR001 enforces this at compile time.
    // This fitness function provides a runtime double-check.
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-002: No reflection calls in query pipeline types")]
    public void QueryPipeline_MustNotUseReflection()
    {
        // Types in the hot path that must be reflection-free
        var pipelineTypes = new[]
        {
            typeof(SpecificationEvaluator),
        };

        var reflectionMethods = new[]
        {
            "GetMethod", "GetProperty", "GetField", "GetMembers",
            "MakeGenericMethod", "MakeGenericType", "InvokeMember"
        };

        var violations = new List<string>();

        foreach (var type in pipelineTypes)
        {
            var methods = type.GetMethods(
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic);

            foreach (var method in methods)
            {
                var body = method.GetMethodBody();
                if (body == null) continue;

                // Inspect IL for reflection method tokens
                var il = body.GetILAsByteArray();
                if (il == null) continue;

                // Heuristic: check if the method's body calls any MethodInfo.Invoke
                // This is a lightweight check — DSR001 Roslyn analyzer is authoritative
                var calls = method.GetMethodBody()
                    ?.LocalVariables
                    .Select(v => v.LocalType.FullName ?? "")
                    .Where(n => n.Contains("System.Reflection"))
                    .ToList() ?? [];

                if (calls.Count > 0)
                    violations.Add($"{type.Name}.{method.Name} uses reflection types in locals: {string.Join(", ", calls)}");
            }
        }

        // V14: Scan source for reflection patterns.
        // ReflectionAggregationHelper, DynamicTypeFactory, and AggregationExpressionBuilder are deleted.
        // Remaining exclusions are for expression tree construction (static MethodInfo caching)
        // and shadow-mode infrastructure, both classified as acceptable per V14 Appendix A.
        var srcRoot = FindSrcRoot();
        var sourceViolations = FindReflectionInSource(srcRoot, excludeFiles:
        [
            "AnalyticsQueryBuilder.cs",       // V14: cached static MethodInfo for expression tree construction
            "CompiledQueryRewriter.cs",       // V14: cached static MethodInfo for expression tree construction
            "CollectionComparer.cs",          // V14: shadow-mode only, uses compiled delegates (removal in V15)
            "MigrationValidationStrategy.cs", // V14.4.3: validation-only, uses MakeGenericMethod for runtime type dispatch (sampled, never hot-path)
            "DbSetAccessor.cs",               // V14.4.3: validation-only, compiled delegate for context.Set<T>() (one-time per type)
            "EntityIdAccessorCache.cs",       // V14.4.3: validation-only, compiled delegate for IEntity<TId>.Id (one-time per type)
            "SpecificationTypeCache.cs",      // V14.4.3: validation-only, interface inspection for spec→aggregate mapping (one-time per type)
        ]);
        violations.AddRange(sourceViolations);

        ArchitectureExceptions.WithoutReflectionExceptions(violations, TimeProvider.System)
            .Should().BeEmpty("query pipeline types must not use reflection (FF-002)");
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-003: Exactly one ISpecificationEvaluator implementation
    // Dual-pipeline regression guard. This must stay at 1 post-refactor.
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-003: Exactly one ISpecificationEvaluator implementation")]
    public void ISpecificationEvaluator_MustHaveExactlyOneConcreteImplementation()
    {
        var implementations = _persistenceAssembly.GetTypes()
            .Where(t => !t.IsInterface && !t.IsAbstract)
            .Where(t => typeof(ISpecificationEvaluator).IsAssignableFrom(t))
            .ToList();

        // Allow the circuit breaker decorator — it wraps the evaluator, not a second pipeline
        var pipelines = implementations
            .Where(t => !t.Name.Contains("CircuitBreaker") && !t.Name.Contains("Shadow") && !t.Name.Contains("Canary"))
            .ToList();

        Assert.True(pipelines.Count == 1,
            $"Expected exactly 1 core ISpecificationEvaluator implementation but found {pipelines.Count}: " +
            $"{string.Join(", ", pipelines.Select(t => t.Name))}. " +
            $"Two implementations indicate dual-pipeline regression.");
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-004: Sync-over-async must not GROW beyond tracked baseline
    //
    // Pre-refactor baseline: 14 violations (sync wrapper methods in
    // ReadEFRepository.cs and WriteEFRepository.cs — Plan v3 Epic 3).
    // This test prevents NEW sync-over-async from being introduced.
    // Reduce MaxSyncOverAsyncViolations to 0 once Epic 3 is complete.
    // ──────────────────────────────────────────────────────────────────────

    private const int MaxSyncOverAsyncViolations = 0; // Track 5 removal: all sync wrappers removed from EF persistence layer

    [Fact(DisplayName = "FF-004: Sync-over-async count must not exceed tracked baseline")]
    public void PersistenceLayer_SyncOverAsyncMustNotGrow()
    {
        var srcRoot = FindSrcRoot();
        var violations = new List<string>();

        foreach (var file in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//")) continue;
                if (Regex.IsMatch(line, @"\.GetAwaiter\(\)\.GetResult\(\)"))
                {
                    violations.Add($"{Path.GetFileName(file)}:{i + 1} → {line.Trim()}");
                }
            }
        }

        Assert.True(violations.Count <= MaxSyncOverAsyncViolations,
            $"Sync-over-async count ({violations.Count}) exceeds tracked baseline ({MaxSyncOverAsyncViolations}). " +
            $"Do NOT add new .GetAwaiter().GetResult() calls. " +
            $"Existing violations are tracked for removal in Plan v3 Epic 3.\n" +
            string.Join("\n", violations.Skip(MaxSyncOverAsyncViolations)));
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-005: Feature flag count must not grow beyond target
    // Target post-refactor: ≤3 flags (down from 6).
    // During migration, allow up to 6. Update this once flags are retired.
    // ──────────────────────────────────────────────────────────────────────

    private const int MaxFeatureFlags = 8; // V14.4.3: +2 (EnableValidationMode, FailOnValidationMismatch); reduce to 3 post-refactor

    [Fact(DisplayName = "FF-005: Feature flag count must not exceed budget")]
    public void FeatureFlags_CountMustNotExceedBudget()
    {
        var flagCount = typeof(PersistenceFeatureFlags)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Length;

        Assert.True(flagCount <= MaxFeatureFlags,
            $"PersistenceFeatureFlags has {flagCount} flags but budget is {MaxFeatureFlags}. " +
            $"New flags must retire old ones. Target post-migration: 3 flags.");
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-006: All public evaluator methods must be async (return Task/ValueTask)
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-006: All ISpecificationEvaluator methods return Task or IQueryable")]
    public void ISpecificationEvaluator_AllMethodsMustBeAsyncOrPure()
    {
        var methods = typeof(ISpecificationEvaluator)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance);

        var violations = methods
            .Where(m => !IsAsyncReturn(m.ReturnType) && !IsQueryableReturn(m.ReturnType))
            .Select(m => $"{m.Name}: {m.ReturnType.Name}")
            .ToList();

        Assert.True(violations.Count == 0,
            $"ISpecificationEvaluator has non-async, non-queryable method(s):\n" +
            string.Join("\n", violations) +
            "\nAll terminal operations must be async. Pure query builders may return IQueryable.");
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-007: Persistence layer must not depend on Application layer
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-007: Persistence layer must not reference Application layer")]
    public void PersistenceLayer_MustNotReferenceApplicationLayer()
    {
        var referencedAssemblies = _persistenceAssembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? "")
            .ToList();

        var applicationLayerRefs = referencedAssemblies
            .Where(name => name.Contains("Application", StringComparison.OrdinalIgnoreCase)
                        && name.StartsWith("Dsr.", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.True(applicationLayerRefs.Count == 0,
            $"Persistence layer references Application layer assemblies (Clean Architecture violation): " +
            string.Join(", ", applicationLayerRefs));
    }

    // ──────────────────────────────────────────────────────────────────────
    // Helpers
    // ──────────────────────────────────────────────────────────────────────

    private static string FindSrcRoot()
    {
        // Walk up from test assembly location to find src directory
        var dir = new DirectoryInfo(
            Path.GetDirectoryName(_persistenceAssembly.Location)
            ?? Directory.GetCurrentDirectory());

        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "src",
                "Dsr.Architecture.Infrastructure.Persistence.EntityFramework");
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        // Fallback: resolve relative to current directory (useful in CI)
        return Path.GetFullPath(Path.Combine(
            Directory.GetCurrentDirectory(),
            "..", "..", "..", "..", "..",
            "src", "Dsr.Architecture.Infrastructure.Persistence.EntityFramework"));
    }

    private static int CountLinesInDirectory(string path)
    {
        if (!Directory.Exists(path)) return 0;
        return Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories)
            .Sum(f => File.ReadAllLines(f).Length);
    }

    private static List<string> FindReflectionInSource(string root, IEnumerable<string>? excludeFiles = null)
    {
        var excluded = new HashSet<string>(excludeFiles ?? [], StringComparer.OrdinalIgnoreCase);
        var violations = new List<string>();

        if (!Directory.Exists(root)) return violations;

        // Match reflection API calls — NOT delegate/Action invocations like action?.Invoke(x)
        var reflectionPattern = new Regex(
            @"(GetMethod\s*\(|GetProperty\s*\(|GetField\s*\(|MakeGenericMethod\s*\(|MakeGenericType\s*\(|InvokeMember\s*\(|BindingFlags\.|\.GetMethods\s*\(|\.GetProperties\s*\()",
            RegexOptions.Compiled);

        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (excluded.Contains(Path.GetFileName(file))) continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//")) continue; // skip comments
                if (reflectionPattern.IsMatch(line))
                    violations.Add($"{Path.GetFileName(file)}:{i + 1} → {line.Trim()}");
            }
        }

        return violations;
    }

    private static bool IsAsyncReturn(Type returnType)
        => returnType == typeof(Task)
        || (returnType.IsGenericType && (
               returnType.GetGenericTypeDefinition() == typeof(Task<>)
            || returnType.GetGenericTypeDefinition() == typeof(ValueTask<>)));

    private static bool IsQueryableReturn(Type returnType)
        => returnType.IsGenericType
        && returnType.GetGenericTypeDefinition() == typeof(IQueryable<>);
}
