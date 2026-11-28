using Microsoft.CodeAnalysis;

namespace Dsr.Ieg.Analysis;

public static class TestDiscovery
{
    private static readonly HashSet<string> TestAttrs = new(StringComparer.Ordinal)
    {
        "Xunit.FactAttribute",
        "Xunit.TheoryAttribute",
        "NUnit.Framework.TestAttribute",
        "NUnit.Framework.TestCaseAttribute",
        "Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute",
        "Microsoft.VisualStudio.TestTools.UnitTesting.DataTestMethodAttribute",
    };

    public static bool IsTestMethod(IMethodSymbol m)
    {
        foreach (var a in m.GetAttributes())
        {
            if (a.AttributeClass is { } ac && TestAttrs.Contains(ac.ToDisplayString()))
                return true;
        }
        return false;
    }

    public static bool IsTestProjectName(string? projectName) =>
        projectName != null && projectName.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase);
}
