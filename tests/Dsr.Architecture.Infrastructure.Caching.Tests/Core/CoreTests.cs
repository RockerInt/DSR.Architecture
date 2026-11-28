// CoreTests.cs
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Domain.Entities;
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using Dsr.Architecture.Infrastructure.Caching.Core;
using FluentAssertions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Dsr.Architecture.Infrastructure.Caching.Tests.Core;

#region Cache profile manager tests
[Trait("Category", "Unit")]
public class CacheProfileManagerTests
{
    private readonly CacheProfileManager _manager;

    public CacheProfileManagerTests() => _manager = new CacheProfileManager();

    [Fact]
    public void BuiltInProfiles_ShouldBeRegistered()
    {
        var profiles = _manager.GetAllProfiles();
        profiles.Should().ContainKeys(
            nameof(CacheProfiles.ShortLived), nameof(CacheProfiles.Aggressive),
            nameof(CacheProfiles.Analytics), nameof(CacheProfiles.NoCache),
            nameof(CacheProfiles.MemoryOnly), nameof(CacheProfiles.DistributedOnly));
    }

    [Fact]
    public void GetProfile_ShouldReturnExisting()
    {
        var profile = _manager.GetProfile(CacheProfiles.ShortLived.Name);
        profile.Should().NotBeNull();
        profile!.AbsoluteExpiration.Should().Be(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void GetProfile_ShouldReturnNullForUnknown()
    {
        _manager.GetProfile("NonExistent").Should().BeNull();
    }

    [Fact]
    public void RegisterProfile_ShouldAdd()
    {
        var custom = new CacheProfile { Name = "Custom", AbsoluteExpiration = TimeSpan.FromHours(4) };
        _manager.RegisterProfile("Custom", custom);
        _manager.GetProfile("Custom").Should().BeSameAs(custom);
    }

    [Fact]
    public void RegisterProfile_ShouldThrowOnNullName() =>
        _manager.Invoking(m => m.RegisterProfile(null!, new CacheProfile()))
            .Should().Throw<ArgumentNullException>();

    [Fact]
    public void RegisterProfile_ShouldThrowOnNullProfile() =>
        _manager.Invoking(m => m.RegisterProfile("X", null!))
            .Should().Throw<ArgumentNullException>();

    [Fact]
    public void RemoveProfile_ReturnsTrueWhenFound()
    {
        _manager.RegisterProfile("Temp", new CacheProfile { Name = "Temp" });
        _manager.RemoveProfile("Temp").Should().BeTrue();
        _manager.GetProfile("Temp").Should().BeNull();
    }

    [Fact]
    public void RemoveProfile_ShouldReturnFalseWhenNotFound() =>
        _manager.RemoveProfile("NonExistent").Should().BeFalse();

    [Fact]
    public void GetOrCreateProfile_ExistingOrDefault()
    {
        var p = _manager.GetOrCreateProfile("NeverSeen");
        p.Name.Should().Be("NeverSeen");
    }
}

[Trait("Category", "Unit")]
public class CacheProfilesTests
{
    [Theory]
    [InlineData("ShortLived")]
    [InlineData("Aggressive")]
    [InlineData("Analytics")]
    [InlineData("NoCache")]
    [InlineData("MemoryOnly")]
    [InlineData("DistributedOnly")]
    public void BuiltInProfile_HasName(string expected)
    {
        var manager = new CacheProfileManager();
        var profile = manager.GetProfile(expected);
        profile.Should().NotBeNull();
        profile!.Name.Should().Be(expected);
    }

    [Fact]
    public void NoCache_DisablesAllLayers()
    {
        var p = CacheProfiles.NoCache;
        p.EnableL1.Should().BeFalse();
        p.EnableL2.Should().BeFalse();
        var policy = p.ToPolicy();
        policy.EnableL1.Should().BeFalse();
        policy.EnableL2.Should().BeFalse();
    }

    [Fact]
    public void ToPolicy_ConvertProfile()
    {
        var p = CacheProfiles.ShortLived;
        var policy = p.ToPolicy();
        policy.AbsoluteExpiration.Should().Be(TimeSpan.FromMinutes(5));
        policy.L1Expiration.Should().Be(TimeSpan.FromMinutes(1));
    }
}

[Trait("Category", "Unit")]
public class CachePolicyTests
{
    [Fact]
    public void Default_SensibleDefaults()
    {
        var p = CachePolicy.Default();
        p.EnableL1.Should().BeTrue();
        p.EnableL2.Should().BeTrue();
        p.RepopulateL1OnL2Hit.Should().BeTrue();
        p.BroadcastInvalidation.Should().BeTrue();
        p.EnableMetrics.Should().BeTrue();
        p.EnableTracing.Should().BeTrue();
        p.Priority.Should().Be(CachePriority.Normal);
    }

    [Fact]
    public void WithExpiration_SetsAbsoluteAndL2()
    {
        var p = CachePolicy.WithExpiration(TimeSpan.FromMinutes(30));
        p.AbsoluteExpiration.Should().Be(TimeSpan.FromMinutes(30));
        p.L2Expiration.Should().Be(TimeSpan.FromMinutes(30));
    }

    [Fact]
    public void WithLayeredExpiration_SeparateExpirations()
    {
        var p = CachePolicy.WithLayeredExpiration(TimeSpan.FromMinutes(5), TimeSpan.FromHours(1));
        p.L1Expiration.Should().Be(TimeSpan.FromMinutes(5));
        p.L2Expiration.Should().Be(TimeSpan.FromHours(1));
        p.AbsoluteExpiration.Should().Be(TimeSpan.FromHours(1));
    }

    [Fact]
    public void WithSlidingExpiration_SlidingOnly()
    {
        var p = CachePolicy.WithSlidingExpiration(TimeSpan.FromMinutes(10));
        p.SlidingExpiration.Should().Be(TimeSpan.FromMinutes(10));
        p.AbsoluteExpiration.Should().BeNull();
    }

    [Fact] public void L1Only_EnableL1DisableL2() => AssertLayer(CachePolicy.L1Only(), true, false);
    [Fact] public void L2Only_DisableL1EnableL2() => AssertLayer(CachePolicy.L2Only(), false, true);
    [Fact] public void NoCache_DisableBoth() => AssertLayer(CachePolicy.NoCache(), false, false);

    private static void AssertLayer(CachePolicy p, bool l1, bool l2)
    {
        p.EnableL1.Should().Be(l1);
        p.EnableL2.Should().Be(l2);
    }
}

[Trait("Category", "Unit")]
public class CacheVersionProviderTests
{
    private readonly IOptions<CacheVersionOptions> _opts = Substitute.For<IOptions<CacheVersionOptions>>();

    [Fact]
    public void CurrentVersion_NotEmpty()
    {
        _opts.Value.Returns(new CacheVersionOptions());
        var provider = new CacheVersionProvider(_opts);
        provider.CurrentVersion.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void ManualVersion_ReturnsConfigured()
    {
        _opts.Value.Returns(new CacheVersionOptions { Source = VersionSource.Manual, ManualVersion = "2.5" });
        var provider = new CacheVersionProvider(_opts);
        provider.CurrentVersion.Should().Be("2.5");
    }

    [Fact]
    public void VersionKey_ContainsOriginalKey()
    {
        _opts.Value.Returns(new CacheVersionOptions());
        var provider = new CacheVersionProvider(_opts);
        provider.VersionKey("my-key").Should().Contain("my-key");
    }

    [Fact]
    public async Task BumpVersion_ChangesVersion()
    {
        _opts.Value.Returns(new CacheVersionOptions());
        var provider = new CacheVersionProvider(_opts);
        var before = provider.CurrentVersion;
        await provider.BumpVersionAsync();
        provider.CurrentVersion.Should().NotBe(before);
    }

    [Fact]
    public void GetVersionForProfile_DefaultsToCurrent()
    {
        _opts.Value.Returns(new CacheVersionOptions());
        var provider = new CacheVersionProvider(_opts);
        provider.GetVersionForProfile("X").Should().Be(provider.CurrentVersion);
    }

    [Fact]
    public async Task BumpProfileVersion_ChangesThatProfile()
    {
        _opts.Value.Returns(new CacheVersionOptions());
        var provider = new CacheVersionProvider(_opts);
        var before = provider.GetVersionForProfile("P");
        await provider.BumpProfileVersionAsync("P");
        provider.GetVersionForProfile("P").Should().NotBe(before);
    }

    [Fact]
    public async Task InitializeFromDistributed_SkipsWhenDisabled()
    {
        var cache = Substitute.For<IDistributedCache>();
        _opts.Value.Returns(new CacheVersionOptions { UseDistributedVersion = false });
        var provider = new CacheVersionProvider(_opts, cache);
        var init = provider.CurrentVersion;
        await provider.InitializeFromDistributedAsync();
        provider.CurrentVersion.Should().Be(init);
    }
}

#endregion

#region Cache key strategy tests
[Trait("Category", "Unit")]
public class CacheKeyStrategyTests
{
    private readonly ICacheVersionProvider _vp = Substitute.For<ICacheVersionProvider>();
    private readonly CacheKeyStrategy _strategy;

    public CacheKeyStrategyTests()
    {
        _vp.VersionKey(Arg.Any<string>()).Returns(x => $"v1:{x.Arg<string>()}");
        _vp.VersionPattern(Arg.Any<string>()).Returns(x => $"v1:{x.Arg<string>()}");
        _strategy = new CacheKeyStrategy(_vp);
    }

    [Fact]
    public void GenerateKey_ForEntity_IncludesTypeAndId()
    {
        var key = _strategy.GenerateKey<Guid, FakeRoot>(Guid.NewGuid());
        key.Should().Contain("FakeRoot");
    }

    [Fact]
    public void GenerateKey_WithSuffix_IncludesSuffix()
    {
        var key = _strategy.GenerateKey<Guid, FakeRoot>(Guid.NewGuid(), "details");
        key.Should().Contain("details");
    }

    [Fact]
    public void GenerateKey_ForSpec_IncludesSpecMarker()
    {
        var spec = new FakeSpec();
        spec.Where(_ => true);
        var key = _strategy.GenerateKey(spec, "List");
        key.Should().Contain("spec");
        key.Should().Contain("List");
    }

    [Fact]
    public void GeneratePattern_ContainsWildcard()
    {
        var p = _strategy.GeneratePattern<Guid, FakeRoot>();
        p.Should().Contain("*");
    }

    [Fact]
    public void ExtractAggregateType_ParsesCorrectly()
    {
        _vp.VersionKey(Arg.Any<string>()).Returns(x => $"dsr:1.0:FakeRoot:some-id");
        var key = _strategy.GenerateKey<Guid, FakeRoot>(Guid.NewGuid());
        _strategy.ExtractAggregateType(key).Should().Be("FakeRoot");
    }

    [Fact]
    public void ExtractEntityId_ParsesCorrectly()
    {
        _vp.VersionKey(Arg.Any<string>()).Returns(x => $"dsr:1.0:FakeRoot:some-id");
        var key = _strategy.GenerateKey<Guid, FakeRoot>(Guid.NewGuid());
        _strategy.ExtractEntityId(key).Should().Be("some-id");
    }

    [Fact] public void ExtractType_ReturnsNullForEmpty() => _strategy.ExtractAggregateType("").Should().BeNull();
    [Fact] public void ExtractId_ReturnsNullForEmpty() => _strategy.ExtractEntityId("").Should().BeNull();
}

// Minimal test aggregate using existing domain base class
public class FakeRoot : Entity<Guid>, IAggregateRoot<Guid>
{
    public int Version => 1;
    public IReadOnlyCollection<Domain.Events.IDomainEvent> DomainEvents => _events;
    private readonly List<Domain.Events.IDomainEvent> _events = new();
    public void ClearDomainEvents() => _events.Clear();
    public FakeRoot() : base(Guid.NewGuid()) { }
}

public class FakeSpec : Specification<Guid, FakeRoot>
{
    public FakeSpec() => Where(_ => true);
}

#endregion
