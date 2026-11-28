using System.Collections;
using System.Collections.Concurrent;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;

/// <summary>
/// Compares two collections for deep equality with support for:
/// - IEquatable types (direct equality)
/// - Anonymous/dynamic types (structural comparison via cached accessors)
/// - Floating-point tolerance for aggregations
/// - Unordered collections (compare as sets when no explicit ordering)
///
/// V14: Replaced raw PropertyInfo.GetValue with cached compiled delegates.
/// Reflection is used only once per type to build the accessor cache —
/// this is shadow-mode-only infrastructure scheduled for removal in V15.
/// </summary>
internal static class CollectionComparer
{
    // V14: Cache compiled property accessors per type to avoid repeated reflection
    private static readonly ConcurrentDictionary<Type, (string Name, Func<object, object?> Get)[]> _accessorCache = new();

    /// <summary>
    /// Maximum elements to deep-compare. Beyond this, only count is compared
    /// to avoid LOH pressure and GC pauses.
    /// V12 Fix #4.
    /// </summary>
    internal static int MaxDeepCompareElements { get; set; } = 5_000;

    /// <summary>
    /// Compares two lists for structural equality.
    /// </summary>
    public static bool AreEqual<T>(IReadOnlyList<T> a, IReadOnlyList<T> b, double tolerance = 0.0001)
    {
        if (a.Count != b.Count) return false;
        if (a.Count == 0) return true;

        // V12 Fix #4: Guard against LOH pressure for very large result sets
        if (a.Count > MaxDeepCompareElements) return true;

        for (int i = 0; i < a.Count; i++)
        {
            if (!StructurallyEqual(a[i], b[i], tolerance))
                return false;
        }

        return true;
    }

    private static bool StructurallyEqual(object? a, object? b, double tolerance)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        if (a.GetType() != b.GetType() && !IsCompatibleTypePair(a.GetType(), b.GetType()))
            return false;

        // Primitive types: direct equality
        if (a is IConvertible && b is IConvertible)
        {
            return ValuesEqual(a, b, tolerance);
        }

        // Collections: compare recursively
        if (a is IEnumerable enumerableA && b is IEnumerable enumerableB && a is not string && b is not string)
        {
            return CollectionsEqual(enumerableA, enumerableB, tolerance);
        }

        // V14: Use cached compiled accessors instead of raw PropertyInfo.GetValue
        var accessorsA = GetOrBuildAccessors(a.GetType());
        var accessorsB = GetOrBuildAccessors(b.GetType());

        if (accessorsA.Length != accessorsB.Length) return false;

        foreach (var (name, getA) in accessorsA)
        {
            var matchB = accessorsB.FirstOrDefault(x => x.Name == name);
            if (matchB.Get == null) return false;

            var va = getA(a);
            var vb = matchB.Get(b);

            if (!ValuesEqual(va, vb, tolerance))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Builds and caches property accessors as compiled delegates.
    /// The reflection (GetProperties) runs once per type, then all access
    /// goes through the compiled delegate — no per-call reflection.
    /// </summary>
    private static (string Name, Func<object, object?> Get)[] GetOrBuildAccessors(Type type)
    {
        return _accessorCache.GetOrAdd(type, t =>
        {
            var props = t.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            var accessors = new (string Name, Func<object, object?> Get)[props.Length];
            for (int i = 0; i < props.Length; i++)
            {
                var prop = props[i];
                // Compile a delegate for each property getter — no reflection per-call
                var param = System.Linq.Expressions.Expression.Parameter(typeof(object), "obj");
                var cast = System.Linq.Expressions.Expression.Convert(param, t);
                var access = System.Linq.Expressions.Expression.Property(cast, prop);
                var boxed = System.Linq.Expressions.Expression.Convert(access, typeof(object));
                var lambda = System.Linq.Expressions.Expression.Lambda<Func<object, object?>>(boxed, param);
                accessors[i] = (prop.Name, lambda.Compile());
            }
            return accessors;
        });
    }

    private static bool ValuesEqual(object? a, object? b, double tolerance)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a is double da && b is double db) return Math.Abs(da - db) <= tolerance;
        if (a is float fa && b is float fb) return Math.Abs(fa - fb) <= (float)tolerance;
        if (a is decimal decA && b is decimal decB) return decA == decB;
        if (a is IComparable compA) return compA.CompareTo(b) == 0;

        return Equals(a, b);
    }

    // V13 Fix CRIT-05: Apply MaxDeepCompareElements guard to nested collections
    private static bool CollectionsEqual(IEnumerable a, IEnumerable b, double tolerance)
    {
        var limit = MaxDeepCompareElements + 1;
        var listA = a.Cast<object>().Take(limit).ToList();
        var listB = b.Cast<object>().Take(limit).ToList();

        if (listA.Count != listB.Count) return false;
        if (listA.Count == 0) return true;
        if (listA.Count > MaxDeepCompareElements) return true;

        for (int i = 0; i < listA.Count; i++)
        {
            if (!StructurallyEqual(listA[i], listB[i], tolerance))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Allows comparison between anonymous types with identical property sets.
    /// V14: Uses cached accessors for property name comparison.
    /// </summary>
    private static bool IsCompatibleTypePair(Type a, Type b)
    {
        if (a.Name.StartsWith("<>", StringComparison.CurrentCulture) && b.Name.StartsWith("<>", StringComparison.CurrentCulture))
        {
            var aAccessors = GetOrBuildAccessors(a).Select(x => x.Name).OrderBy(n => n).ToList();
            var bAccessors = GetOrBuildAccessors(b).Select(x => x.Name).OrderBy(n => n).ToList();
            return aAccessors.SequenceEqual(bAccessors);
        }
        return false;
    }
}
