using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation.Helpers;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation.Comparers;

/// <summary>
/// Compares single entity results by ID.
/// Entities implement <c>IEntity{TId}</c> — ID comparison is deterministic.
/// </summary>
internal sealed class EntityComparer<T> : IResultComparer<T> where T : class
{
    public static readonly EntityComparer<T> Instance = new();

    public ComparisonResult Compare(T newResult, T legacyResult)
    {
        if (newResult is null && legacyResult is null)
            return ComparisonResult.Equal;
        if (newResult is null || legacyResult is null)
            return ComparisonResult.NotEqual(
                $"Null mismatch: new is {(newResult is null ? "null" : "not null")}, legacy is {(legacyResult is null ? "null" : "not null")}");

        var idAccessor = EntityIdAccessorCache.GetAccessor(typeof(T));
        var newId = idAccessor(newResult);
        var legacyId = idAccessor(legacyResult);

        if (Equals(newId, legacyId))
            return ComparisonResult.Equal;

        return ComparisonResult.NotEqual(
            $"Entity ID mismatch: new={newId}, legacy={legacyId}");
    }
}
