using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Packaging;

/// <summary>
/// FS-DR-04 (REL-073): for EF, Mongo and Dapper alike, the package versions a provider declares
/// must be the versions that load in the process that verifies it ("tested = declared").
/// Framework-supplied assemblies may load at a higher version than declared; see
/// <see cref="DeclaredProviderDependencies.Decide"/>.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class ProviderDependencyFidelityTests(ITestOutputHelper output)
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

        var judgments = DeclaredProviderDependencies.Judge(declared);

        declared.Should().NotBeEmpty("{0} declares third-party packages", provider);
        foreach (var judgment in judgments)
        {
            output.WriteLine((judgment.Passes ? "ok   " : "FAIL ") + judgment);
        }

        var mismatches = judgments.Where(j => !j.Passes).Select(j => j.ToString()).ToList();
        mismatches.Should().BeEmpty("every package {0} declares must load at its declared version in this process", provider);
    }
}
