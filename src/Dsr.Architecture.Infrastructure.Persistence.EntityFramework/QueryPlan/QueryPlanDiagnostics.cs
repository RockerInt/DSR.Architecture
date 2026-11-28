namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;

/// <summary>
/// Optional diagnostics attached to a query plan for observability.
/// </summary>
public sealed record QueryPlanDiagnostics
{
    public required TimeSpan PlanBuildTime { get; init; }
    public required bool FromPlanCache { get; init; }
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;
}
