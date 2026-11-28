namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation.Comparers;

/// <summary>
/// Compares scalar query results (count, sum, avg, etc.) using default equality.
/// </summary>
internal sealed class ScalarComparer<T> : IResultComparer<T> where T : class
{
    public static readonly ScalarComparer<T> Instance = new();

    public ComparisonResult Compare(T newResult, T legacyResult)
    {
        if (EqualityComparer<T>.Default.Equals(newResult, legacyResult))
            return ComparisonResult.Equal;

        return ComparisonResult.NotEqual(
            $"Scalar mismatch: new={newResult}, legacy={legacyResult}");
    }
}
