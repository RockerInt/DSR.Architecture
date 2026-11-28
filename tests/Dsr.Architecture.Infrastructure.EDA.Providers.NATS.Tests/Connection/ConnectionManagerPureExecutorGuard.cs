using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Connection;

/// <summary>
/// Roslyn-based architectural guard enforcing the Step 14 contract that
/// <c>NatsConnectionManager</c> is a pure runtime executor: descriptor
/// branching is confined to the constructor and its constructor-scope
/// helpers; all other members are descriptor-oblivious.
/// </summary>
/// <remarks>
/// <para>
/// The guard parses <c>NatsConnectionManager.cs</c> via Roslyn, walks every
/// member declaration, and asserts that no <c>if</c>, <c>switch</c>
/// statement, or switch expression whose governing expression reads
/// <c>_descriptor</c> or <c>descriptor</c> appears outside the
/// constructor-scope allow-list.
/// </para>
/// <para>
/// The allow-list is intentionally narrow: the ctor (<c>.ctor</c>) plus
/// three named helpers (<c>BuildNatsOpts</c>, <c>BuildTlsOpts</c>,
/// <c>BuildAuthOpts</c>) that are invoked only from the constructor.
/// Adding a member to the allow-list is a deliberate act requiring review —
/// no member is ever implicitly allow-listed.
/// </para>
/// </remarks>
public sealed class ConnectionManagerPureExecutorGuard
{
    private static readonly string SourceFilePath = LocateSourceFile();

    /// <summary>
    /// Members permitted to branch on descriptor fields. The constructor and
    /// its private-helper method names. Any member outside this list that
    /// branches on <c>_descriptor</c> / <c>descriptor</c> is an offender.
    /// </summary>
    private static readonly HashSet<string> ConstructorScopeMemberNames = new(StringComparer.Ordinal)
    {
        ".ctor",
        "BuildNatsOpts",
        "BuildTlsOpts",
        "BuildAuthOpts",
    };

    private static readonly HashSet<string> DescriptorIdentifiers = new(StringComparer.Ordinal)
    {
        "_descriptor",
        "descriptor",
    };

    // ── 1. No runtime-member branches on descriptor fields ───────────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void No_Runtime_Member_Branches_On_Descriptor()
    {
        var root = ParseSource();

        var offenders = new List<string>();

        // Method declarations (excluding constructor-scope helpers).
        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            var name = method.Identifier.Text;
            if (ConstructorScopeMemberNames.Contains(name))
            {
                continue;
            }
            CollectBranchesOnDescriptor(method, $"method {name}", offenders);
        }

        // Property declarations (getters, setters, init-accessors, expression bodies).
        foreach (var property in root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
        {
            var name = property.Identifier.Text;
            CollectBranchesOnDescriptor(property, $"property {name}", offenders);
        }

        // Local functions that are declared at class scope (inside non-ctor methods).
        // Any local function inside a constructor-scope member is implicitly allowed
        // via the outer member's allow-list membership.

        offenders.Should().BeEmpty(
            "NatsConnectionManager runtime members must not branch on descriptor fields. " +
            "Offenders: " + string.Join("; ", offenders));
    }

    // ── 2. Constructor-scope allow-list members actually exist ───────────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Constructor_Scope_AllowList_Members_Are_Present_In_Source()
    {
        // A defensive cross-check: if a named helper is renamed or removed, the
        // guard would silently accept more runtime offenders. We assert each
        // named helper (besides .ctor) is actually declared in the file.
        var root = ParseSource();

        var declaredMethodNames = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Select(m => m.Identifier.Text)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var expected in ConstructorScopeMemberNames)
        {
            if (expected == ".ctor") continue; // constructor is a CtorDeclarationSyntax, not MethodDeclarationSyntax
            declaredMethodNames.Should().Contain(expected,
                $"constructor-scope allow-list names '{expected}', but it is not declared in NatsConnectionManager — allow-list drift");
        }
    }

    // ── 3. Descriptor is never stored as a field (no post-ctor access) ───

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void Descriptor_Is_Not_Stored_As_A_Field()
    {
        // If `_descriptor` were a field, runtime members could read it without
        // branching — which is technically compliant with the branch-ban but
        // invites future drift. We enforce the stronger invariant: the
        // descriptor does not survive the constructor as state.
        var root = ParseSource();

        var fields = root.DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .SelectMany(f => f.Declaration.Variables.Select(v => v.Identifier.Text))
            .ToList();

        fields.Should().NotContain("_descriptor",
            "NatsConnectionManager must not retain the descriptor as a field; " +
            "interpretation is sealed in the constructor and the descriptor is consumed there");
    }

    // ── 4. Runtime members do not reference the descriptor identifier ────

    [Fact]
    [Trait("Category", "FitnessFunction")]
    public void No_Runtime_Member_References_Descriptor_Identifier()
    {
        // Stronger than (1): even non-branching reads are forbidden outside
        // constructor scope. This closes the "read for a log message" loophole.
        var root = ParseSource();

        var offenders = new List<string>();

        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            var name = method.Identifier.Text;
            if (ConstructorScopeMemberNames.Contains(name))
            {
                continue;
            }
            var hits = method.DescendantNodes()
                .OfType<IdentifierNameSyntax>()
                .Where(n => DescriptorIdentifiers.Contains(n.Identifier.Text))
                .Select(n => $"method {name}: '{n.Identifier.Text}' @ line {n.GetLocation().GetLineSpan().StartLinePosition.Line + 1}")
                .ToList();
            offenders.AddRange(hits);
        }

        offenders.Should().BeEmpty(
            "NatsConnectionManager runtime members must not reference the descriptor at all. " +
            "Offenders: " + string.Join("; ", offenders));
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private static CompilationUnitSyntax ParseSource()
    {
        var source = File.ReadAllText(SourceFilePath);
        var tree = CSharpSyntaxTree.ParseText(source);
        return (CompilationUnitSyntax)tree.GetRoot();
    }

    private static void CollectBranchesOnDescriptor(SyntaxNode memberRoot, string memberLabel, List<string> offenders)
    {
        foreach (var ifStmt in memberRoot.DescendantNodes().OfType<IfStatementSyntax>())
        {
            if (ReferencesDescriptor(ifStmt.Condition))
            {
                offenders.Add($"{memberLabel}: if-statement @ line {LineOf(ifStmt)}");
            }
        }
        foreach (var swStmt in memberRoot.DescendantNodes().OfType<SwitchStatementSyntax>())
        {
            if (ReferencesDescriptor(swStmt.Expression))
            {
                offenders.Add($"{memberLabel}: switch-statement @ line {LineOf(swStmt)}");
            }
        }
        foreach (var swExpr in memberRoot.DescendantNodes().OfType<SwitchExpressionSyntax>())
        {
            if (ReferencesDescriptor(swExpr.GoverningExpression))
            {
                offenders.Add($"{memberLabel}: switch-expression @ line {LineOf(swExpr)}");
            }
        }
        foreach (var condExpr in memberRoot.DescendantNodes().OfType<ConditionalExpressionSyntax>())
        {
            if (ReferencesDescriptor(condExpr.Condition))
            {
                offenders.Add($"{memberLabel}: conditional-expression @ line {LineOf(condExpr)}");
            }
        }
    }

    private static bool ReferencesDescriptor(ExpressionSyntax? expr)
    {
        if (expr is null) return false;
        return expr.DescendantNodesAndSelf()
            .OfType<IdentifierNameSyntax>()
            .Any(n => DescriptorIdentifiers.Contains(n.Identifier.Text));
    }

    private static int LineOf(SyntaxNode node) =>
        node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    private static string LocateSourceFile()
    {
        // Walk up from the test assembly location until we find src/ containing the file.
        const string relative = "src/Dsr.Architecture.Infrastructure.EDA.Providers.NATS/Connection/NatsConnectionManager.cs";
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }
        throw new FileNotFoundException(
            "Could not locate NatsConnectionManager.cs source. The guard requires source-text access; " +
            "run tests from within the repository working tree.",
            relative);
    }
}
