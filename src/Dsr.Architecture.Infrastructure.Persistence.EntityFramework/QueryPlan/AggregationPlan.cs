using Dsr.Architecture.Domain.Specifications.Enums;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;

/// <summary>
/// Describes how an aggregation query should be executed.
/// </summary>
public readonly record struct AggregationPlan
{
    public required AggregationType AggregationType { get; init; }
    public required Type ResultType { get; init; }
}
