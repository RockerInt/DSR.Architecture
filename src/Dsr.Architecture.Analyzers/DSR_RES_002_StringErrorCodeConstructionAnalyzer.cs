using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Dsr.Architecture.Analyzers;

/// <summary>
/// DSR_RES_002 — <c>new Error(ErrorCode, ErrorCategory, string, Exception?)</c>
/// is the single canonical construction form for V2 <c>Error</c>. Any
/// attempt to pass a <c>string</c> where <c>ErrorCode</c> is expected
/// (e.g. a misplaced overload introduced accidentally) must fail compile.
/// This analyzer also catches the common migration mistake of wrapping a
/// raw string as the first argument — an ambiguous overload would bind.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DSR_RES_002_StringErrorCodeConstructionAnalyzer : DiagnosticAnalyzer
{
    private const string ErrorMetadataName = "Dsr.Architecture.Result.Error";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(DiagnosticDescriptors.DSR_RES_002_StringErrorCodeConstruction);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(start =>
        {
            var errorType = start.Compilation.GetTypeByMetadataName(ErrorMetadataName);
            if (errorType is null) return;

            start.RegisterSyntaxNodeAction(ctx => AnalyzeCreation(ctx, errorType),
                SyntaxKind.ObjectCreationExpression);
        });
    }

    private static void AnalyzeCreation(SyntaxNodeAnalysisContext context, INamedTypeSymbol errorType)
    {
        var creation = (ObjectCreationExpressionSyntax)context.Node;
        var type = context.SemanticModel.GetTypeInfo(creation, context.CancellationToken).Type;
        if (!SymbolEqualityComparer.Default.Equals(type, errorType)) return;

        var args = creation.ArgumentList?.Arguments;
        if (args is null || args.Value.Count == 0) return;

        var firstArg = args.Value[0];
        var argType = context.SemanticModel.GetTypeInfo(firstArg.Expression, context.CancellationToken).Type;
        if (argType is null) return;

        // If the first positional arg is a raw string rather than an
        // ErrorCode instance, flag it. Catalog codes come in as value-type
        // ErrorCode; string-literal codes are never acceptable.
        if (argType.SpecialType == SpecialType.System_String)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.DSR_RES_002_StringErrorCodeConstruction,
                creation.GetLocation(),
                firstArg.ToString()));
        }
    }
}
