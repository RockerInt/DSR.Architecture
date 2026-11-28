namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;

/// <summary>
/// Classifies the terminal operation a query will execute.
/// </summary>
public enum QueryKind
{
    List,
    Single,
    Scalar,
    Projected,
    Grouped
}

/// <summary>
/// Determines how the query is compiled and executed.
/// </summary>
public enum ExecutionStrategy
{
    /// <summary>EF.CompileAsyncQuery — fully pre-compiled, highest performance.</summary>
    Compiled,

    /// <summary>Compiled only when complexity analysis confirms safety.</summary>
    CompiledIfSafe,

    /// <summary>Standard IQueryable evaluation — always safe, no pre-compilation.</summary>
    Dynamic
}

/// <summary>
/// Determines how query results are materialized.
/// </summary>
public enum MaterializationStrategy
{
    /// <summary>ToListAsync — buffered in memory.</summary>
    Buffered,

    /// <summary>AsAsyncEnumerable — streamed row by row.</summary>
    Streaming
}
