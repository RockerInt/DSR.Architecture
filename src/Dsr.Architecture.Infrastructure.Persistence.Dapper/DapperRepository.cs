using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.Dapper.Specifications;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using Microsoft.Extensions.Logging;
using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper;

/// <summary>
/// Combined repository implementation for Dapper.
/// </summary>
public class DapperRepository<TContext, TId, TAggregate> : IRepository<TId, TAggregate>
    where TContext : DapperDbContext
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>
{
    private readonly DapperReadRepository<TContext, TId, TAggregate> _readRepository;
    private readonly DapperWriteRepository<TContext, TId, TAggregate> _writeRepository;

    public DapperRepository(
        IUnitOfWork<TContext> unitOfWork,
        IDapperSpecificationEvaluator evaluator,
        ISqlBuilder baseSqlBuilder,
        ISqlStatementBuilder sqlBuilder,
        ILogger<DapperReadRepository<TContext, TId, TAggregate>> readLogger,
        ILogger<DapperWriteRepository<TContext, TId, TAggregate>> writeLogger)
    {
        _readRepository = new DapperReadRepository<TContext, TId, TAggregate>(
            unitOfWork, evaluator, readLogger);
        _writeRepository = new DapperWriteRepository<TContext, TId, TAggregate>(
            unitOfWork, sqlBuilder, baseSqlBuilder, writeLogger);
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

    public Task<Outcome<IEnumerable<dynamic>>> ListDynamicAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
        => _readRepository.ListDynamicAsync(specification, cancellationToken);

    public Task<Outcome<TAggregate>> GetAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
        => _readRepository.GetAsync(specification, cancellationToken);

    public Task<Outcome<TAggregate>> GetByIdAsync(
        TId id,
        CancellationToken cancellationToken = default)
        => _readRepository.GetByIdAsync(id, cancellationToken);

    public Task<Outcome<T>> GetScalarAsync<T>(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default) where T : struct
        => _readRepository.GetScalarAsync<T>(specification, cancellationToken);

    public Task<Outcome<bool>> AnyAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
        => _readRepository.AnyAsync(specification, cancellationToken);

    public Task<Outcome<int>> CountAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
        => _readRepository.CountAsync(specification, cancellationToken);

    public Task<Outcome<TAggregate>> AddAsync(
        TAggregate aggregate,
        CancellationToken cancellationToken = default)
        => _writeRepository.AddAsync(aggregate, cancellationToken);

    public Task<Outcome<ICollection<TAggregate>>> AddRangeAsync(
        ICollection<TAggregate> aggregates,
        CancellationToken cancellationToken = default)
        => _writeRepository.AddRangeAsync(aggregates, cancellationToken);

    public Task<Outcome<TAggregate>> UpdateAsync(
        TAggregate aggregate,
        CancellationToken cancellationToken = default)
        => _writeRepository.UpdateAsync(aggregate, cancellationToken);

    public Task<Outcome> RemoveAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
        => _writeRepository.RemoveAsync(specification, cancellationToken);

    public Task<Outcome> RemoveByIdAsync(
        TId id,
        CancellationToken cancellationToken = default)
        => _writeRepository.RemoveByIdAsync(id, cancellationToken);

    public Task<Outcome> RemoveRangeAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
        => _writeRepository.RemoveRangeAsync(specification, cancellationToken);
}
