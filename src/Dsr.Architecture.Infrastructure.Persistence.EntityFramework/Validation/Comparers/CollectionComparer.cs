using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation.Helpers;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation.Comparers;

/// <summary>
/// Compares list results: count + ordered ID comparison.
/// Order matters — the specification defines ordering.
///
/// V14.4.3: Extracts element type from the collection's generic interface
/// to resolve the correct ID accessor (fixes V14.4.2 <c>EntityIdAccessor{object}</c> bug).
/// </summary>
internal sealed class CollectionComparer<T> : IResultComparer<T> where T : class
{
    public static readonly CollectionComparer<T> Instance = new();

    public ComparisonResult Compare(T newResult, T legacyResult)
    {
        var (newList, legacyList, elementType) = UnwrapCollections(newResult, legacyResult);

        if (newList is null && legacyList is null)
            return ComparisonResult.Equal;
        if (newList is null || legacyList is null)
            return ComparisonResult.NotEqual(
                $"Null mismatch: new is {(newList is null ? "null" : "not null")}");

        if (newList.Count != legacyList.Count)
            return ComparisonResult.NotEqual(
                $"Count mismatch: new={newList.Count}, legacy={legacyList.Count}");

        // Use element-type-aware ID accessor (cached per element type)
        var idAccessor = EntityIdAccessorCache.GetAccessor(elementType);

        var differences = new List<string>();
        for (int i = 0; i < newList.Count; i++)
        {
            var newId = idAccessor(newList[i]);
            var legacyId = idAccessor(legacyList[i]);
            if (!Equals(newId, legacyId))
                differences.Add($"Index {i}: new={newId}, legacy={legacyId}");
        }

        return differences.Count == 0
            ? ComparisonResult.Equal
            : ComparisonResult.NotEqual(differences);
    }

    private static (IReadOnlyList<object>? newList, IReadOnlyList<object>? legacyList, Type elementType)
        UnwrapCollections(T newResult, T legacyResult)
    {
        // Extract element type from T (e.g., IReadOnlyList<Order> -> Order)
        var elementType = typeof(T).GetInterfaces()
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            .Select(i => i.GetGenericArguments()[0])
            .FirstOrDefault(t => t != typeof(object));

        // Also check T itself if it's IEnumerable<>
        if (elementType is null && typeof(T).IsGenericType
            && typeof(T).GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            elementType = typeof(T).GetGenericArguments()[0];
        }

        elementType ??= typeof(object);

        var newList = (newResult as IEnumerable<object>)?.ToList();
        var legacyList = (legacyResult as IEnumerable<object>)?.ToList();

        return (newList, legacyList, elementType);
    }
}
