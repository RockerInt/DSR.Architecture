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
        => RunCore(analyzer, consumerSource, BuildReferences());

    private static ImmutableArray<Diagnostic> RunCore(
        DiagnosticAnalyzer analyzer, string consumerSource, IReadOnlyList<MetadataReference> references)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName: "ConsumerAssembly",
            syntaxTrees: new[] { CSharpSyntaxTree.ParseText(consumerSource) },
            references: references,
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

    /// <summary>
    /// Like <see cref="Run(DiagnosticAnalyzer, string)"/>, but first compiles each entry of
    /// <paramref name="stubAssemblies"/> (assembly name to source) into its own in-memory
    /// metadata assembly and references it from the consumer compilation. Trusted-platform
    /// entries with the same assembly name are dropped, so the stub is the only definition
    /// of that assembly regardless of which packages the test project restores.
    /// </summary>
    public static ImmutableArray<Diagnostic> Run(
        DiagnosticAnalyzer analyzer,
        string consumerSource,
        IReadOnlyDictionary<string, string> stubAssemblies)
    {
        var references = BuildReferences()
            .Where(r => !(r is PortableExecutableReference pe
                && pe.FilePath is { } path
                && stubAssemblies.ContainsKey(Path.GetFileNameWithoutExtension(path))))
            .ToList();

        var stubReferences = new List<MetadataReference>();
        foreach (var (assemblyName, stubSource) in stubAssemblies)
        {
            stubReferences.Add(CompileStubAssembly(assemblyName, stubSource, references));
        }

        references.AddRange(stubReferences);
        return RunCore(analyzer, consumerSource, references);
    }

    private static MetadataReference CompileStubAssembly(
        string assemblyName, string stubSource, IReadOnlyList<MetadataReference> references)
    {
        var stubCompilation = CSharpCompilation.Create(
            assemblyName,
            new[] { CSharpSyntaxTree.ParseText(stubSource) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var stream = new MemoryStream();
        var emit = stubCompilation.Emit(stream);
        if (!emit.Success)
        {
            throw new InvalidOperationException(
                $"Stub assembly '{assemblyName}' did not compile: "
                + string.Join(Environment.NewLine, emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        }

        return MetadataReference.CreateFromImage(stream.ToArray());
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
