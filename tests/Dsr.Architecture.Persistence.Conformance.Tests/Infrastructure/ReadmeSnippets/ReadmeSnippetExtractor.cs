using System.Text;
using System.Text.RegularExpressions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure.ReadmeSnippets;

/// <summary>One marked registration snippet extracted verbatim from a README.</summary>
internal sealed record ReadmeSnippet(string Source, int Line, string Code);

/// <summary>
/// Extracts registration snippets from a README (FS-REL-02a). A snippet is a csharp fence directly preceded by the
/// marker line <see cref="Marker"/>. A marker without a csharp fence, or an unmarked csharp block containing
/// <c>services.Add</c>, fails: unmarked registration snippets cannot escape the compile-and-execute check.
/// </summary>
internal static partial class ReadmeSnippetExtractor
{
    public const string Marker = "<!-- dsr:registration-snippet -->";

    private const string CSharpFence = "```csharp";
    private const string FenceClose = "```";

    [GeneratedRegex(@"\bservices\s*\.\s*Add")]
    private static partial Regex RegistrationCall();

    public static IReadOnlyList<ReadmeSnippet> Extract(string markdown, string source)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var snippets = new List<ReadmeSnippet>();

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line == Marker)
            {
                var fenceIndex = i + 1;
                if (fenceIndex >= lines.Length || lines[fenceIndex].Trim() != CSharpFence)
                {
                    throw new InvalidOperationException($"{source}:{i + 1}: marker is not directly followed by a '{CSharpFence}' fence.");
                }

                var (code, end) = ReadFence(lines, fenceIndex, source);
                snippets.Add(new ReadmeSnippet(source, fenceIndex + 1, code));
                i = end;
            }
            else if (line == CSharpFence)
            {
                var (code, end) = ReadFence(lines, i, source);
                if (RegistrationCall().IsMatch(code))
                {
                    throw new InvalidOperationException($"{source}:{i + 1}: unmarked csharp block contains 'services.Add'; mark it with '{Marker}' or remove the registration call.");
                }

                i = end;
            }
        }

        return snippets;
    }

    public static IReadOnlyList<ReadmeSnippet> ExtractFile(string path) => Extract(File.ReadAllText(path), path);

    /// <summary>Finds the repository root by walking up from the test binaries to <c>src/Dsr.Architecture.sln</c>.</summary>
    public static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Dsr.Architecture.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("src/Dsr.Architecture.sln not found above " + AppContext.BaseDirectory);
    }

    private static (string Code, int EndIndex) ReadFence(string[] lines, int openIndex, string source)
    {
        var code = new StringBuilder();
        for (var j = openIndex + 1; j < lines.Length; j++)
        {
            if (lines[j].Trim() == FenceClose)
            {
                return (code.ToString().TrimEnd('\n'), j);
            }

            code.Append(lines[j]).Append('\n');
        }

        throw new InvalidOperationException($"{source}:{openIndex + 1}: fence is not closed.");
    }
}
