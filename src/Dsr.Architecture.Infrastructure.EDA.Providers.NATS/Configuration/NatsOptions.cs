namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;

/// <summary>
/// NATS transport provider options. Strongly-typed POCO configuration consumed
/// exclusively by startup components (validator, capability resolver, binding
/// materializer). No hot-path component under <c>Bus/</c>, <c>Subscriptions/</c>,
/// or <c>Connection/</c> may reference this type — runtime behavior originates
/// solely from <c>NatsTransportBindings</c> and <c>NatsConnectionDescriptor</c>.
/// </summary>
/// <remarks>
/// <para>
/// Provider-local by design. Exposes no <c>NATS.Net</c> client types —
/// translation to client types is performed inside the binding materializer at
/// Phase 2, not here. This keeps <c>EDA.Abstractions</c> and <c>EDA</c> core
/// free of provider concepts (Cardinal Rule C.2).
/// </para>
/// <para>
/// Transport mode (core NATS vs JetStream) is NOT a field on this type.
/// Per the Macro Plan, mode is bound at DI registration (one extension call
/// per transport mode) and fixed for the execution lifetime. <see cref="JetStream"/>
/// options are populated only when the JetStream registration path is used;
/// the validator ignores them otherwise.
/// </para>
/// <para>
/// DLQ strategy on this type is a <em>selection</em>, not a behavioral
/// definition. The DLQ contract is anchored in EDA core semantics and validated
/// against the Kafka reference implementation as the current conformance
/// baseline; this provider supplies only a subject-based mapping.
/// </para>
/// </remarks>
public sealed class NatsOptions
{
    /// <summary>
    /// Logical bus this provider serves. Overwritten by the transport builder
    /// from <c>IEdaBuilder.BusName</c>.
    /// </summary>
    public string BusName { get; set; } = "default";

    /// <summary>
    /// Comma-separated NATS server URLs (e.g. <c>"nats://host-1:4222,nats://host-2:4222"</c>).
    /// Required.
    /// </summary>
    public string Servers { get; set; } = "";

    /// <summary>
    /// Optional client name surfaced in server monitoring endpoints and in the
    /// <c>messaging.nats.client_name</c> span tag.
    /// </summary>
    public string? ClientName { get; set; }

    /// <summary>
    /// Initial connect timeout. Applied once at Phase 3 infrastructure validation
    /// and again by the runtime connection manager on reconnect attempts.
    /// </summary>
    public TimeSpan ConnectionTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Base wait between reconnect attempts. Used as input to the
    /// descriptor's resolved reconnect policy at Phase 2; the runtime manager
    /// consumes only the resolved policy, never this value directly.
    /// </summary>
    public TimeSpan ReconnectWait { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Maximum reconnect attempts; <c>-1</c> means unbounded (default).
    /// </summary>
    public int MaxReconnects { get; set; } = -1;

    /// <summary>
    /// Request-reply timeout for core NATS publish operations that await a
    /// flush/ack round-trip. Not used by JetStream publish (see
    /// <see cref="NatsJetStreamOptions.PublishAckTimeout"/>).
    /// </summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Consumer-side poll timeout per iteration. Controls host responsiveness
    /// to shutdown; lower values increase CPU usage on idle subscriptions.
    /// </summary>
    public TimeSpan PollTimeout { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// JetStream-specific options. Populated only when the JetStream DI
    /// registration path is used; ignored by the core NATS registration.
    /// </summary>
    public NatsJetStreamOptions JetStream { get; set; } = new();

    /// <summary>Dead-letter strategy selection (subject-based mapping).</summary>
    public NatsDeadLetterOptions DeadLetter { get; set; } = new();

    /// <summary>Subject-rule tunables (single authoritative ruleset at runtime).</summary>
    public NatsSubjectOptions Subject { get; set; } = new();

    /// <summary>Transport security configuration.</summary>
    public NatsSecurity Security { get; set; } = new();
}

/// <summary>
/// JetStream-specific options. Applied only when transport mode is JetStream
/// (bound at DI registration). Infrastructure assertion is discovery-only by
/// default; stream creation requires explicit opt-in via
/// <see cref="AssertMode"/> = <see cref="JetStreamAssertMode.AssertConfig"/>.
/// </summary>
public sealed class NatsJetStreamOptions
{
    /// <summary>
    /// Controls Phase 3 behavior. <see cref="JetStreamAssertMode.DiscoverOnly"/>
    /// reads stream and consumer state read-only and fails startup on mismatch.
    /// <see cref="JetStreamAssertMode.AssertConfig"/> additionally compares
    /// declared configuration against asserted state and fails startup on
    /// divergence. Neither mode creates streams.
    /// </summary>
    public JetStreamAssertMode AssertMode { get; set; } = JetStreamAssertMode.DiscoverOnly;

    /// <summary>
    /// Durable-consumer name prefix; final durable name is
    /// <c>$"{DurableNamePrefix}.{BusName}.{mapping-id}"</c>.
    /// </summary>
    public string DurableNamePrefix { get; set; } = "dsr.eda";

    /// <summary>
    /// Server-driven ack-wait window before a JetStream message is
    /// redelivered. Surfaced as the <c>AckWait</c> on durable consumers.
    /// </summary>
    public TimeSpan AckWait { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Maximum delivery attempts before the server terminates the message.
    /// Beyond this count the provider emits to the DLQ subject per the
    /// cross-provider DLQ contract.
    /// </summary>
    public int MaxDeliver { get; set; } = 5;

    /// <summary>
    /// Timeout awaiting a publish-ack from the JetStream server. Distinct from
    /// <see cref="NatsOptions.RequestTimeout"/>, which governs core NATS.
    /// </summary>
    public TimeSpan PublishAckTimeout { get; set; } = TimeSpan.FromSeconds(10);
}

/// <summary>
/// Dead-letter strategy. Selects the naming mode for the subject to which
/// terminal-disposition messages are emitted. The DLQ <em>contract</em>
/// (triggering conditions, envelope preservation, observability attributes)
/// is owned by EDA core; this type selects only the provider-local naming
/// mapping.
/// </summary>
public sealed class NatsDeadLetterOptions
{
    /// <summary>Naming mode for the DLQ subject derived from the original subject.</summary>
    public DeadLetterNamingMode NamingMode { get; set; } = DeadLetterNamingMode.SubjectSuffix;

    /// <summary>
    /// Fixed prefix applied when <see cref="NamingMode"/> is
    /// <see cref="DeadLetterNamingMode.FixedPrefix"/>. Ignored otherwise.
    /// Resulting subject is <c>$"{FixedPrefix}.{original_subject}"</c>.
    /// </summary>
    public string? FixedPrefix { get; set; }
}

/// <summary>
/// Subject-rule tunables. Feeds the single authoritative subject-rule contract
/// (<c>NatsSubjectRuleSet</c>) consulted by both startup validation and
/// resolver invocation. Rule definitions themselves (no wildcards in publish,
/// reserved-character set, non-empty tokens) are not configurable — they are
/// part of the provider contract.
/// </summary>
public sealed class NatsSubjectOptions
{
    /// <summary>
    /// Hard ceiling on the number of dot-separated tokens in a subject.
    /// Default 16 matches common NATS deployment practice.
    /// </summary>
    public int MaxTokenDepth { get; set; } = 16;

    /// <summary>
    /// When <c>true</c> (default), subjects containing non-ASCII bytes are
    /// rejected by the ruleset. When <c>false</c>, non-ASCII is permitted
    /// subject to the remaining rules.
    /// </summary>
    public bool AsciiOnly { get; set; } = true;
}

/// <summary>
/// Transport security configuration. Credential fields are redacted by
/// <c>NatsConfigRedactor</c> before any log emission.
/// </summary>
public sealed class NatsSecurity
{
    /// <summary>TLS transport mode; <see cref="NatsTlsMode.None"/> only permitted against loopback servers.</summary>
    public NatsTlsMode TlsMode { get; set; } = NatsTlsMode.None;

    /// <summary>CA certificate file path.</summary>
    public string? CaFile { get; set; }

    /// <summary>Client certificate file path.</summary>
    public string? CertFile { get; set; }

    /// <summary>Client private key file path.</summary>
    public string? KeyFile { get; set; }

    /// <summary>Optional private key password; never logged.</summary>
    public string? KeyPassword { get; set; }

    /// <summary>Authentication mode. Populates exactly one credential set below.</summary>
    public NatsCredentialsMode CredentialsMode { get; set; } = NatsCredentialsMode.None;

    /// <summary>User name when <see cref="CredentialsMode"/> is <see cref="NatsCredentialsMode.UsernamePassword"/>.</summary>
    public string? Username { get; set; }

    /// <summary>Password when <see cref="CredentialsMode"/> is <see cref="NatsCredentialsMode.UsernamePassword"/>; never logged.</summary>
    public string? Password { get; set; }

    /// <summary><c>.creds</c> file path when <see cref="CredentialsMode"/> is <see cref="NatsCredentialsMode.CredentialsFile"/>.</summary>
    public string? CredentialsFile { get; set; }

    /// <summary>Nkey public id when <see cref="CredentialsMode"/> is <see cref="NatsCredentialsMode.Nkey"/>.</summary>
    public string? Nkey { get; set; }

    /// <summary>Nkey seed material when <see cref="CredentialsMode"/> is <see cref="NatsCredentialsMode.Nkey"/> or <see cref="NatsCredentialsMode.JwtAndSeed"/>; never logged.</summary>
    public string? NkeySeed { get; set; }

    /// <summary>JWT token when <see cref="CredentialsMode"/> is <see cref="NatsCredentialsMode.JwtAndSeed"/>; never logged.</summary>
    public string? Jwt { get; set; }
}

/// <summary>Phase 3 assertion behavior for JetStream streams and consumers.</summary>
public enum JetStreamAssertMode
{
    /// <summary>Read-only discovery. Streams and consumers must already exist; mismatch fails startup. No creation. Default.</summary>
    DiscoverOnly,

    /// <summary>Read-only assertion. Declared configuration is compared against asserted state; divergence fails startup. No creation.</summary>
    AssertConfig,
}

/// <summary>Naming mode for the DLQ subject derived from the original subject.</summary>
public enum DeadLetterNamingMode
{
    /// <summary>DLQ subject is <c>"{original_subject}.DLQ"</c>. Default.</summary>
    SubjectSuffix,

    /// <summary>DLQ subject is <c>"{FixedPrefix}.{original_subject}"</c>. Requires <see cref="NatsDeadLetterOptions.FixedPrefix"/>.</summary>
    FixedPrefix,
}

/// <summary>Transport security mode for NATS connections.</summary>
public enum NatsTlsMode
{
    /// <summary>No TLS. Only permitted against loopback servers; rejected by the validator for non-loopback endpoints.</summary>
    None,

    /// <summary>TLS required; connection fails if the server does not negotiate TLS.</summary>
    Required,
}

/// <summary>Authentication mode for the NATS connection.</summary>
public enum NatsCredentialsMode
{
    /// <summary>No authentication.</summary>
    None,

    /// <summary>Username and password supplied on <see cref="NatsSecurity"/>.</summary>
    UsernamePassword,

    /// <summary>NATS credentials file (<c>.creds</c>) path supplied on <see cref="NatsSecurity"/>.</summary>
    CredentialsFile,

    /// <summary>Nkey public id plus seed supplied on <see cref="NatsSecurity"/>.</summary>
    Nkey,

    /// <summary>JWT plus Nkey seed supplied on <see cref="NatsSecurity"/>.</summary>
    JwtAndSeed,
}
