using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Errors;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework;

/// <summary>
/// Repository implementation for read operations using Entity Framework Core.
/// </summary>
public class ReadEFRepository<TContext, TId, TAggregate> : IReadRepository<TId, TAggregate>
    where TContext : DbContext
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
{
    private readonly DbContext _context;
    private readonly ICompiledSpecificationExecutor _executor;
    private readonly ILogger<ReadEFRepository<TContext, TId, TAggregate>> _logger;

    public ReadEFRepository(
        IUnitOfWork<TContext> unitOfWork,
        ICompiledSpecificationExecutor executor,
        ILogger<ReadEFRepository<TContext, TId, TAggregate>> logger)
    {
        _context = unitOfWork.Context;
        _executor = executor;
        _logger = logger;
    }

    public ReadEFRepository(
        ITransactionalEFUnitOfWork unitOfWork,
        ICompiledSpecificationExecutor executor,
        ILogger<ReadEFRepository<TContext, TId, TAggregate>> logger)
    {
        _context = unitOfWork.Accessor.DbContexts.FirstOrDefault(x => x is TContext)
            ?? throw new InvalidOperationException($"No DbContext of type {typeof(TContext).Name} found in the unit of work.");
        _executor = executor;
        _logger = logger;
    }

    public async Task<Outcome<IEnumerable<TAggregate>>> ListAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var items = await _executor.ExecuteAsync(_context, specification, cancellationToken).ConfigureAwait(false);
            return Outcome<IEnumerable<TAggregate>>.Success(items);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while retrieving entities by specification.");
            return Outcome<IEnumerable<TAggregate>>.Failure(EfErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<IEnumerable<TProjected>>> ListAsync<TProjected>(
        ISpecification<TId, TAggregate> specification,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var items = await _executor.ExecuteAsync(_context, specification, projection, cancellationToken).ConfigureAwait(false);
            return Outcome<IEnumerable<TProjected>>.Success(items);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while retrieving and projecting entities by specification.");
            return Outcome<IEnumerable<TProjected>>.Failure(EfErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<TAggregate>> GetAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var item = await _executor.ExecuteSingleAsync(_context, specification, cancellationToken).ConfigureAwait(false);
            if (item is null)
            {
                return Outcome<TAggregate>.Failure(new Error(
                    ErrorCatalog.ResourceNotFound,
                    ErrorCategory.NotFound,
                    "Aggregate not found for specification."));
            }
            return Outcome<TAggregate>.Success(item);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while retrieving the entity by specification.");
            return Outcome<TAggregate>.Failure(EfErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<TAggregate>> GetByIdAsync(TId id, CancellationToken cancellationToken = default)
    {
        try
        {
            var item = await _context.Set<TAggregate>().FindAsync([id], cancellationToken).ConfigureAwait(false);
            if (item is null)
            {
                return Outcome<TAggregate>.Failure(new Error(
                    ErrorCatalog.ResourceNotFound,
                    ErrorCategory.NotFound,
                    $"Aggregate with id '{id}' not found."));
            }
            return Outcome<TAggregate>.Success(item);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while retrieving the entity by ID.");
            return Outcome<TAggregate>.Failure(EfErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<T>> GetScalarAsync<T>(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default) where T : struct
    {
        try
        {
            var value = await _executor.ExecuteScalarAsync<T, TId, TAggregate>(_context, specification, cancellationToken).ConfigureAwait(false);
            return Outcome<T>.Success(value);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while retrieving the scalar value by specification.");
            return Outcome<T>.Failure(EfErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<bool>> AnyAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var query = _context.Set<TAggregate>().AsNoTracking();
            if (specification.Criteria != null)
                query = query.Where(specification.Criteria);

            var exists = await query.AnyAsync(cancellationToken).ConfigureAwait(false);
            return Outcome<bool>.Success(exists);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while checking if any entity matches the specification.");
            return Outcome<bool>.Failure(EfErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<int>> CountAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var query = _context.Set<TAggregate>().AsNoTracking();
            if (specification.Criteria != null)
                query = query.Where(specification.Criteria);

            var count = await query.CountAsync(cancellationToken).ConfigureAwait(false);
            return Outcome<int>.Success(count);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while counting entities that match the specification.");
            return Outcome<int>.Failure(EfErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<IEnumerable<dynamic>>> ListDynamicAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var items = await _executor.ExecuteDynamicAsync(_context, specification, cancellationToken).ConfigureAwait(false);
            return Outcome<IEnumerable<dynamic>>.Success(items);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while retrieving dynamic entities by specification.");
            return Outcome<IEnumerable<dynamic>>.Failure(EfErrorTranslator.Translate(ex));
        }
    }
}
