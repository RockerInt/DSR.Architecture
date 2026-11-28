using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Dsr.Architecture.Analyzers;

/// <summary>
/// DSR_DOM_001 — Flags any new <c>throw new DomainException(...)</c> site in
/// source code. Intended to fire inside Domain and Domain.* assemblies; runs
/// globally since analyzer packages do not get a namespace filter. Consumers
/// who want to grandfather an existing site should add a
/// <c>#pragma warning disable DSR_DOM_001</c> with a tracking issue ID, or
/// add the site to the project's <c>suppressions.xml</c> file.
/// Phase 0 severity is <see cref="DiagnosticSeverity.Info"/>; promoted per
/// the deprecation pipeline (CLAUDE.md §C.3).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DSR_DOM_001_DomainExceptionAnalyzer : DiagnosticAnalyzer
{
    // Matches the single canonical framework DomainException type. We check
    // by simple name first (fast path), then verify containing namespace via
    // SemanticModel to avoid false positives from unrelated user types.
    private const string DomainExceptionTypeName = "DomainException";
    private const string FrameworkDomainNamespacePrefix = "Dsr.Architecture.Domain";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(DiagnosticDescriptors.DSR_DOM_001_NoNewDomainExceptionThrow);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

        context.RegisterSyntaxNodeAction(AnalyzeThrow, Microsoft.CodeAnalysis.CSharp.SyntaxKind.ThrowExpression);
        context.RegisterSyntaxNodeAction(AnalyzeThrowStatement, Microsoft.CodeAnalysis.CSharp.SyntaxKind.ThrowStatement);
    }

    private static void AnalyzeThrow(SyntaxNodeAnalysisContext context)
    {
        var throwExpr = (ThrowExpressionSyntax)context.Node;
        if (throwExpr.Expression is ObjectCreationExpressionSyntax oce)
            CheckCreation(context, oce);
    }

    private static void AnalyzeThrowStatement(SyntaxNodeAnalysisContext context)
    {
        var throwStmt = (ThrowStatementSyntax)context.Node;
        if (throwStmt.Expression is ObjectCreationExpressionSyntax oce)
            CheckCreation(context, oce);
    }

    private static void CheckCreation(SyntaxNodeAnalysisContext context, ObjectCreationExpressionSyntax oce)
    {
        // Fast path: name check before semantic lookup.
        var typeName = (oce.Type as IdentifierNameSyntax)?.Identifier.Text
                       ?? (oce.Type as QualifiedNameSyntax)?.Right.Identifier.Text;
        if (typeName != DomainExceptionTypeName) return;

        var typeInfo = context.SemanticModel.GetTypeInfo(oce, context.CancellationToken);
        var type = typeInfo.Type as INamedTypeSymbol;
        if (type is null) return;

        // Require the type to live under the framework's Domain namespace so
        // consumer types named "DomainException" in foreign namespaces are
        // not punished.
        var ns = type.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        if (!ns.StartsWith(FrameworkDomainNamespacePrefix, System.StringComparison.Ordinal))
            return;

        var method = oce.FirstAncestorOrSelf<MethodDeclarationSyntax>();
        var methodName = method?.Identifier.Text ?? "<unknown>";

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.DSR_DOM_001_NoNewDomainExceptionThrow,
            oce.GetLocation(),
            methodName));
    }
}
