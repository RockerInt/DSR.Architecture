using System.Diagnostics.CodeAnalysis;
using Confluent.Kafka;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Configuration;

/// <summary>
/// Static validator applied at <c>AddOptions&lt;KafkaOptions&gt;.ValidateOnStart</c>.
/// Enforces the §2.5 rejection list so misconfiguration surfaces at startup,
/// not in the hot path.
/// </summary>
internal static class KafkaOptionsValidator
{
    /// <summary>Forbidden librdkafka keys — overriding any of these breaks the provider's safety model.</summary>
    internal static readonly IReadOnlySet<string> ForbiddenAdditionalPropertyKeys =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "enable.auto.commit",
            "enable.auto.offset.store",
            "allow.auto.create.topics",
            "enable.idempotence",
            "acks",
        };

    private static readonly IReadOnlySet<string> LoopbackHosts =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "localhost",
            "127.0.0.1",
            "::1",
            "[::1]",
        };

    /// <summary>Returns <c>true</c> when <paramref name="options"/> is valid; otherwise sets <paramref name="error"/> to a descriptive message.</summary>
    internal static bool Validate(KafkaOptions options, [NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.BootstrapServers))
        {
            error = "Kafka options: BootstrapServers is required.";
            return false;
        }

        if (options.Security.Protocol == SecurityProtocol.Plaintext &&
            !AllHostsAreLoopback(options.BootstrapServers))
        {
            error = "Kafka options: Plaintext is only permitted against loopback hosts.";
            return false;
        }

        if (options.SessionTimeoutMs <= 0)
        {
            error = "Kafka options: SessionTimeoutMs must be > 0.";
            return false;
        }

        if (options.MaxPollIntervalMs < 2 * options.SessionTimeoutMs)
        {
            error = "Kafka options: MaxPollIntervalMs must be >= 2 × SessionTimeoutMs.";
            return false;
        }

        if (options.CommitMode == CommitMode.Periodic &&
            options.PeriodicCommitInterval <= TimeSpan.Zero)
        {
            error = "Kafka options: PeriodicCommitInterval must be > 0 when CommitMode is Periodic.";
            return false;
        }

        if (options.PollTimeout <= TimeSpan.Zero)
        {
            error = "Kafka options: PollTimeout must be > 0.";
            return false;
        }

        if (options.ProducerFlushTimeout < TimeSpan.Zero)
        {
            error = "Kafka options: ProducerFlushTimeout must be >= 0.";
            return false;
        }

        if (options.RetryBackoff < TimeSpan.Zero)
        {
            error = "Kafka options: RetryBackoff must be >= 0.";
            return false;
        }

        foreach (var key in options.AdditionalProperties.Keys)
        {
            if (ForbiddenAdditionalPropertyKeys.Contains(key))
            {
                error = $"Kafka options: AdditionalProperties key '{key}' overrides a forced invariant.";
                return false;
            }
        }

        if (RequiresSasl(options.Security.Protocol) && options.Security.SaslMechanism is null)
        {
            error = $"Kafka options: Security.SaslMechanism is required for protocol {options.Security.Protocol}.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(options.GroupIdPrefix))
        {
            error = "Kafka options: GroupIdPrefix is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(options.BusName))
        {
            error = "Kafka options: BusName is required.";
            return false;
        }

        error = null;
        return true;
    }

    private static bool RequiresSasl(SecurityProtocol protocol) =>
        protocol == SecurityProtocol.SaslPlaintext ||
        protocol == SecurityProtocol.SaslSsl;

    private static bool AllHostsAreLoopback(string bootstrapServers)
    {
        var parts = bootstrapServers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;

        foreach (var part in parts)
        {
            var host = ExtractHost(part);
            if (!LoopbackHosts.Contains(host)) return false;
        }
        return true;
    }

    private static string ExtractHost(string hostPort)
    {
        // Supports "host:port" and IPv6 "[::1]:9092".
        if (hostPort.StartsWith('['))
        {
            var close = hostPort.IndexOf(']');
            return close > 0 ? hostPort.Substring(1, close - 1) : hostPort;
        }

        var colon = hostPort.IndexOf(':');
        return colon > 0 ? hostPort[..colon] : hostPort;
    }
}
