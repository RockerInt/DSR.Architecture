using FluentAssertions;
using Xunit;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Packaging;

/// <summary>
/// FS-DR-04-FIX3 (REL-073): the fidelity decision must fail a lower framework version and a differing
/// package version, and must accept a framework-supplied version at or above the declared one.
/// Synthetic inputs only; the detection fact reads this host's runtime.
/// </summary>
[Trait("Category", "Unit")]
public sealed class ProviderDependencyFidelityRuleTests
{
    private const string Package = "Microsoft.Extensions.Options";
    private static readonly string FrameworkDir = Dir("synthetic", "dotnet", "shared", "Microsoft.AspNetCore.App", "10.0.15");
    private static readonly string[] Frameworks = [FrameworkDir];

    private static string Dir(params string[] parts) =>
        Path.Combine([Path.DirectorySeparatorChar.ToString(), .. parts]) + Path.DirectorySeparatorChar;

    private static string InFramework() => FrameworkDir + Package + ".dll";

    private static string AppLocal() => Dir("synthetic", "app") + Package + ".dll";

    [Theory]
    [InlineData("10.0.3", "10.0.15", true)]
    [InlineData("10.0.15", "10.0.15", true)]
    [InlineData("10.0.15", "10.0.16", true)]
    [InlineData("10.0.15", "10.0.3", false)]
    [InlineData("10.0.15", "10.0.15-rc.1", false)]
    [InlineData("10.0.15", "10.0.16-rc.1+abc", true)]
    [InlineData("10.0.15", "10.0.15+abcdef", true)]
    [InlineData("10.0.15", "garbage", false)]
    public void Decide_ShouldJudgeFrameworkResolved_WhenLoadedVersionComparedToDeclared(string declared, string loaded, bool passes)
    {
        var judgment = DeclaredProviderDependencies.Decide(Package, declared, InFramework(), Frameworks, null, loaded);

        judgment.Branch.Should().Be("framework-resolved");
        judgment.Passes.Should().Be(passes, judgment.ToString());
    }

    [Fact]
    public void Decide_ShouldFail_WhenFrameworkResolvedWithoutInformationalVersion()
    {
        var judgment = DeclaredProviderDependencies.Decide(Package, "10.0.15", InFramework(), Frameworks, null, null);

        judgment.Branch.Should().Be("framework-resolved");
        judgment.Passes.Should().BeFalse();
    }

    [Fact]
    public void Decide_ShouldIgnoreDepsJson_WhenFrameworkResolved()
    {
        var judgment = DeclaredProviderDependencies.Decide(Package, "10.0.15", InFramework(), Frameworks, "10.0.15", "10.0.3");

        judgment.Passes.Should().BeFalse("absence or presence in deps.json is not what judges a framework assembly");
    }

    [Theory]
    [InlineData("10.0.15", "10.0.15", true)]
    [InlineData("10.0.15", "10.0.14", false)]
    [InlineData("10.0.15", "10.0.16", false)]
    [InlineData("10.0.15", "10.0.15.0", false)]
    public void Decide_ShouldRequireExactMatch_WhenPackageResolved(string declared, string depsVersion, bool passes)
    {
        var judgment = DeclaredProviderDependencies.Decide(Package, declared, AppLocal(), Frameworks, depsVersion, "99.0.0");

        judgment.Branch.Should().Be("package-resolved");
        judgment.Passes.Should().Be(passes, judgment.ToString());
    }

    [Fact]
    public void Decide_ShouldFail_WhenPackageResolvedAndAbsentFromDepsJson()
    {
        var judgment = DeclaredProviderDependencies.Decide(Package, "10.0.15", AppLocal(), Frameworks, null, "99.0.0");

        judgment.Branch.Should().Be("package-resolved");
        judgment.Loaded.Should().Be("<not in deps.json>");
        judgment.Passes.Should().BeFalse();
    }

    [Fact]
    public void Decide_ShouldFail_WhenNotInTrustedPlatformAssemblies()
    {
        var judgment = DeclaredProviderDependencies.Decide(Package, "10.0.15", null, Frameworks, "10.0.15", "10.0.15");

        judgment.Loaded.Should().Be("<not loaded>");
        judgment.Passes.Should().BeFalse();
    }

    [Fact]
    public void Decide_ShouldTreatSiblingPrefixPathAsPackageResolved_WhenDirectoryNameSharesPrefix()
    {
        var sibling = Dir("synthetic", "dotnet", "shared", "Microsoft.AspNetCore.App", "10.0.150") + Package + ".dll";

        var wrong = DeclaredProviderDependencies.Decide(Package, "10.0.15", sibling, Frameworks, "10.0.14", "99.0.0");
        var exact = DeclaredProviderDependencies.Decide(Package, "10.0.15", sibling, Frameworks, "10.0.15", "99.0.0");

        wrong.Branch.Should().Be("package-resolved");
        wrong.Passes.Should().BeFalse();
        exact.Branch.Should().Be("package-resolved");
        exact.Passes.Should().BeTrue();
    }

    [Fact]
    public void FrameworkDirectories_ShouldDetectNetCoreAppDirectory_WhenHostRuns()
    {
        var directories = DeclaredProviderDependencies.FrameworkDirectories();

        var coreLib = Path.GetDirectoryName(typeof(object).Assembly.Location)! + Path.DirectorySeparatorChar;
        directories["Microsoft.NETCore.App"].Should().Be(coreLib);
        directories.Should().ContainKey("Microsoft.AspNetCore.App", "this host references the ASP.NET Core shared framework");
        directories["Microsoft.AspNetCore.App"].Should().EndWith(Path.DirectorySeparatorChar.ToString());
    }
}
