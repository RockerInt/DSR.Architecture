using System.Reflection;
using System.Runtime.Loader;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Dsr.Architecture.Application.Tests.Infrastructure;

namespace Dsr.Architecture.Application.Tests.ReleaseNotes;

/// <summary>
/// FS-DR-MEDIATR (ADR-REL-020): the "after" blocks of the release notes' "IRequest → IUseCase" section compile
/// verbatim, together, against the real built framework assemblies. "Before" blocks use MediatR and are
/// illustrative: they are never compiled, so MediatR is never restored.
/// </summary>
public sealed class ReleaseNotesSnippetTests
{
    private const int ExpectedAfterBlocks = 5;
    private const int ExpectedIllustrativeBlocks = 5;

    private static string Markdown => File.ReadAllText(ReleaseNotesSnippetExtractor.ReleaseNotesPath());

    [Fact]
    [Trait("Category", "Unit")]
    public void Extractor_Finds_The_Expected_Number_Of_After_And_Illustrative_Blocks()
    {
        var snippets = ReleaseNotesSnippetExtractor.Extract(Markdown, "RELEASE-NOTES.md");

        snippets.Count(s => s.Kind == ReleaseNotesSnippetKind.After).Should().Be(ExpectedAfterBlocks);
        snippets.Count(s => s.Kind == ReleaseNotesSnippetKind.Illustrative).Should().Be(ExpectedIllustrativeBlocks);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Extractor_Rejects_An_Unmarked_Csharp_Block()
    {
        var markdown = ReleaseNotesSnippetExtractor.SectionHeading + "\n\n```csharp\nclass A {}\n```\n";

        var act = () => ReleaseNotesSnippetExtractor.Extract(markdown, "x.md");

        act.Should().Throw<InvalidOperationException>().WithMessage("*unmarked csharp block*");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Extractor_Rejects_A_Marker_Without_A_Fence_And_A_Missing_Section()
    {
        var orphan = ReleaseNotesSnippetExtractor.SectionHeading + "\n\n" + ReleaseNotesSnippetExtractor.CompileMarker + "\ntext\n";

        var orphanAct = () => ReleaseNotesSnippetExtractor.Extract(orphan, "x.md");
        var missingAct = () => ReleaseNotesSnippetExtractor.Extract("# nothing", "x.md");

        orphanAct.Should().Throw<InvalidOperationException>().WithMessage("*not directly followed*");
        missingAct.Should().Throw<InvalidOperationException>().WithMessage("*not found*");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void After_Blocks_Compile_Together_Verbatim_With_Zero_Errors()
    {
        var errors = CompileAfterBlocks(Markdown, out _);

        errors.Should().BeEmpty();
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Compile_Check_Fails_On_A_Broken_After_Block_In_A_Copy_Of_The_Notes()
    {
        // Proves the check can fail: the copy is in memory, the real file is never touched.
        var broken = Markdown.Replace("IUseCaseHandler<GetOrder, Outcome<OrderDto>>", "IUseCaseHandler<GetOrder, Outcome<MissingDto>>", StringComparison.Ordinal);
        broken.Should().NotBe(Markdown, "the mutation must hit the notes");

        var errors = CompileAfterBlocks(broken, out var bytes);

        errors.Should().Contain(e => e.Contains("MissingDto", StringComparison.Ordinal));
        bytes.Should().BeNull();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void A_Lost_Compile_Marker_Fails_Extraction_Instead_Of_Skipping_The_Block()
    {
        var lost = Markdown.Replace(ReleaseNotesSnippetExtractor.CompileMarker + "\n", string.Empty, StringComparison.Ordinal);
        lost.Should().NotBe(Markdown, "the mutation must hit the notes");

        var act = () => ReleaseNotesSnippetExtractor.Extract(lost, "copy.md");

        act.Should().Throw<InvalidOperationException>().WithMessage("*unmarked csharp block*");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void No_After_Block_Mentions_MediatR_And_Before_Blocks_Are_Illustrative()
    {
        var snippets = ReleaseNotesSnippetExtractor.Extract(Markdown, "RELEASE-NOTES.md");

        snippets.Where(s => s.Kind == ReleaseNotesSnippetKind.After)
            .Should().OnlyContain(s => !s.Code.Contains("MediatR", StringComparison.OrdinalIgnoreCase));
        snippets.Where(s => s.Kind == ReleaseNotesSnippetKind.Illustrative)
            .Should().OnlyContain(s => s.Code.Contains("MediatR", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void After_Registration_Block_Runs_Through_The_Real_Container_And_Scan()
    {
        // The compiled OrdersRegistration.AddOrders calls AddDsrApplication on the compiled assembly:
        // the scan finds GetOrder/GetOrderHandler and the dispatch registry is built (fails fast otherwise).
        var errors = CompileAfterBlocks(Markdown, out var assemblyBytes);
        errors.Should().BeEmpty();

        var context = new AssemblyLoadContext("release-notes-after", isCollectible: true);
        try
        {
            using var stream = new MemoryStream(assemblyBytes!);
            var assembly = context.LoadFromStream(stream);
            var registration = assembly.GetType("Contoso.Orders.OrdersRegistration", throwOnError: true)!;
            var addOrders = registration.GetMethod("AddOrders", BindingFlags.Public | BindingFlags.Static)!;

            var services = new ServiceCollection();
            services.AddLogging();
            var result = addOrders.Invoke(null, [services, new ConfigurationBuilder().Build()]);

            result.Should().BeSameAs(services);
            services.Should().Contain(d =>
                d.ServiceType == typeof(Dsr.Architecture.Application.UseCases.IUseCaseDispatcher));
            using var provider = services.BuildServiceProvider(
                new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
            services.Should().Contain(d =>
                d.ServiceType.IsGenericTypeDefinition
                && d.ServiceType == typeof(Dsr.Architecture.Application.UseCases.IUseCaseBehavior<,>)
                && d.ImplementationType!.Name.StartsWith("TimingBehavior", StringComparison.Ordinal));
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Section_States_That_Application_1_0_5_Depended_On_MediatR_14_0_0()
    {
        var section = ReleaseNotesSnippetExtractor.Section(Markdown);

        section.Should().Contain("`Dsr.Architecture.Application` 1.0.5");
        section.Should().Contain("depended on **MediatR 14.0.0**");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Section_States_That_A_Hand_Registered_Handler_Is_Not_Dispatched()
    {
        var section = ReleaseNotesSnippetExtractor.Section(Markdown);

        section.Should().Contain("A handler registered by hand is not dispatched");
        section.Should().Contain("`SendAsync` throws `InvalidOperationException`");
        section.Should().Contain("names the use case type");
        section.Should().Contain("AddDsrApplication(configuration, assemblies)");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Section_Warns_That_MediatR_Pipeline_Behaviors_Compile_But_Are_Not_Executed()
    {
        var section = Flatten(ReleaseNotesSnippetExtractor.Section(Markdown));

        section.Should().Contain("a 1.x `IPipelineBehavior<,>` still compiles but is no longer executed");
        section.Should().Contain("the framework dispatcher never runs it");
        section.Should().Contain("search your code for `IPipelineBehavior`, `IRequestHandler` and `IMediator`");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Section_States_Where_Handler_Registration_Failures_Surface_And_Their_Exception_Types()
    {
        var section = Flatten(ReleaseNotesSnippetExtractor.Section(Markdown));

        section.Should().Contain("**Duplicate handlers:** `InvalidOperationException` at the `AddDsrApplication` call that introduces the second handler");
        section.Should().Contain("**Missing handler, in a generic host:** `OptionsValidationException` at host start, before any hosted service starts");
        section.Should().Contain("**Missing handler, without a host:** `InvalidOperationException` at the first resolution of `IUseCaseDispatcher`");
        section.Should().Contain("`ValidateOnBuild` alone does not run the missing-handler check");
    }

    private static string Flatten(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ");

    private static IReadOnlyList<string> CompileAfterBlocks(string markdown, out byte[]? assemblyBytes)
    {
        var trees = ReleaseNotesSnippetExtractor.Extract(markdown, "RELEASE-NOTES.md")
            .Where(s => s.Kind == ReleaseNotesSnippetKind.After)
            .Select(s => CSharpSyntaxTree.ParseText(s.Code, new CSharpParseOptions(LanguageVersion.Latest)))
            .ToList();
        trees.Should().NotBeEmpty("a lost marker must not silently skip the compile check");

        var compilation = CSharpCompilation.Create(
            "ReleaseNotesAfterSnippets",
            trees,
            BuildReferences(),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        assemblyBytes = emit.Success ? stream.ToArray() : null;
        return emit.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString())
            .ToList();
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

        foreach (var location in new[]
        {
            typeof(DependencyInjection).Assembly.Location,
            typeof(Dsr.Architecture.Result.Outcome<>).Assembly.Location,
        })
        {
            if (!references.OfType<PortableExecutableReference>().Any(r => r.FilePath == location))
            {
                references.Add(MetadataReference.CreateFromFile(location));
            }
        }

        return references;
    }
}
