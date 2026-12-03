using Xunit.Abstractions;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Packaging;

/// <summary>
/// FS-DR-04 (REL-073): the package versions a provider declares must be the versions that load in
/// the process that verifies it ("tested = declared"). Framework-supplied assemblies may load at a
/// higher version than declared; see <see cref="DeclaredProviderDependencies.Decide"/>.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class ProviderDependencyFidelityTests(ITestOutputHelper output)
{
    private const string Provider = "Dsr.Architecture.Infrastructure.Persistence.EntityFramework";

    [Fact]
    public void LoadedVersions_ShouldEqualDeclaredVersions_WhenProviderIsLoaded()
    {
        var declared = DeclaredProviderDependencies.Declared(Provider);

        var judgments = DeclaredProviderDependencies.Judge(declared);

        declared.Should().NotBeEmpty("{0} declares third-party packages", Provider);
        foreach (var judgment in judgments)
        {
            output.WriteLine((judgment.Passes ? "ok   " : "FAIL ") + judgment);
        }

        var mismatches = judgments.Where(j => !j.Passes).Select(j => j.ToString()).ToList();
        mismatches.Should().BeEmpty("every package {0} declares must load at its declared version in this process", Provider);
    }
}
