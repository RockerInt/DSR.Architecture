using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Dsr.Ieg.Analysis;

public static class SyncOverAsyncDetector
{
    public static bool IsSyncOverAsync(ExpressionSyntax expr, SemanticModel sm)
    {
        var symbol = sm.GetSymbolInfo(expr).Symbol;
        return symbol switch
        {
            IPropertySymbol p when p.Name == "Result" && IsTask(p.ContainingType) => true,
            IMethodSymbol m when (m.Name is "Wait" or "GetAwaiter") && IsTask(m.ContainingType) => true,
            _ => false
        };
    }

    private static bool IsTask(INamedTypeSymbol? t)
    {
        if (t is null) return false;
        var name = t.ToDisplayString();
        return name == "System.Threading.Tasks.Task"
            || name == "System.Threading.Tasks.Task<TResult>"
            || (t.IsGenericType && t.ConstructedFrom?.ToDisplayString() == "System.Threading.Tasks.Task<TResult>");
    }
}
