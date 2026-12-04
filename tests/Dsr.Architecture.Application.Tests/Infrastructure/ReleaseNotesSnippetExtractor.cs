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

    public static string Section(string markdown) => Section(markdown, SectionHeading);

    public static string Section(string markdown, string sectionHeading)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        ArgumentException.ThrowIfNullOrEmpty(sectionHeading);
        var lines = Normalize(markdown);
        var (start, end) = FindSection(lines, sectionHeading);
        if (start < 0)
        {
            throw new InvalidOperationException($"Section '{sectionHeading}' not found in the release notes.");
        }

        return string.Join('\n', lines[start..end]);
    }

    public static IReadOnlyList<ReleaseNotesSnippet> Extract(string markdown, string source) =>
        Extract(markdown, source, SectionHeading);

    public static IReadOnlyList<ReleaseNotesSnippet> Extract(string markdown, string source, string sectionHeading)
    {
        ArgumentException.ThrowIfNullOrEmpty(sectionHeading);
        var lines = Normalize(markdown);
        var (start, end) = FindSection(lines, sectionHeading);
        if (start < 0)
        {
            throw new InvalidOperationException($"{source}: section '{sectionHeading}' not found.");
        }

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

    public static string ApplicationReadmePath() =>
        Path.Combine(RepositoryRoot(), "src", "Dsr.Architecture.Application", "README.md");

    /// <summary>Section bounds: from the heading line up to the next heading of the same or a higher level (fences are not scanned).</summary>
    private static (int Start, int End) FindSection(string[] lines, string sectionHeading)
    {
        var start = Array.FindIndex(lines, l => l.StartsWith(sectionHeading, StringComparison.Ordinal));
        if (start < 0)
        {
            return (-1, -1);
        }

        var level = sectionHeading.TakeWhile(c => c == '#').Count();
        var end = Array.FindIndex(lines, start + 1, l => IsHeadingAtOrAbove(l, level));
        return (start, end < 0 ? lines.Length : end);
    }

    private static bool IsHeadingAtOrAbove(string line, int level)
    {
        var hashes = line.TakeWhile(c => c == '#').Count();
        return hashes > 0 && hashes <= level && hashes < line.Length && line[hashes] == ' ';
    }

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
