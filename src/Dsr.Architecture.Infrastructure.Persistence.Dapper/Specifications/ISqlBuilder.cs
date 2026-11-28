using Dapper;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper.Specifications;

/// <summary>
/// Interface for building SQL queries from specifications.
/// </summary>
public interface ISqlBuilder
{
    /// <summary>
    /// Builds the SELECT clause for a query.
    /// </summary>
    string BuildSelectClause<TAggregate>() where TAggregate : class;

    /// <summary>
    /// Builds the FROM clause with table name resolution.
    /// </summary>
    string BuildFromClause<TAggregate>() where TAggregate : class;

    /// <summary>
    /// Builds the WHERE clause from specification criteria.
    /// </summary>
    (string Sql, DynamicParameters Parameters) BuildWhereClause<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Builds the ORDER BY clause from specification ordering.
    /// </summary>
    string BuildOrderByClause<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Builds the pagination clause (OFFSET/FETCH or LIMIT/OFFSET).
    /// </summary>
    string BuildPagingClause<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Quotes an identifier according to the database provider.
    /// </summary>
    string QuoteIdentifier(string identifier);
}
