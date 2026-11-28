// Dsr.Architecture.Infrastructure.Caching/Core/CacheProfileManager.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace Dsr.Architecture.Infrastructure.Caching.Core;

/// <summary>
/// Manages cache profiles for reusable configuration.
/// Provides registration, retrieval, and removal of named cache profiles.
/// </summary>
public class CacheProfileManager : ICacheProfileManager
{
    private readonly ConcurrentDictionary<string, CacheProfile> _profiles = new();
    private readonly ILogger<CacheProfileManager>? _logger;

    public CacheProfileManager(ILogger<CacheProfileManager>? logger = null)
    {
        _logger = logger;
        RegisterBuiltInProfiles();
    }

    /// <inheritdoc />
    public CacheProfile? GetProfile(string name)
    {
        _profiles.TryGetValue(name, out var profile);
        return profile;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, CacheProfile> GetAllProfiles()
    {
        return new Dictionary<string, CacheProfile>(_profiles);
    }

    /// <inheritdoc />
    public void RegisterProfile(string name, CacheProfile profile)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentNullException(nameof(name), "Profile name cannot be null or empty");
        }

        if (profile == null)
        {
            throw new ArgumentNullException(nameof(profile), "Profile cannot be null");
        }

        _profiles[name] = profile;
        _logger?.LogDebug("Registered cache profile '{Profile}'", name);
    }

    /// <inheritdoc />
    public bool RemoveProfile(string name)
    {
        if (_profiles.TryRemove(name, out var removed))
        {
            _logger?.LogDebug("Removed cache profile '{Profile}'", name);
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public CacheProfile GetOrCreateProfile(string name)
    {
        return _profiles.GetOrAdd(name, _ => new CacheProfile
        {
            Name = name,
            AbsoluteExpiration = TimeSpan.FromMinutes(10),
            EnableL1 = true,
            EnableL2 = true
        });
    }

    private void RegisterBuiltInProfiles()
    {
        RegisterProfile(nameof(CacheProfiles.ShortLived), CacheProfiles.ShortLived);
        RegisterProfile(nameof(CacheProfiles.Aggressive), CacheProfiles.Aggressive);
        RegisterProfile(nameof(CacheProfiles.Analytics), CacheProfiles.Analytics);
        RegisterProfile(nameof(CacheProfiles.NoCache), CacheProfiles.NoCache);
        RegisterProfile(nameof(CacheProfiles.MemoryOnly), CacheProfiles.MemoryOnly);
        RegisterProfile(nameof(CacheProfiles.DistributedOnly), CacheProfiles.DistributedOnly);

        _logger?.LogDebug("Registered built-in cache profiles");
    }
}
