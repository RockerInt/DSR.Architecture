using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Dsr.Ieg.Analysis;

public enum EdgeKind { DiRegistration, DiFactory, DirectCall, CtorInjection }

public sealed class DiGraph
{
    // Adjacency: FQN(service or caller) → set of FQN(implementation or callee)
    private readonly ConcurrentDictionary<string, HashSet<string>> _edges = new(StringComparer.Ordinal);

    public void AddEdge(string from, string to, EdgeKind kind)
    {
        _ = kind;
        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to)) return;
        _edges.AddOrUpdate(from,
            _ => new HashSet<string>(StringComparer.Ordinal) { to },
            (_, set) => { lock (set) { set.Add(to); } return set; });
    }

    public IReadOnlyCollection<string> Neighbors(string from) =>
        _edges.TryGetValue(from, out var s) ? s : Array.Empty<string>();

    public int NodeCount => _edges.Count;
    public int EdgeCount
    {
        get
        {
            int total = 0;
            foreach (var kv in _edges) total += kv.Value.Count;
            return total;
        }
    }

    /// <summary>Bounded BFS from start. Returns true if target reached within maxDepth.</summary>
    public bool CanReach(string start, string target, int maxDepth)
    {
        if (string.Equals(start, target, StringComparison.Ordinal)) return true;
        var visited = new HashSet<string>(StringComparer.Ordinal) { start };
        var queue = new Queue<(string node, int depth)>();
        queue.Enqueue((start, 0));
        while (queue.Count > 0)
        {
            var (node, depth) = queue.Dequeue();
            if (depth >= maxDepth) continue;
            foreach (var n in Neighbors(node))
            {
                if (!visited.Add(n)) continue;
                if (string.Equals(n, target, StringComparison.Ordinal)) return true;
                queue.Enqueue((n, depth + 1));
            }
        }
        return false;
    }

    /// <summary>Returns all reachable nodes from start within maxDepth.</summary>
    public HashSet<string> ReachableFrom(string start, int maxDepth)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { start };
        var queue = new Queue<(string node, int depth)>();
        queue.Enqueue((start, 0));
        while (queue.Count > 0)
        {
            var (node, depth) = queue.Dequeue();
            if (depth >= maxDepth) continue;
            foreach (var n in Neighbors(node))
            {
                if (!visited.Add(n)) continue;
                queue.Enqueue((n, depth + 1));
            }
        }
        return visited;
    }
}

public static class DiGraphBuilder
{
    public static async Task<DiGraph> BuildAsync(Solution solution, SemanticModelCache cache, CancellationToken ct)
    {
        var graph = new DiGraph();
        int partialFailures = 0;

        foreach (var project in solution.Projects)
        {
            foreach (var doc in project.Documents)
            {
                if (doc.FilePath is null) continue;
                try
                {
                    var root = await doc.GetSyntaxRootAsync(ct).ConfigureAwait(false);
                    if (root is null) continue;
                    var sm = await cache.GetAsync(doc, ct).ConfigureAwait(false);
                    if (sm is null) continue;

                    foreach (var inv in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
                    {
                        VisitInvocation(inv, sm, graph);
                    }

                    // Constructor injection edges: for each type, walk ctor params
                    foreach (var td in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
                    {
                        var sym = sm.GetDeclaredSymbol(td, ct) as INamedTypeSymbol;
                        if (sym is null) continue;
                        var ownerFqn = sym.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                        foreach (var ctor in sym.InstanceConstructors)
                        {
                            foreach (var p in ctor.Parameters)
                            {
                                if (p.Type is INamedTypeSymbol pt)
                                {
                                    var paramFqn = pt.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                                    graph.AddEdge(ownerFqn, paramFqn, EdgeKind.CtorInjection);
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    partialFailures++;
                    Console.Error.WriteLine($"[ieg.digraph.partial] {project.Name}/{Path.GetFileName(doc.FilePath)}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        if (partialFailures > 0)
            Console.Error.WriteLine($"[ieg.digraph.partial] total partial doc failures: {partialFailures}");

        return graph;
    }

    private static void VisitInvocation(InvocationExpressionSyntax inv, SemanticModel sm, DiGraph graph)
    {
        var sym = sm.GetSymbolInfo(inv).Symbol as IMethodSymbol;
        if (sym is null) return;
        if (!IsServiceCollectionRegistration(sym)) return;

        // Generic form with 2 type args: AddTransient<IFoo, Foo>()
        if (sym.IsGenericMethod && sym.TypeArguments.Length == 2)
        {
            var service = sym.TypeArguments[0];
            var impl = sym.TypeArguments[1];
            graph.AddEdge(Fqn(service), Fqn(impl), EdgeKind.DiRegistration);
            return;
        }

        // Non-generic: AddTransient(typeof(IFoo), typeof(Foo))
        if (sym.Parameters.Length >= 2 && inv.ArgumentList.Arguments.Count >= 2)
        {
            if (TryReadTypeOf(inv.ArgumentList.Arguments[0].Expression, sm, out var svcSym) &&
                TryReadTypeOf(inv.ArgumentList.Arguments[1].Expression, sm, out var implSym) &&
                svcSym is not null && implSym is not null)
            {
                graph.AddEdge(Fqn(svcSym), Fqn(implSym), EdgeKind.DiRegistration);
                return;
            }
        }

        // Single generic type arg with factory: AddSingleton<IFoo>(sp => new Foo())
        if (sym.IsGenericMethod && sym.TypeArguments.Length == 1)
        {
            var service = sym.TypeArguments[0];
            foreach (var creation in inv.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
            {
                var ctor = sm.GetSymbolInfo(creation).Symbol as IMethodSymbol;
                if (ctor is not null)
                    graph.AddEdge(Fqn(service), Fqn(ctor.ContainingType), EdgeKind.DiFactory);
            }
        }
    }

    private static string Fqn(ITypeSymbol t) =>
        t.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static bool TryReadTypeOf(ExpressionSyntax expr, SemanticModel sm, out ITypeSymbol? typeSym)
    {
        typeSym = null;
        if (expr is TypeOfExpressionSyntax to)
        {
            typeSym = sm.GetTypeInfo(to.Type).Type;
            return typeSym is not null;
        }
        // Fallback: typeInfo
        var ti = sm.GetTypeInfo(expr);
        if (ti.Type is not null)
        {
            typeSym = ti.Type;
            return true;
        }
        return false;
    }

    private static bool IsServiceCollectionRegistration(IMethodSymbol sym)
    {
        // Heuristic: method name starts with Add/TryAdd AND belongs to a
        // type whose name contains ServiceCollectionServiceExtensions, or
        // it's an extension method whose receiver is IServiceCollection.
        var name = sym.Name;
        if (!(name.StartsWith("Add", StringComparison.Ordinal) || name.StartsWith("TryAdd", StringComparison.Ordinal)))
            return false;

        var containing = sym.ContainingType?.ToDisplayString() ?? "";
        if (containing.Contains("ServiceCollection", StringComparison.Ordinal)) return true;

        if (sym.IsExtensionMethod && sym.Parameters.Length > 0)
        {
            var recv = sym.Parameters[0].Type;
            if (recv.ToDisplayString().Contains("IServiceCollection", StringComparison.Ordinal))
                return true;
            foreach (var iface in recv.AllInterfaces)
            {
                if (iface.ToDisplayString().Contains("IServiceCollection", StringComparison.Ordinal))
                    return true;
            }
        }
        return false;
    }
}
