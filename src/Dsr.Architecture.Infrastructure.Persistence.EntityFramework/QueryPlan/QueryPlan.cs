namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;

/// <summary>
/// Immutable execution blueprint for a specification query.
/// Cacheable and reusable across requests with identical shapes.
///
/// V14.4.3: Declared as sealed record to support <c>with</c> expressions
/// when attaching the current specification to a cached plan.
/// Identity is based solely on <see cref="CacheKey"/> — the specification
/// reference is metadata, not identity.
/// </summary>
public sealed record QueryPlan
{
    // ── Core execution blueprint ──

    public required QueryShapeKey CacheKey { get; init; }
    public required QueryKind Kind { get; init; }
    public required ExecutionStrategy Strategy { get; init; }
    public required MaterializationStrategy Materialization { get; init; }
    public required QueryShape Shape { get; init; }
    public AggregationPlan? Aggregation { get; init; }
    public GroupingPlan? Grouping { get; init; }
    public QueryPlanDiagnostics? Diagnostics { get; init; }
    public required string StrategyReason { get; init; }

    // ── V14.4.2/V14.4.3 additions ──

    /// <summary>
    /// Reference to the originating specification instance.
    /// Used ONLY for: validation re-execution, diagnostics, logging.
    /// NEVER used in execution logic or cache key computation.
    /// Stored as object to avoid making QueryPlan generic.
    /// </summary>
    public required object OriginatingSpecification { get; init; }

    /// <summary>
    /// Type of the originating specification.
    /// Used for diagnostics and mismatch reporting.
    /// </summary>
    public required Type SpecificationType { get; init; }

    // ── Identity: QueryShapeKey only ──

    public bool Equals(QueryPlan? other) => other is not null && CacheKey == other.CacheKey;
    public override int GetHashCode() => CacheKey.GetHashCode();
}
