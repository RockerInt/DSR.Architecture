using Dapper;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.Dapper.Errors;
using Dsr.Architecture.Infrastructure.Persistence.Dapper.Specifications;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper;

/// <summary>
/// Repository implementation for write operations using Dapper.
/// </summary>
public class DapperWriteRepository<TContext, TId, TAggregate> : IWriteRepository<TId, TAggregate>
    where TContext : DapperDbContext
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
{
    protected readonly TContext Context;
    protected readonly ISqlStatementBuilder SqlBuilder;
    protected readonly ISqlBuilder BaseSqlBuilder;
    protected readonly ILogger<DapperWriteRepository<TContext, TId, TAggregate>> Logger;

    public DapperWriteRepository(
        IUnitOfWork<TContext> unitOfWork,
        ISqlStatementBuilder sqlBuilder,
        ISqlBuilder baseSqlBuilder,
        ILogger<DapperWriteRepository<TContext, TId, TAggregate>> logger)
    {
        Context = unitOfWork.Context;
        SqlBuilder = sqlBuilder;
        BaseSqlBuilder = baseSqlBuilder;
        Logger = logger;
    }

    public async Task<Outcome<TAggregate>> AddAsync(
        TAggregate aggregate,
        CancellationToken cancellationToken = default)
    {
        if (aggregate is null)
        {
            return Outcome<TAggregate>.Failure(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                "Entity cannot be null."));
        }

        try
        {
            var sql = SqlBuilder.BuildInsertStatement<TAggregate>();
            var parameters = SqlBuilder.BuildInsertParameters(aggregate);

            if (Context.Connection.State != System.Data.ConnectionState.Open)
                Context.Connection.Open();

            var id = await Context.Connection.ExecuteScalarAsync<TId>(
                new CommandDefinition(sql, parameters, Context.Transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);

            var idProperty = typeof(TAggregate).GetProperty("Id");
            if (idProperty != null && idProperty.CanWrite)
            {
                idProperty.SetValue(aggregate, id);
            }

            Context.TrackAffectedRows(1);
            return Outcome<TAggregate>.Success(aggregate);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while adding the entity.");
            return Outcome<TAggregate>.Failure(DapperErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<ICollection<TAggregate>>> AddRangeAsync(
        ICollection<TAggregate> aggregates,
        CancellationToken cancellationToken = default)
    {
        if (aggregates is null || aggregates.Count == 0)
        {
            return Outcome<ICollection<TAggregate>>.Failure(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                "Entities collection cannot be null or empty."));
        }

        try
        {
            var addedEntities = new List<TAggregate>();
            foreach (var aggregate in aggregates)
            {
                var outcome = await AddAsync(aggregate, cancellationToken).ConfigureAwait(false);
                if (outcome.IsSuccess && outcome.Value != null)
                {
                    addedEntities.Add(outcome.Value);
                }
                else if (!outcome.IsSuccess)
                {
                    return Outcome<ICollection<TAggregate>>.Failure(outcome.Errors);
                }
            }

            return Outcome<ICollection<TAggregate>>.Success(addedEntities);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while adding entities.");
            return Outcome<ICollection<TAggregate>>.Failure(DapperErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<TAggregate>> UpdateAsync(
        TAggregate aggregate,
        CancellationToken cancellationToken = default)
    {
        if (aggregate is null)
        {
            return Outcome<TAggregate>.Failure(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                "Entity cannot be null."));
        }

        try
        {
            var sql = SqlBuilder.BuildUpdateStatement<TAggregate>();
            var parameters = SqlBuilder.BuildUpdateParameters(aggregate);

            var rowsAffected = await Context.Connection.ExecuteAsync(
                new CommandDefinition(sql, parameters, Context.Transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            Context.TrackAffectedRows(rowsAffected);

            return Outcome<TAggregate>.Success(aggregate);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while updating the entity.");
            return Outcome<TAggregate>.Failure(DapperErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome> RemoveAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var (whereClause, parameters) = BaseSqlBuilder.BuildWhereClause(specification);
            var deleteSql = SqlBuilder.BuildDeleteStatement<TAggregate>();

            var fullSql = $"{deleteSql}{whereClause}";

            var affectedRows = await Context.Connection.ExecuteAsync(
                new CommandDefinition(fullSql, parameters, Context.Transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            Context.TrackAffectedRows(affectedRows);

            Logger.LogInformation("Removed {Count} entities matching specification.", affectedRows);
            return Outcome.Success();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while removing entities by specification.");
            return Outcome.Failure(DapperErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome> RemoveByIdAsync(
        TId id,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var sql = SqlBuilder.BuildDeleteStatement<TAggregate>();
            var parameters = new DynamicParameters();
            parameters.Add("Id", id);

            var idColumn = BaseSqlBuilder.QuoteIdentifier("Id");
            var fullSql = $"{sql} WHERE {idColumn} = @Id";

            var affectedRows = await Context.Connection.ExecuteAsync(
                new CommandDefinition(fullSql, parameters, Context.Transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);

            if (affectedRows == 0)
            {
                return Outcome.Failure(new Error(
                    ErrorCatalog.ResourceNotFound,
                    ErrorCategory.NotFound,
                    "Entity not found."));
            }

            Context.TrackAffectedRows(affectedRows);
            Logger.LogInformation("Removed entity with ID {Id}.", id);
            return Outcome.Success();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while removing entity by ID.");
            return Outcome.Failure(DapperErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome> RemoveRangeAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        return await RemoveAsync(specification, cancellationToken).ConfigureAwait(false);
    }
}
