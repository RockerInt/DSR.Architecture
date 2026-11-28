// Dsr.Architecture.Infrastructure.Caching/Abstractions/ICacheVersionProvider.cs
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Provides cache key versioning for safe deployments.
/// Every key includes a version prefix to handle stale cache after deployments.
/// </summary>
public interface ICacheVersionProvider
{
    /// <summary>
    /// Gets the current cache version.
    /// </summary>
    string CurrentVersion { get; }

    /// <summary>
    /// Gets the version for a specific cache profile.
    /// </summary>
    /// <param name="profileName">The name of the cache profile.</param>
    /// <returns>The version string for the specified profile.</returns>
    string GetVersionForProfile(string profileName);

    /// <summary>
    /// Bumps the global cache version (useful after deployments).
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task BumpVersionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Bumps the version for a specific profile.
    /// </summary>
    /// <param name="profileName">The name of the cache profile.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task BumpProfileVersionAsync(string profileName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Prepends version to a cache key.
    /// </summary>
    /// <param name="key">The cache key to version.</param>
    /// <returns>The versioned cache key.</returns>
    string VersionKey(string key);

    /// <summary>
    /// Prepends version to a pattern for invalidation.
    /// </summary>
    /// <param name="pattern">The pattern to version.</param>
    /// <returns>The versioned pattern.</returns>
    string VersionPattern(string pattern);
}
