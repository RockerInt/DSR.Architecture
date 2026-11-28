// Dsr.Architecture.Infrastructure.Caching/Abstractions/CacheVersionOptions.cs
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Configuration options for cache version provider.
/// </summary>
public class CacheVersionOptions
{
    /// <summary>
    /// Version source strategy.
    /// </summary>
    public VersionSource Source { get; set; } = VersionSource.AssemblyVersion;

    /// <summary>
    /// Manual version override (used when Source = Manual).
    /// </summary>
    public string? ManualVersion { get; set; }

    /// <summary>
    /// Custom version format string.
    /// </summary>
    public string? VersionFormat { get; set; }

    /// <summary>
    /// Store version in Redis for distributed consistency.
    /// </summary>
    public bool UseDistributedVersion { get; set; }

    /// <summary>
    /// Redis key for distributed version storage.
    /// </summary>
    public string DistributedVersionKey { get; set; } = "cache:version:global";

    /// <summary>
    /// Prefix for all cache keys.
    /// </summary>
    public string KeyPrefix { get; set; } = "dsr:cache";

    /// <summary>
    /// Separator between version and key parts.
    /// </summary>
    public string KeySeparator { get; set; } = ":";
}

/// <summary>
/// Defines the source for cache versioning.
/// </summary>
public enum VersionSource
{
    /// <summary>
    /// Use the assembly version of the application.
    /// </summary>
    AssemblyVersion,

    /// <summary>
    /// Use the app version from configuration.
    /// </summary>
    AppVersion,

    /// <summary>
    /// Use a manually specified version.
    /// </summary>
    Manual,

    /// <summary>
    /// Use the Git commit hash (if available).
    /// </summary>
    GitCommitHash,

    /// <summary>
    /// Use an environment variable for versioning.
    /// </summary>
    EnvironmentVariable
}
