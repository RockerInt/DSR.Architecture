using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Telemetry;

/// <summary>
/// Pure transformation from a <see cref="NatsConnectionDescriptor"/> to a
/// log- / telemetry-safe snapshot. Preserves observability value
/// (endpoints, timings, modes) and eliminates secret material
/// (passwords, JWT, NKey seeds, key material).
/// </summary>
/// <remarks>
/// <para>
/// Contract (Step 15):
/// <list type="bullet">
///   <item><description>Returns a brand-new <see cref="RedactedDescriptor"/> DTO; never the descriptor, never a mutated instance.</description></item>
///   <item><description>No logging, no DI, no external calls, no lazy evaluation.</description></item>
///   <item><description>No mutation of the input.</description></item>
///   <item><description>Deterministic: same input → structurally equal output.</description></item>
/// </list>
/// </para>
/// <para>
/// Redaction policy:
/// <list type="bullet">
///   <item><description><b>Redacted</b> — <c>Tls.KeyFile</c>, <c>Tls.KeyPassword</c>, <c>Credentials.Password</c>, <c>Credentials.Nkey</c>, <c>Credentials.NkeySeed</c>, <c>Credentials.Jwt</c>.</description></item>
///   <item><description><b>Preserved</b> — endpoints, client name, timeouts, reconnect policy, TLS mode, <c>Tls.CaFile</c>, <c>Tls.CertFile</c>, credentials mode, username, credentials-file path.</description></item>
/// </list>
/// A <see langword="null"/> secret field remains <see langword="null"/> in
/// the redacted output — distinguishing "not configured" from "configured
/// and hidden". A non-null secret field is replaced by the marker string
/// <see cref="RedactedMarker"/>.
/// </para>
/// </remarks>
internal static class NatsConfigRedactor
{
    /// <summary>Marker string used in place of redacted secret values.</summary>
    public const string RedactedMarker = "***";

    /// <summary>
    /// Produces a log-safe snapshot of <paramref name="descriptor"/>.
    /// The returned value is always a fresh <see cref="RedactedDescriptor"/>
    /// instance; the descriptor and its sub-records are never returned or
    /// mutated.
    /// </summary>
    public static object Redact(NatsConnectionDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        return new RedactedDescriptor(
            Endpoints: descriptor.Endpoints,
            ClientName: descriptor.ClientName,
            ConnectionTimeout: descriptor.ConnectionTimeout,
            ReconnectWait: descriptor.ReconnectWait,
            MaxReconnects: descriptor.MaxReconnects,
            RequestTimeout: descriptor.RequestTimeout,
            Tls: new RedactedTls(
                Mode: descriptor.Tls.Mode,
                CaFile: descriptor.Tls.CaFile,
                CertFile: descriptor.Tls.CertFile,
                KeyFile: RedactIfPresent(descriptor.Tls.KeyFile),
                KeyPassword: RedactIfPresent(descriptor.Tls.KeyPassword)),
            Credentials: new RedactedCredentials(
                Mode: descriptor.Credentials.Mode,
                Username: descriptor.Credentials.Username,
                Password: RedactIfPresent(descriptor.Credentials.Password),
                CredentialsFile: descriptor.Credentials.CredentialsFile,
                Nkey: RedactIfPresent(descriptor.Credentials.Nkey),
                NkeySeed: RedactIfPresent(descriptor.Credentials.NkeySeed),
                Jwt: RedactIfPresent(descriptor.Credentials.Jwt)));
    }

    private static string? RedactIfPresent(string? value) =>
        value is null ? null : RedactedMarker;

    /// <summary>Log-safe snapshot of <see cref="NatsConnectionDescriptor"/>.</summary>
    public sealed record RedactedDescriptor(
        IReadOnlyList<string> Endpoints,
        string? ClientName,
        TimeSpan ConnectionTimeout,
        TimeSpan ReconnectWait,
        int MaxReconnects,
        TimeSpan RequestTimeout,
        RedactedTls Tls,
        RedactedCredentials Credentials);

    /// <summary>Log-safe snapshot of <see cref="NatsConnectionTls"/>.</summary>
    public sealed record RedactedTls(
        NatsConnectionTlsMode Mode,
        string? CaFile,
        string? CertFile,
        string? KeyFile,
        string? KeyPassword);

    /// <summary>Log-safe snapshot of <see cref="NatsConnectionCredentials"/>.</summary>
    public sealed record RedactedCredentials(
        NatsConnectionCredentialsMode Mode,
        string? Username,
        string? Password,
        string? CredentialsFile,
        string? Nkey,
        string? NkeySeed,
        string? Jwt);
}
