using System.Diagnostics;
using Dsr.Ieg.Analysis;
using Dsr.Ieg.Config;
using Dsr.Ieg.Mapping;
using Dsr.Ieg.Model;

namespace Dsr.Ieg.Execution;

public sealed class ExecutionGuardV2
{
    public async Task<(GuardResult Result, GuardRunDiagnostics Diagnostics)> EvaluateAsync(
        ChangeSet changeSet, GuardOptions options, CancellationToken ct)
    {
        var diag = new GuardRunDiagnostics();
        var totalSw = Stopwatch.StartNew();

        var swLoad = Stopwatch.StartNew();
        var solution = await WorkspaceLoader.LoadAsync(options.SolutionPath, ct).ConfigureAwait(false);
        swLoad.Stop();
        diag.SolutionLoadSeconds = swLoad.Elapsed.TotalSeconds;
        diag.ProjectCount = solution.Projects.Count();
        diag.DocumentCount = solution.Projects.Sum(p => p.Documents.Count());

        var smCache = new SemanticModelCache(solution);

        var swIdx = Stopwatch.StartNew();
        var symbolIndex = await SymbolIndex.BuildAsync(solution, smCache, ct).ConfigureAwait(false);
        swIdx.Stop();
        diag.SymbolIndexSeconds = swIdx.Elapsed.TotalSeconds;

        var swDi = Stopwatch.StartNew();
        var diGraph = await DiGraphBuilder.BuildAsync(solution, smCache, ct).ConfigureAwait(false);
        swDi.Stop();
        diag.DiGraphSeconds = swDi.Elapsed.TotalSeconds;
        diag.DiGraphNodes = diGraph.NodeCount;
        diag.DiGraphEdges = diGraph.EdgeCount;

        var swTests = Stopwatch.StartNew();
        var testFiles = await TestMapperV2.DiscoverTestFilesAsync(solution, smCache, ct).ConfigureAwait(false);
        swTests.Stop();
        diag.TestDiscoverySeconds = swTests.Elapsed.TotalSeconds;
        diag.TestFileCount = testFiles.Count;
        diag.TestMethodCount = testFiles.Values.Sum(t => t.TestMethodCount);
        diag.AssertedTestMethodCount = testFiles.Values.Sum(t => t.AssertedMethodCount);

        var mapper = new TestMapperV2(solution, smCache, diGraph, symbolIndex, testFiles);

        var evidences = new List<MappingEvidence>();
        var failures = new List<MappingFailure>();

        var swMap = Stopwatch.StartNew();
        var csSources = changeSet.AddedOrModified.Where(IsCSharp).ToList();
        diag.ChangedCSharpFiles = csSources.Count;
        foreach (var src in csSources)
        {
            try
            {
                var full = Path.IsPathRooted(src) ? src : Path.GetFullPath(src);
                var r = mapper.Map(full, options);
                evidences.AddRange(r.Evidence);
                failures.AddRange(r.Failures);
            }
            catch (Exception ex)
            {
                failures.Add(new MappingFailure(src, MappingFailureKind.NO_MAPPING_FOUND, $"exception: {ex.GetType().Name}: {ex.Message}"));
            }
        }
        swMap.Stop();
        diag.MappingSeconds = swMap.Elapsed.TotalSeconds;

        var pre = VerdictAggregator.Preflight(evidences, failures, options);
        TestRunSummary? testRun = null;
        if (pre.Status != GuardStatus.FAIL && !options.SkipTestRun)
        {
            var filters = BuildTestFilter(evidences);
            testRun = await DotnetTestRunner.RunAsync(options, filters, ct).ConfigureAwait(false);
        }

        var final = pre.Status == GuardStatus.FAIL
            ? pre
            : VerdictAggregator.Finalize(evidences, failures, testRun, options);

        totalSw.Stop();
        diag.TotalSeconds = totalSw.Elapsed.TotalSeconds;

        return (final, diag);
    }

    private static bool IsCSharp(string p) =>
        p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string> BuildTestFilter(IReadOnlyList<MappingEvidence> evidences)
    {
        var filters = new List<string>();
        foreach (var e in evidences.GroupBy(e => e.TestFile))
        {
            var fname = Path.GetFileNameWithoutExtension(e.Key);
            filters.Add($"FullyQualifiedName~{fname}");
        }
        return filters;
    }
}

public sealed class GuardRunDiagnostics
{
    public double TotalSeconds { get; set; }
    public double SolutionLoadSeconds { get; set; }
    public double SymbolIndexSeconds { get; set; }
    public double DiGraphSeconds { get; set; }
    public double TestDiscoverySeconds { get; set; }
    public double MappingSeconds { get; set; }
    public int ProjectCount { get; set; }
    public int DocumentCount { get; set; }
    public int DiGraphNodes { get; set; }
    public int DiGraphEdges { get; set; }
    public int TestFileCount { get; set; }
    public int TestMethodCount { get; set; }
    public int AssertedTestMethodCount { get; set; }
    public int ChangedCSharpFiles { get; set; }
}
