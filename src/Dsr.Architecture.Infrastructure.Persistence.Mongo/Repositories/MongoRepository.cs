using System.Linq.Expressions;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Abstractions;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Concurrency;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using Microsoft.Extensions.Logging;
using IAsyncPolicy = Polly.IAsyncPolicy;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Repositories;

/// <summary>
/// Unified repository over MongoDB. Composes <see cref="MongoReadRepository{TContext, TId, TAggregate}"/>
/// and <see cref="MongoWriteRepository{TContext, TId, TAggregate}"/> over the same unit of work and
/// delegates every operation to them without adding semantics.
/// </summary>
/// <typeparam name="TContext">The MongoDB context type.</typeparam>
/// <typeparam name="TId">The aggregate identifier type.</typeparam>
/// <typeparam name="TAggregate">The aggregate type.</typeparam>
public class MongoRepository<TContext, TId, TAggregate> : IRepository<TId, TAggregate>
    where TContext : MongoDbContext
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>, IMongoEntity<TId>
{
    private readonly MongoReadRepository<TContext, TId, TAggregate> _readRepository;
    private readonly MongoWriteRepository<TContext, TId, TAggregate> _writeRepository;

    /// <summary>Initializes a new instance of <see cref="MongoRepository{TContext, TId, TAggregate}"/>.</summary>
    public MongoRepository(
        IUnitOfWork<TContext> unitOfWork,
        ILogger<MongoReadRepository<TContext, TId, TAggregate>> readLogger,
        ILogger<MongoWriteRepository<TContext, TId, TAggregate>> writeLogger,
        IConcurrencyStrategy concurrencyStrategy,
        IAsyncPolicy resiliencePolicy)
    {
        _readRepository = new MongoReadRepository<TContext, TId, TAggregate>(unitOfWork, readLogger, resiliencePolicy);
        _writeRepository = new MongoWriteRepository<TContext, TId, TAggregate>(
            unitOfWork, writeLogger, concurrencyStrategy, resiliencePolicy);
    }

    /// <inheritdoc />
    public Task<Outcome<IEnumerable<TAggregate>>> ListAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
        => _readRepository.ListAsync(specification, cancellationToken);

    /// <inheritdoc />
    public Task<Outcome<IEnumerable<TProjected>>> ListAsync<TProjected>(
        ISpecification<TId, TAggregate> specification,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken cancellationToken = default)
        => _readRepository.ListAsync(specification, projection, cancellationToken);

    /// <inheritdoc />
    public Task<Outcome<IEnumerable<dynamic>>> ListDynamicAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
        => _readRepository.ListDynamicAsync(specification, cancellationToken);

    /// <inheritdoc />
    public Task<Outcome<TAggregate>> GetAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
        => _readRepository.GetAsync(specification, cancellationToken);

    /// <inheritdoc />
    public Task<Outcome<TAggregate>> GetByIdAsync(TId id, CancellationToken cancellationToken = default)
        => _readRepository.GetByIdAsync(id, cancellationToken);

    /// <inheritdoc />
    public Task<Outcome<T>> GetScalarAsync<T>(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default) where T : struct
        => _readRepository.GetScalarAsync<T>(specification, cancellationToken);

    /// <inheritdoc />
    public Task<Outcome<bool>> AnyAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
        => _readRepository.AnyAsync(specification, cancellationToken);

    /// <inheritdoc />
    public Task<Outcome<int>> CountAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
        => _readRepository.CountAsync(specification, cancellationToken);

    /// <inheritdoc />
    public Task<Outcome<TAggregate>> AddAsync(TAggregate aggregate, CancellationToken cancellationToken = default)
        => _writeRepository.AddAsync(aggregate, cancellationToken);

    /// <inheritdoc />
    public Task<Outcome<ICollection<TAggregate>>> AddRangeAsync(
        ICollection<TAggregate> aggregates,
        CancellationToken cancellationToken = default)
        => _writeRepository.AddRangeAsync(aggregates, cancellationToken);

    /// <inheritdoc />
    public Task<Outcome<TAggregate>> UpdateAsync(TAggregate aggregate, CancellationToken cancellationToken = default)
        => _writeRepository.UpdateAsync(aggregate, cancellationToken);

    /// <inheritdoc />
    public Task<Outcome> RemoveAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
        => _writeRepository.RemoveAsync(specification, cancellationToken);

    /// <inheritdoc />
    public Task<Outcome> RemoveByIdAsync(TId id, CancellationToken cancellationToken = default)
        => _writeRepository.RemoveByIdAsync(id, cancellationToken);

    /// <inheritdoc />
    public Task<Outcome> RemoveRangeAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
        => _writeRepository.RemoveRangeAsync(specification, cancellationToken);
}
