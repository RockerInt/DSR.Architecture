using System.Globalization;
// Dsr.Architecture.Infrastructure.Caching/Core/CacheVersionProvider.cs
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using System.Reflection;

namespace Dsr.Architecture.Infrastructure.Caching.Core;

/// <summary>
/// Provides cache key versioning for safe deployments.
/// Uses assembly version by default with support for distributed versioning.
/// </summary>
public class CacheVersionProvider : ICacheVersionProvider
{
    private readonly CacheVersionOptions _options;
    private readonly IDistributedCache? _distributedCache;
    private readonly ILogger<CacheVersionProvider>? _logger;
    private readonly string _assemblyVersion;
    private readonly ConcurrentDictionary<string, string> _profileVersions = new();
    private string _currentVersion;

    public CacheVersionProvider(
        IOptions<CacheVersionOptions> options,
        IDistributedCache? distributedCache = null,
        ILogger<CacheVersionProvider>? logger = null)
    {
        _options = options.Value;
        _distributedCache = distributedCache;
        _logger = logger;
        _assemblyVersion = GetAssemblyVersion();
        _currentVersion = GetInitialVersion();
    }

    /// <inheritdoc />
    public string CurrentVersion => _currentVersion;

    private string GetInitialVersion()
    {
        return _options.Source switch
        {
            VersionSource.AssemblyVersion => _assemblyVersion,
            VersionSource.AppVersion => GetAppVersion(),
            VersionSource.Manual => _options.ManualVersion ?? _assemblyVersion,
            VersionSource.GitCommitHash => GetGitCommitHash(),
            VersionSource.EnvironmentVariable => GetEnvironmentVersion(),
            _ => _assemblyVersion
        };
    }

    private static string GetAssemblyVersion()
    {
        var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var version = assembly.GetName().Version?.ToString() ?? "1.0.0";

        // Use only major.minor for versioning to avoid too frequent invalidations
        var parts = version.Split('.');
        return parts.Length >= 2 ? $"{parts[0]}.{parts[1]}" : version;
    }

    private string GetAppVersion()
    {
        return Environment.GetEnvironmentVariable("APP_VERSION")
            ?? Environment.GetEnvironmentVariable("DOTNET_APP_VERSION")
            ?? _assemblyVersion;
    }

    private string GetGitCommitHash()
    {
        var commitHash = Environment.GetEnvironmentVariable("GIT_COMMIT")
            ?? Environment.GetEnvironmentVariable("COMMIT_SHA")
            ?? Environment.GetEnvironmentVariable("GITHUB_SHA");

        return commitHash?[..Math.Min(7, commitHash.Length)] ?? _assemblyVersion;
    }

    private string GetEnvironmentVersion()
    {
        return Environment.GetEnvironmentVariable("CACHE_VERSION")
            ?? Environment.GetEnvironmentVariable("DEPLOYMENT_VERSION")
            ?? _assemblyVersion;
    }

    /// <inheritdoc />
    public string GetVersionForProfile(string profileName)
    {
        if (_profileVersions.TryGetValue(profileName, out var version))
        {
            return version;
        }

        return _currentVersion;
    }

    /// <inheritdoc />
    public async Task BumpVersionAsync(CancellationToken cancellationToken = default)
    {
        var newVersion = GenerateNextVersion(_currentVersion);
        _currentVersion = newVersion;

        if (_options.UseDistributedVersion && _distributedCache != null)
        {
            try
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(newVersion);
                await _distributedCache.SetAsync(
                    _options.DistributedVersionKey,
                    bytes,
                    new DistributedCacheEntryOptions { AbsoluteExpiration = DateTimeOffset.MaxValue },
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Failed to store version in distributed cache");
            }
        }

        _logger?.LogInformation("Cache version bumped to {Version}", newVersion);
    }

    /// <inheritdoc />
    public async Task BumpProfileVersionAsync(string profileName, CancellationToken cancellationToken = default)
    {
        var currentProfileVersion = GetVersionForProfile(profileName);
        var newVersion = GenerateNextVersion(currentProfileVersion);

        _profileVersions[profileName] = newVersion;

        _logger?.LogInformation("Profile '{Profile}' version bumped to {Version}", profileName, newVersion);

        if (_options.UseDistributedVersion && _distributedCache != null)
        {
            try
            {
                var key = $"{_options.DistributedVersionKey}:profile:{profileName}";
                var bytes = System.Text.Encoding.UTF8.GetBytes(newVersion);
                await _distributedCache.SetAsync(
                    key,
                    bytes,
                    new DistributedCacheEntryOptions { AbsoluteExpiration = DateTimeOffset.MaxValue },
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Failed to store profile version in distributed cache");
            }
        }
    }

    /// <inheritdoc />
    public string VersionKey(string key)
    {
        var versionedKey = $"{_options.KeyPrefix}{_options.KeySeparator}{_currentVersion}{_options.KeySeparator}{key}";
        return versionedKey;
    }

    /// <inheritdoc />
    public string VersionPattern(string pattern)
    {
        // For patterns, we version the prefix part
        // Pattern "user:*" becomes "dsr:cache:1.0:user:*"
        var cleanPattern = pattern.TrimStart('*');
        return $"{_options.KeyPrefix}{_options.KeySeparator}{_currentVersion}{_options.KeySeparator}{cleanPattern}";
    }

    private static string GenerateNextVersion(string currentVersion)
    {
        // Try to increment the last numeric part
        var parts = currentVersion.Split('.');
        if (parts.Length > 0 && int.TryParse(parts[^1], out var lastPart))
        {
            parts[^1] = (lastPart + 1).ToString(CultureInfo.CurrentCulture);
            return string.Join(".", parts);
        }

        // If can't parse, just append .1
        return $"{currentVersion}.1";
    }

    /// <summary>
    /// Initializes the version from distributed cache if configured.
    /// </summary>
    public async Task InitializeFromDistributedAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.UseDistributedVersion || _distributedCache == null)
        {
            return;
        }

        try
        {
            var bytes = await _distributedCache.GetAsync(_options.DistributedVersionKey, cancellationToken).ConfigureAwait(false);
            if (bytes != null && bytes.Length > 0)
            {
                var version = System.Text.Encoding.UTF8.GetString(bytes);
                if (!string.IsNullOrEmpty(version))
                {
                    _currentVersion = version;
                    _logger?.LogInformation("Initialized cache version from distributed cache: {Version}", version);
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to initialize version from distributed cache");
        }
    }
}
