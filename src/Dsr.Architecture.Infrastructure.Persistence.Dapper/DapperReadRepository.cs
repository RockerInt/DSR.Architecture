using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.Dapper.Errors;
using Dsr.Architecture.Infrastructure.Persistence.Dapper.Specifications;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper;

/// <summary>
/// Repository implementation for read operations using Dapper.
/// </summary>
public class DapperReadRepository<TContext, TId, TAggregate> : IReadRepository<TId, TAggregate>
    where TContext : DapperDbContext
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
{
    protected readonly TContext Context;
    protected readonly IDapperSpecificationEvaluator Evaluator;
    protected readonly ILogger<DapperReadRepository<TContext, TId, TAggregate>> Logger;

    public DapperReadRepository(
        IUnitOfWork<TContext> unitOfWork,
        IDapperSpecificationEvaluator evaluator,
        ILogger<DapperReadRepository<TContext, TId, TAggregate>> logger)
    {
        Context = unitOfWork.Context;
        Evaluator = evaluator;
        Logger = logger;
    }

    public async Task<Outcome<IEnumerable<TAggregate>>> ListAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var results = await Evaluator.ExecuteAsync(
                Context.Connection,
                specification,
                Context.Transaction,
                cancellationToken).ConfigureAwait(false);
            return Outcome<IEnumerable<TAggregate>>.Success(results);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while retrieving entities by specification.");
            return Outcome<IEnumerable<TAggregate>>.Failure(DapperErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<IEnumerable<TProjected>>> ListAsync<TProjected>(
        ISpecification<TId, TAggregate> specification,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var results = await Evaluator.ExecuteAsync(
                Context.Connection,
                specification,
                projection,
                Context.Transaction,
                cancellationToken).ConfigureAwait(false);
            return Outcome<IEnumerable<TProjected>>.Success(results);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while retrieving projected entities by specification.");
            return Outcome<IEnumerable<TProjected>>.Failure(DapperErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<IEnumerable<dynamic>>> ListDynamicAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        if (specification is not IAnalyticsSpecification<TId, TAggregate> analyticsSpec)
        {
            return Outcome<IEnumerable<dynamic>>.Failure(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                "Specification must be IAnalyticsSpecification."));
        }

        try
        {
            var results = await Evaluator.ExecuteDynamicAsync(
                Context.Connection,
                analyticsSpec,
                Context.Transaction,
                cancellationToken).ConfigureAwait(false);
            return Outcome<IEnumerable<dynamic>>.Success(results);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while retrieving dynamic entities by specification.");
            return Outcome<IEnumerable<dynamic>>.Failure(DapperErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<TAggregate>> GetAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var results = await Evaluator.ExecuteAsync(
                Context.Connection,
                specification,
                Context.Transaction,
                cancellationToken).ConfigureAwait(false);

            var entity = results.FirstOrDefault();
            if (entity is null)
            {
                return Outcome<TAggregate>.Failure(new Error(
                    ErrorCatalog.ResourceNotFound,
                    ErrorCategory.NotFound,
                    "Aggregate not found for specification."));
            }

            return Outcome<TAggregate>.Success(entity);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while retrieving entity by specification.");
            return Outcome<TAggregate>.Failure(DapperErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<TAggregate>> GetByIdAsync(
        TId id,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await Evaluator.GetByIdAsync<TId, TAggregate>(
                Context.Connection,
                id,
                Context.Transaction,
                cancellationToken).ConfigureAwait(false);

            if (result is null)
            {
                return Outcome<TAggregate>.Failure(new Error(
                    ErrorCatalog.ResourceNotFound,
                    ErrorCategory.NotFound,
                    $"Aggregate with id '{id}' not found."));
            }

            return Outcome<TAggregate>.Success(result);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while retrieving entity by ID.");
            return Outcome<TAggregate>.Failure(DapperErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<T>> GetScalarAsync<T>(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default) where T : struct
    {
        if (specification is not IAnalyticsSpecification<TId, TAggregate> analyticsSpec)
        {
            return Outcome<T>.Failure(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                "Specification must be IAnalyticsSpecification."));
        }

        try
        {
            var result = await Evaluator.ExecuteScalarAsync<T, TId, TAggregate>(
                Context.Connection,
                analyticsSpec,
                Context.Transaction,
                cancellationToken).ConfigureAwait(false);
            return Outcome<T>.Success(result);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while retrieving scalar value by specification.");
            return Outcome<T>.Failure(DapperErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<bool>> AnyAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var results = await Evaluator.ExecuteAsync(
                Context.Connection,
                specification,
                Context.Transaction,
                cancellationToken).ConfigureAwait(false);
            return Outcome<bool>.Success(results.Count > 0);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while checking entity existence by specification.");
            return Outcome<bool>.Failure(DapperErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<int>> CountAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        if (specification is not IAnalyticsSpecification<TId, TAggregate> analyticsSpec)
        {
            return Outcome<int>.Failure(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                "Specification must be IAnalyticsSpecification for CountAsync."));
        }

        try
        {
            var result = await Evaluator.ExecuteScalarAsync<int, TId, TAggregate>(
                Context.Connection,
                analyticsSpec,
                Context.Transaction,
                cancellationToken).ConfigureAwait(false);
            return Outcome<int>.Success(result);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while counting entities by specification.");
            return Outcome<int>.Failure(DapperErrorTranslator.Translate(ex));
        }
    }
}
