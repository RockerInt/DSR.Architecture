using System.Reflection;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework;
using FluentAssertions;
using Xunit;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Composition;

/// <summary>
/// FS-REL-02a (C.5, §R.1): the five EF 1.0.5 registration methods are <c>[Obsolete(error: true)]</c>, and each
/// message must appear word for word in the 2.0 release notes and in DEPRECATIONS.md.
/// </summary>
public sealed class ObsoleteMessageReleaseNotesTests
{
    private static readonly string[] MethodNames =
    [
        "AddUnifiedPersistence",
        "AddReadOnlyPersistence",
        "AddWritePersistence",
        "AddTrackedDbContext",
        "AddMultiContextUnitOfWork",
    ];

    public static TheoryData<string> Methods
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var name in MethodNames)
            {
                data.Add(name);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Methods))]
    public void ObsoleteMessage_IsErrorAndAppearsVerbatimInReleaseNotesAndDeprecations(string methodName)
    {
        var method = typeof(DependencyInjection)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(m => m.Name == methodName);

        var obsolete = method.GetCustomAttribute<ObsoleteAttribute>();

        obsolete.Should().NotBeNull($"{methodName} must be marked [Obsolete]");
        obsolete!.IsError.Should().BeTrue($"{methodName} must be obsolete-as-error");
        obsolete.Message.Should().NotBeNullOrWhiteSpace();

        var root = FindRepositoryRoot();
        var releaseNotes = File.ReadAllText(Path.Combine(root, "docs", "Releases", "2.0", "RELEASE-NOTES.md"));
        var deprecations = File.ReadAllText(Path.Combine(root, "DEPRECATIONS.md"));

        releaseNotes.Should().Contain(obsolete.Message, $"the 2.0 release notes must quote the {methodName} message verbatim");
        deprecations.Should().Contain(obsolete.Message, $"DEPRECATIONS.md must quote the {methodName} message verbatim");
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "src", "Dsr.Architecture.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root (src/Dsr.Architecture.sln) not found above the test base directory.");
    }
}
