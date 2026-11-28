using System.Collections.Immutable;
using System.Reflection;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Dsr.Architecture.Analyzers.Tests;

/// <summary>
/// Minimal host-free analyzer harness. Builds an in-memory compilation with
/// just enough stub symbols to exercise each analyzer without dragging in the
/// full MediatR + framework dependency graph. The stubs intentionally
/// mirror the production symbol names and namespaces — diagnostic predicates
/// match by metadata name only.
/// </summary>
internal static class AnalyzerTestHarness
{
    public static ImmutableArray<Diagnostic> RunAnalyzer(
        DiagnosticAnalyzer analyzer,
        string source)
    {
        var frameworkStubs = FrameworkStubs;

        var syntaxTree = CSharpSyntaxTree.ParseText(source);
        var references = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Threading.Tasks.Task).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Collections.Generic.IEnumerable<>).Assembly.Location),
        };

        var netstandardPath = Path.Combine(
            Path.GetDirectoryName(typeof(object).Assembly.Location)!,
            "netstandard.dll");
        if (File.Exists(netstandardPath))
            references.Add(MetadataReference.CreateFromFile(netstandardPath));

        var runtimePath = Path.Combine(
            Path.GetDirectoryName(typeof(object).Assembly.Location)!,
            "System.Runtime.dll");
        if (File.Exists(runtimePath))
            references.Add(MetadataReference.CreateFromFile(runtimePath));

        var compilation = CSharpCompilation.Create(
            assemblyName: "TestAssembly",
            syntaxTrees:  new[] { syntaxTree, CSharpSyntaxTree.ParseText(frameworkStubs) },
            references:   references,
            options:      new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var diagnostics = compilation.GetDiagnostics();
        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        errors.Should().BeEmpty(
            "the test fixture must compile; mis-staged stubs hide analyzer bugs. Compiler errors: {0}",
            string.Join("\n", errors.Select(e => e.ToString())));

        var withAnalyzer = compilation.WithAnalyzers(ImmutableArray.Create(analyzer));
        return withAnalyzer.GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
    }

    /// <summary>
    /// Minimum synthetic framework surface — just enough for the analyzers'
    /// <c>GetTypeByMetadataName</c> lookups to resolve.
    /// </summary>
    private const string FrameworkStubs = """
        namespace Dsr.Architecture.Result
        {
            public interface IResult { }
            public class Result : IResult { }
        }
        namespace Dsr.Architecture.Domain.Events
        {
            public interface IDomainEvent { }
        }
        namespace Dsr.Architecture.Application.Abstractions
        {
            using Dsr.Architecture.Domain.Events;
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;

            public interface IDomainEventDispatcher
            {
                Task DispatchAsync(IReadOnlyCollection<IDomainEvent> events, CancellationToken ct = default);
            }

            public interface IEventPublisher
            {
                Task PublishAsync(object integrationEvent, CancellationToken ct = default);
            }

            public interface IOutboxWriter
            {
                Task WriteAsync(IReadOnlyCollection<IDomainEvent> events, CancellationToken ct = default);
            }
        }
        namespace MediatR
        {
            using System.Threading;
            using System.Threading.Tasks;

            public delegate Task<TResponse> RequestHandlerDelegate<TResponse>(CancellationToken ct = default);

            public interface IPipelineBehavior<TRequest, TResponse>
            {
                Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken);
            }
        }
        """;
}
