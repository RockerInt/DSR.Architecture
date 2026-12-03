using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Packaging;

/// <summary>
/// FS-DR-04 (REL-073): the package versions a provider declares must be the versions that load in
/// the process that verifies it ("tested = declared").
/// </summary>
[Trait("Category", "Conformance")]
public sealed class ProviderDependencyFidelityTests
{
    private const string Provider = "Dsr.Architecture.Infrastructure.Persistence.EntityFramework";

    [Fact]
    public void LoadedVersions_ShouldEqualDeclaredVersions_WhenProviderIsLoaded()
    {
        var declared = DeclaredProviderDependencies.Declared(Provider);
        var loaded = DeclaredProviderDependencies.Loaded();

        declared.Should().NotBeEmpty("{0} declares third-party packages", Provider);
        var mismatches = declared
            .Select(d => (Package: d.Key, Declared: d.Value, Loaded: loaded.GetValueOrDefault(d.Key) ?? "<not loaded>"))
            .Where(x => x.Declared != x.Loaded)
            .Select(x => $"{x.Package}: declared {x.Declared}, loaded {x.Loaded}")
            .ToList();

        mismatches.Should().BeEmpty("every package {0} declares must load at its declared version in this process", Provider);
    }
}
