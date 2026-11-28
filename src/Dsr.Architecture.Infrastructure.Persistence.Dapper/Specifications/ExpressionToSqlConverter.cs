using System.Linq.Expressions;
using Dapper;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper.Specifications;

/// <summary>
/// Converts LINQ expression trees to SQL WHERE clauses with parameters.
/// </summary>
internal static class ExpressionToSqlConverter
{
    /// <summary>
    /// Converts an expression to SQL WHERE clause with parameters.
    /// </summary>
    public static (string WhereClause, DynamicParameters Parameters) Convert<T>(
        Expression<Func<T, bool>>? expression,
        string parameterPrefix = "p",
        DatabaseProvider provider = DatabaseProvider.SqlServer)
    {
        if (expression == null)
            return ("1=1", new DynamicParameters());

        var visitor = new SqlExpressionVisitor(parameterPrefix, provider);
        visitor.Visit(expression.Body);
        return visitor.GetResult();
    }
}
