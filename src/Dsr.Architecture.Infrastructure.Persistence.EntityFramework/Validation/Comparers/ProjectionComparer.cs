namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation.Comparers;

/// <summary>
/// Compares projected (DTO) results.
/// Uses structural equality: direct Equals for records, JSON fallback otherwise.
/// This is validation-only — never in the hot path.
/// </summary>
internal sealed class ProjectionComparer<T> : IResultComparer<T> where T : class
{
    public static readonly ProjectionComparer<T> Instance = new();

    public ComparisonResult Compare(T newResult, T legacyResult)
    {
        if (newResult is null && legacyResult is null)
            return ComparisonResult.Equal;
        if (newResult is null || legacyResult is null)
            return ComparisonResult.NotEqual(
                $"Null mismatch: new is {(newResult is null ? "null" : "not null")}");

        // For record types and types with value equality: direct Equals
        if (EqualityComparer<T>.Default.Equals(newResult, legacyResult))
            return ComparisonResult.Equal;

        // Fallback: serialize both to JSON and compare strings.
        // JSON comparison is deterministic when property order is consistent.
        var newJson = System.Text.Json.JsonSerializer.Serialize(newResult, s_options);
        var legacyJson = System.Text.Json.JsonSerializer.Serialize(legacyResult, s_options);

        if (string.Equals(newJson, legacyJson, StringComparison.Ordinal))
            return ComparisonResult.Equal;

        return ComparisonResult.NotEqual(
            $"Projection mismatch: new={Truncate(newJson)}, legacy={Truncate(legacyJson)}");
    }

    private static readonly System.Text.Json.JsonSerializerOptions s_options = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private static string Truncate(string s, int max = 200)
        => s.Length <= max ? s : string.Concat(s.AsSpan(0, max), "...");
}
