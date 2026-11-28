using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Configuration;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Telemetry;

/// <summary>
/// Builds a log-safe view of <see cref="KafkaOptions"/> for diagnostic
/// emission. Replaces SASL passwords, SSL key passwords, and any
/// <c>AdditionalProperties</c> entry whose key looks like a secret with the
/// literal token <c>"***"</c>. Preserves enough context for operators to
/// identify misconfiguration without leaking credentials.
/// </summary>
internal static class KafkaConfigRedactor
{
    private const string RedactedToken = "***";

    private static readonly string[] SecretKeySuffixes =
    {
        "password", "secret", "token", "key", "credential",
    };

    /// <summary>Returns a dictionary view of <paramref name="options"/> with all secret fields redacted.</summary>
    public static IReadOnlyDictionary<string, string?> Redact(KafkaOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var dict = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["BusName"] = options.BusName,
            ["BootstrapServers"] = options.BootstrapServers,
            ["GroupIdPrefix"] = options.GroupIdPrefix,
            ["ClientId"] = options.ClientId,
            ["AutoOffsetReset"] = options.AutoOffsetReset.ToString(),
            ["SessionTimeoutMs"] = options.SessionTimeoutMs.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["MaxPollIntervalMs"] = options.MaxPollIntervalMs.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["PollTimeout"] = options.PollTimeout.ToString(),
            ["CommitMode"] = options.CommitMode.ToString(),
            ["PeriodicCommitInterval"] = options.PeriodicCommitInterval.ToString(),
            ["RetryBackoff"] = options.RetryBackoff.ToString(),
            ["Acks"] = options.Acks.ToString(),
            ["EnableIdempotence"] = options.EnableIdempotence.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["LingerMs"] = options.LingerMs.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Compression"] = options.Compression.ToString(),
            ["ProducerFlushTimeout"] = options.ProducerFlushTimeout.ToString(),
            ["DeadLetterTopic"] = options.DeadLetterTopic,
            ["Partitioning"] = options.Partitioning.ToString(),

            // Security — credentials redacted; protocol + mechanism + usernames + cert paths are not secret.
            ["Security.Protocol"] = options.Security.Protocol.ToString(),
            ["Security.SaslMechanism"] = options.Security.SaslMechanism?.ToString(),
            ["Security.SaslUsername"] = options.Security.SaslUsername,
            ["Security.SaslPassword"] = IsPresent(options.Security.SaslPassword) ? RedactedToken : null,
            ["Security.SslCaLocation"] = options.Security.SslCaLocation,
            ["Security.SslCertificateLocation"] = options.Security.SslCertificateLocation,
            ["Security.SslKeyLocation"] = options.Security.SslKeyLocation,
            ["Security.SslKeyPassword"] = IsPresent(options.Security.SslKeyPassword) ? RedactedToken : null,
        };

        foreach (var kvp in options.AdditionalProperties)
        {
            dict[$"AdditionalProperties[{kvp.Key}]"] = LooksSecret(kvp.Key) ? RedactedToken : kvp.Value;
        }

        return dict;
    }

    private static bool IsPresent(string? s) => !string.IsNullOrEmpty(s);

    private static bool LooksSecret(string key)
    {
        foreach (var suffix in SecretKeySuffixes)
        {
            if (key.Contains(suffix, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
