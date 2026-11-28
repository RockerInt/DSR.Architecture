namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;

/// <summary>
/// Named-options support. The NATS builder holds a mutable <c>NatsOptions</c>
/// instance populated by the caller configurator; <see cref="CopyInto"/> deep-
/// copies that instance into the per-bus named-options instance produced by
/// <c>IOptionsMonitor&lt;NatsOptions&gt;</c>. Using direct assignment would
/// alias the configurator's instance across buses, and any later mutation on
/// the configurator surface would leak into a running Phase 2 snapshot.
/// </summary>
/// <remarks>
/// Pure transformation: no I/O, no time, no randomness, no DI container
/// access. Every nested sub-type (<c>NatsJetStreamOptions</c>,
/// <c>NatsDeadLetterOptions</c>, <c>NatsSubjectOptions</c>, <c>NatsSecurity</c>)
/// is reconstructed so that mutation of <paramref name="src"/> after the copy
/// cannot be observed through <paramref name="dst"/>.
/// </remarks>
internal static class NatsOptionsCloner
{
    /// <summary>Copies every field of <paramref name="src"/> into <paramref name="dst"/>; reconstructs every nested sub-type.</summary>
    internal static void CopyInto(NatsOptions src, NatsOptions dst)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(dst);

        // ── Root ─────────────────────────────────────────────────────────
        dst.BusName = src.BusName;
        dst.Servers = src.Servers;
        dst.ClientName = src.ClientName;
        dst.ConnectionTimeout = src.ConnectionTimeout;
        dst.ReconnectWait = src.ReconnectWait;
        dst.MaxReconnects = src.MaxReconnects;
        dst.RequestTimeout = src.RequestTimeout;
        dst.PollTimeout = src.PollTimeout;

        // ── JetStream ────────────────────────────────────────────────────
        dst.JetStream = new NatsJetStreamOptions
        {
            AssertMode = src.JetStream.AssertMode,
            DurableNamePrefix = src.JetStream.DurableNamePrefix,
            AckWait = src.JetStream.AckWait,
            MaxDeliver = src.JetStream.MaxDeliver,
            PublishAckTimeout = src.JetStream.PublishAckTimeout,
        };

        // ── Dead-letter ──────────────────────────────────────────────────
        dst.DeadLetter = new NatsDeadLetterOptions
        {
            NamingMode = src.DeadLetter.NamingMode,
            FixedPrefix = src.DeadLetter.FixedPrefix,
        };

        // ── Subject rules ────────────────────────────────────────────────
        dst.Subject = new NatsSubjectOptions
        {
            MaxTokenDepth = src.Subject.MaxTokenDepth,
            AsciiOnly = src.Subject.AsciiOnly,
        };

        // ── Security ─────────────────────────────────────────────────────
        dst.Security = new NatsSecurity
        {
            TlsMode = src.Security.TlsMode,
            CaFile = src.Security.CaFile,
            CertFile = src.Security.CertFile,
            KeyFile = src.Security.KeyFile,
            KeyPassword = src.Security.KeyPassword,
            CredentialsMode = src.Security.CredentialsMode,
            Username = src.Security.Username,
            Password = src.Security.Password,
            CredentialsFile = src.Security.CredentialsFile,
            Nkey = src.Security.Nkey,
            NkeySeed = src.Security.NkeySeed,
            Jwt = src.Security.Jwt,
        };
    }
}
