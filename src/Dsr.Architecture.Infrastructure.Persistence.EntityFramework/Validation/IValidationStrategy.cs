using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation;

/// <summary>
/// Strategy for validating query execution results.
/// Implementations compare new-pipeline results against legacy-pipeline results.
/// </summary>
public interface IValidationStrategy
{
    Task ValidateAsync<T>(QueryPlan.QueryPlan plan, T newResult, CancellationToken ct) where T : class;
}
