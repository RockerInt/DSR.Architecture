namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation;

/// <summary>
/// Compares two query results for semantic equality.
/// Implementations are query-kind-specific and deterministic.
/// V14.4.3: <c>in</c> variance — comparers only consume <typeparamref name="T"/>.
/// </summary>
public interface IResultComparer<in T> where T : class
{
    ComparisonResult Compare(T newResult, T legacyResult);
}

/// <summary>
/// Result of comparing two query results.
/// V14.4.3: Factory methods merged into the record to avoid naming collision.
/// </summary>
public sealed record ComparisonResult(
    bool IsEqual,
    IReadOnlyList<string> Differences)
{
    /// <summary>Singleton for equal results — zero allocation.</summary>
    public static readonly ComparisonResult Equal = new(true, Array.Empty<string>());

    public static ComparisonResult NotEqual(params string[] differences)
        => new(false, differences);

    public static ComparisonResult NotEqual(IReadOnlyList<string> differences)
        => new(false, differences);
}
