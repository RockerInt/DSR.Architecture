using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Dsr.Architecture.Analyzers;

/// <summary>
/// DSR0005 — Any named type that implements a use-case pipeline behavior
/// interface (<c>IUseCaseBehavior&lt;,&gt;</c> or MediatR's
/// <c>IPipelineBehavior&lt;,&gt;</c>) is forbidden from referencing
/// <c>IEventPublisher</c> anywhere in its declaration — ctor, fields,
/// properties, method bodies. Published broker calls inside the use-case
/// pipeline violate the outbox-only invariant.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DSR0005_EventPublisherInPipelineBehaviorAnalyzer : DiagnosticAnalyzer
{
    private const string UseCaseBehaviorFullName  = "Dsr.Architecture.Application.UseCases.IUseCaseBehavior`2";
    private const string PipelineBehaviorFullName = "MediatR.IPipelineBehavior`2";
    private const string EventPublisherFullName   = "Dsr.Architecture.Application.Abstractions.IEventPublisher";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(DiagnosticDescriptors.DSR0005_EventPublisherInBehavior);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(start =>
        {
            var useCaseBehavior  = start.Compilation.GetTypeByMetadataName(UseCaseBehaviorFullName);
            var pipelineBehavior = start.Compilation.GetTypeByMetadataName(PipelineBehaviorFullName);
            var eventPublisher   = start.Compilation.GetTypeByMetadataName(EventPublisherFullName);
            if (eventPublisher is null || (useCaseBehavior is null && pipelineBehavior is null)) return;

            start.RegisterSymbolAction(ctx => AnalyzeType(ctx, useCaseBehavior, pipelineBehavior, eventPublisher),
                SymbolKind.NamedType);
        });
    }

    private static void AnalyzeType(
        SymbolAnalysisContext context,
        INamedTypeSymbol? useCaseBehavior,
        INamedTypeSymbol? pipelineBehavior,
        INamedTypeSymbol eventPublisher)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class) return;

        if (!ImplementsOpenGeneric(type, useCaseBehavior) &&
            !ImplementsOpenGeneric(type, pipelineBehavior)) return;

        // Scan declared members for IEventPublisher references in signatures
        // (fields, properties, ctor/method parameter types). Body references
        // are caught via OperationAction below.
        foreach (var member in type.GetMembers())
        {
            switch (member)
            {
                case IFieldSymbol f when ReferencesPublisher(f.Type, eventPublisher):
                    Report(context, f.Locations, type);
                    break;

                case IPropertySymbol p when ReferencesPublisher(p.Type, eventPublisher):
                    Report(context, p.Locations, type);
                    break;

                case IMethodSymbol m:
                    foreach (var param in m.Parameters)
                    {
                        if (ReferencesPublisher(param.Type, eventPublisher))
                            Report(context, param.Locations, type);
                    }
                    break;
            }
        }

        // Body-level usages (method invocations, local references) are
        // detected at operation analysis time.
        RegisterOperationScan(context, type, eventPublisher);
    }

    private static void RegisterOperationScan(
        SymbolAnalysisContext context,
        INamedTypeSymbol type,
        INamedTypeSymbol eventPublisher)
    {
        // Walk every declaring syntax reference (partial classes) and inspect
        // methods/property accessors for referenced symbols. Since a symbol
        // action cannot register operation actions for arbitrary methods, we
        // walk the syntax tree directly via the semantic model.
        foreach (var syntaxRef in type.DeclaringSyntaxReferences)
        {
            var node = syntaxRef.GetSyntax(context.CancellationToken);
            var model = context.Compilation.GetSemanticModel(node.SyntaxTree);

            foreach (var descendant in node.DescendantNodes())
            {
                var symbolInfo = model.GetSymbolInfo(descendant, context.CancellationToken);
                var symbol = symbolInfo.Symbol ?? symbolInfo.CandidateSymbols.FirstOrDefault();
                if (symbol is null) continue;

                if (ReferencesPublisherSymbol(symbol, eventPublisher))
                {
                    var diag = Diagnostic.Create(
                        DiagnosticDescriptors.DSR0005_EventPublisherInBehavior,
                        descendant.GetLocation(),
                        type.Name);
                    context.ReportDiagnostic(diag);
                }
            }
        }
    }

    private static bool ReferencesPublisherSymbol(ISymbol symbol, INamedTypeSymbol eventPublisher)
    {
        switch (symbol)
        {
            case INamedTypeSymbol t:
                return SymbolEqualityComparer.Default.Equals(t, eventPublisher) ||
                       t.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, eventPublisher));
            case IMethodSymbol m:
                return SymbolEqualityComparer.Default.Equals(m.ContainingType, eventPublisher) ||
                       m.ContainingType.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, eventPublisher));
            case IPropertySymbol p:
                return ReferencesPublisher(p.Type, eventPublisher);
            case IFieldSymbol f:
                return ReferencesPublisher(f.Type, eventPublisher);
            case IParameterSymbol pp:
                return ReferencesPublisher(pp.Type, eventPublisher);
            case ILocalSymbol l:
                return ReferencesPublisher(l.Type, eventPublisher);
        }
        return false;
    }

    private static bool ReferencesPublisher(ITypeSymbol type, INamedTypeSymbol eventPublisher)
        => SymbolEqualityComparer.Default.Equals(type, eventPublisher) ||
           type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, eventPublisher));

    private static bool ImplementsOpenGeneric(INamedTypeSymbol type, INamedTypeSymbol? openGeneric)
    {
        if (openGeneric is null) return false;
        foreach (var iface in type.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, openGeneric))
                return true;
        }
        return false;
    }

    private static void Report(SymbolAnalysisContext context, ImmutableArray<Location> locations, INamedTypeSymbol type)
    {
        var location = locations.IsDefaultOrEmpty ? Location.None : locations[0];
        var diag = Diagnostic.Create(
            DiagnosticDescriptors.DSR0005_EventPublisherInBehavior,
            location,
            type.Name);
        context.ReportDiagnostic(diag);
    }
}
