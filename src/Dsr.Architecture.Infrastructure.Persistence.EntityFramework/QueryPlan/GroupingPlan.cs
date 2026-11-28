namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;

/// <summary>
/// Describes how a grouped query should be executed.
/// </summary>
public readonly record struct GroupingPlan
{
    public required Type KeyType { get; init; }
    public required Type ResultType { get; init; }
}
