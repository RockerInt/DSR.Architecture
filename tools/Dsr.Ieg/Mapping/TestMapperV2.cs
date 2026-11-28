using Dsr.Ieg.Analysis;
using Dsr.Ieg.Config;
using Dsr.Ieg.Model;
using Microsoft.CodeAnalysis;

namespace Dsr.Ieg.Mapping;

public sealed class MapResult
{
    public required IReadOnlyList<MappingEvidence> Evidence { get; init; }
    public required IReadOnlyList<MappingFailure> Failures { get; init; }
}

public sealed class TestMapperV2
{
    private readonly Solution _solution;
    private readonly SemanticModelCache _cache;
    private readonly DiGraph _diGraph;
    private readonly SymbolIndex _index;
    // Pre-computed: file -> test methods (with assertion info)
    private readonly Dictionary<string, TestFileInfo> _testFiles;

    public TestMapperV2(Solution solution, SemanticModelCache cache, DiGraph diGraph, SymbolIndex index, Dictionary<string, TestFileInfo> testFiles)
    {
        _solution = solution;
        _cache = cache;
        _diGraph = diGraph;
        _index = index;
        _testFiles = testFiles;
    }

    public static async Task<Dictionary<string, TestFileInfo>> DiscoverTestFilesAsync(
        Solution solution, SemanticModelCache cache, CancellationToken ct)
    {
        var result = new Dictionary<string, TestFileInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var proj in solution.Projects)
        {
            if (!TestDiscovery.IsTestProjectName(proj.Name)) continue;
            foreach (var doc in proj.Documents)
            {
                if (doc.FilePath is null) continue;
                var sm = await cache.GetAsync(doc, ct).ConfigureAwait(false);
                if (sm is null) continue;
                var root = await doc.GetSyntaxRootAsync(ct).ConfigureAwait(false);
                if (root is null) continue;

                int testMethods = 0;
                int asserted = 0;
                var referencedTypes = new HashSet<string>(StringComparer.Ordinal);
                var containingTypes = new HashSet<string>(StringComparer.Ordinal);
                string? nsName = null;

                foreach (var td in root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax>())
                {
                    var typeSym = sm.GetDeclaredSymbol(td, ct) as INamedTypeSymbol;
                    if (typeSym is null) continue;
                    nsName ??= typeSym.ContainingNamespace?.ToDisplayString();
                    containingTypes.Add(typeSym.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));

                    foreach (var m in typeSym.GetMembers().OfType<IMethodSymbol>())
                    {
                        if (!TestDiscovery.IsTestMethod(m)) continue;
                        testMethods++;
                        if (AssertionValidator.HasAssertion(m, cache, ct)) asserted++;
                    }
                }

                if (testMethods == 0) continue;

                // Collect referenced types from pre-built index
                foreach (var r in cache.Solution.GetDocument(doc.Id)?.FilePath is { } fp
                    ? Array.Empty<string>() : Array.Empty<string>()) { /* placeholder */ }

                result[doc.FilePath] = new TestFileInfo
                {
                    FilePath = doc.FilePath,
                    ProjectName = proj.Name,
                    Namespace = nsName ?? "",
                    TestMethodCount = testMethods,
                    AssertedMethodCount = asserted,
                    ContainingTypes = containingTypes
                };
            }
        }
        return result;
    }

    public MapResult Map(string sourceFile, GuardOptions options)
    {
        var evidences = new List<MappingEvidence>();
        var failures = new List<MappingFailure>();

        if (!File.Exists(sourceFile))
        {
            failures.Add(new MappingFailure(sourceFile, MappingFailureKind.NO_MAPPING_FOUND, "source file not found on disk"));
            return new MapResult { Evidence = evidences, Failures = failures };
        }

        var srcProj = _index.GetProject(sourceFile);
        if (srcProj is null)
        {
            failures.Add(new MappingFailure(sourceFile, MappingFailureKind.NO_MAPPING_FOUND, "source file not in solution"));
            return new MapResult { Evidence = evidences, Failures = failures };
        }

        // Source symbols
        var srcSymbols = _index.DefinedSymbols(sourceFile);
        if (srcSymbols.Count == 0)
        {
            // Could still be referenced as type-free (e.g. pure helpers). Try by file name heuristic.
        }

        // Source namespaces (computed as parent of each defined symbol)
        var srcNamespaces = new HashSet<string>(
            srcSymbols.Select(Namespace).Where(n => !string.IsNullOrEmpty(n)), StringComparer.Ordinal);

        // DI-reachable impl symbols from each source symbol (treated as "service")
        var diReachable = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in srcSymbols)
        {
            foreach (var r in _diGraph.ReachableFrom(s, options.MaxGraphDepth))
                diReachable.Add(r);
        }

        // Does any test project reference the source project (directly or transitively)?
        // Evaluate once per candidate test file project.

        // Iterate test files; for each, compute signals
        foreach (var tf in _testFiles.Values)
        {
            var testRefs = _index.ReferencedSymbols(tf.FilePath);

            // Signal: Direct call (E5) — test references a source-defined symbol directly
            bool direct = srcSymbols.Any(s => testRefs.Contains(s));

            // Signal: Transitive (E5b) — test references a type that DI-resolves to a source symbol
            bool transitive = false;
            if (!direct)
            {
                // Test references some symbol that reaches a source symbol via DI graph.
                foreach (var refSym in testRefs)
                {
                    var reachable = _diGraph.ReachableFrom(refSym, options.MaxGraphDepth);
                    if (srcSymbols.Any(s => reachable.Contains(s)))
                    {
                        transitive = true;
                        break;
                    }
                }
                // Also: a source symbol that IS the implementation behind something
                // the test references (i.e. source appears in diReachable set and
                // test references the service).
                if (!transitive && diReachable.Count > 0)
                {
                    if (testRefs.Any(r => diReachable.Contains(r)))
                        transitive = true;
                }
            }

            // Signal: Namespace proximity — test namespace shares a prefix with a src namespace
            bool nsProx = false;
            foreach (var sns in srcNamespaces)
            {
                if (string.IsNullOrEmpty(sns) || string.IsNullOrEmpty(tf.Namespace)) continue;
                if (tf.Namespace.StartsWith(sns, StringComparison.Ordinal)) { nsProx = true; break; }
                // also: strip ".Tests" from test ns
                var tns = tf.Namespace;
                var idx = tns.IndexOf(".Tests", StringComparison.Ordinal);
                if (idx > 0) tns = tns.Substring(0, idx) + tns.Substring(idx + 6);
                if (tns.StartsWith(sns, StringComparison.Ordinal) || sns.StartsWith(tns, StringComparison.Ordinal)) { nsProx = true; break; }
            }

            // Signal: Project linkage — test project has a project reference chain to source project
            bool projLink = HasProjectLinkage(tf.ProjectName, srcProj, options.MaxGraphDepth);

            // Signal: Name similarity — any source type name ≈ test type name root (>=0.6)
            bool nameSim = false;
            foreach (var src in srcSymbols)
            {
                var srcName = ShortName(src);
                foreach (var tct in tf.ContainingTypes)
                {
                    var tstName = ShortName(tct);
                    var root = NameNormalizer.SymbolRoot(tstName);
                    var sim = NameNormalizer.SymbolSimilarity(srcName, root);
                    if (sim >= 0.6) { nameSim = true; break; }
                }
                if (nameSim) break;
            }
            // Fallback: file name similarity
            if (!nameSim)
            {
                var srcFile = Path.GetFileNameWithoutExtension(sourceFile);
                var tstFile = Path.GetFileNameWithoutExtension(tf.FilePath);
                var tstRoot = NameNormalizer.SymbolRoot(tstFile);
                if (NameNormalizer.SymbolSimilarity(srcFile, tstRoot) >= 0.6) nameSim = true;
            }

            if (!direct && !transitive && !nsProx && !projLink && !nameSim) continue;

            var signalSet = new SignalSet(direct, transitive, nsProx, projLink, nameSim);
            var (score, tier) = ConfidenceModel.Score(signalSet);

            // AMBIGUOUS: test file exists but has 0 asserted tests (F-5 edge case)
            if (tf.AssertedMethodCount == 0)
            {
                failures.Add(new MappingFailure(sourceFile, MappingFailureKind.AMBIGUOUS_MAPPING,
                    $"test file {Path.GetFileName(tf.FilePath)} has {tf.TestMethodCount} test methods but none assert"));
            }

            evidences.Add(new MappingEvidence
            {
                SourceFile = sourceFile,
                TestFile = tf.FilePath,
                Score = score,
                Tier = tier,
                Signals = ConfidenceModel.SignalNames(signalSet)
            });
        }

        if (evidences.Count == 0)
        {
            // Classify: is there any test project that even references the source project?
            var anyTestProjectLinked = _testFiles.Values.Any(t => HasProjectLinkage(t.ProjectName, srcProj, options.MaxGraphDepth));
            if (!anyTestProjectLinked)
                failures.Add(new MappingFailure(sourceFile, MappingFailureKind.NO_TEST_PROJECT,
                    $"no test project references source project '{srcProj}'"));
            else
                failures.Add(new MappingFailure(sourceFile, MappingFailureKind.NO_MAPPING_FOUND,
                    $"test projects linked to '{srcProj}' exist but no test targets this source"));
        }

        return new MapResult { Evidence = evidences, Failures = failures };
    }

    private static string ShortName(string fqn)
    {
        if (fqn.StartsWith("global::", StringComparison.Ordinal))
            fqn = fqn.Substring(8);
        // strip generic markers
        var gen = fqn.IndexOf('<');
        if (gen > 0) fqn = fqn.Substring(0, gen);
        var idx = fqn.LastIndexOf('.');
        return idx >= 0 ? fqn[(idx + 1)..] : fqn;
    }

    private static string Namespace(string fqn)
    {
        // Strip leading "global::" introduced by FullyQualifiedFormat
        if (fqn.StartsWith("global::", StringComparison.Ordinal))
            fqn = fqn.Substring(8);
        var idx = fqn.LastIndexOf('.');
        return idx >= 0 ? fqn[..idx] : "";
    }

    private readonly Dictionary<(string, string), bool> _linkageCache = new();
    private bool HasProjectLinkage(string testProject, string srcProject, int maxDepth)
    {
        if (string.Equals(testProject, srcProject, StringComparison.OrdinalIgnoreCase)) return true;
        var key = (testProject, srcProject);
        if (_linkageCache.TryGetValue(key, out var cached)) return cached;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { testProject };
        var queue = new Queue<(string, int)>();
        queue.Enqueue((testProject, 0));
        bool found = false;
        while (queue.Count > 0)
        {
            var (p, d) = queue.Dequeue();
            if (d >= maxDepth) continue;
            foreach (var r in _index.ProjectReferences(p))
            {
                if (!visited.Add(r)) continue;
                if (string.Equals(r, srcProject, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
                queue.Enqueue((r, d + 1));
            }
            if (found) break;
        }
        _linkageCache[key] = found;
        return found;
    }
}

public sealed class TestFileInfo
{
    public required string FilePath { get; init; }
    public required string ProjectName { get; init; }
    public required string Namespace { get; init; }
    public required int TestMethodCount { get; init; }
    public required int AssertedMethodCount { get; init; }
    public required HashSet<string> ContainingTypes { get; init; }
}
