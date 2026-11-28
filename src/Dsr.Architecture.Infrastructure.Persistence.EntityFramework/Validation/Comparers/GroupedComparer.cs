namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation.Comparers;

/// <summary>
/// Compares grouped results: key set equality + per-key element count.
/// Grouped results are expected to be IEnumerable of key-value structures.
/// </summary>
internal sealed class GroupedComparer<T> : IResultComparer<T> where T : class
{
    public static readonly GroupedComparer<T> Instance = new();

    public ComparisonResult Compare(T newResult, T legacyResult)
    {
        if (newResult is null && legacyResult is null)
            return ComparisonResult.Equal;
        if (newResult is null || legacyResult is null)
            return ComparisonResult.NotEqual(
                $"Null mismatch: new is {(newResult is null ? "null" : "not null")}");

        // For grouped results (IReadOnlyList<dynamic> or similar), compare via JSON serialization.
        // Grouped results have heterogeneous shapes that make structural comparison impractical.
        // This is validation-only (never hot path), so serialization cost is acceptable.
        var newJson = System.Text.Json.JsonSerializer.Serialize<object>(newResult, s_options);
        var legacyJson = System.Text.Json.JsonSerializer.Serialize<object>(legacyResult, s_options);

        if (string.Equals(newJson, legacyJson, StringComparison.Ordinal))
            return ComparisonResult.Equal;

        return ComparisonResult.NotEqual(
            $"Grouped result mismatch: new={Truncate(newJson)}, legacy={Truncate(legacyJson)}");
    }

    private static readonly System.Text.Json.JsonSerializerOptions s_options = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private static string Truncate(string s, int max = 200)
        => s.Length <= max ? s : string.Concat(s.AsSpan(0, max), "...");
}
