using System.Linq.Expressions;

namespace Dsr.Architecture.Domain.Specifications.Extensions;

/// <summary>
/// Provides extension methods for combining LINQ expressions.
/// Uses ParameterRebinder instead of Expression.Invoke to ensure EF Core compatibility.
/// </summary>
public static class SpecificationExtensions
{
    /// <summary>
    /// Combines two expressions using a logical AND operator.
    /// </summary>
    public static Expression<Func<T, bool>> And<T>(
        this Expression<Func<T, bool>> left,
        Expression<Func<T, bool>> right)
    {
        if (left == null) return right;
        if (right == null) return left;

        var param = Expression.Parameter(typeof(T));
        var leftBody = ParameterRebinder.Replace(left.Body, left.Parameters[0], param);
        var rightBody = ParameterRebinder.Replace(right.Body, right.Parameters[0], param);

        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(leftBody, rightBody), param);
    }

    /// <summary>
    /// Combines two expressions using a logical OR operator.
    /// </summary>
    public static Expression<Func<T, bool>> Or<T>(
        this Expression<Func<T, bool>> left,
        Expression<Func<T, bool>> right)
    {
        if (left == null) return right;
        if (right == null) return left;

        var param = Expression.Parameter(typeof(T));
        var leftBody = ParameterRebinder.Replace(left.Body, left.Parameters[0], param);
        var rightBody = ParameterRebinder.Replace(right.Body, right.Parameters[0], param);

        return Expression.Lambda<Func<T, bool>>(Expression.OrElse(leftBody, rightBody), param);
    }
}
