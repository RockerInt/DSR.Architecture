namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;

/// <summary>
/// Immutable infrastructure value object carrying every parameter required
/// by <c>NatsConnectionManager</c> to establish and maintain the NATS
/// connection. Produced exclusively by <c>NatsBindingMaterializer</c> at
/// Phase 2; consumed exclusively by <c>NatsConnectionManager</c>.
/// </summary>
/// <remarks>
/// <para>
/// Contract (Micro Plan vNext+6 Patches 1 &amp; 5):
/// <list type="bullet">
///   <item><description>Init-only properties only; no setters at any visibility.</description></item>
///   <item><description>No behavior beyond constructor and trivial property getters.</description></item>
///   <item><description>No <c>Lazy&lt;T&gt;</c>, delegates, <c>Func&lt;&gt;</c>, factories, or service-locator references.</description></item>
///   <item><description>No runtime reconstruction — values are fully materialized at construction.</description></item>
///   <item><description>Compile-time dependency set excludes <c>NatsOptions</c>, <c>NatsCapabilitySet</c>, <c>NatsTransportBindings</c>, and any DI container abstraction.</description></item>
/// </list>
/// </para>
/// <para>
/// Every field is resolved, normalized, and final when the constructor
/// returns. Reconnect backoff is captured as a final policy value, not a
/// callback. Credentials and TLS material are captured as concrete
/// sub-records whose contents are likewise resolved at Phase 2.
/// </para>
/// </remarks>
internal sealed record NatsConnectionDescriptor
{
    /// <summary>Connection endpoints in the order they will be attempted. Read-only; the backing array is frozen at Phase 2.</summary>
    public required IReadOnlyList<string> Endpoints { get; init; }

    /// <summary>Optional client name surfaced in server monitoring and in the <c>messaging.nats.client_name</c> span tag.</summary>
    public string? ClientName { get; init; }

    /// <summary>Initial connect timeout.</summary>
    public required TimeSpan ConnectionTimeout { get; init; }

    /// <summary>Base wait between reconnect attempts (final resolved policy value).</summary>
    public required TimeSpan ReconnectWait { get; init; }

    /// <summary>Maximum reconnect attempts; <c>-1</c> denotes unbounded.</summary>
    public required int MaxReconnects { get; init; }

    /// <summary>Request-reply timeout for publish-ack round-trips (core NATS path).</summary>
    public required TimeSpan RequestTimeout { get; init; }

    /// <summary>Resolved TLS material handle.</summary>
    public required NatsConnectionTls Tls { get; init; }

    /// <summary>Resolved credentials handle.</summary>
    public required NatsConnectionCredentials Credentials { get; init; }
}

/// <summary>Resolved TLS material. Immutable value object; all fields final at construction.</summary>
internal sealed record NatsConnectionTls
{
    /// <summary>TLS transport mode.</summary>
    public required NatsConnectionTlsMode Mode { get; init; }

    /// <summary>CA certificate file path.</summary>
    public string? CaFile { get; init; }

    /// <summary>Client certificate file path (mTLS).</summary>
    public string? CertFile { get; init; }

    /// <summary>Client private key file path (mTLS).</summary>
    public string? KeyFile { get; init; }

    /// <summary>Private key password (redacted by the config redactor).</summary>
    public string? KeyPassword { get; init; }
}

/// <summary>TLS transport mode. Descriptor-local; not shared with options layer.</summary>
internal enum NatsConnectionTlsMode
{
    /// <summary>No TLS (loopback-only — enforced at Phase 1 by the options validator).</summary>
    None,

    /// <summary>TLS required; connection fails if the server does not negotiate TLS.</summary>
    Required,
}

/// <summary>Resolved credentials. Immutable value object; all fields final at construction.</summary>
internal sealed record NatsConnectionCredentials
{
    /// <summary>Authentication mode.</summary>
    public required NatsConnectionCredentialsMode Mode { get; init; }

    /// <summary>Username (UsernamePassword mode).</summary>
    public string? Username { get; init; }

    /// <summary>Password (UsernamePassword mode); redacted by the config redactor.</summary>
    public string? Password { get; init; }

    /// <summary><c>.creds</c> file path (CredentialsFile mode).</summary>
    public string? CredentialsFile { get; init; }

    /// <summary>Nkey public id (Nkey mode).</summary>
    public string? Nkey { get; init; }

    /// <summary>Nkey seed material (Nkey / JwtAndSeed modes); redacted by the config redactor.</summary>
    public string? NkeySeed { get; init; }

    /// <summary>JWT token (JwtAndSeed mode); redacted by the config redactor.</summary>
    public string? Jwt { get; init; }
}

/// <summary>Authentication mode. Descriptor-local; not shared with options layer.</summary>
internal enum NatsConnectionCredentialsMode
{
    /// <summary>No authentication.</summary>
    None,

    /// <summary>Username + Password.</summary>
    UsernamePassword,

    /// <summary>NATS credentials file.</summary>
    CredentialsFile,

    /// <summary>Nkey public id + seed.</summary>
    Nkey,

    /// <summary>JWT + Nkey seed.</summary>
    JwtAndSeed,
}
