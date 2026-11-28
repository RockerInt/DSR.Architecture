using System.Text;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Routing;

/// <summary>
/// Single-method strategy translating <see cref="EnvelopeHeaders"/> into a
/// wire-ready Kafka partition key. Rule order (§2.4 of <c>KafkaPlan2.md</c>):
/// <list type="number">
///   <item><description><see cref="EnvelopeHeaders.PartitionKey"/> if non-empty.</description></item>
///   <item><description>else <see cref="EnvelopeHeaders.Subject"/> if non-empty.</description></item>
///   <item><description>else <c>null</c> — the driver's sticky/round-robin partitioner decides.</description></item>
/// </list>
/// The strategy NEVER hashes the payload. The source of ordering is declared
/// explicitly by the publisher; silent changes would break consumer ordering
/// across versions.
/// </summary>
internal static class KafkaPartitionStrategy
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <summary>Returns UTF-8 bytes for the selected key, or <c>null</c> to delegate to the driver partitioner.</summary>
    public static byte[]? Resolve(EnvelopeHeaders headers)
    {
        if (headers is null) return null;

        if (!string.IsNullOrEmpty(headers.PartitionKey))
            return Utf8.GetBytes(headers.PartitionKey);

        if (!string.IsNullOrEmpty(headers.Subject))
            return Utf8.GetBytes(headers.Subject);

        return null;
    }
}
