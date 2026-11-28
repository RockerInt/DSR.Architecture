using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Query;

/// <summary>
/// Represents a sort direction for a query.
/// </summary>
public enum SortDirection
{
    /// <summary>
    /// Ascending order.
    /// </summary>
    Ascending = 1,

    /// <summary>
    /// Descending order.
    /// </summary>
    Descending = -1
}

/// <summary>
/// Represents a sort entry with an expression and direction.
/// </summary>
/// <typeparam name="T">The type of the entity being sorted.</typeparam>
public class SortEntry<T>
{
    /// <summary>
    /// Gets the sort expression.
    /// </summary>
    public Expression<Func<T, object>> Expression { get; }

    /// <summary>
    /// Gets the sort direction.
    /// </summary>
    public SortDirection Direction { get; }

    /// <summary>
    /// Initializes a new instance of the SortEntry class.
    /// </summary>
    /// <param name="expression">The sort expression.</param>
    /// <param name="direction">The sort direction.</param>
    public SortEntry(Expression<Func<T, object>> expression, SortDirection direction)
    {
        Expression = expression;
        Direction = direction;
    }
}
