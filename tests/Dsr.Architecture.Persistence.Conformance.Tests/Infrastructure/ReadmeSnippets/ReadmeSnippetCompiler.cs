using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure.ReadmeSnippets;

/// <summary>Result of compiling one snippet: the emitted image and the diagnostics that make it fail.</summary>
internal sealed record SnippetCompilation(byte[]? Image, IReadOnlyList<string> Failures)
{
    public bool Succeeded => Image is not null && Failures.Count == 0;
}

/// <summary>Result of executing one snippet: the service types that were registered, built and resolved.</summary>
internal sealed record SnippetExecution(IReadOnlyList<string> RegisteredServiceTypes, IReadOnlyList<string> ResolvedServiceTypes);

/// <summary>
/// Compiles a README snippet verbatim and executes its registration (FS-REL-02a). The snippet is wrapped in
/// <c>Register(IServiceCollection services, string connectionString)</c> under a fixed using list and compiled
/// with the provider's sample source, referencing framework, BCL and provider assemblies but NOT the test assembly.
/// Any error, and any obsolete-use warning (CS0612/CS0618), fails. Execution runs on a fresh
/// <c>ServiceCollection().AddLogging()</c> baseline, builds with ValidateOnBuild and ValidateScopes and resolves every
/// closed service the snippet added (the non-public owner index is excluded as non-contract). No I/O: connection
/// strings point to a closed local port. The Mongo client monitor may attempt a refused connect in the background.
/// </summary>
internal static class ReadmeSnippetCompiler
{
    private const string HostType = "ReadmeSnippetHost";
    private const string HostMethod = "Register";

    private static readonly string[] ReferencedPrefixes =
    [
        "System.", "Microsoft.", "netstandard", "mscorlib", "Dsr.Architecture.", "MongoDB.", "Dapper", "SharpCompress", "Snappier", "ZstdSharp",
    ];

    private static readonly string[] ExcludedPrefixes =
    [
        "Microsoft.CodeAnalysis", "Microsoft.TestPlatform", "Microsoft.VisualStudio", "Microsoft.Testing", "Microsoft.DotNet",
        "Microsoft.CodeCoverage",
    ];

    private static readonly string[] ObsoleteWarningIds = ["CS0612", "CS0618"];

    private static readonly Lazy<IReadOnlyList<MetadataReference>> References = new(LoadReferences);

    public static SnippetCompilation Compile(SnippetProvider provider, string snippet)
    {
        ArgumentNullException.ThrowIfNull(snippet);

        var host = new StringBuilder();
        foreach (var ns in ReadmeSampleSources.Usings(provider))
        {
            host.Append("using ").Append(ns).Append(";\n");
        }

        host.Append("public static class ").Append(HostType).Append("\n{\n")
            .Append("    public static void ").Append(HostMethod).Append("(IServiceCollection services, string connectionString)\n    {\n")
            .Append(snippet).Append("\n    }\n}\n");

        var options = new CSharpParseOptions(LanguageVersion.Latest);
        var compilation = CSharpCompilation.Create(
            "ReadmeSnippet_" + Guid.NewGuid().ToString("N"),
            [
                CSharpSyntaxTree.ParseText(ReadmeSampleSources.Source(provider), options, "Samples.cs"),
                CSharpSyntaxTree.ParseText(host.ToString(), options, "Snippet.cs"),
            ],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        var failures = emit.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error || ObsoleteWarningIds.Contains(d.Id, StringComparer.Ordinal))
            .Select(d => d.ToString())
            .ToList();

        return new SnippetCompilation(emit.Success ? stream.ToArray() : null, failures);
    }

    public static async Task<SnippetExecution> ExecuteAsync(SnippetProvider provider, string snippet)
    {
        var compilation = Compile(provider, snippet);
        if (!compilation.Succeeded)
        {
            throw new InvalidOperationException("Snippet does not compile:\n" + string.Join('\n', compilation.Failures));
        }

        var loadContext = new AssemblyLoadContext("readme-snippet", isCollectible: true);
        try
        {
            using var image = new MemoryStream(compilation.Image!);
            var assembly = loadContext.LoadFromStream(image);
            var register = assembly.GetType(HostType, throwOnError: true)!.GetMethod(HostMethod, BindingFlags.Public | BindingFlags.Static)!;

            var services = new ServiceCollection().AddLogging();
            var baseline = CompositionAssertions.Snapshot(services);
            try
            {
                register.Invoke(null, [services, ReadmeSampleSources.ConnectionString(provider)]);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            }

            var contract = CompositionAssertions.Added(services, baseline)
                .Where(d => !CompositionAssertions.IsOwnerIndex(d) && !d.ServiceType.ContainsGenericParameters && !d.IsKeyedService)
                .Select(d => d.ServiceType)
                .Distinct()
                .ToList();

            var resolved = new List<string>();
            var provider2 = services.BuildServiceProvider(CompositionAssertions.Strict);
            await using (provider2.ConfigureAwait(false))
            {
                var scope = provider2.CreateAsyncScope();
                await using (scope.ConfigureAwait(false))
                {
                    foreach (var type in contract)
                    {
                        if (scope.ServiceProvider.GetService(type) is null)
                        {
                            throw new InvalidOperationException($"Registered service {type} resolved to null.");
                        }

                        resolved.Add(type.ToString());
                    }
                }
            }

            return new SnippetExecution([.. contract.Select(t => t.ToString())], resolved);
        }
        finally
        {
            loadContext.Unload();
        }
    }

    private static IReadOnlyList<MetadataReference> LoadReferences()
    {
        var testAssembly = typeof(ReadmeSnippetCompiler).Assembly.GetName().Name;
        var trusted = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        return [.. trusted.Split(Path.PathSeparator)
            .Where(path =>
            {
                var name = Path.GetFileNameWithoutExtension(path);
                return !string.Equals(name, testAssembly, StringComparison.Ordinal)
                    && ReferencedPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal))
                    && !ExcludedPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal));
            })
            .Select(path => MetadataReference.CreateFromFile(path))];
    }
}
