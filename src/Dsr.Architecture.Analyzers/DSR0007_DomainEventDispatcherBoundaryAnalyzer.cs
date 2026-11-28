using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Dsr.Architecture.Analyzers;

/// <summary>
/// DSR0007 — The motivating enforcement rule of V3.
///
/// Any named type implementing <c>IDomainEventDispatcher</c> must only
/// reference types whose containing assembly is one of:
///   - Dsr.Architecture.Persistence.Abstractions (IOutboxWriter, UoW)
///   - Dsr.Architecture.Domain (IDomainEvent + derivatives)
///   - System / System.* / Microsoft.Extensions.Logging.Abstractions (BCL)
///   - MediatR (for dispatcher types co-registered with MediatR)
///
/// Any reference to <c>IEventPublisher</c>, a broker SDK (Confluent.Kafka,
/// Azure.Messaging.*, RabbitMQ.Client, MongoDB.*, etc.) is flagged. This
/// prevents a consumer implementation from awaiting a broker publish inside
/// the UoW transaction — the precise bypass the fitness test cannot catch.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DSR0007_DomainEventDispatcherBoundaryAnalyzer : DiagnosticAnalyzer
{
    private const string DispatcherFullName = "Dsr.Architecture.Application.Abstractions.IDomainEventDispatcher";

    // Assembly name prefixes considered part of the legal surface for a
    // dispatcher body. The list is intentionally narrow; anything else is
    // flagged.
    private static readonly string[] AllowedAssemblyPrefixes =
    {
        "Dsr.Architecture.Persistence.Abstractions",
        "Dsr.Architecture.Domain",
        "Dsr.Architecture.Application.Abstractions", // IOutboxWriter / IDomainEventCollector live here
        "System",
        "mscorlib",
        "netstandard",
        "Microsoft.Extensions.Logging",
        "Microsoft.Extensions.Options",
        "MediatR",
    };

    // Symbols/namespaces that are ALWAYS forbidden, even if their assembly
    // otherwise appears benign (paranoid defense against assembly name games).
    private static readonly string[] ForbiddenNamespacePrefixes =
    {
        "Confluent.Kafka",
        "Azure.Messaging",
        "RabbitMQ.Client",
        "Amazon.SQS",
        "Amazon.SimpleNotificationService",
        "Microsoft.ServiceBus",
        "Google.Cloud.PubSub",
        "MongoDB",
        "StackExchange.Redis",
    };

    private const string EventPublisherFullName = "Dsr.Architecture.Application.Abstractions.IEventPublisher";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(DiagnosticDescriptors.DSR0007_DispatcherBoundary);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(start =>
        {
            var dispatcher     = start.Compilation.GetTypeByMetadataName(DispatcherFullName);
            var eventPublisher = start.Compilation.GetTypeByMetadataName(EventPublisherFullName);
            if (dispatcher is null) return;

            var currentAssembly = start.Compilation.Assembly;
            start.RegisterSymbolAction(ctx => AnalyzeType(ctx, dispatcher, eventPublisher, currentAssembly),
                SymbolKind.NamedType);
        });
    }

    private static void AnalyzeType(
        SymbolAnalysisContext context,
        INamedTypeSymbol dispatcher,
        INamedTypeSymbol? eventPublisher,
        IAssemblySymbol currentAssembly)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class) return;
        if (!type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, dispatcher))) return;

        foreach (var syntaxRef in type.DeclaringSyntaxReferences)
        {
            var node  = syntaxRef.GetSyntax(context.CancellationToken);
            var model = context.Compilation.GetSemanticModel(node.SyntaxTree);

            foreach (var descendant in node.DescendantNodes())
            {
                var info = model.GetSymbolInfo(descendant, context.CancellationToken);
                var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
                if (symbol is null) continue;

                var referenced = ExtractReferencedType(symbol);
                if (referenced is null) continue;

                // Explicit hard-block: IEventPublisher specifically.
                if (eventPublisher is not null &&
                    (SymbolEqualityComparer.Default.Equals(referenced, eventPublisher) ||
                     referenced.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, eventPublisher))))
                {
                    Report(context, descendant.GetLocation(), type, referenced);
                    continue;
                }

                if (IsAllowedType(referenced, currentAssembly)) continue;

                Report(context, descendant.GetLocation(), type, referenced);
            }
        }
    }

    private static ITypeSymbol? ExtractReferencedType(ISymbol symbol)
    {
        return symbol switch
        {
            ITypeSymbol t => t,
            IMethodSymbol m => m.ContainingType,
            IPropertySymbol p => p.ContainingType,
            IFieldSymbol f => f.ContainingType,
            IEventSymbol e => e.ContainingType,
            _ => null,
        };
    }

    private static bool IsAllowedType(ITypeSymbol type, IAssemblySymbol currentAssembly)
    {
        var ns = type.ContainingNamespace?.ToDisplayString() ?? string.Empty;

        foreach (var forbidden in ForbiddenNamespacePrefixes)
        {
            if (ns.StartsWith(forbidden, System.StringComparison.Ordinal))
                return false;
        }

        // Types declared in the consumer's own compilation are allowed. The
        // boundary targets EXTERNAL broker SDKs and IEventPublisher, not a
        // consumer's internal helper types. (Transitive scans through
        // consumer helpers are out of scope for this rule — keep the
        // analyzer deterministic.)
        if (SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, currentAssembly))
            return true;

        var assembly = type.ContainingAssembly?.Name ?? string.Empty;
        foreach (var prefix in AllowedAssemblyPrefixes)
        {
            if (assembly.StartsWith(prefix, System.StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static void Report(
        SymbolAnalysisContext context,
        Location location,
        INamedTypeSymbol type,
        ITypeSymbol referenced)
    {
        var diag = Diagnostic.Create(
            DiagnosticDescriptors.DSR0007_DispatcherBoundary,
            location,
            type.Name,
            referenced.ToDisplayString());
        context.ReportDiagnostic(diag);
    }
}
