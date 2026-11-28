using Microsoft.CodeAnalysis;

namespace Dsr.Ieg.Analysis;

public static class NameNormalizer
{
    private static readonly string[] TestSuffixes = new[]
    {
        "IntegrationTests", "IntegrationTest", "ConformanceTests", "Tests", "Test", "Spec", "Specs", "Fixture"
    };

    public static string ProjectKey(string name) => name.ToLowerInvariant();

    public static string FullName(INamedTypeSymbol sym) =>
        sym.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).TrimStart('g', 'l', 'o', 'b', 'a', 'l', ':');

    public static string SymbolRoot(string typeName)
    {
        var name = typeName;
        foreach (var suf in TestSuffixes)
        {
            if (name.EndsWith(suf, StringComparison.Ordinal) && name.Length > suf.Length)
            {
                name = name[..^suf.Length];
                break;
            }
        }
        return name;
    }

    /// <summary>
    /// Normalized Levenshtein similarity on symbol roots, case-insensitive.
    /// Returns value in [0,1] where 1 is identical.
    /// </summary>
    public static double SymbolSimilarity(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return 1.0;
        int la = a.Length, lb = b.Length;
        if (la == 0 || lb == 0) return 0.0;
        int dist = Levenshtein(a, b);
        int max = Math.Max(la, lb);
        return 1.0 - (double)dist / max;
    }

    private static int Levenshtein(string s, string t)
    {
        var a = s.ToLowerInvariant();
        var b = t.ToLowerInvariant();
        int n = a.Length, m = b.Length;
        if (n == 0) return m;
        if (m == 0) return n;
        var d = new int[n + 1, m + 1];
        for (int i = 0; i <= n; i++) d[i, 0] = i;
        for (int j = 0; j <= m; j++) d[0, j] = j;
        for (int i = 1; i <= n; i++)
        {
            for (int j = 1; j <= m; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
            }
        }
        return d[n, m];
    }
}
