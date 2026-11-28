using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Configuration;

/// <summary>
/// Phase 1 validator contract. Exercises accept + reject paths over
/// <see cref="NatsOptions"/>. The validator is a pure predicate — no I/O,
/// no clocks, no DI — so these tests run as plain xUnit units with zero
/// fixture dependencies.
/// </summary>
/// <remarks>
/// Test shape mirrors the failure ordering of the validator itself: root →
/// JetStream → DLQ → subject → security. Each reject test mutates exactly
/// one field of a known-valid baseline so the diagnostic attribution is
/// unambiguous.
/// </remarks>
public sealed class NatsOptionsTests
{
    /// <summary>Known-valid baseline: loopback NATS server, TLS=None (loopback-exempt), no auth.</summary>
    private static NatsOptions ValidBaseline() => new()
    {
        BusName = "test-bus",
        Servers = "nats://localhost:4222",
        ConnectionTimeout = TimeSpan.FromSeconds(5),
        ReconnectWait = TimeSpan.FromSeconds(2),
        MaxReconnects = -1,
        RequestTimeout = TimeSpan.FromSeconds(10),
        PollTimeout = TimeSpan.FromMilliseconds(250),
    };

    // ── Defaults ─────────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Default_Constructed_Options_Reject_Missing_Servers()
    {
        var options = new NatsOptions();

        var ok = NatsOptionsValidator.Validate(options, out var error);

        ok.Should().BeFalse();
        error.Should().Contain("Servers is required");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Default_JetStream_AckWait_Is_Positive()
    {
        var options = new NatsOptions();

        options.JetStream.AckWait.Should().BeGreaterThan(TimeSpan.Zero);
        options.JetStream.MaxDeliver.Should().BeGreaterThan(0);
        options.JetStream.PublishAckTimeout.Should().BeGreaterThan(TimeSpan.Zero);
        options.Subject.MaxTokenDepth.Should().BeGreaterThan(0);
    }

    // ── Accept path ──────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Valid_Baseline_Should_Pass()
    {
        var options = ValidBaseline();

        var ok = NatsOptionsValidator.Validate(options, out var error);

        ok.Should().BeTrue();
        error.Should().BeNull();
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("nats://localhost:4222")]
    [InlineData("tls://localhost:4222")]
    [InlineData("ws://localhost:8080")]
    [InlineData("wss://localhost:8080")]
    [InlineData("nats://localhost:4222,nats://127.0.0.1:4223")]
    public void Valid_Server_Schemes_And_Multi_Host_Should_Pass(string servers)
    {
        var options = ValidBaseline();
        options.Servers = servers;

        NatsOptionsValidator.Validate(options, out var error).Should().BeTrue(because: error);
    }

    // ── Root reject paths ────────────────────────────────────────────────

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("")]
    [InlineData("   ")]
    public void Reject_Empty_BusName(string busName)
    {
        var options = ValidBaseline();
        options.BusName = busName;

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("BusName is required");
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("")]
    [InlineData("   ")]
    public void Reject_Empty_Servers(string servers)
    {
        var options = ValidBaseline();
        options.Servers = servers;

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("Servers is required");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_Unparseable_Server_Url()
    {
        var options = ValidBaseline();
        options.Servers = "not a url";

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("not a valid absolute URL");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_Unsupported_Scheme()
    {
        var options = ValidBaseline();
        options.Servers = "http://localhost:4222";

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("unsupported scheme");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_NonPositive_ConnectionTimeout()
    {
        var options = ValidBaseline();
        options.ConnectionTimeout = TimeSpan.Zero;

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("ConnectionTimeout must be > 0");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_Negative_ReconnectWait()
    {
        var options = ValidBaseline();
        options.ReconnectWait = TimeSpan.FromSeconds(-1);

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("ReconnectWait must be >= 0");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_MaxReconnects_Below_Minus_One()
    {
        var options = ValidBaseline();
        options.MaxReconnects = -2;

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("MaxReconnects");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Accept_MaxReconnects_Minus_One_As_Unbounded()
    {
        var options = ValidBaseline();
        options.MaxReconnects = -1;

        NatsOptionsValidator.Validate(options, out _).Should().BeTrue();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_NonPositive_PollTimeout()
    {
        var options = ValidBaseline();
        options.PollTimeout = TimeSpan.Zero;

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("PollTimeout must be > 0");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_NonPositive_RequestTimeout()
    {
        var options = ValidBaseline();
        options.RequestTimeout = TimeSpan.Zero;

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("RequestTimeout must be > 0");
    }

    // ── JetStream reject paths ───────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_Empty_JetStream_DurableNamePrefix()
    {
        var options = ValidBaseline();
        options.JetStream.DurableNamePrefix = "";

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("JetStream.DurableNamePrefix");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_NonPositive_JetStream_AckWait()
    {
        var options = ValidBaseline();
        options.JetStream.AckWait = TimeSpan.Zero;

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("JetStream.AckWait");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_NonPositive_JetStream_MaxDeliver()
    {
        var options = ValidBaseline();
        options.JetStream.MaxDeliver = 0;

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("JetStream.MaxDeliver");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_NonPositive_JetStream_PublishAckTimeout()
    {
        var options = ValidBaseline();
        options.JetStream.PublishAckTimeout = TimeSpan.Zero;

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("JetStream.PublishAckTimeout");
    }

    // ── DLQ reject paths ─────────────────────────────────────────────────

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Reject_FixedPrefix_Mode_Without_Prefix(string? prefix)
    {
        var options = ValidBaseline();
        options.DeadLetter.NamingMode = DeadLetterNamingMode.FixedPrefix;
        options.DeadLetter.FixedPrefix = prefix;

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("DeadLetter.FixedPrefix");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Accept_FixedPrefix_Mode_With_Prefix()
    {
        var options = ValidBaseline();
        options.DeadLetter.NamingMode = DeadLetterNamingMode.FixedPrefix;
        options.DeadLetter.FixedPrefix = "dlq";

        NatsOptionsValidator.Validate(options, out _).Should().BeTrue();
    }

    // ── Subject reject paths ─────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_NonPositive_MaxTokenDepth()
    {
        var options = ValidBaseline();
        options.Subject.MaxTokenDepth = 0;

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("Subject.MaxTokenDepth");
    }

    // ── Security reject paths ────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_TlsNone_On_NonLoopback()
    {
        var options = ValidBaseline();
        options.Servers = "nats://nats.example.com:4222";
        options.Security.TlsMode = NatsTlsMode.None;

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("TlsMode = None is only permitted against loopback");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Accept_TlsRequired_On_NonLoopback()
    {
        var options = ValidBaseline();
        options.Servers = "tls://nats.example.com:4222";
        options.Security.TlsMode = NatsTlsMode.Required;

        NatsOptionsValidator.Validate(options, out _).Should().BeTrue();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_CertFile_Without_KeyFile()
    {
        var options = ValidBaseline();
        options.Security.CertFile = "/etc/nats/client.crt";
        options.Security.KeyFile = null;

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("CertFile and Security.KeyFile must be supplied together");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Reject_KeyFile_Without_CertFile()
    {
        var options = ValidBaseline();
        options.Security.CertFile = null;
        options.Security.KeyFile = "/etc/nats/client.key";

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain("CertFile and Security.KeyFile must be supplied together");
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(NatsCredentialsMode.UsernamePassword, "Username and Security.Password")]
    [InlineData(NatsCredentialsMode.CredentialsFile, "CredentialsFile is required")]
    [InlineData(NatsCredentialsMode.Nkey, "Nkey and Security.NkeySeed")]
    [InlineData(NatsCredentialsMode.JwtAndSeed, "Jwt and Security.NkeySeed")]
    public void Reject_Credentials_Mode_Missing_Fields(NatsCredentialsMode mode, string expectedFragment)
    {
        var options = ValidBaseline();
        options.Security.CredentialsMode = mode;
        // All credential fields left blank.

        NatsOptionsValidator.Validate(options, out var error).Should().BeFalse();
        error.Should().Contain(expectedFragment);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Accept_UsernamePassword_When_Both_Supplied()
    {
        var options = ValidBaseline();
        options.Security.CredentialsMode = NatsCredentialsMode.UsernamePassword;
        options.Security.Username = "app";
        options.Security.Password = "secret";

        NatsOptionsValidator.Validate(options, out _).Should().BeTrue();
    }

    // ── Cloner contract (Step 2 parity) ──────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Cloner_Produces_Independent_Snapshot()
    {
        var src = ValidBaseline();
        src.JetStream.MaxDeliver = 7;
        src.DeadLetter.NamingMode = DeadLetterNamingMode.FixedPrefix;
        src.DeadLetter.FixedPrefix = "dlq";
        src.Security.CredentialsMode = NatsCredentialsMode.UsernamePassword;
        src.Security.Username = "app";
        src.Security.Password = "secret";

        var dst = new NatsOptions();
        NatsOptionsCloner.CopyInto(src, dst);

        // Scalars copied.
        dst.BusName.Should().Be("test-bus");
        dst.Servers.Should().Be(src.Servers);
        dst.JetStream.MaxDeliver.Should().Be(7);
        dst.DeadLetter.NamingMode.Should().Be(DeadLetterNamingMode.FixedPrefix);
        dst.DeadLetter.FixedPrefix.Should().Be("dlq");
        dst.Security.Username.Should().Be("app");

        // Sub-types are fresh instances, not aliased.
        dst.JetStream.Should().NotBeSameAs(src.JetStream);
        dst.DeadLetter.Should().NotBeSameAs(src.DeadLetter);
        dst.Subject.Should().NotBeSameAs(src.Subject);
        dst.Security.Should().NotBeSameAs(src.Security);

        // Mutating src after clone does not leak into dst.
        src.JetStream.MaxDeliver = 99;
        src.Security.Password = "leaked";
        dst.JetStream.MaxDeliver.Should().Be(7);
        dst.Security.Password.Should().Be("secret");
    }
}
