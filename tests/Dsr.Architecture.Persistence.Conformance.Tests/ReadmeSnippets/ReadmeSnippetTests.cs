using System.Text.RegularExpressions;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure.ReadmeSnippets;
using FluentAssertions;
using Xunit;

namespace Dsr.Architecture.Persistence.Conformance.Tests.ReadmeSnippets;

/// <summary>
/// FS-REL-02a: the registration snippets in the persistence READMEs are compiled verbatim and executed
/// (real Roslyn compilation, real Microsoft.Extensions.DependencyInjection container with ValidateOnBuild and
/// ValidateScopes, every registered service resolved, no I/O). The mechanism is documented in ReadmeSnippets/README.md.
/// </summary>
[Trait("Category", "Conformance")]
public sealed partial class ReadmeSnippetTests
{
    private const string EfReadme = "src/Dsr.Architecture.Infrastructure.Persistence.EntityFramework/README.md";
    private const string MongoReadme = "src/Dsr.Architecture.Infrastructure.Persistence.Mongo/README.md";
    private const string DapperReadme = "src/Dsr.Architecture.Infrastructure.Persistence.Dapper/README.md";
    private const string AbstractionsReadme = "src/Dsr.Architecture.Persistence.Abstractions/README.md";
    private const string MechanismReadme = "tests/Dsr.Architecture.Persistence.Conformance.Tests/ReadmeSnippets/README.md";

    private static readonly (string Path, SnippetProvider? Provider)[] Readmes =
    [
        (EfReadme, SnippetProvider.EntityFramework),
        (MongoReadme, SnippetProvider.Mongo),
        (DapperReadme, SnippetProvider.Dapper),
        (AbstractionsReadme, null),
    ];

    [GeneratedRegex(@"^\|\s*`(?<path>[^`]+)`\s*\|\s*(?<count>\d+)\s*\|\s*$", RegexOptions.Multiline)]
    private static partial Regex CountRow();

    public static TheoryData<string, int> MarkedSnippets()
    {
        var data = new TheoryData<string, int>();
        foreach (var (path, provider) in Readmes.Where(r => r.Provider is not null))
        {
            var count = ReadmeSnippetExtractor.ExtractFile(Resolve(path)).Count;
            for (var i = 0; i < count; i++)
            {
                data.Add(path, i);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(MarkedSnippets))]
    public async Task Snippet_CompilesVerbatim_BuildsValidated_AndResolvesEveryRegisteredService(string readme, int index)
    {
        var provider = Readmes.Single(r => r.Path == readme).Provider!.Value;
        var snippet = ReadmeSnippetExtractor.ExtractFile(Resolve(readme))[index];

        var compilation = ReadmeSnippetCompiler.Compile(provider, snippet.Code);
        compilation.Failures.Should().BeEmpty("{0}:{1} must compile verbatim against the canonical sample set", readme, snippet.Line);

        var execution = await ReadmeSnippetCompiler.ExecuteAsync(provider, snippet.Code);

        execution.RegisteredServiceTypes.Should().NotBeEmpty();
        execution.ResolvedServiceTypes.Should().BeEquivalentTo(execution.RegisteredServiceTypes, "every registered service resolves");
        execution.ResolvedServiceTypes.Should().Contain(
            t => t.StartsWith(typeof(IRepository<,>).Namespace + ".I", StringComparison.Ordinal) && t.Contains("Repository`2[", StringComparison.Ordinal),
            "a registration snippet must register at least one repository service");
    }

    [Fact]
    public void EntityFrameworkReadme_HasFourMarkedSnippets() =>
        ReadmeSnippetExtractor.ExtractFile(Resolve(EfReadme)).Should().HaveCount(4);

    [Fact]
    public void MongoReadme_HasOneMarkedSnippet() =>
        ReadmeSnippetExtractor.ExtractFile(Resolve(MongoReadme)).Should().ContainSingle();

    [Fact]
    public void DapperReadme_HasOneMarkedSnippet() =>
        ReadmeSnippetExtractor.ExtractFile(Resolve(DapperReadme)).Should().ContainSingle();

    [Fact]
    public void AbstractionsReadme_HasNoRegistrationSnippet_AndPassesTheGuard() =>
        ReadmeSnippetExtractor.ExtractFile(Resolve(AbstractionsReadme)).Should().BeEmpty();

    [Fact]
    public void MechanismReadme_ListsExactlyTheScannedReadmesAndTheirCounts()
    {
        var listed = CountRow().Matches(File.ReadAllText(Resolve(MechanismReadme)))
            .ToDictionary(m => m.Groups["path"].Value, m => int.Parse(m.Groups["count"].Value, System.Globalization.CultureInfo.InvariantCulture));

        var actual = Readmes.ToDictionary(r => r.Path, r => ReadmeSnippetExtractor.ExtractFile(Resolve(r.Path)).Count);

        listed.Should().BeEquivalentTo(actual, "the documented table must match the READMEs the tests scan");
        File.Exists(Resolve(MechanismReadme)).Should().BeTrue();
    }

    [Fact]
    public void Snippet_UsingANonCanonicalConsumerType_FailsCompilation()
    {
        const string snippet = "services.AddEfPersistence<NotInTheSampleSet>(o => o.UseSqlServer(connectionString)).AddRepository<Guid, Order>();";

        var compilation = ReadmeSnippetCompiler.Compile(SnippetProvider.EntityFramework, snippet);

        compilation.Succeeded.Should().BeFalse();
        compilation.Failures.Should().Contain(f => f.Contains("CS0246", StringComparison.Ordinal) && f.Contains("NotInTheSampleSet", StringComparison.Ordinal));
    }

    [Fact]
    public void Snippet_ReferencingTheTestAssembly_FailsCompilation()
    {
        const string snippet = "var x = typeof(Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure.Order);";

        var compilation = ReadmeSnippetCompiler.Compile(SnippetProvider.EntityFramework, snippet);

        compilation.Succeeded.Should().BeFalse("the test assembly is not referenced");
    }

    [Fact]
    public void Extractor_FailsOnAnUnmarkedBlockThatRegistersServices()
    {
        const string markdown = "# T\n\n```csharp\nservices.AddEfPersistence<AppDbContext>(o => { });\n```\n";

        var act = () => ReadmeSnippetExtractor.Extract(markdown, "inline.md");

        act.Should().Throw<InvalidOperationException>().WithMessage("*unmarked*services.Add*");
    }

    [Fact]
    public void Extractor_FailsOnAMarkerWithoutACSharpFence()
    {
        const string markdown = ReadmeSnippetExtractor.Marker + "\n\nsome prose\n";

        var act = () => ReadmeSnippetExtractor.Extract(markdown, "inline.md");

        act.Should().Throw<InvalidOperationException>().WithMessage("*not directly followed*");
    }

    [Fact]
    public void Extractor_ReturnsMarkedBlocksVerbatim_AndIgnoresUnmarkedUsageBlocks()
    {
        const string markdown = ReadmeSnippetExtractor.Marker + "\n```csharp\nservices.AddX();\n```\n\n```csharp\npublic class Handler;\n```\n";

        var snippets = ReadmeSnippetExtractor.Extract(markdown, "inline.md");

        snippets.Should().ContainSingle().Which.Code.Should().Be("services.AddX();");
    }

    private static string Resolve(string repositoryRelativePath) =>
        Path.Combine(ReadmeSnippetExtractor.RepositoryRoot(), repositoryRelativePath.Replace('/', Path.DirectorySeparatorChar));
}
