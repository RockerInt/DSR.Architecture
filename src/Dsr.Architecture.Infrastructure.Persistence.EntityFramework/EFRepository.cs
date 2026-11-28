using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries.Interfaces;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework;

/// <summary>
/// Repository implementation for managing aggregates using Entity Framework Core.
/// This repository acts as a composite wrapper, delegating read operations to <see cref="ReadEFRepository{TContext, TId, TAggregate}"/>
/// and write operations to <see cref="WriteEFRepository{TContext, TId, TAggregate}"/>.
/// </summary>
public class EFRepository<TContext, TId, TAggregate> : IRepository<TId, TAggregate>, IReadRepository<TId, TAggregate>, IWriteRepository<TId, TAggregate>
    where TContext : DbContext
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
{
    private readonly ReadEFRepository<TContext, TId, TAggregate> _readRepository;
    private readonly WriteEFRepository<TContext, TId, TAggregate> _writeRepository;

    public EFRepository(
        IUnitOfWork<TContext> unitOfWork,
        ICompiledSpecificationExecutor executor,
        ILogger<ReadEFRepository<TContext, TId, TAggregate>> loggerReader,
        ILogger<WriteEFRepository<TContext, TId, TAggregate>> loggerWriter)
    {
        _readRepository = new ReadEFRepository<TContext, TId, TAggregate>(unitOfWork, executor, loggerReader);
        _writeRepository = new WriteEFRepository<TContext, TId, TAggregate>(unitOfWork, loggerWriter);
    }

    public EFRepository(
        ITransactionalEFUnitOfWork unitOfWork,
        ICompiledSpecificationExecutor executor,
        ILogger<ReadEFRepository<TContext, TId, TAggregate>> loggerReader,
        ILogger<WriteEFRepository<TContext, TId, TAggregate>> loggerWriter)
    {
        _readRepository = new ReadEFRepository<TContext, TId, TAggregate>(unitOfWork, executor, loggerReader);
        _writeRepository = new WriteEFRepository<TContext, TId, TAggregate>(unitOfWork, loggerWriter);
    }

    public Task<Outcome<IEnumerable<TAggregate>>> ListAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
        => _readRepository.ListAsync(specification, cancellationToken);

    public Task<Outcome<IEnumerable<TProjected>>> ListAsync<TProjected>(
        ISpecification<TId, TAggregate> specification,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken cancellationToken = default)
        => _readRepository.ListAsync(specification, projection, cancellationToken);

    public Task<Outcome<TAggregate>> GetAsync(ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default)
        => _readRepository.GetAsync(specification, cancellationToken);

    public Task<Outcome<TAggregate>> GetByIdAsync(TId id, CancellationToken cancellationToken = default)
        => _readRepository.GetByIdAsync(id, cancellationToken);

    public Task<Outcome<T>> GetScalarAsync<T>(ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default) where T : struct
        => _readRepository.GetScalarAsync<T>(specification, cancellationToken);

    public Task<Outcome<bool>> AnyAsync(ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default)
        => _readRepository.AnyAsync(specification, cancellationToken);

    public Task<Outcome<int>> CountAsync(ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default)
        => _readRepository.CountAsync(specification, cancellationToken);

    public Task<Outcome<IEnumerable<dynamic>>> ListDynamicAsync(ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default)
        => _readRepository.ListDynamicAsync(specification, cancellationToken);

    public Task<Outcome<TAggregate>> AddAsync(TAggregate aggregate, CancellationToken cancellationToken = default)
        => _writeRepository.AddAsync(aggregate, cancellationToken);

    public Task<Outcome<ICollection<TAggregate>>> AddRangeAsync(ICollection<TAggregate> aggregates, CancellationToken cancellationToken = default)
        => _writeRepository.AddRangeAsync(aggregates, cancellationToken);

    public Task<Outcome<TAggregate>> UpdateAsync(TAggregate aggregate, CancellationToken cancellationToken = default)
        => _writeRepository.UpdateAsync(aggregate, cancellationToken);

    public Task<Outcome> RemoveAsync(ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default)
        => _writeRepository.RemoveAsync(specification, cancellationToken);

    public Task<Outcome> RemoveByIdAsync(TId id, CancellationToken cancellationToken = default)
        => _writeRepository.RemoveByIdAsync(id, cancellationToken);

    public Task<Outcome> RemoveRangeAsync(ISpecification<TId, TAggregate> specification, CancellationToken cancellationToken = default)
        => _writeRepository.RemoveRangeAsync(specification, cancellationToken);
}
