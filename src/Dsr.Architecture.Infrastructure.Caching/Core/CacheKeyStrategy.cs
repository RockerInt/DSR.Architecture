// Dsr.Architecture.Infrastructure.Caching/Core/CacheKeyStrategy.cs
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Caching.Abstractions;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dsr.Architecture.Infrastructure.Caching.Core;

/// <summary>
/// Default implementation of <see cref="ICacheKeyStrategy"/> with versioning support.
/// Generates consistent, versioned cache keys for entities and specifications.
/// </summary>
public class CacheKeyStrategy : ICacheKeyStrategy
{
    private readonly ICacheVersionProvider _versionProvider;
    private readonly string _prefix;
    private readonly string _separator;

    public CacheKeyStrategy(
        ICacheVersionProvider versionProvider,
        string prefix = "dsr",
        string separator = ":")
    {
        _versionProvider = versionProvider;
        _prefix = prefix;
        _separator = separator;
    }

    /// <inheritdoc />
    public string GenerateKey<TId, TAggregate>(
        TId id,
        string? suffix = null)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var aggregateType = typeof(TAggregate).Name;
        var keyParts = new List<string> { _prefix, aggregateType, id.ToString()! };

        if (!string.IsNullOrEmpty(suffix))
        {
            keyParts.Add(suffix);
        }

        var baseKey = string.Join(_separator, keyParts);
        return _versionProvider.VersionKey(baseKey);
    }

    /// <inheritdoc />
    public string GenerateKey<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification,
        string? suffix = null)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var aggregateType = typeof(TAggregate).Name;
        var specHash = ComputeSpecificationHash(specification);

        var keyParts = new List<string>
        {
            _prefix,
            aggregateType,
            "spec",
            specHash
        };

        if (!string.IsNullOrEmpty(suffix))
        {
            keyParts.Add(suffix);
        }

        var baseKey = string.Join(_separator, keyParts);
        return _versionProvider.VersionKey(baseKey);
    }

    /// <inheritdoc />
    public string GeneratePattern<TId, TAggregate>(string? suffix = null)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var aggregateType = typeof(TAggregate).Name;
        var patternParts = new List<string> { _prefix, aggregateType, "*" };

        if (!string.IsNullOrEmpty(suffix))
        {
            patternParts.Add(suffix);
        }

        var basePattern = string.Join(_separator, patternParts);
        return _versionProvider.VersionPattern(basePattern);
    }

    /// <inheritdoc />
    public string? ExtractAggregateType(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        var parts = key.Split(_separator, StringSplitOptions.RemoveEmptyEntries);

        // Expected format: prefix:aggregateType:id or prefix:version:aggregateType:id
        if (parts.Length >= 3)
        {
            // Find the part that looks like an aggregate type (PascalCase, no digits)
            foreach (var part in parts)
            {
                if (IsAggregateTypeName(part))
                {
                    return part;
                }
            }
        }

        return null;
    }

    /// <inheritdoc />
    public string? ExtractEntityId(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        var parts = key.Split(_separator, StringSplitOptions.RemoveEmptyEntries);

        // Expected format: prefix:aggregateType:id or prefix:version:aggregateType:id
        // ID is typically after the aggregate type
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (IsAggregateTypeName(parts[i]) && i + 1 < parts.Length)
            {
                // Skip "spec" if present
                if (parts[i + 1] == "spec" && i + 2 < parts.Length)
                {
                    return null; // Specification keys don't have simple IDs
                }
                return parts[i + 1];
            }
        }

        return null;
    }

    private static string ComputeSpecificationHash<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        // Use spec type name + aggregate type to build a deterministic hash.
        // Avoids serializing Expression<Func<...>> members which are not JSON-serializable.
        var specIdentity = $"{typeof(TAggregate).Name}:{specification.GetType().FullName}";

        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(specIdentity));

        var hashString = Convert.ToBase64String(hash)
            .Replace("+", "-")
            .Replace("/", "_")
            .Replace("=", "");

        return hashString.Length > 16 ? hashString[..16] : hashString;
    }

    private static bool IsAggregateTypeName(string part)
    {
        // Aggregate type names are typically PascalCase and don't contain only digits
        if (string.IsNullOrEmpty(part))
        {
            return false;
        }

        // Check if it's all digits (likely an ID or version)
        if (part.All(char.IsDigit))
        {
            return false;
        }

        // Check if it starts with uppercase (PascalCase convention)
        return char.IsUpper(part[0]);
    }
}
