using Dapper;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using System.Data;
using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper.Specifications;

/// <summary>
/// Implementation of IDapperSpecificationEvaluator that translates specifications to SQL.
/// </summary>
public class DapperSpecificationEvaluator(ISqlBuilder sqlBuilder, DapperAnalyticsBuilder analyticsBuilder, DapperDbContextOptions options) : IDapperSpecificationEvaluator
{
    private readonly ISqlBuilder _sqlBuilder = sqlBuilder;
    private readonly DapperAnalyticsBuilder _analyticsBuilder = analyticsBuilder;
    private readonly DapperDbContextOptions _options = options;

    /// <inheritdoc />
    public async Task<List<TAggregate>> ExecuteAsync<TId, TAggregate>(
        IDbConnection connection,
        ISpecification<TId, TAggregate> specification,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var select = _sqlBuilder.BuildSelectClause<TAggregate>();
        var from = _sqlBuilder.BuildFromClause<TAggregate>();
        var (where, parameters) = _sqlBuilder.BuildWhereClause<TId, TAggregate>(specification);
        var orderBy = _sqlBuilder.BuildOrderByClause<TId, TAggregate>(specification);
        var paging = _sqlBuilder.BuildPagingClause<TId, TAggregate>(specification);

        var sql = $"{select}{from}{where}{orderBy}{paging}";

        var results = await connection.QueryAsync<TAggregate>(new CommandDefinition(sql, parameters, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return results.ToList();
    }

    /// <inheritdoc />
    public async Task<List<TProjected>> ExecuteAsync<TId, TAggregate, TProjected>(
        IDbConnection connection,
        ISpecification<TId, TAggregate> specification,
        Expression<Func<TAggregate, TProjected>> projection,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        // For projection in Dapper, we ideally should select only required columns
        // but for simplicity here we select all and then project in memory or use a more complex SQL builder
        var results = await ExecuteAsync(connection, specification, transaction, cancellationToken).ConfigureAwait(false);
        return results.Select(projection.Compile()).ToList();
    }

    /// <inheritdoc />
    public async Task<List<dynamic>> ExecuteDynamicAsync<TId, TAggregate>(
        IDbConnection connection,
        IAnalyticsSpecification<TId, TAggregate> specification,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var (sql, parameters) = _analyticsBuilder.BuildGroupByQuery<TId, TAggregate>(specification);

        var results = await connection.QueryAsync(new CommandDefinition(sql, parameters, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return results.ToList();
    }

    /// <inheritdoc />
    public async Task<T> ExecuteScalarAsync<T, TId, TAggregate>(
        IDbConnection connection,
        IAnalyticsSpecification<TId, TAggregate> specification,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
        where T : struct
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var (sql, parameters) = _analyticsBuilder.BuildGroupByQuery<TId, TAggregate>(specification);

        return await connection.ExecuteScalarAsync<T>(new CommandDefinition(sql, parameters, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<TAggregate?> GetByIdAsync<TId, TAggregate>(
        IDbConnection connection,
        TId id,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
        where TAggregate : class, IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var select = _sqlBuilder.BuildSelectClause<TAggregate>();
        var from = _sqlBuilder.BuildFromClause<TAggregate>();
        var idColumn = QuoteIdentifier("Id");
        var sql = $"{select}{from} WHERE {idColumn} = @Id";

        var parameters = new DynamicParameters();
        parameters.Add("Id", id);

        return await connection.QueryFirstOrDefaultAsync<TAggregate>(new CommandDefinition(sql, parameters, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private string QuoteIdentifier(string identifier)
    {
        return _options.Provider switch
        {
            DatabaseProvider.SqlServer => $"[{identifier}]",
            DatabaseProvider.PostgreSql or DatabaseProvider.Sqlite or DatabaseProvider.MySql => $"\"{identifier}\"",
            _ => $"[{identifier}]"
        };
    }
}
