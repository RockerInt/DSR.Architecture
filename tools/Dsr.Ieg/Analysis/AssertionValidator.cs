using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Dsr.Ieg.Analysis;

public static class AssertionValidator
{
    private static readonly string[] AssertPrefixes =
    {
        "Xunit.Assert.",
        "NUnit.Framework.Assert.",
        "Microsoft.VisualStudio.TestTools.UnitTesting.Assert.",
        "FluentAssertions."
    };

    public static bool HasAssertion(IMethodSymbol testMethod, SemanticModelCache cache, CancellationToken ct)
    {
        foreach (var r in testMethod.DeclaringSyntaxReferences)
        {
            var body = r.GetSyntax(ct);
            var tree = body.SyntaxTree;
            var doc = cache.Solution.GetDocument(tree);
            if (doc is null) continue;
            SemanticModel? sm = cache.GetAsync(doc, ct).GetAwaiter().GetResult();
            if (sm is null) continue;
            foreach (var inv in body.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var symInfo = sm.GetSymbolInfo(inv);
                var sym = symInfo.Symbol as IMethodSymbol;
                if (sym is null) continue;
                var ct0 = sym.ContainingType;
                if (ct0 is null) continue;
                var full = ct0.ToDisplayString() + ".";
                if (AssertPrefixes.Any(p => full.StartsWith(p, StringComparison.Ordinal)))
                    return true;
            }
        }
        return false;
    }
}
