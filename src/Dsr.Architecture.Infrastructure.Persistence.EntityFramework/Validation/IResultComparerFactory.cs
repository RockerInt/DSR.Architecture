using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation;

/// <summary>
/// Selects the appropriate <see cref="IResultComparer{T}"/> for a given <see cref="QueryKind"/>.
/// </summary>
public interface IResultComparerFactory
{
    IResultComparer<T> GetComparer<T>(QueryKind kind) where T : class;
}
