using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;

namespace Dsr.Ieg.Analysis;

/// <summary>
/// Reverse index: symbol-fully-qualified-name → list of file paths that define that symbol.
/// Also indexes: file-path → set of symbol-fully-qualified-names defined in that file.
/// Built once per run; shared by all signals.
/// </summary>
public sealed class SymbolIndex
{
    // Symbol FQN → defining files
    private readonly ConcurrentDictionary<string, HashSet<string>> _symbolToFiles = new(StringComparer.Ordinal);
    // File path → defined symbol FQNs
    private readonly ConcurrentDictionary<string, HashSet<string>> _fileToSymbols = new(StringComparer.OrdinalIgnoreCase);
    // File path → referenced symbol FQNs (from semantic info)
    private readonly ConcurrentDictionary<string, HashSet<string>> _fileRefs = new(StringComparer.OrdinalIgnoreCase);
    // File path → project name
    private readonly ConcurrentDictionary<string, string> _fileProject = new(StringComparer.OrdinalIgnoreCase);
    // Project name → referenced project names
    private readonly ConcurrentDictionary<string, HashSet<string>> _projectRefs = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, HashSet<string>> FileToSymbols => _fileToSymbols;
    public IReadOnlyDictionary<string, HashSet<string>> FileRefs => _fileRefs;

    public static async Task<SymbolIndex> BuildAsync(Solution solution, SemanticModelCache cache, CancellationToken ct)
    {
        var idx = new SymbolIndex();

        foreach (var project in solution.Projects)
        {
            var refs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pr in project.ProjectReferences)
            {
                var dep = solution.GetProject(pr.ProjectId);
                if (dep is not null) refs.Add(dep.Name);
            }
            idx._projectRefs[project.Name] = refs;

            foreach (var doc in project.Documents)
            {
                if (doc.FilePath is null) continue;
                idx._fileProject[doc.FilePath] = project.Name;

                var sm = await cache.GetAsync(doc, ct).ConfigureAwait(false);
                if (sm is null) continue;

                var root = await doc.GetSyntaxRootAsync(ct).ConfigureAwait(false);
                if (root is null) continue;

                var defined = new HashSet<string>(StringComparer.Ordinal);
                var referenced = new HashSet<string>(StringComparer.Ordinal);

                foreach (var node in root.DescendantNodes())
                {
                    // Defined types
                    if (node is Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax td)
                    {
                        var s = sm.GetDeclaredSymbol(td, ct) as INamedTypeSymbol;
                        if (s is not null)
                        {
                            var fqn = s.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                            defined.Add(fqn);
                            idx._symbolToFiles.AddOrUpdate(fqn,
                                _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { doc.FilePath! },
                                (_, set) => { lock (set) { set.Add(doc.FilePath!); } return set; });
                        }
                    }
                    // Invocations / identifiers / member access with type info
                    else if (node is Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax
                             or Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax
                             or Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax
                             or Microsoft.CodeAnalysis.CSharp.Syntax.ObjectCreationExpressionSyntax)
                    {
                        var info = sm.GetSymbolInfo(node, ct);
                        var sym = info.Symbol ?? (info.CandidateSymbols.Length > 0 ? info.CandidateSymbols[0] : null);
                        if (sym is null) continue;
                        INamedTypeSymbol? ct2 = sym switch
                        {
                            INamedTypeSymbol nt => nt,
                            IMethodSymbol ms => ms.ContainingType,
                            IPropertySymbol ps => ps.ContainingType,
                            IFieldSymbol fs => fs.ContainingType,
                            IEventSymbol es => es.ContainingType,
                            _ => null
                        };
                        if (ct2 is null) continue;
                        var fqn = ct2.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                        referenced.Add(fqn);
                    }
                }

                idx._fileToSymbols[doc.FilePath] = defined;
                idx._fileRefs[doc.FilePath] = referenced;
            }
        }

        return idx;
    }

    public IReadOnlyCollection<string> DefinedSymbols(string filePath) =>
        _fileToSymbols.TryGetValue(filePath, out var s) ? s : Array.Empty<string>();

    public IReadOnlyCollection<string> ReferencedSymbols(string filePath) =>
        _fileRefs.TryGetValue(filePath, out var s) ? s : Array.Empty<string>();

    public string? GetProject(string filePath) =>
        _fileProject.TryGetValue(filePath, out var p) ? p : null;

    public IReadOnlyCollection<string> ProjectReferences(string projectName) =>
        _projectRefs.TryGetValue(projectName, out var s) ? s : Array.Empty<string>();

    public IEnumerable<string> FilesDefining(string symbolFqn) =>
        _symbolToFiles.TryGetValue(symbolFqn, out var s) ? s : Array.Empty<string>();

    public IEnumerable<KeyValuePair<string, HashSet<string>>> AllFilesWithRefs() => _fileRefs;
}
