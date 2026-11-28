using System.Collections.Concurrent;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;

/// <summary>
/// Normalizes high-cardinality metric tag values to prevent cardinality explosion.
/// Full names are preserved in structured logs for debugging.
///
/// V12 Fix #13: Bounds specification type cardinality in OpenTelemetry metrics.
/// </summary>
internal static class MetricTagNormalizer
{
    private static readonly ConcurrentDictionary<string, byte> _knownSpecs = new(StringComparer.Ordinal);
    private const int MaxUniqueSpecs = 200;

    /// <summary>
    /// Returns the spec name if within cardinality budget, otherwise "__overflow__".
    /// </summary>
    public static string NormalizeSpecType(string specTypeName)
    {
        if (_knownSpecs.Count < MaxUniqueSpecs || _knownSpecs.ContainsKey(specTypeName))
        {
            _knownSpecs.TryAdd(specTypeName, 0);
            return specTypeName;
        }

        return "__overflow__";
    }
}
