using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Reads the third-party packages a provider project declares (csproj plus the central
/// <c>src/Directory.Packages.props</c>, <c>VersionOverride</c> honoured) and the package versions
/// loaded by this test host (its deps.json), and judges each declared package against what the host
/// actually loaded. Read-only and deterministic. Test infrastructure is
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

    private const string FrameworkResolved = "framework-resolved";
    private const string PackageResolved = "package-resolved";
    private const string NotLoaded = "<not loaded>";
    private const string NotInDeps = "<not in deps.json>";
    private static readonly string[] FrameworkDepsFiles =
        ["Microsoft.NETCore.App.deps.json", "Microsoft.AspNetCore.App.deps.json"];

    /// <summary>The outcome of judging one declared package: branch, directory, compared versions, verdict.</summary>
    internal sealed record Judgment(
        string Package, string Branch, string Directory, string Declared, string Loaded, bool Passes)
    {
        public override string ToString() =>
            $"{Package}: {Branch}: declared {Declared}, loaded {Loaded}" + (Directory.Length > 0 ? $" [{Directory}]" : string.Empty);
    }

    /// <summary>
    /// Shared framework directories of this process (framework name to directory with a trailing
    /// separator), taken from the framework deps files the runtime reports in APP_CONTEXT_DEPS_FILES.
    /// The NETCore.App directory must be the directory of System.Private.CoreLib.
    /// </summary>
    public static IReadOnlyDictionary<string, string> FrameworkDirectories()
    {
        var depsFiles = (AppContext.GetData("APP_CONTEXT_DEPS_FILES") as string)
            ?? throw new InvalidOperationException("APP_CONTEXT_DEPS_FILES is not set for this test host.");

        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in depsFiles.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = Path.GetFileName(file);
            var match = FrameworkDepsFiles.FirstOrDefault(f => string.Equals(f, name, StringComparison.Ordinal));
            if (match is null)
            {
                continue;
            }

            var directory = Path.GetFullPath(Path.GetDirectoryName(file)!);
            found[match[..^".deps.json".Length]] = WithTrailingSeparator(directory);
        }

        if (!found.TryGetValue("Microsoft.NETCore.App", out var netCore))
        {
            throw new InvalidOperationException("No Microsoft.NETCore.App deps file in APP_CONTEXT_DEPS_FILES: " + depsFiles);
        }

        var coreLibDirectory = WithTrailingSeparator(Path.GetDirectoryName(typeof(object).Assembly.Location)!);
        if (!string.Equals(netCore, coreLibDirectory, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Microsoft.NETCore.App directory '{netCore}' does not match the System.Private.CoreLib directory '{coreLibDirectory}'.");
        }

        return found;
    }

    /// <summary>Judges every declared package against the assemblies this process actually loaded.</summary>
    public static IReadOnlyList<Judgment> Judge(IReadOnlyDictionary<string, string> declared)
    {
        var frameworkDirectories = FrameworkDirectories().Values.ToList();
        var depsVersions = Loaded();
        var trustedAssemblies = ((AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string)
            ?? throw new InvalidOperationException("TRUSTED_PLATFORM_ASSEMBLIES is not set for this test host."))
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

        var judgments = new List<Judgment>();
        foreach (var (package, declaredVersion) in declared)
        {
            var trusted = trustedAssemblies.FirstOrDefault(p =>
                string.Equals(Path.GetFileName(p), package + ".dll", StringComparison.OrdinalIgnoreCase));
            string? informational = null;
            if (trusted is not null)
            {
                var assembly = Assembly.Load(new AssemblyName(package));
                if (!string.Equals(assembly.Location, trusted, StringComparison.Ordinal))
                {
                    judgments.Add(new Judgment(
                        package, PackageResolved, string.Empty, declaredVersion,
                        $"<loaded from '{assembly.Location}', not the trusted path '{trusted}'>", false));
                    continue;
                }

                informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            }

            judgments.Add(Decide(
                package, declaredVersion, trusted, frameworkDirectories,
                depsVersions.GetValueOrDefault(package), informational));
        }

        return judgments;
    }

    /// <summary>
    /// Pure decision. An assembly counts as framework-resolved only if its trusted-platform path lies inside
    /// a shared framework directory; absence from deps.json is never proof. Framework-resolved: the loaded
    /// informational version must be at least the declared version. Otherwise the deps.json version must
    /// equal the declared version exactly (ordinal).
    /// </summary>
    internal static Judgment Decide(
        string package,
        string declaredVersion,
        string? trustedPath,
        IEnumerable<string> frameworkDirectories,
        string? depsVersion,
        string? informationalVersion)
    {
        if (trustedPath is null)
        {
            return new Judgment(package, PackageResolved, string.Empty, declaredVersion, NotLoaded, false);
        }

        var framework = frameworkDirectories.FirstOrDefault(d =>
            trustedPath.StartsWith(WithTrailingSeparator(d), StringComparison.Ordinal));
        if (framework is null)
        {
            var loaded = depsVersion ?? NotInDeps;
            return new Judgment(
                package, PackageResolved, Path.GetDirectoryName(trustedPath) ?? string.Empty, declaredVersion, loaded,
                string.Equals(loaded, declaredVersion, StringComparison.Ordinal));
        }

        var shown = informationalVersion ?? "<no informational version>";
        return new Judgment(
            package, FrameworkResolved, framework, declaredVersion, shown,
            AtLeastDeclared(informationalVersion, declaredVersion));
    }

    private static bool AtLeastDeclared(string? informationalVersion, string declaredVersion)
    {
        if (informationalVersion is null || !TryParseCore(declaredVersion, out var declaredCore, out _))
        {
            return false;
        }

        if (!TryParseCore(informationalVersion, out var loadedCore, out var label))
        {
            return false;
        }

        var comparison = loadedCore.CompareTo(declaredCore);
        return comparison > 0 || (comparison == 0 && label is null);
    }

    private static bool TryParseCore(string value, out Version core, out string? label)
    {
        core = new Version(0, 0, 0);
        label = null;
        var withoutMetadata = value.Split('+')[0];
        var dash = withoutMetadata.IndexOf('-');
        var numeric = dash < 0 ? withoutMetadata : withoutMetadata[..dash];
        label = dash < 0 ? null : withoutMetadata[(dash + 1)..];
        var parts = numeric.Split('.');
        if (parts.Length != 3
            || !parts.All(p => p.Length > 0 && p.All(char.IsAsciiDigit))
            || !Version.TryParse(numeric, out var parsed))
        {
            return false;
        }

        core = parsed;
        return true;
    }

    private static string WithTrailingSeparator(string directory) =>
        directory.EndsWith(Path.DirectorySeparatorChar) ? directory : directory + Path.DirectorySeparatorChar;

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
