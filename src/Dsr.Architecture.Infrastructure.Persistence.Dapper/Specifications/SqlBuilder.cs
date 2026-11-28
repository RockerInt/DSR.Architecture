using System.Globalization;
using Dapper;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using System.Text;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper.Specifications;

/// <summary>
/// Implementation of ISqlBuilder that builds SQL queries from specifications.
/// </summary>
public class SqlBuilder(DatabaseProvider provider) : ISqlBuilder
{
    private readonly DatabaseProvider _provider = provider;

    /// <inheritdoc />
    public string BuildSelectClause<TAggregate>() where TAggregate : class
    {
        return "SELECT *";
    }

    /// <inheritdoc />
    public string BuildFromClause<TAggregate>() where TAggregate : class
    {
        return $" FROM {TableNameResolver.GetTableName<TAggregate>(_provider)}";
    }

    /// <inheritdoc />
    public (string Sql, DynamicParameters Parameters) BuildWhereClause<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (specification.Criteria == null)
            return (string.Empty, new DynamicParameters());

        var visitor = new SqlExpressionVisitor("p", _provider);
        visitor.Visit(specification.Criteria);
        var (sql, parameters) = visitor.GetResult();

        return (string.IsNullOrEmpty(sql) ? string.Empty : $" WHERE {sql}", parameters);
    }

    /// <inheritdoc />
    public string BuildOrderByClause<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var orderBy = new StringBuilder();

        if (specification.OrderByExpression != null)
        {
            orderBy.Append(CultureInfo.CurrentCulture, $" ORDER BY {GetColumnName(specification.OrderByExpression)} ASC");
        }
        else if (specification.OrderByDescendingExpression != null)
        {
            orderBy.Append(CultureInfo.CurrentCulture, $" ORDER BY {GetColumnName(specification.OrderByDescendingExpression)} DESC");
        }

        return orderBy.ToString();
    }

    /// <inheritdoc />
    public string BuildPagingClause<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (!specification.Skip.HasValue && !specification.Take.HasValue)
            return string.Empty;

        var skip = specification.Skip ?? 0;
        var take = specification.Take ?? 10;

        return _provider switch
        {
            DatabaseProvider.SqlServer => $" OFFSET {skip} ROWS FETCH NEXT {take} ROWS ONLY",
            DatabaseProvider.Sqlite or DatabaseProvider.PostgreSql or DatabaseProvider.MySql => $" LIMIT {take} OFFSET {skip}",
            _ => $" OFFSET {skip} ROWS FETCH NEXT {take} ROWS ONLY"
        };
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

        throw new NotSupportedException("Expression type not supported for column name resolution.");
    }

    /// <inheritdoc />
    public string QuoteIdentifier(string identifier)
    {
        return _provider switch
        {
            DatabaseProvider.SqlServer => $"[{identifier}]",
            DatabaseProvider.PostgreSql or DatabaseProvider.Sqlite or DatabaseProvider.MySql => $"\"{identifier}\"",
            _ => $"[{identifier}]"
        };
    }
}
