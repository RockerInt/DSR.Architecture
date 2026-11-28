// DistributedIntegrationTests.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions.Models;
using Dsr.Architecture.Infrastructure.Caching.MultiLayer;
using Dsr.Architecture.Infrastructure.Caching.Warming;
using FluentAssertions;
using Xunit;

namespace Dsr.Architecture.Infrastructure.Caching.Tests.Distributed;

[Trait("Category", "Unit")]
public class InvalidationMessageTests
{
    [Fact]
    public void ForKey_ShouldCreateKeyMessage()
    {
        var msg = InvalidationMessage.ForKey("user:123", "instance-a");
        msg.Type.Should().Be(InvalidationType.Key);
        msg.Pattern.Should().Be("user:123");
        msg.SourceInstance.Should().Be("instance-a");
        msg.MessageId.Should().NotBeEmpty();
    }

    [Fact]
    public void ForPattern_ShouldCreatePatternMessage()
    {
        var msg = InvalidationMessage.ForPattern("user:*", "instance-b");
        msg.Type.Should().Be(InvalidationType.Pattern);
        msg.Pattern.Should().Be("user:*");
    }

    [Fact]
    public void ForAll_ShouldCreateAllMessage()
    {
        var msg = InvalidationMessage.ForAll("instance-c");
        msg.Type.Should().Be(InvalidationType.All);
        msg.Pattern.Should().Be("*");
    }

    [Fact]
    public void TwoMessagesHaveDifferentIds()
    {
        var m1 = InvalidationMessage.ForKey("key", "src");
        var m2 = InvalidationMessage.ForKey("key", "src");
        m1.MessageId.Should().NotBe(m2.MessageId);
    }

    [Fact]
    public void Timestamp_IsRecent()
    {
        var msg = InvalidationMessage.ForKey("key", "src");
        var now = DateTimeOffset.UtcNow;
        (now - msg.Timestamp).Should().BeLessThan(TimeSpan.FromSeconds(5));
    }
}

[Trait("Category", "Unit")]
public class MultiLayerConfigTests
{
    [Fact]
    public void DefaultConfig_HasSensibleDefaults()
    {
        var config = new MultiLayerConfiguration();
        config.EnableL1.Should().BeTrue();
        config.EnableL2.Should().BeTrue();
        config.RepopulateL1OnL2Hit.Should().BeTrue();
        config.WriteThrough.Should().BeTrue();
        config.DefaultL1Expiration.Should().Be(TimeSpan.FromMinutes(5));
        config.DefaultL2Expiration.Should().Be(TimeSpan.FromMinutes(30));
    }
}

[Trait("Category", "Unit")]
public class WarmEntryTests
{
    [Fact]
    public void Constructor_ShouldSetProperties()
    {
        var entry = new WarmEntry
        {
            Id = "test-entry",
            Key = "cache:test",
            Factory = () => Task.FromResult<object?>("value"),
            Priority = WarmPriority.High,
            Policy = CachePolicy.L1Only()
        };

        entry.Id.Should().Be("test-entry");
        entry.Key.Should().Be("cache:test");
        entry.Priority.Should().Be(WarmPriority.High);
        entry.Policy.Should().NotBeNull();
    }
}
