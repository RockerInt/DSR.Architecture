using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation.Comparers;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation;

/// <summary>
/// Dispatches to the correct comparer based on <see cref="QueryKind"/>.
/// Comparers are singletons — no allocation per comparison.
/// </summary>
internal sealed class ResultComparerFactory : IResultComparerFactory
{
    public IResultComparer<T> GetComparer<T>(QueryKind kind) where T : class
    {
        return kind switch
        {
            QueryKind.Scalar => ScalarComparer<T>.Instance,
            QueryKind.Single => EntityComparer<T>.Instance,
            QueryKind.List => CollectionComparer<T>.Instance,
            QueryKind.Grouped => GroupedComparer<T>.Instance,
            QueryKind.Projected => ProjectionComparer<T>.Instance,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported query kind for comparison")
        };
    }
}
