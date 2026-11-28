namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Verification;

/// <summary>
/// Configuration for the continuous verification background service.
/// Register via <c>AddPersistenceVerification(opt => ...)</c>.
/// </summary>
public sealed class PersistenceVerificationOptions
{
    /// <summary>
    /// Enables the cache efficiency verifier (VERIFY-004).
    /// Monitors hit ratio, eviction rate, and shape explosion.
    /// Default: true.
    /// </summary>
    public bool EnableCacheValidator { get; set; } = true;

    /// <summary>
    /// How often the cache efficiency verifier runs.
    /// Default: 5 minutes.
    /// </summary>
    public TimeSpan CacheValidatorInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Minimum acceptable cache hit ratio (0.0–1.0).
    /// An alert is emitted when the ratio falls below this value for <see cref="CacheHitRatioAlertWindow"/>.
    /// Default: 0.60.
    /// </summary>
    public double MinimumCacheHitRatio { get; set; } = 0.60;

    /// <summary>
    /// How long the hit ratio must stay below <see cref="MinimumCacheHitRatio"/> before an alert fires.
    /// Default: 15 minutes.
    /// </summary>
    public TimeSpan CacheHitRatioAlertWindow { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Maximum acceptable eviction rate as a fraction of cache size per minute (0.0–1.0).
    /// Default: 0.05 (5 %).
    /// </summary>
    public double MaxEvictionRatePerMinute { get; set; } = 0.05;
}
