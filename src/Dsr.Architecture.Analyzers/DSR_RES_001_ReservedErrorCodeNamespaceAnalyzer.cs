using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Dsr.Architecture.Analyzers;

/// <summary>
/// DSR_RES_001 — Flags <c>new ErrorCode("dsr.*", ...)</c> construction
/// outside the framework's own assemblies. Framework assemblies
/// (those whose name starts with <c>Dsr.Architecture.</c>) are exempt so
/// the <c>ErrorCatalog</c> itself can populate the reserved namespace.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DSR_RES_001_ReservedErrorCodeNamespaceAnalyzer : DiagnosticAnalyzer
{
    private const string ErrorCodeMetadataName   = "Dsr.Architecture.Result.ErrorCode";
    private const string ReservedNamespacePrefix = "dsr.";
    private const string FrameworkAssemblyPrefix = "Dsr.Architecture.";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(DiagnosticDescriptors.DSR_RES_001_ReservedErrorCodeNamespace);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(start =>
        {
            var errorCode = start.Compilation.GetTypeByMetadataName(ErrorCodeMetadataName);
            if (errorCode is null) return;

            // Exempt framework-owned assemblies — the catalog lives there.
            var assemblyName = start.Compilation.AssemblyName ?? string.Empty;
            if (assemblyName.StartsWith(FrameworkAssemblyPrefix, System.StringComparison.Ordinal))
                return;

            start.RegisterSyntaxNodeAction(ctx => AnalyzeCreation(ctx, errorCode),
                SyntaxKind.ObjectCreationExpression);
            start.RegisterSyntaxNodeAction(ctx => AnalyzeImplicitCreation(ctx, errorCode),
                SyntaxKind.ImplicitObjectCreationExpression);
        });
    }

    private static void AnalyzeCreation(SyntaxNodeAnalysisContext context, INamedTypeSymbol errorCode)
    {
        var creation = (ObjectCreationExpressionSyntax)context.Node;
        var type = context.SemanticModel.GetTypeInfo(creation, context.CancellationToken).Type;
        if (!SymbolEqualityComparer.Default.Equals(type, errorCode)) return;

        Check(context, creation.ArgumentList, creation.GetLocation());
    }

    private static void AnalyzeImplicitCreation(SyntaxNodeAnalysisContext context, INamedTypeSymbol errorCode)
    {
        var creation = (ImplicitObjectCreationExpressionSyntax)context.Node;
        var type = context.SemanticModel.GetTypeInfo(creation, context.CancellationToken).Type;
        if (!SymbolEqualityComparer.Default.Equals(type, errorCode)) return;

        Check(context, creation.ArgumentList, creation.GetLocation());
    }

    private static void Check(SyntaxNodeAnalysisContext context, ArgumentListSyntax? args, Location location)
    {
        if (args is null || args.Arguments.Count == 0) return;

        // First positional argument (or named "Namespace") is the namespace string.
        var nsArg = args.Arguments.FirstOrDefault(a =>
            a.NameColon?.Name.Identifier.Text == "Namespace") ?? args.Arguments[0];

        var constant = context.SemanticModel.GetConstantValue(nsArg.Expression, context.CancellationToken);
        if (!constant.HasValue || constant.Value is not string ns) return;

        if (ns.StartsWith(ReservedNamespacePrefix, System.StringComparison.Ordinal))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.DSR_RES_001_ReservedErrorCodeNamespace,
                location,
                ns));
        }
    }
}
