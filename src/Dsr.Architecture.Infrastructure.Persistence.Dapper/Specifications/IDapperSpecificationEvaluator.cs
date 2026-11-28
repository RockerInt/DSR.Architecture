using System.Data;
using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper.Specifications;

/// <summary>
/// Defines an interface for evaluating specifications against Dapper connections,
/// translating them into SQL queries and executing them.
/// </summary>
public interface IDapperSpecificationEvaluator
{
    /// <summary>
    /// Executes a specification and returns a list of aggregates.
    /// </summary>
    Task<List<TAggregate>> ExecuteAsync<TId, TAggregate>(
        IDbConnection connection,
        ISpecification<TId, TAggregate> specification,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Executes a specification with projection and returns a list of projected results.
    /// </summary>
    Task<List<TProjected>> ExecuteAsync<TId, TAggregate, TProjected>(
        IDbConnection connection,
        ISpecification<TId, TAggregate> specification,
        Expression<Func<TAggregate, TProjected>> projection,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Executes an analytics specification and returns dynamic results.
    /// </summary>
    Task<List<dynamic>> ExecuteDynamicAsync<TId, TAggregate>(
        IDbConnection connection,
        IAnalyticsSpecification<TId, TAggregate> specification,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Executes a scalar aggregation (Count, Sum, Avg, Max, Min).
    /// </summary>
    Task<T> ExecuteScalarAsync<T, TId, TAggregate>(
        IDbConnection connection,
        IAnalyticsSpecification<TId, TAggregate> specification,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
        where T : struct
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Gets a single aggregate by ID.
    /// </summary>
    Task<TAggregate?> GetByIdAsync<TId, TAggregate>(
        IDbConnection connection,
        TId id,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;
}
