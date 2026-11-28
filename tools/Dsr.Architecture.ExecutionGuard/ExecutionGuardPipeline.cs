using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Dsr.Architecture.ExecutionGuard;

/// <summary>
/// End-to-end orchestrator for the IEG.
///
/// Executes stages 1–5 deterministically and aggregates the verdict
/// per spec §5.6. Stage ordering matches §5.1; stage 5 (audit) is
/// always evaluated even if earlier stages already FAILed, so the
/// final report is complete (per spec §5.1 commentary).
/// </summary>
public sealed class ExecutionGuardPipeline
{
    private readonly string _repoRoot;
    private readonly string _solutionPath;

    public ExecutionGuardPipeline(string repoRoot, string solutionPath)
    {
        _repoRoot = repoRoot;
        _solutionPath = solutionPath;
    }

    public async Task<Verdict> RunAsync(string baseRef, bool allowDirty, bool runTests)
    {
        // Stage 1 — change detection.
        var changes = new ChangeDetector(_repoRoot).Detect(baseRef, allowDirty);

        // Workspace load (with fail-loud — IEG_INFRA_WORKSPACE_LOAD if it throws).
        MappingEngine engine;
        try
        {
            engine = await MappingEngine.LoadAsync(_solutionPath).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return EmptyVerdict("FAIL", new[] { ReasonCode.IEG_INFRA_WORKSPACE_LOAD }, changes.CommitHash,
                projectSetHash: "", note: ex.Message);
        }

        // Stage 2 — mapping.
        var mappings = await engine.MapAsync(changes.SutFiles).ConfigureAwait(false);

        // Stage 3 — quality.
        var solution = engine.Solution;
        var qualityFindings = await ValidateQualityAsync(solution, mappings, changes.SutFiles).ConfigureAwait(false);

        // Stage 4 — execute (test projects union).
        ExecutionResult exec = new(0, 0, 0, 0, BuildOk: true, TimedOut: false, Array.Empty<string>());
        if (runTests)
        {
            var projects = ResolveTestProjects(solution, mappings);
            exec = new TestExecutor(_repoRoot).Run(projects);
        }

        // Stage 5 — governance audit (always).
        var audit = await new GovernanceAuditor(solution).AuditAsync(
            changes.SutFiles.Concat(changes.OtherFiles.Where(f => f.EndsWith(".cs", StringComparison.Ordinal))).ToList())
            .ConfigureAwait(false);

        // Stage 6 — verdict aggregation (§5.6 + §5.7).
        var reasons = AggregateReasons(mappings, qualityFindings, exec, audit);
        var verdict = reasons.Count == 0 ? "PASS" : "FAIL";

        return new Verdict(
            Result: verdict,
            ReasonCodes: reasons,
            Mappings: mappings,
            QualityFindings: qualityFindings,
            Execution: exec,
            Audit: audit,
            CommitHash: changes.CommitHash,
            ProjectSetHash: ProjectSetHash(solution));
    }

    private static IReadOnlyList<ReasonCode> AggregateReasons(
        IReadOnlyList<MappingResult> mappings,
        IReadOnlyList<QualityFinding> quality,
        ExecutionResult exec,
        AuditResult audit)
    {
        var reasons = new SortedSet<ReasonCode>();
        foreach (var m in mappings.Where(m => !m.Mapped))
            foreach (var r in m.FailureReasons) reasons.Add(r);

        foreach (var q in quality) reasons.Add(q.Reason);

        if (!exec.BuildOk) reasons.Add(ReasonCode.IEG_EXEC_BUILD_FAILED);
        if (exec.Failed > 0) reasons.Add(ReasonCode.IEG_EXEC_TEST_FAILED);
        if (exec.TimedOut) reasons.Add(ReasonCode.IEG_EXEC_TIMEOUT);

        if (!audit.Pass)
        {
            foreach (var v in audit.Violations)
            {
                reasons.Add(v.RuleId switch
                {
                    "DSR_DEP_001" or "DSR_DEP_002" => ReasonCode.IEG_AUDIT_LAYER_BREACH,
                    "DSR_NAMING_001" => ReasonCode.IEG_AUDIT_NAMING,
                    _ => ReasonCode.IEG_AUDIT_FORBIDDEN_PATTERN
                });
            }
        }

        return reasons.ToList(); // SortedSet → deterministic order.
    }

    private static async Task<IReadOnlyList<QualityFinding>> ValidateQualityAsync(
        Solution solution,
        IReadOnlyList<MappingResult> mappings,
        IReadOnlyList<string> changedSutFiles)
    {
        // Build (testFile → (root, model)) map for mapped tests.
        var trees = new Dictionary<string, (SyntaxNode, SemanticModel?)>(StringComparer.Ordinal);
        foreach (var test in mappings.Where(m => m.Mapped).SelectMany(m => m.MappedTests).Distinct())
        {
            var doc = solution.Projects.SelectMany(p => p.Documents)
                .FirstOrDefault(d => d.FilePath != null &&
                                     d.FilePath.Replace('\\', '/').EndsWith(test.Replace('\\', '/'), StringComparison.Ordinal));
            if (doc is null) continue;
            var tree = await doc.GetSyntaxTreeAsync().ConfigureAwait(false);
            var model = await doc.GetSemanticModelAsync().ConfigureAwait(false);
            if (tree is null) continue;
            trees[test] = (await tree.GetRootAsync().ConfigureAwait(false), model);
        }

        // Collect changed SUT type symbols.
        var changedTypes = new List<INamedTypeSymbol>();
        foreach (var sutPath in changedSutFiles)
        {
            var doc = solution.Projects.SelectMany(p => p.Documents)
                .FirstOrDefault(d => d.FilePath != null &&
                                     d.FilePath.Replace('\\', '/').EndsWith(sutPath.Replace('\\', '/'), StringComparison.Ordinal));
            if (doc is null) continue;
            var tree = await doc.GetSyntaxTreeAsync().ConfigureAwait(false);
            var model = await doc.GetSemanticModelAsync().ConfigureAwait(false);
            if (tree is null || model is null) continue;
            var root = await tree.GetRootAsync().ConfigureAwait(false);
            foreach (var td in root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax>())
                if (model.GetDeclaredSymbol(td) is INamedTypeSymbol nts) changedTypes.Add(nts);
        }

        return new QualityValidator().Validate(mappings, trees, changedTypes);
    }

    private static IReadOnlyList<string> ResolveTestProjects(Solution solution, IReadOnlyList<MappingResult> mappings)
    {
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var test in mappings.Where(m => m.Mapped).SelectMany(m => m.MappedTests))
        {
            var doc = solution.Projects.SelectMany(p => p.Documents)
                .FirstOrDefault(d => d.FilePath != null &&
                                     d.FilePath.Replace('\\', '/').EndsWith(test.Replace('\\', '/'), StringComparison.Ordinal));
            if (doc?.Project.FilePath is { } proj) paths.Add(proj);
        }
        return paths.ToList();
    }

    private static Verdict EmptyVerdict(string result, IReadOnlyList<ReasonCode> reasons, string commit, string projectSetHash, string note = "")
    {
        return new Verdict(
            Result: result,
            ReasonCodes: reasons,
            Mappings: Array.Empty<MappingResult>(),
            QualityFindings: string.IsNullOrEmpty(note)
                ? Array.Empty<QualityFinding>()
                : new[] { new QualityFinding("(workspace)", "(load)", ReasonCode.IEG_INFRA_WORKSPACE_LOAD, note) },
            Execution: new ExecutionResult(0, 0, 0, 0, true, false, Array.Empty<string>()),
            Audit: new AuditResult(true, Array.Empty<AuditViolation>()),
            CommitHash: commit,
            ProjectSetHash: projectSetHash);
    }

    private static string ProjectSetHash(Solution sol)
    {
        var sb = new StringBuilder();
        foreach (var p in sol.Projects.OrderBy(p => p.AssemblyName, StringComparer.Ordinal))
            sb.Append(p.AssemblyName).Append(';');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }
}
