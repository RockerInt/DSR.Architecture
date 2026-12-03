using System.Text.Json;
using System.Xml.Linq;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Reads the third-party packages a provider project declares (csproj plus the central
/// <c>src/Directory.Packages.props</c>, <c>VersionOverride</c> honoured) and the package versions
/// loaded by this test host (its deps.json). Read-only and deterministic. Test infrastructure is
/// duplicated per test project (tests/CLAUDE.md K.7); the logic is identical in each copy.
/// </summary>
internal static class DeclaredProviderDependencies
{
    private const string FrameworkPackagePrefix = "Dsr.Architecture.";

    /// <summary>Declared third-party package id to exact version for <paramref name="providerProject"/>.</summary>
    public static IReadOnlyDictionary<string, string> Declared(string providerProject)
    {
        var root = RepositoryRoot();
        var central = ReadCentralVersions(Path.Combine(root, "src", "Directory.Packages.props"));
        var csproj = XDocument.Load(Path.Combine(root, "src", providerProject, providerProject + ".csproj"));

        var declared = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var reference in csproj.Descendants().Where(e => e.Name.LocalName == "PackageReference"))
        {
            var id = (string?)reference.Attribute("Include");
            if (string.IsNullOrEmpty(id) || id.StartsWith(FrameworkPackagePrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var version = (string?)reference.Attribute("VersionOverride")
                ?? (string?)reference.Attribute("Version")
                ?? (central.TryGetValue(id, out var managed) ? managed : null)
                ?? throw new InvalidOperationException(
                    $"{providerProject} declares {id} without a version in the csproj or src/Directory.Packages.props.");
            declared[id] = version;
        }

        return declared;
    }

    /// <summary>Package id to version for every package library in this test host's deps.json.</summary>
    public static IReadOnlyDictionary<string, string> Loaded()
    {
        var depsFiles = (AppContext.GetData("APP_CONTEXT_DEPS_FILES") as string)
            ?? throw new InvalidOperationException("APP_CONTEXT_DEPS_FILES is not set for this test host.");
        var depsFile = depsFiles.Split(';', StringSplitOptions.RemoveEmptyEntries)[0];

        using var stream = File.OpenRead(depsFile);
        using var json = JsonDocument.Parse(stream);

        var loaded = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var library in json.RootElement.GetProperty("libraries").EnumerateObject())
        {
            if (library.Value.GetProperty("type").GetString() != "package")
            {
                continue;
            }

            var separator = library.Name.LastIndexOf('/');
            loaded[library.Name[..separator]] = library.Name[(separator + 1)..];
        }

        return loaded;
    }

    private static Dictionary<string, string> ReadCentralVersions(string propsPath)
    {
        var props = XDocument.Load(propsPath);
        return props.Descendants()
            .Where(e => e.Name.LocalName == "PackageVersion")
            .ToDictionary(
                e => (string)e.Attribute("Include")!,
                e => (string)e.Attribute("Version")!,
                StringComparer.OrdinalIgnoreCase);
    }

    private static string RepositoryRoot()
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
}
