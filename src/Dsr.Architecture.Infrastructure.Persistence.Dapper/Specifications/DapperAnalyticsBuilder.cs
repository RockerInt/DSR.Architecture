using System.Globalization;
using Dapper;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Enums;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using System.Text;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper.Specifications;

/// <summary>
/// Builds SQL GROUP BY queries from IAnalyticsSpecification.
/// </summary>
public class DapperAnalyticsBuilder(DatabaseProvider provider = DatabaseProvider.SqlServer)
{
    private readonly DatabaseProvider _provider = provider;

    /// <summary>
    /// Builds a GROUP BY SQL query from an analytics specification.
    /// </summary>
    public (string Sql, DynamicParameters Parameters) BuildGroupByQuery<TId, TAggregate>(
        IAnalyticsSpecification<TId, TAggregate> specification)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var sql = new StringBuilder();
        var parameters = new DynamicParameters();

        // SELECT clause with aggregation functions
        sql.Append(BuildSelectClause<TId, TAggregate>(specification));

        // FROM clause
        sql.Append(CultureInfo.CurrentCulture, $" FROM {TableNameResolver.GetTableName<TAggregate>(_provider)}");

        // WHERE clause (from Criteria)
        if (specification.Criteria != null)
        {
            var visitor = new SqlExpressionVisitor("p", _provider);
            visitor.Visit(specification.Criteria);
            var (whereClause, whereParams) = visitor.GetResult();
            
            if (!string.IsNullOrEmpty(whereClause))
            {
                sql.Append(CultureInfo.CurrentCulture, $" WHERE {whereClause}");
                parameters.AddDynamicParams(whereParams);
            }
        }

        // GROUP BY clause
        if (specification.GroupByExpression != null)
        {
            sql.Append(CultureInfo.CurrentCulture, $" GROUP BY {GetColumnName(specification.GroupByExpression)}");
        }

        // HAVING clause
        if (specification.HavingExpression != null)
        {
            // Simplified: parsing HAVING expressions is complex, using empty for now or basic implementation
            // sql.Append($" HAVING ..."); 
        }

        // ORDER BY clause
        if (specification.OrderByExpression != null)
        {
            sql.Append(CultureInfo.CurrentCulture, $" ORDER BY {GetColumnName(specification.OrderByExpression)} ASC");
        }
        else if (specification.OrderByDescendingExpression != null)
        {
            sql.Append(CultureInfo.CurrentCulture, $" ORDER BY {GetColumnName(specification.OrderByDescendingExpression)} DESC");
        }

        return (sql.ToString(), parameters);
    }

    private string BuildSelectClause<TId, TAggregate>(IAnalyticsSpecification<TId, TAggregate> spec)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var columns = new List<string>();

        // Add group by column
        if (spec.GroupByExpression != null)
        {
            columns.Add(GetColumnName(spec.GroupByExpression));
        }

        // Add aggregation columns
        foreach (var agg in spec.Aggregations)
        {
            var aggFunction = agg.Type switch
            {
                AggregationType.Sum => $"SUM({GetColumnName(agg.Selector)})",
                AggregationType.Count => $"COUNT({GetColumnName(agg.Selector)})",
                AggregationType.Avg => $"AVG({GetColumnName(agg.Selector)})",
                AggregationType.Max => $"MAX({GetColumnName(agg.Selector)})",
                AggregationType.Min => $"MIN({GetColumnName(agg.Selector)})",
                _ => throw new NotSupportedException($"Aggregation type {agg.Type} not supported")
            };
            columns.Add($"{aggFunction} AS {QuoteIdentifier(agg.Alias)}");
        }

        if (columns.Count == 0) return "SELECT *";

        return $"SELECT {string.Join(", ", columns)}";
    }

    private string GetColumnName(System.Linq.Expressions.LambdaExpression expression)
    {
        if (expression.Body is System.Linq.Expressions.MemberExpression memberExpression)
        {
            return QuoteIdentifier(memberExpression.Member.Name);
        }

        if (expression.Body is System.Linq.Expressions.UnaryExpression unaryExpression &&
            unaryExpression.Operand is System.Linq.Expressions.MemberExpression innerMemberExpression)
        {
            return QuoteIdentifier(innerMemberExpression.Member.Name);
        }

        return "*";
    }

    private string QuoteIdentifier(string identifier)
    {
        return _provider switch
        {
            DatabaseProvider.SqlServer => $"[{identifier}]",
            DatabaseProvider.PostgreSql or DatabaseProvider.Sqlite or DatabaseProvider.MySql => $"\"{identifier}\"",
            _ => $"[{identifier}]"
        };
    }
}
