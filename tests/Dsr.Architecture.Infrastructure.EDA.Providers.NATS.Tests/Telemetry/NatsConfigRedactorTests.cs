using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bindings;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Capabilities;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Telemetry;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Telemetry;

/// <summary>
/// Unit tests for <see cref="NatsConfigRedactor"/>. Covers the five
/// contract invariants specified in the Step 15 plan:
/// <list type="number">
///   <item><description>Sensitive fields are redacted.</description></item>
///   <item><description>Non-sensitive fields are preserved verbatim.</description></item>
///   <item><description>Output is a brand-new instance (not the descriptor, not a mutated instance).</description></item>
///   <item><description>No null leak — <see langword="null"/> secret inputs stay <see langword="null"/>, non-null secret inputs become the marker.</description></item>
///   <item><description>Deterministic — the same input produces structurally equal output on repeated calls.</description></item>
/// </list>
/// </summary>
public sealed class NatsConfigRedactorTests
{
    // ── 1. Sensitive fields are redacted ─────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Redacts_All_Specified_Secret_Fields_When_Populated()
    {
        var descriptor = BuildDescriptor(populateSecrets: true);

        var redacted = (NatsConfigRedactor.RedactedDescriptor)NatsConfigRedactor.Redact(descriptor);

        // TLS secrets.
        redacted.Tls.KeyFile.Should().Be(NatsConfigRedactor.RedactedMarker);
        redacted.Tls.KeyPassword.Should().Be(NatsConfigRedactor.RedactedMarker);

        // Credentials secrets.
        redacted.Credentials.Password.Should().Be(NatsConfigRedactor.RedactedMarker);
        redacted.Credentials.Nkey.Should().Be(NatsConfigRedactor.RedactedMarker);
        redacted.Credentials.NkeySeed.Should().Be(NatsConfigRedactor.RedactedMarker);
        redacted.Credentials.Jwt.Should().Be(NatsConfigRedactor.RedactedMarker);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Redacted_Output_Does_Not_Expose_Any_Original_Secret_Substring()
    {
        // Strong anti-leak test: dump the redacted output to text and assert
        // that no original secret value appears anywhere.
        var descriptor = BuildDescriptor(populateSecrets: true);

        var redacted = NatsConfigRedactor.Redact(descriptor);
        var text = redacted.ToString() ?? string.Empty;

        text.Should().NotContain("supersecret-password");
        text.Should().NotContain("supersecret-jwt");
        text.Should().NotContain("supersecret-seed");
        text.Should().NotContain("supersecret-nkey");
        text.Should().NotContain("supersecret-keypass");
        text.Should().NotContain("/tls/private.key");
    }

    // ── 2. Non-sensitive fields are preserved ────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Preserves_Connection_Topology_And_Policy_Fields()
    {
        var descriptor = BuildDescriptor(populateSecrets: true);

        var redacted = (NatsConfigRedactor.RedactedDescriptor)NatsConfigRedactor.Redact(descriptor);

        redacted.Endpoints.Should().Equal(descriptor.Endpoints);
        redacted.ClientName.Should().Be(descriptor.ClientName);
        redacted.ConnectionTimeout.Should().Be(descriptor.ConnectionTimeout);
        redacted.ReconnectWait.Should().Be(descriptor.ReconnectWait);
        redacted.MaxReconnects.Should().Be(descriptor.MaxReconnects);
        redacted.RequestTimeout.Should().Be(descriptor.RequestTimeout);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Preserves_Tls_Mode_Ca_And_Cert_Paths()
    {
        var descriptor = BuildDescriptor(populateSecrets: true);

        var redacted = (NatsConfigRedactor.RedactedDescriptor)NatsConfigRedactor.Redact(descriptor);

        redacted.Tls.Mode.Should().Be(descriptor.Tls.Mode);
        redacted.Tls.CaFile.Should().Be(descriptor.Tls.CaFile);
        redacted.Tls.CertFile.Should().Be(descriptor.Tls.CertFile);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Preserves_Credentials_Mode_Username_And_CredsFile_Path()
    {
        var descriptor = BuildDescriptor(populateSecrets: true);

        var redacted = (NatsConfigRedactor.RedactedDescriptor)NatsConfigRedactor.Redact(descriptor);

        redacted.Credentials.Mode.Should().Be(descriptor.Credentials.Mode);
        redacted.Credentials.Username.Should().Be(descriptor.Credentials.Username);
        redacted.Credentials.CredentialsFile.Should().Be(descriptor.Credentials.CredentialsFile);
    }

    // ── 3. Output is a new instance ──────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Return_Value_Is_Not_The_Descriptor()
    {
        var descriptor = BuildDescriptor(populateSecrets: false);

        var redacted = NatsConfigRedactor.Redact(descriptor);

        redacted.Should().NotBeSameAs(descriptor,
            "the redactor must return a new object; leaking the descriptor is a secret-leak hazard");
        redacted.Should().BeOfType<NatsConfigRedactor.RedactedDescriptor>();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Return_Value_Is_A_Fresh_Instance_Each_Call()
    {
        var descriptor = BuildDescriptor(populateSecrets: false);

        var first = NatsConfigRedactor.Redact(descriptor);
        var second = NatsConfigRedactor.Redact(descriptor);

        first.Should().NotBeSameAs(second,
            "repeated calls must each produce a new instance — a shared cached instance would be a subtle leak vector");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Redactor_Does_Not_Mutate_The_Descriptor()
    {
        var descriptor = BuildDescriptor(populateSecrets: true);
        var originalPassword = descriptor.Credentials.Password;
        var originalJwt = descriptor.Credentials.Jwt;
        var originalKeyFile = descriptor.Tls.KeyFile;

        _ = NatsConfigRedactor.Redact(descriptor);

        descriptor.Credentials.Password.Should().Be(originalPassword);
        descriptor.Credentials.Jwt.Should().Be(originalJwt);
        descriptor.Tls.KeyFile.Should().Be(originalKeyFile);
    }

    // ── 4. No null leaks ─────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Null_Secret_Fields_Stay_Null_In_Redacted_Output()
    {
        // The redactor must distinguish "not configured" (null) from
        // "configured and hidden" (marker). Null inputs stay null.
        var descriptor = BuildDescriptor(populateSecrets: false);

        var redacted = (NatsConfigRedactor.RedactedDescriptor)NatsConfigRedactor.Redact(descriptor);

        redacted.Tls.KeyFile.Should().BeNull();
        redacted.Tls.KeyPassword.Should().BeNull();
        redacted.Credentials.Password.Should().BeNull();
        redacted.Credentials.Nkey.Should().BeNull();
        redacted.Credentials.NkeySeed.Should().BeNull();
        redacted.Credentials.Jwt.Should().BeNull();
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Rejects_Null_Descriptor()
    {
        Action act = () => NatsConfigRedactor.Redact(null!);

        act.Should().Throw<ArgumentNullException>()
            .WithParameterName("descriptor");
    }

    // ── 5. Deterministic ─────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Unit")]
    public void Same_Descriptor_Produces_Structurally_Equal_Output_On_Repeated_Calls()
    {
        var descriptor = BuildDescriptor(populateSecrets: true);

        var first = (NatsConfigRedactor.RedactedDescriptor)NatsConfigRedactor.Redact(descriptor);
        var second = (NatsConfigRedactor.RedactedDescriptor)NatsConfigRedactor.Redact(descriptor);

        first.Should().Be(second,
            "record-structural equality must hold across repeated redactions of the same input");
    }

    // ── Fixtures ─────────────────────────────────────────────────────────

    private static NatsConnectionDescriptor BuildDescriptor(bool populateSecrets)
    {
        var options = new NatsOptions
        {
            BusName = "telemetry-bus",
            Servers = "nats://broker-a:4222,nats://broker-b:4222",
            ClientName = "telemetry-client",
            ConnectionTimeout = TimeSpan.FromSeconds(5),
            ReconnectWait = TimeSpan.FromSeconds(2),
            MaxReconnects = 7,
            RequestTimeout = TimeSpan.FromSeconds(10),
        };

        if (populateSecrets)
        {
            options.Security.TlsMode = NatsTlsMode.Required;
            options.Security.CaFile = "/tls/ca.crt";
            options.Security.CertFile = "/tls/client.crt";
            options.Security.KeyFile = "/tls/private.key";
            options.Security.KeyPassword = "supersecret-keypass";

            options.Security.CredentialsMode = NatsCredentialsMode.JwtAndSeed;
            options.Security.Username = "alice";
            options.Security.Password = "supersecret-password";
            options.Security.CredentialsFile = "/nats/user.creds";
            options.Security.Nkey = "supersecret-nkey";
            options.Security.NkeySeed = "supersecret-seed";
            options.Security.Jwt = "supersecret-jwt";
        }

        var capabilities = NatsCapabilityResolver.Resolve(NatsTransportMode.CoreNats);

        var (_, descriptor) = NatsBindingMaterializer.Materialize(
            NatsTransportMode.CoreNats, options, capabilities,
            [], [],
            new NoopPublisherFactory(), new NoopSubscriptionFactory());

        return descriptor;
    }

    private sealed class NoopPublisherFactory : IPublisherFactory
    {
        public Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus.IEventPublisher Create(
            PublishMappingDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no publish declarations in redactor-test fixture");
    }

    private sealed class NoopSubscriptionFactory : ISubscriptionFactory
    {
        public IBoundSubscription Create(
            SubscriptionDeclaration declaration,
            NatsTransportMode mode,
            NatsConnectionDescriptor descriptor)
            => throw new InvalidOperationException("no subscription declarations in redactor-test fixture");
    }
}
