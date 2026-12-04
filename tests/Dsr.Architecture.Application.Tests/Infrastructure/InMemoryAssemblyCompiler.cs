using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Dsr.Architecture.Application.Tests.Infrastructure;

/// <summary>
/// Compiles C# fixture source against the built Application assembly and the
/// trusted platform assemblies, then loads it into a collectible load context
/// that resolves every dependency from the default context, so the fixture
/// shares type identity with the framework (<c>IUseCase&lt;&gt;</c> etc.).
/// Fixtures are never compiled into the test assembly itself, because other
/// tests scan it and a faulty fixture would break them.
/// </summary>
internal sealed class CompiledAssembly : IDisposable
{
    private readonly FixtureLoadContext _context;

    private CompiledAssembly(FixtureLoadContext context, Assembly assembly)
    {
        _context = context;
        Assembly = assembly;
    }

    public Assembly Assembly { get; }

    public Type GetType(string fullName) =>
        Assembly.GetType(fullName, throwOnError: false)
        ?? throw new InvalidOperationException($"Fixture type '{fullName}' was not found in '{Assembly.GetName().Name}'.");

    public void Dispose() => _context.Unload();

    public static CompiledAssembly Compile(string assemblyName, string source)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest))],
            BuildReferences(),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        if (!emit.Success)
        {
            var errors = emit.Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.ToString());
            throw new InvalidOperationException(
                $"Fixture '{assemblyName}' did not compile: {string.Join(Environment.NewLine, errors)}");
        }

        stream.Position = 0;
        var context = new FixtureLoadContext(assemblyName);
        return new CompiledAssembly(context, context.LoadFromStream(stream));
    }

    private static List<MetadataReference> BuildReferences()
    {
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string
            ?? throw new InvalidOperationException("TRUSTED_PLATFORM_ASSEMBLIES is not available.");

        var references = tpa
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                && !Path.GetFileName(path).StartsWith("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase))
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList();

        var applicationPath = typeof(DependencyInjection).Assembly.Location;
        if (!references.OfType<PortableExecutableReference>().Any(r => r.FilePath == applicationPath))
            references.Add(MetadataReference.CreateFromFile(applicationPath));

        return references;
    }

    private sealed class FixtureLoadContext(string name) : AssemblyLoadContext(name, isCollectible: true)
    {
        // Returning null defers to the default context, which already holds the framework assemblies.
        protected override Assembly? Load(AssemblyName assemblyName) => null;
    }
}
