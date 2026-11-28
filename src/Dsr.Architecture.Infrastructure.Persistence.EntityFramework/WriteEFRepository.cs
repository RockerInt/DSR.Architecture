using System.Diagnostics.CodeAnalysis;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Errors;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework;

/// <summary>
/// Repository implementation for write operations using Entity Framework Core.
/// </summary>
public class WriteEFRepository<TContext, TId, TAggregate> : IWriteRepository<TId, TAggregate>
    where TContext : DbContext
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
{
    private readonly DbContext _context;
    private readonly DbSet<TAggregate> _dbSet;
    private readonly ILogger<WriteEFRepository<TContext, TId, TAggregate>> _logger;

    public WriteEFRepository(IUnitOfWork<TContext> unitOfWork, ILogger<WriteEFRepository<TContext, TId, TAggregate>> logger)
    {
        _context = unitOfWork.Context;
        _dbSet = _context.Set<TAggregate>();
        _logger = logger;
    }

    public WriteEFRepository(ITransactionalEFUnitOfWork unitOfWork, ILogger<WriteEFRepository<TContext, TId, TAggregate>> logger)
    {
        _context = unitOfWork.Accessor.DbContexts.FirstOrDefault(x => x is TContext)
            ?? throw new InvalidOperationException($"No DbContext of type {typeof(TContext).Name} found in the unit of work.");
        _dbSet = _context.Set<TAggregate>();
        _logger = logger;
    }

    public async Task<Outcome<TAggregate>> AddAsync(TAggregate entity, CancellationToken cancellationToken = default)
    {
        if (entity is null)
        {
            return Outcome<TAggregate>.Failure(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                "Entity cannot be null."));
        }

        try
        {
            await _dbSet.AddAsync(entity, cancellationToken).ConfigureAwait(false);
            return Outcome<TAggregate>.Success(entity);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while adding the entity.");
            return Outcome<TAggregate>.Failure(EfErrorTranslator.Translate(ex));
        }
    }

    [SuppressMessage("Naming", "CA1725:Parameter names should match base declaration", Justification = "Public surface: renaming or reshaping this member is an L3 break (CLAUDE.md §B, §C.3). Existing instance only; new code is still checked. Renaming 'entities' to 'aggregates' breaks named-argument callers.")]
    public async Task<Outcome<ICollection<TAggregate>>> AddRangeAsync(ICollection<TAggregate> entities, CancellationToken cancellationToken = default)
    {
        if (entities is null || entities.Count == 0)
        {
            return Outcome<ICollection<TAggregate>>.Failure(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                "Entities collection cannot be null or empty."));
        }

        try
        {
            await _dbSet.AddRangeAsync(entities, cancellationToken).ConfigureAwait(false);
            return Outcome<ICollection<TAggregate>>.Success(entities);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while adding the entities.");
            return Outcome<ICollection<TAggregate>>.Failure(EfErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<TAggregate>> UpdateAsync(TAggregate entity, CancellationToken cancellationToken = default)
    {
        if (entity is null)
        {
            return Outcome<TAggregate>.Failure(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                "Entity cannot be null."));
        }
        if (entity.Id is null)
        {
            return Outcome<TAggregate>.Failure(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                "Entity ID cannot be null."));
        }

        try
        {
            if (!await _dbSet.AnyAsync(e => e.Id!.Equals(entity.Id), cancellationToken).ConfigureAwait(false))
            {
                return Outcome<TAggregate>.Failure(new Error(
                    ErrorCatalog.ResourceNotFound,
                    ErrorCategory.NotFound,
                    "Entity not found in the database."));
            }

            _context.Entry(entity).State = EntityState.Modified;
            return Outcome<TAggregate>.Success(entity);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while updating the entity.");
            return Outcome<TAggregate>.Failure(EfErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome> RemoveAsync(ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default)
    {
        if (specification.Criteria is null)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                "The criteria of the specification cannot be null."));
        }

        try
        {
            var entity = await _dbSet.FirstOrDefaultAsync(specification.Criteria, cancellationToken).ConfigureAwait(false);
            if (entity != null)
                _dbSet.Remove(entity);

            return Outcome.Success();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while removing the entity by specification.");
            return Outcome.Failure(EfErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome> RemoveByIdAsync(TId id, CancellationToken cancellationToken = default)
    {
        if (id is null)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                "ID cannot be null."));
        }

        try
        {
            var entity = await _dbSet.FindAsync([id], cancellationToken).ConfigureAwait(false);
            if (entity != null)
                _dbSet.Remove(entity);

            return Outcome.Success();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while removing the entity by ID.");
            return Outcome.Failure(EfErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome> RemoveRangeAsync(ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default)
    {
        if (specification.Criteria is null)
        {
            return Outcome.Failure(new Error(
                ErrorCatalog.ValidationFailed,
                ErrorCategory.Validation,
                "Filter expression cannot be null."));
        }

        try
        {
            var entities = await _dbSet.Where(specification.Criteria).ToListAsync(cancellationToken).ConfigureAwait(false);
            if (entities is not null && entities.Count != 0)
                _dbSet.RemoveRange(entities);

            return Outcome.Success();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while removing entities by specification.");
            return Outcome.Failure(EfErrorTranslator.Translate(ex));
        }
    }
}
