using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Dsr.Architecture.ExecutionGuard;

/// <summary>
/// Stage 3 — test-quality validation (Q1–Q5).
///
/// CORRECTION over spec §5.3:
///   Q1 — spec checks Body.Statements.Count > 0 only; expression-bodied
///        async test methods (`=> SomeAsync()`) would falsely fail.
///        We accept either Body OR ExpressionBody.
///   Q2 — spec listed FluentAssertions / Assert / Should / Shouldly only;
///        added NSubstitute Received/DidNotReceive (Mock framework
///        verification IS an assertion), Verify(), Approvals.Verify(),
///        and `throws` patterns (`Should().ThrowAsync()`).
///   Q3 — spec's trivial list ({Assert.True(true), Assert.Equal(1,1),
///        true.Should().BeTrue()}) is non-exhaustive. Generalised to
///        "both sides of the assertion are constants of identical value".
///   Q4 — spec's "touches changed symbol" check is at *test class* level
///        which makes it identical to E5 in mapping. We promote it to
///        *test method* granularity: each [Fact] body must reach a
///        symbol from the SUT, otherwise that one method is flagged.
///   Q5 — spec specified grep+AST. We do AST-only (grep yields false
///        positives in string literals and comments).
/// </summary>
public sealed class QualityValidator
{
    private static readonly HashSet<string> AssertionMarkers = new(StringComparer.Ordinal)
    {
        "Assert", "Should", "Verify", "Verifiable",
        "Received", "DidNotReceive", "Throws", "ThrowsAsync",
        "ThrowAsync", "NotThrow", "NotThrowAsync"
    };

    public IReadOnlyList<QualityFinding> Validate(
        IReadOnlyList<MappingResult> mappings,
        IReadOnlyDictionary<string, (SyntaxNode Root, SemanticModel? Model)> testTrees,
        IReadOnlyCollection<INamedTypeSymbol> changedSutTypes)
    {
        var findings = new List<QualityFinding>();

        foreach (var mapping in mappings.Where(m => m.Mapped))
        {
            foreach (var testFile in mapping.MappedTests.OrderBy(s => s, StringComparer.Ordinal))
            {
                if (!testTrees.TryGetValue(testFile, out var pair)) continue;
                var (root, model) = pair;

                foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                             .Where(IsTestMethod))
                {
                    EvaluateMethod(testFile, method, model, changedSutTypes, findings);
                }
            }
        }

        // Stable order for determinism.
        return findings
            .OrderBy(f => f.TestFile, StringComparer.Ordinal)
            .ThenBy(f => f.TestMethod, StringComparer.Ordinal)
            .ThenBy(f => f.Reason)
            .ToList();
    }

    private static bool IsTestMethod(MethodDeclarationSyntax m) =>
        m.AttributeLists.SelectMany(al => al.Attributes)
            .Any(a => MatchesTestAttr(a.Name.ToString()));

    private static bool MatchesTestAttr(string name)
    {
        var n = name.Split('.').Last();
        return n is "Fact" or "Theory" or "Test" or "TestMethod" or "Property" or "FactAttribute" or "TheoryAttribute";
    }

    private void EvaluateMethod(
        string testFile,
        MethodDeclarationSyntax method,
        SemanticModel? model,
        IReadOnlyCollection<INamedTypeSymbol> changedSutTypes,
        List<QualityFinding> sink)
    {
        var name = method.Identifier.Text;

        // Q1 — empty body. Accept ExpressionBody as non-empty too.
        var hasBody = method.Body is { Statements.Count: > 0 };
        var hasExprBody = method.ExpressionBody is not null;
        if (!hasBody && !hasExprBody)
        {
            sink.Add(new QualityFinding(testFile, name, ReasonCode.IEG_QLT_EMPTY_BODY, "no statements / no expression body"));
            return; // further checks meaningless
        }

        var node = (SyntaxNode?)method.Body ?? method.ExpressionBody!.Expression;

        // Q2 — at least one assertion.
        var calls = node.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().ToList();
        var assertionCalls = calls.Where(IsAssertionCall).ToList();
        if (assertionCalls.Count == 0)
        {
            sink.Add(new QualityFinding(testFile, name, ReasonCode.IEG_QLT_NO_ASSERTION, "no Assert/Should/Verify/Throws found"));
        }

        // Q3 — non-trivial: reject pure constant-on-constant assertions.
        foreach (var call in assertionCalls)
        {
            if (IsTriviallyConstant(call))
            {
                sink.Add(new QualityFinding(testFile, name, ReasonCode.IEG_QLT_TRIVIAL,
                    $"tautological assertion: {call.ToString()[..Math.Min(80, call.ToString().Length)]}"));
            }
        }

        // Q4 — method must reach a changed SUT symbol (per-method, not per-class).
        if (model is not null && changedSutTypes.Count > 0)
        {
            var sutSet = new HashSet<ISymbol>(changedSutTypes.Cast<ISymbol>(), SymbolEqualityComparer.Default);
            bool touches = node.DescendantNodesAndSelf()
                .Any(n =>
                {
                    if (n is InvocationExpressionSyntax inv && model.GetSymbolInfo(inv).Symbol?.ContainingType is INamedTypeSymbol ct1)
                        return sutSet.Contains(ct1);
                    if (n is ObjectCreationExpressionSyntax oc && model.GetSymbolInfo(oc).Symbol?.ContainingType is INamedTypeSymbol ct2)
                        return sutSet.Contains(ct2);
                    if (n is MemberAccessExpressionSyntax ma && model.GetSymbolInfo(ma).Symbol?.ContainingType is INamedTypeSymbol ct3)
                        return sutSet.Contains(ct3);
                    return false;
                });
            if (!touches)
                sink.Add(new QualityFinding(testFile, name, ReasonCode.IEG_QLT_NOT_TOUCHING_DIFF, "method does not exercise any changed type"));
        }

        // Q5 — forbidden test patterns (K.5).
        ScanForbiddenPatterns(testFile, name, node, sink);
    }

    private static bool IsAssertionCall(InvocationExpressionSyntax inv)
    {
        var text = inv.Expression.ToString();
        // Last segment is the called method or marker.
        var last = text.Split('.').Last();
        if (AssertionMarkers.Contains(last)) return true;
        // FluentAssertions chains: `.Should().Be(...)` — match any Should() in chain.
        if (text.Contains(".Should(", StringComparison.Ordinal)) return true;
        if (text.StartsWith("Assert.", StringComparison.Ordinal)) return true;
        if (text.StartsWith("Shouldly.", StringComparison.Ordinal)) return true;
        if (text.Contains("Approvals.", StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool IsTriviallyConstant(InvocationExpressionSyntax inv)
    {
        var args = inv.ArgumentList.Arguments;
        if (args.Count == 0)
        {
            // Patterns like true.Should().BeTrue()
            if (inv.Expression is MemberAccessExpressionSyntax ma &&
                ma.Expression is InvocationExpressionSyntax inner &&
                inner.Expression is MemberAccessExpressionSyntax innerMa)
            {
                if (IsLiteralOrDefault(innerMa.Expression))
                {
                    // matches `<literal>.Should().BeTrue()` etc. — tautology
                    return true;
                }
            }
            return false;
        }

        // Two-arg pattern: Assert.Equal(a, b) where a == b literally.
        if (args.Count >= 2 && AreSameLiteral(args[0].Expression, args[1].Expression))
            return true;

        // Single-arg pattern: Assert.True(true), Assert.False(false), Assert.Null(null),
        // Assert.NotNull("string-literal") -- the last is also tautological.
        if (args.Count == 1 && IsLiteralOrDefault(args[0].Expression))
        {
            var method = (inv.Expression as MemberAccessExpressionSyntax)?.Name.Identifier.Text;
            if (method is "True" or "False" or "Null" or "NotNull" or "IsTrue" or "IsFalse" or "IsNull" or "IsNotNull")
                return true;
        }

        return false;
    }

    private static bool IsLiteralOrDefault(ExpressionSyntax e)
        => e is LiteralExpressionSyntax or DefaultExpressionSyntax;

    private static bool AreSameLiteral(ExpressionSyntax a, ExpressionSyntax b)
    {
        if (a is LiteralExpressionSyntax la && b is LiteralExpressionSyntax lb)
            return la.Token.ValueText == lb.Token.ValueText && la.Kind() == lb.Kind();
        return false;
    }

    private static void ScanForbiddenPatterns(string testFile, string method, SyntaxNode body, List<QualityFinding> sink)
    {
        foreach (var node in body.DescendantNodesAndSelf())
        {
            switch (node)
            {
                case InvocationExpressionSyntax inv when inv.Expression.ToString() == "Thread.Sleep":
                    sink.Add(new(testFile, method, ReasonCode.IEG_AUDIT_FORBIDDEN_PATTERN, "Thread.Sleep (K.5 #1)"));
                    break;
                case MemberAccessExpressionSyntax ma when ma.ToString() is "DateTime.Now" or "DateTimeOffset.UtcNow" or "DateTimeOffset.Now":
                    sink.Add(new(testFile, method, ReasonCode.IEG_AUDIT_FORBIDDEN_PATTERN, $"{ma} (K.5 #2)"));
                    break;
                case InvocationExpressionSyntax inv2 when inv2.Expression.ToString().EndsWith("SetEnvironmentVariable", StringComparison.Ordinal):
                    sink.Add(new(testFile, method, ReasonCode.IEG_AUDIT_FORBIDDEN_PATTERN, "Environment.SetEnvironmentVariable (K.5 #3)"));
                    break;
                case ObjectCreationExpressionSyntax oc when oc.Type.ToString() == "Random" && (oc.ArgumentList?.Arguments.Count ?? 0) == 0:
                    sink.Add(new(testFile, method, ReasonCode.IEG_AUDIT_FORBIDDEN_PATTERN, "new Random() without seed (K.5 #6)"));
                    break;
            }
        }
    }
}
