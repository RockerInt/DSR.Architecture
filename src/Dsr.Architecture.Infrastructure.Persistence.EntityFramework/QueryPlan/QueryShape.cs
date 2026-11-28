namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;

/// <summary>
/// Describes the structural shape of a specification's expression tree.
/// Two specs with identical shapes produce identical query plans regardless of parameter values.
/// </summary>
public readonly record struct QueryShape
{
    public required bool HasCriteria { get; init; }
    public required int IncludeCount { get; init; }
    public required bool HasOrderBy { get; init; }
    public required bool HasPaging { get; init; }
    public required bool HasGroupBy { get; init; }
    public required int AggregationCount { get; init; }
    public required bool HasProjection { get; init; }
    public required long ExpressionFingerprint { get; init; }
}
