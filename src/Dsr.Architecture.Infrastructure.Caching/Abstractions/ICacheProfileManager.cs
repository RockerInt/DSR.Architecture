// Dsr.Architecture.Infrastructure.Caching/Abstractions/ICacheProfileManager.cs
namespace Dsr.Architecture.Infrastructure.Caching.Abstractions;

/// <summary>
/// Manages cache profiles for reusable configuration.
/// </summary>
public interface ICacheProfileManager
{
    /// <summary>
    /// Gets a profile by name.
    /// </summary>
    /// <param name="name">The name of the profile.</param>
    /// <returns>The cache profile if found; otherwise, null.</returns>
    CacheProfile? GetProfile(string name);

    /// <summary>
    /// Gets all registered profiles.
    /// </summary>
    /// <returns>A dictionary of profile names to profiles.</returns>
    IReadOnlyDictionary<string, CacheProfile> GetAllProfiles();

    /// <summary>
    /// Registers a profile.
    /// </summary>
    /// <param name="name">The name of the profile.</param>
    /// <param name="profile">The profile configuration.</param>
    void RegisterProfile(string name, CacheProfile profile);

    /// <summary>
    /// Removes a profile.
    /// </summary>
    /// <param name="name">The name of the profile to remove.</param>
    /// <returns>True if the profile was removed; otherwise, false.</returns>
    bool RemoveProfile(string name);

    /// <summary>
    /// Gets a profile by name or creates a default one if not found.
    /// </summary>
    /// <param name="name">The name of the profile.</param>
    /// <returns>The cache profile if found; otherwise, a new default profile.</returns>
    CacheProfile GetOrCreateProfile(string name);
}
