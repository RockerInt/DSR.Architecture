using System.Diagnostics;

namespace Dsr.Architecture.Infrastructure.EDA.Telemetry;

/// <summary>
/// Single canonical <see cref="ActivitySource"/> for EDA spans. Providers
/// and custom middleware MUST emit on this source; OTEL listeners subscribe
/// by <see cref="Name"/>.
/// </summary>
public static class EdaActivitySource
{
    /// <summary>Stable name registered with OTEL listeners.</summary>
    public const string Name = "Dsr.Architecture.Infrastructure.EDA";

    /// <summary>Source version, advanced with the EDA core package version.</summary>
    public const string Version = "1.0.0";

    /// <summary>The shared <see cref="ActivitySource"/> instance.</summary>
    public static readonly ActivitySource Source = new(Name, Version);
}
