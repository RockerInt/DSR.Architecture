using System.Text;

namespace Dsr.Architecture.Application.Tests.Infrastructure;

/// <summary>Whether a release-notes C# block must compile (<see cref="After"/>) or is illustrative 1.x code.</summary>
internal enum ReleaseNotesSnippetKind
{
    After,
    Illustrative,
}

/// <summary>One marked C# block extracted verbatim from the release notes.</summary>
internal sealed record ReleaseNotesSnippet(ReleaseNotesSnippetKind Kind, int Line, string Code);

/// <summary>
/// Extracts the C# blocks of the release notes' "IRequest → IUseCase" section (FS-DR-MEDIATR). A block is a csharp
/// fence directly preceded by <see cref="CompileMarker"/> ("after", compiled) or <see cref="IllustrativeMarker"/>
/// ("before", never compiled). A marker without a csharp fence, an unmarked csharp block, an unclosed fence or a
/// missing section all throw, so a lost marker cannot silently skip the compile check.
/// Mirrors the README snippet extractor of the conformance tests (no cross-test-project references).
/// </summary>
internal static class ReleaseNotesSnippetExtractor
{
    public const string CompileMarker = "<!-- dsr:release-notes-snippet -->";
    public const string IllustrativeMarker = "<!-- dsr:illustrative -->";
    public const string SectionHeading = "### IRequest → IUseCase";

    private const string CSharpFence = "```csharp";
    private const string FenceClose = "```";

    public static string Section(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var lines = Normalize(markdown);
        var start = Array.FindIndex(lines, l => l.StartsWith(SectionHeading, StringComparison.Ordinal));
        if (start < 0)
        {
            throw new InvalidOperationException($"Section '{SectionHeading}' not found in the release notes.");
        }

        var end = Array.FindIndex(lines, start + 1, l => l.StartsWith("## ", StringComparison.Ordinal) || l.StartsWith("### ", StringComparison.Ordinal));
        return string.Join('\n', lines[start..(end < 0 ? lines.Length : end)]);
    }

    public static IReadOnlyList<ReleaseNotesSnippet> Extract(string markdown, string source)
    {
        var lines = Normalize(markdown);
        var start = Array.FindIndex(lines, l => l.StartsWith(SectionHeading, StringComparison.Ordinal));
        if (start < 0)
        {
            throw new InvalidOperationException($"{source}: section '{SectionHeading}' not found.");
        }

        var end = Array.FindIndex(lines, start + 1, l => l.StartsWith("## ", StringComparison.Ordinal) || l.StartsWith("### ", StringComparison.Ordinal));
        end = end < 0 ? lines.Length : end;

        var snippets = new List<ReleaseNotesSnippet>();
        for (var i = start + 1; i < end; i++)
        {
            var line = lines[i].Trim();
            if (line is CompileMarker or IllustrativeMarker)
            {
                if (i + 1 >= end || lines[i + 1].Trim() != CSharpFence)
                {
                    throw new InvalidOperationException($"{source}:{i + 1}: marker is not directly followed by a '{CSharpFence}' fence.");
                }

                var (code, close) = ReadFence(lines, i + 1, source);
                var kind = line == CompileMarker ? ReleaseNotesSnippetKind.After : ReleaseNotesSnippetKind.Illustrative;
                snippets.Add(new ReleaseNotesSnippet(kind, i + 2, code));
                i = close;
            }
            else if (line == CSharpFence)
            {
                throw new InvalidOperationException(
                    $"{source}:{i + 1}: unmarked csharp block; mark it with '{CompileMarker}' (compiled) or '{IllustrativeMarker}' (never compiled).");
            }
        }

        return snippets;
    }

    public static IReadOnlyList<ReleaseNotesSnippet> ExtractFile(string path) => Extract(File.ReadAllText(path), path);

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

    public static string ReleaseNotesPath() =>
        Path.Combine(RepositoryRoot(), "docs", "Releases", "2.0", "RELEASE-NOTES.md");

    private static string[] Normalize(string markdown) =>
        markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    private static (string Code, int CloseIndex) ReadFence(string[] lines, int openIndex, string source)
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
