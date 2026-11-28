using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.MSBuild;

namespace Dsr.Architecture.ExecutionGuard;

/// <summary>
/// Stage 2 — deterministic source→test mapping.
///
/// Implements the 6 evidence signals from spec §5.2.3 plus E5b
/// (transitive symbol reach, depth ≤ 2). Threshold = 0.60 + mandatory
/// E5 OR E5b (spec required strict E5 only — too tight for indirect
/// calls; see Models.cs comment on E5b).
///
/// CORRECTION: spec §5.2.3 E5 detection ("any symbol in the test
/// class resolves via SymbolFinder.FindReferencesAsync to a member of
/// a SUT type in C") is the wrong direction — FindReferencesAsync
/// finds *callers of a known symbol*. To check "test references SUT"
/// we walk the test method's invocations and resolve them via the
/// semantic model. This is also faster (no full-solution scan).
///
/// CORRECTION: partial classes — the spec treats one source file
/// = one type. We aggregate all syntax trees of a partial type before
/// computing E2/E5; otherwise a change in one partial sibling silently
/// loses E5 against tests that touch the other sibling.
///
/// CORRECTION: generic types — spec's "FooTests for SUT Foo" check
/// must strip type parameters (`Foo<T>` ↔ `FooTests`).
/// </summary>
public sealed class MappingEngine
{
    private readonly Solution _solution;

    public Solution Solution => _solution;

    public MappingEngine(Solution solution) => _solution = solution;

    public static async Task<MappingEngine> LoadAsync(string solutionPath)
    {
        var ws = MSBuildWorkspace.Create();
        ws.WorkspaceFailed += (_, e) =>
        {
            // Fail-loud, never silent: spec violated this by being mute on workspace errors.
            if (e.Diagnostic.Kind == WorkspaceDiagnosticKind.Failure)
                throw new InvalidOperationException($"Workspace load failure: {e.Diagnostic.Message}");
        };
        var solution = await ws.OpenSolutionAsync(solutionPath).ConfigureAwait(false);
        return new MappingEngine(solution);
    }

    public async Task<IReadOnlyList<MappingResult>> MapAsync(IReadOnlyList<string> changedSutFiles)
    {
        var results = new List<MappingResult>();

        foreach (var sutPath in changedSutFiles.OrderBy(s => s, StringComparer.Ordinal))
        {
            var sutDoc = FindDocument(sutPath);
            if (sutDoc is null)
            {
                results.Add(Failed(sutPath, ReasonCode.IEG_MAP_NO_TEST_FOUND));
                continue;
            }

            var sutInfo = await ExtractSutInfoAsync(sutDoc).ConfigureAwait(false);
            if (sutInfo.Types.Count == 0)
            {
                // No publicly testable type in this file (e.g., AssemblyInfo, generated).
                results.Add(Failed(sutPath, ReasonCode.IEG_MAP_NO_TEST_FOUND));
                continue;
            }

            var candidateTestProjects = FindCandidateTestProjects(sutInfo.Project);
            var candidateTests = await CollectTestFilesAsync(candidateTestProjects).ConfigureAwait(false);

            if (candidateTests.Count == 0)
            {
                results.Add(Failed(sutPath, ReasonCode.IEG_MAP_NO_TEST_FOUND));
                continue;
            }

            var scored = new List<(Document Doc, double Conf, List<EvidenceSignal> Sigs, List<string> Evidence)>();
            foreach (var (testDoc, hasTestAttr) in candidateTests)
            {
                var (conf, sigs, evidence) = await ScoreAsync(sutInfo, testDoc, hasTestAttr).ConfigureAwait(false);
                if (conf > 0)
                    scored.Add((testDoc, conf, sigs, evidence));
            }

            // Mandatory E5 or E5b (relaxed from spec's E5-only).
            var passing = scored
                .Where(t => t.Conf >= EvidenceWeights.MappingThreshold &&
                            (t.Sigs.Contains(EvidenceSignal.E5_DirectSymbolReference) ||
                             t.Sigs.Contains(EvidenceSignal.E5b_TransitiveSymbolReach)))
                .OrderByDescending(t => t.Conf)
                .ThenBy(t => t.Doc.FilePath, StringComparer.Ordinal)
                .ToList();

            if (passing.Count == 0)
            {
                var topConf = scored.DefaultIfEmpty().Max(t => t.Conf);
                var hasAnyE5 = scored.Any(t =>
                    t.Sigs.Contains(EvidenceSignal.E5_DirectSymbolReference) ||
                    t.Sigs.Contains(EvidenceSignal.E5b_TransitiveSymbolReach));

                var reason = !hasAnyE5
                    ? ReasonCode.IEG_MAP_NO_SYMBOL_EDGE
                    : ReasonCode.IEG_MAP_LOW_CONFIDENCE;
                results.Add(Failed(sutPath, reason, topConf));
            }
            else
            {
                results.Add(new MappingResult(
                    SourceFile: sutPath,
                    MappedTests: passing.Select(p => Rel(p.Doc.FilePath!)).ToList(),
                    Confidence: passing[0].Conf,
                    Signals: passing[0].Sigs,
                    CoverageEvidence: passing[0].Evidence,
                    Mapped: true,
                    FailureReasons: Array.Empty<ReasonCode>()));
            }
        }

        return results;
    }

    private static MappingResult Failed(string sutPath, ReasonCode code, double confidence = 0)
        => new(sutPath, Array.Empty<string>(), confidence, Array.Empty<EvidenceSignal>(),
               Array.Empty<string>(), Mapped: false, new[] { code });

    private Document? FindDocument(string relPath)
    {
        var norm = relPath.Replace('\\', '/');
        return _solution.Projects
            .SelectMany(p => p.Documents)
            .FirstOrDefault(d => d.FilePath != null &&
                                 d.FilePath.Replace('\\', '/').EndsWith("/" + norm, StringComparison.Ordinal));
    }

    private async Task<SutInfo> ExtractSutInfoAsync(Document sutDoc)
    {
        var tree = await sutDoc.GetSyntaxTreeAsync().ConfigureAwait(false);
        var model = await sutDoc.GetSemanticModelAsync().ConfigureAwait(false);
        if (tree is null || model is null)
            return new SutInfo(sutDoc.Project, "", new List<INamedTypeSymbol>(), new HashSet<ISymbol>(SymbolEqualityComparer.Default));

        var root = await tree.GetRootAsync().ConfigureAwait(false);
        var typeDecls = root.DescendantNodes().OfType<TypeDeclarationSyntax>();
        var types = new List<INamedTypeSymbol>();
        var members = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        string ns = "";

        foreach (var td in typeDecls)
        {
            if (model.GetDeclaredSymbol(td) is INamedTypeSymbol sym)
            {
                types.Add(sym);
                ns = sym.ContainingNamespace?.ToDisplayString() ?? "";
                foreach (var m in sym.GetMembers())
                    members.Add(m);
            }
        }
        return new SutInfo(sutDoc.Project, ns, types, members);
    }

    private IReadOnlyList<Project> FindCandidateTestProjects(Project sutProject)
    {
        var sutAsm = sutProject.AssemblyName;
        // Spec §5.2.2 missed `*.IntegrationTests`, `*.Conformance.Tests`, `*.Eda.Tests` etc.
        // Match any project whose assembly name starts with sutAsm and contains "Tests",
        // OR has a project reference to sutProject.
        return _solution.Projects
            .Where(p =>
                (p.AssemblyName.StartsWith(sutAsm + ".", StringComparison.Ordinal) && p.AssemblyName.Contains("Tests", StringComparison.Ordinal)) ||
                p.ProjectReferences.Any(pr => _solution.GetProject(pr.ProjectId)?.Id == sutProject.Id))
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static async Task<List<(Document Doc, bool HasTestAttr)>> CollectTestFilesAsync(IReadOnlyList<Project> projects)
    {
        var list = new List<(Document, bool)>();
        foreach (var proj in projects)
        {
            foreach (var doc in proj.Documents)
            {
                if (doc.FilePath is null || !doc.FilePath.EndsWith(".cs", StringComparison.Ordinal))
                    continue;
                var tree = await doc.GetSyntaxTreeAsync().ConfigureAwait(false);
                if (tree is null) continue;
                var root = await tree.GetRootAsync().ConfigureAwait(false);
                var hasAttr = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.AttributeLists.SelectMany(al => al.Attributes)
                        .Any(a => IsTestAttr(a.Name.ToString())));
                if (hasAttr) list.Add((doc, true));
            }
        }
        return list;
    }

    private static bool IsTestAttr(string name)
    {
        var n = name.Split('.').Last();
        return n is "Fact" or "Theory" or "Test" or "TestMethod" or "Property" or "FactAttribute" or "TheoryAttribute";
    }

    private async Task<(double Conf, List<EvidenceSignal> Sigs, List<string> Evidence)>
        ScoreAsync(SutInfo sut, Document testDoc, bool hasTestAttr)
    {
        var sigs = new List<EvidenceSignal>();
        var evidence = new List<string>();

        var tree = await testDoc.GetSyntaxTreeAsync().ConfigureAwait(false);
        var model = await testDoc.GetSemanticModelAsync().ConfigureAwait(false);
        if (tree is null || model is null) return (0, sigs, evidence);

        var root = await tree.GetRootAsync().ConfigureAwait(false);

        // E1 — namespace correlation
        var ns = root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault()?.Name.ToString() ?? "";
        if (ns == sut.Namespace || ns == sut.Namespace + ".Tests" || ns.StartsWith(sut.Namespace + ".", StringComparison.Ordinal))
            sigs.Add(EvidenceSignal.E1_NamespaceCorrelation);

        // E2 — class-name symmetry (with generic-arity stripping)
        var testTypeNames = root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Select(t => t.Identifier.Text).ToList();
        var sutNames = sut.Types.Select(t => StripGeneric(t.Name)).ToHashSet(StringComparer.Ordinal);
        bool e2 = testTypeNames.Any(tn =>
        {
            var bare = StripGeneric(tn);
            return sutNames.Contains(bare.TrimEnd('s').Replace("Tests", "").Replace("Spec", "").Replace("Behavior", "")) ||
                   sutNames.Any(s => bare == s + "Tests" || bare == s + "Spec" || bare == s + "Behavior");
        });
        if (e2) sigs.Add(EvidenceSignal.E2_ClassNameSymmetry);

        // E3 — project-pair convention (matches if test project name relates to SUT project)
        if (testDoc.Project.AssemblyName.StartsWith(sut.Project.AssemblyName + ".", StringComparison.Ordinal))
            sigs.Add(EvidenceSignal.E3_ProjectPairConvention);

        // E4 — test framework attribute on at least one method
        if (hasTestAttr) sigs.Add(EvidenceSignal.E4_TestFrameworkAttribute);

        // E6 — using import
        var usings = root.DescendantNodes().OfType<UsingDirectiveSyntax>()
            .Select(u => u.Name?.ToString() ?? "");
        if (usings.Any(u => u == sut.Namespace || u.StartsWith(sut.Namespace + ".", StringComparison.Ordinal)))
            sigs.Add(EvidenceSignal.E6_UsingImport);

        // E5 / E5b — symbol reach (direct + transitive depth ≤ 2)
        var (e5, e5b, evidenceLines) = await ComputeSymbolReachAsync(sut, testDoc, root, model).ConfigureAwait(false);
        if (e5) sigs.Add(EvidenceSignal.E5_DirectSymbolReference);
        else if (e5b) sigs.Add(EvidenceSignal.E5b_TransitiveSymbolReach);
        evidence.AddRange(evidenceLines);

        var conf = Math.Min(1.0, sigs.Sum(EvidenceWeights.Of));
        return (conf, sigs, evidence);
    }

    private async Task<(bool E5, bool E5b, List<string> Evidence)> ComputeSymbolReachAsync(
        SutInfo sut, Document testDoc, SyntaxNode testRoot, SemanticModel testModel)
    {
        var evidence = new List<string>();
        bool e5 = false;

        var sutTypeSet = new HashSet<ISymbol>(sut.Types, SymbolEqualityComparer.Default);

        var testMethods = testRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.AttributeLists.SelectMany(al => al.Attributes).Any(a => IsTestAttr(a.Name.ToString())));

        var directlyReachedSymbols = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var tm in testMethods)
        {
            foreach (var inv in tm.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var sym = testModel.GetSymbolInfo(inv).Symbol;
                if (sym is null) continue;
                directlyReachedSymbols.Add(sym);
                if (sym.ContainingType is INamedTypeSymbol ct && sutTypeSet.Contains(ct))
                {
                    e5 = true;
                    evidence.Add($"{tm.Identifier.Text} → {ct.Name}.{sym.Name}");
                }
            }
            foreach (var oc in tm.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
            {
                var sym = testModel.GetSymbolInfo(oc).Symbol;
                if (sym?.ContainingType is INamedTypeSymbol ct)
                {
                    directlyReachedSymbols.Add(sym);
                    if (sutTypeSet.Contains(ct))
                    {
                        e5 = true;
                        evidence.Add($"{tm.Identifier.Text} → new {ct.Name}");
                    }
                }
            }
        }

        if (e5) return (true, false, evidence);

        // E5b — transitive: any directly-reached method that internally references a SUT type.
        // Bounded depth = 2; bounded fan-out = 32 to keep determinism cheap.
        bool e5b = false;
        int budget = 32;
        foreach (var reached in directlyReachedSymbols.Take(budget))
        {
            if (reached.DeclaringSyntaxReferences.Length == 0) continue;
            foreach (var sref in reached.DeclaringSyntaxReferences)
            {
                var node = await sref.GetSyntaxAsync().ConfigureAwait(false);
                var doc = _solution.GetDocument(node.SyntaxTree);
                if (doc is null) continue;
                var sm = await doc.GetSemanticModelAsync().ConfigureAwait(false);
                if (sm is null) continue;
                foreach (var inv in node.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    var s = sm.GetSymbolInfo(inv).Symbol;
                    if (s?.ContainingType is INamedTypeSymbol ct && sutTypeSet.Contains(ct))
                    {
                        e5b = true;
                        evidence.Add($"(transitive) {reached.Name} → {ct.Name}.{s.Name}");
                        break;
                    }
                }
                if (e5b) break;
            }
            if (e5b) break;
        }

        return (false, e5b, evidence);
    }

    private static string StripGeneric(string n)
    {
        var idx = n.IndexOf('`');
        return idx < 0 ? n : n[..idx];
    }

    private string Rel(string abs)
    {
        var solDir = Path.GetDirectoryName(_solution.FilePath) ?? "";
        var rel = Path.GetRelativePath(solDir, abs).Replace('\\', '/');
        return rel;
    }

    private sealed record SutInfo(
        Project Project,
        string Namespace,
        List<INamedTypeSymbol> Types,
        HashSet<ISymbol> Members);
}
