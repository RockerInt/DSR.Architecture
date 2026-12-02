using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Dsr.Architecture.Analyzers.Tests.Infrastructure;

/// <summary>
/// Runs an analyzer over consumer source compiled against metadata references of the
/// real, built framework assemblies. It declares NO framework stubs: every framework type
/// the source uses must bind to a built assembly, as it does in a consumer project.
/// Contrast with <c>AnalyzerTestHarness</c>, whose in-compilation stubs mask REL-066.
/// </summary>
internal static class MetadataReferenceAnalyzerRunner
{
    private const string TrustedPlatformAssembliesKey = "TRUSTED_PLATFORM_ASSEMBLIES";

    public static ImmutableArray<Diagnostic> Run(DiagnosticAnalyzer analyzer, string consumerSource)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName: "ConsumerAssembly",
            syntaxTrees: new[] { CSharpSyntaxTree.ParseText(consumerSource) },
            references: BuildReferences(),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var compileErrors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString())
            .ToArray();
        if (compileErrors.Length > 0)
        {
            throw new InvalidOperationException(
                "Consumer source did not bind against the built framework assemblies: "
                + string.Join(Environment.NewLine, compileErrors));
        }

        return compilation
            .WithAnalyzers(ImmutableArray.Create(analyzer))
            .GetAnalyzerDiagnosticsAsync()
            .GetAwaiter()
            .GetResult();
    }

    // The test process's own trusted platform assemblies: the runtime plus the built
    // Dsr.Architecture.* assemblies (Application, Domain, EDA.Abstractions, ...) and their
    // package dependencies, resolved from deps.json. These are the real assemblies, not stubs.
    private static List<MetadataReference> BuildReferences()
    {
        var tpa = AppContext.GetData(TrustedPlatformAssembliesKey) as string
            ?? throw new InvalidOperationException($"{TrustedPlatformAssembliesKey} is not available.");

        var references = tpa
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(IsManagedReferenceCandidate)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList();

        var applicationAssemblyPath = typeof(Dsr.Architecture.Application.Abstractions.IOutboxWriter).Assembly.Location;
        if (!references.OfType<PortableExecutableReference>().Any(r => r.FilePath == applicationAssemblyPath))
        {
            references.Add(MetadataReference.CreateFromFile(applicationAssemblyPath));
        }

        return references;
    }

    private static bool IsManagedReferenceCandidate(string path) =>
        path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
        && !Path.GetFileName(path).StartsWith("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase)
        && !Path.GetFileName(path).StartsWith("Dsr.Architecture.Analyzers", StringComparison.OrdinalIgnoreCase);
}
