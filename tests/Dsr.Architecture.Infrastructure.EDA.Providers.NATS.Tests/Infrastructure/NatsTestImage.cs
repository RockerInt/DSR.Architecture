namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Infrastructure;

/// <summary>
/// The single NATS broker image used by every NATS Testcontainers test. CI
/// pre-pulls the image by reading the <c>Reference</c> declaration below as
/// text, so keep it on one line in the form <c>internal const string Reference = "...";</c>.
/// Pinned digest for later checks: sha256:00e8be05...
/// </summary>
internal static class NatsTestImage
{
    internal const string Reference = "nats:2.9.25";
}
