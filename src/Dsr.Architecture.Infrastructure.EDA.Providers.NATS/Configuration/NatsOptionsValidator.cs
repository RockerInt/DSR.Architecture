using System.Diagnostics.CodeAnalysis;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;

/// <summary>
/// Static validator applied at <c>AddOptions&lt;NatsOptions&gt;.ValidateOnStart</c>.
/// This is Phase 1 of the three-phase startup: a pure predicate over
/// <see cref="NatsOptions"/>. No connections opened. No registry reads.
/// The capability model and subject-rule contract are NOT consulted — Phase 1
/// precedes both, by design (Macro Plan vNext+3 §3.Startup).
/// </summary>
/// <remarks>
/// Returns a single diagnostic identifying the field path and reason on the
/// first failure. Failure ordering is stable: root fields → JetStream → DLQ →
/// subject → security. Callers wire this into
/// <c>IValidateOptions&lt;NatsOptions&gt;</c> so misconfiguration fails at
/// <c>ValidateOnStart</c> and cannot reach Phase 2.
/// </remarks>
internal static class NatsOptionsValidator
{
    /// <summary>Permitted NATS connection URL schemes.</summary>
    private static readonly HashSet<string> PermittedSchemes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "nats",
            "tls",
            "ws",
            "wss",
        };

    private static readonly HashSet<string> LoopbackHosts =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "localhost",
            "127.0.0.1",
            "::1",
            "[::1]",
        };

    /// <summary>Returns <c>true</c> when <paramref name="options"/> is valid; otherwise sets <paramref name="error"/> to a descriptive message.</summary>
    internal static bool Validate(NatsOptions options, [NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(options);

        // ── Root ─────────────────────────────────────────────────────────
        if (string.IsNullOrWhiteSpace(options.BusName))
        {
            error = "NATS options: BusName is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(options.Servers))
        {
            error = "NATS options: Servers is required.";
            return false;
        }

        if (!TryValidateServers(options.Servers, out error))
        {
            return false;
        }

        if (options.ConnectionTimeout <= TimeSpan.Zero)
        {
            error = "NATS options: ConnectionTimeout must be > 0.";
            return false;
        }

        if (options.ReconnectWait < TimeSpan.Zero)
        {
            error = "NATS options: ReconnectWait must be >= 0.";
            return false;
        }

        if (options.MaxReconnects < -1)
        {
            error = "NATS options: MaxReconnects must be >= -1 (-1 denotes unbounded).";
            return false;
        }

        if (options.RequestTimeout <= TimeSpan.Zero)
        {
            error = "NATS options: RequestTimeout must be > 0.";
            return false;
        }

        if (options.PollTimeout <= TimeSpan.Zero)
        {
            error = "NATS options: PollTimeout must be > 0.";
            return false;
        }

        // ── JetStream ────────────────────────────────────────────────────
        // Always validated. The JetStream registration path will consume these
        // values; the core-NATS registration path ignores them at Phase 2 but
        // the shape must still be coherent at Phase 1.
        if (string.IsNullOrWhiteSpace(options.JetStream.DurableNamePrefix))
        {
            error = "NATS options: JetStream.DurableNamePrefix is required.";
            return false;
        }

        if (options.JetStream.AckWait <= TimeSpan.Zero)
        {
            error = "NATS options: JetStream.AckWait must be > 0.";
            return false;
        }

        if (options.JetStream.MaxDeliver <= 0)
        {
            error = "NATS options: JetStream.MaxDeliver must be > 0.";
            return false;
        }

        if (options.JetStream.PublishAckTimeout <= TimeSpan.Zero)
        {
            error = "NATS options: JetStream.PublishAckTimeout must be > 0.";
            return false;
        }

        // ── Dead-letter ──────────────────────────────────────────────────
        if (options.DeadLetter.NamingMode == DeadLetterNamingMode.FixedPrefix &&
            string.IsNullOrWhiteSpace(options.DeadLetter.FixedPrefix))
        {
            error = "NATS options: DeadLetter.FixedPrefix is required when NamingMode is FixedPrefix.";
            return false;
        }

        // ── Subject-rule tunables ────────────────────────────────────────
        // Rule DEFINITIONS are not configurable — enforced by NatsSubjectRuleSet.
        // Only tunables (MaxTokenDepth, AsciiOnly) land here; bool needs no range check.
        if (options.Subject.MaxTokenDepth <= 0)
        {
            error = "NATS options: Subject.MaxTokenDepth must be > 0.";
            return false;
        }

        // ── Security ─────────────────────────────────────────────────────
        if (options.Security.TlsMode == NatsTlsMode.None &&
            !AllHostsAreLoopback(options.Servers))
        {
            error = "NATS options: TlsMode = None is only permitted against loopback servers.";
            return false;
        }

        // mTLS cert + key must be paired.
        var hasCert = !string.IsNullOrWhiteSpace(options.Security.CertFile);
        var hasKey = !string.IsNullOrWhiteSpace(options.Security.KeyFile);
        if (hasCert != hasKey)
        {
            error = "NATS options: Security.CertFile and Security.KeyFile must be supplied together for mTLS.";
            return false;
        }

        if (!TryValidateCredentials(options.Security, out error))
        {
            return false;
        }

        error = null;
        return true;
    }

    private static bool TryValidateServers(string servers, [NotNullWhen(false)] out string? error)
    {
        var parts = servers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            error = "NATS options: Servers must contain at least one URL.";
            return false;
        }

        foreach (var part in parts)
        {
            if (!Uri.TryCreate(part, UriKind.Absolute, out var uri))
            {
                error = $"NATS options: Servers entry '{part}' is not a valid absolute URL.";
                return false;
            }

            if (!PermittedSchemes.Contains(uri.Scheme))
            {
                error = $"NATS options: Servers entry '{part}' uses unsupported scheme '{uri.Scheme}'. Permitted: nats, tls, ws, wss.";
                return false;
            }

            if (string.IsNullOrEmpty(uri.Host))
            {
                error = $"NATS options: Servers entry '{part}' is missing a host.";
                return false;
            }
        }

        error = null;
        return true;
    }

    private static bool TryValidateCredentials(NatsSecurity security, [NotNullWhen(false)] out string? error)
    {
        switch (security.CredentialsMode)
        {
            case NatsCredentialsMode.None:
                break;

            case NatsCredentialsMode.UsernamePassword:
                if (string.IsNullOrWhiteSpace(security.Username) ||
                    string.IsNullOrWhiteSpace(security.Password))
                {
                    error = "NATS options: Security.Username and Security.Password are required when CredentialsMode is UsernamePassword.";
                    return false;
                }
                break;

            case NatsCredentialsMode.CredentialsFile:
                if (string.IsNullOrWhiteSpace(security.CredentialsFile))
                {
                    error = "NATS options: Security.CredentialsFile is required when CredentialsMode is CredentialsFile.";
                    return false;
                }
                break;

            case NatsCredentialsMode.Nkey:
                if (string.IsNullOrWhiteSpace(security.Nkey) ||
                    string.IsNullOrWhiteSpace(security.NkeySeed))
                {
                    error = "NATS options: Security.Nkey and Security.NkeySeed are required when CredentialsMode is Nkey.";
                    return false;
                }
                break;

            case NatsCredentialsMode.JwtAndSeed:
                if (string.IsNullOrWhiteSpace(security.Jwt) ||
                    string.IsNullOrWhiteSpace(security.NkeySeed))
                {
                    error = "NATS options: Security.Jwt and Security.NkeySeed are required when CredentialsMode is JwtAndSeed.";
                    return false;
                }
                break;

            default:
                error = $"NATS options: Security.CredentialsMode has unsupported value '{security.CredentialsMode}'.";
                return false;
        }

        error = null;
        return true;
    }

    private static bool AllHostsAreLoopback(string servers)
    {
        var parts = servers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;

        foreach (var part in parts)
        {
            if (!Uri.TryCreate(part, UriKind.Absolute, out var uri)) return false;
            if (!LoopbackHosts.Contains(uri.Host)) return false;
        }
        return true;
    }
}
