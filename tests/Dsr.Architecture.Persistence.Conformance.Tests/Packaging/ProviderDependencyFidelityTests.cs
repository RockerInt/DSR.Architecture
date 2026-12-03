using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Packaging;

/// <summary>
/// FS-DR-04 (REL-073): for EF, Mongo and Dapper alike, the package versions a provider declares
/// must be the versions that load in the process that verifies it ("tested = declared").
/// </summary>
[Trait("Category", "Conformance")]
public sealed class ProviderDependencyFidelityTests
{
    public static TheoryData<string> Providers => new()
    {
        "Dsr.Architecture.Infrastructure.Persistence.EntityFramework",
        "Dsr.Architecture.Infrastructure.Persistence.Mongo",
        "Dsr.Architecture.Infrastructure.Persistence.Dapper",
    };

    [Theory]
    [MemberData(nameof(Providers))]
    public void LoadedVersions_ShouldEqualDeclaredVersions_WhenProviderIsLoaded(string provider)
    {
        var declared = DeclaredProviderDependencies.Declared(provider);
        var loaded = DeclaredProviderDependencies.Loaded();

        declared.Should().NotBeEmpty("{0} declares third-party packages", provider);
        var mismatches = declared
            .Select(d => (Package: d.Key, Declared: d.Value, Loaded: loaded.GetValueOrDefault(d.Key) ?? "<not loaded>"))
            .Where(x => x.Declared != x.Loaded)
            .Select(x => $"{x.Package}: declared {x.Declared}, loaded {x.Loaded}")
            .ToList();

        mismatches.Should().BeEmpty("every package {0} declares must load at its declared version in this process", provider);
    }
}
