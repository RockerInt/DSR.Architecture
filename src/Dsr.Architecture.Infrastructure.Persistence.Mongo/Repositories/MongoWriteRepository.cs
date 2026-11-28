using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Abstractions;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Concurrency;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Errors;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Query.Translators;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using IAsyncPolicy = Polly.IAsyncPolicy;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Repositories;

/// <summary>
/// Repository implementation for write operations using MongoDB.
/// </summary>
public class MongoWriteRepository<TContext, TId, TAggregate> : IWriteRepository<TId, TAggregate>
    where TContext : MongoDbContext
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>, IMongoEntity<TId>
{
    protected readonly TContext Context;
    protected readonly IMongoCollection<TAggregate> Collection;
    protected readonly ILogger<MongoWriteRepository<TContext, TId, TAggregate>> Logger;
    private readonly IConcurrencyStrategy _concurrencyStrategy;
    private readonly IAsyncPolicy _resiliencePolicy;

    public MongoWriteRepository(
        IUnitOfWork<TContext> unitOfWork,
        ILogger<MongoWriteRepository<TContext, TId, TAggregate>> logger,
        IConcurrencyStrategy concurrencyStrategy,
        IAsyncPolicy resiliencePolicy)
    {
        Context = unitOfWork.Context;
        Collection = Context.GetCollection<TAggregate>();
        Logger = logger;
        _concurrencyStrategy = concurrencyStrategy;
        _resiliencePolicy = resiliencePolicy ?? throw new ArgumentNullException(nameof(resiliencePolicy));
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
                "Aggregate cannot be null."));
        }

        try
        {
            if (aggregate is IMongoEntity<TId> mongoEntity)
            {
                mongoEntity.CreatedAt = DateTime.UtcNow;
                mongoEntity.Version = 1;
            }

            await _resiliencePolicy.ExecuteAsync(async ct =>
            {
                if (Context.Session is not null && Context.Session.IsInTransaction)
                    await Collection.InsertOneAsync(Context.Session, aggregate, cancellationToken: ct).ConfigureAwait(false);
                else
                    await Collection.InsertOneAsync(aggregate, cancellationToken: ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            return Outcome<TAggregate>.Success(aggregate);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while adding the entity.");
            return Outcome<TAggregate>.Failure(MongoErrorTranslator.Translate(ex));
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
                "Aggregates collection cannot be null or empty."));
        }

        try
        {
            var utcNow = DateTime.UtcNow;
            foreach (var aggregate in aggregates)
            {
                if (aggregate is IMongoEntity<TId> mongoEntity)
                {
                    mongoEntity.CreatedAt = utcNow;
                    mongoEntity.Version = 1;
                }
            }

            await _resiliencePolicy.ExecuteAsync(async ct =>
            {
                if (Context.Session is not null && Context.Session.IsInTransaction)
                    await Collection.InsertManyAsync(Context.Session, aggregates, cancellationToken: ct).ConfigureAwait(false);
                else
                    await Collection.InsertManyAsync(aggregates, cancellationToken: ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            return Outcome<ICollection<TAggregate>>.Success(aggregates);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while adding multiple entities.");
            return Outcome<ICollection<TAggregate>>.Failure(MongoErrorTranslator.Translate(ex));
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
                "Aggregate cannot be null."));
        }

        try
        {
            var modifiedAt = DateTime.UtcNow;
            var filter = BuildOptimisticFilter(aggregate);
            var update = BuildPartialUpdate(aggregate, modifiedAt);

            var result = await _resiliencePolicy.ExecuteAsync(async ct =>
            {
                return Context.Session is not null && Context.Session.IsInTransaction
                    ? await Collection.UpdateOneAsync(Context.Session, filter, update, cancellationToken: ct).ConfigureAwait(false)
                    : await Collection.UpdateOneAsync(filter, update, cancellationToken: ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            if (result.MatchedCount == 0)
            {
                var idFilter = Builders<TAggregate>.Filter.Eq(e => e.Id, aggregate.Id);
                var currentFind = Context.Session is not null && Context.Session.IsInTransaction
                    ? Collection.Find(Context.Session, idFilter)
                    : Collection.Find(idFilter);

                var currentEntity = await currentFind.SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

                if (currentEntity is null)
                {
                    return Outcome<TAggregate>.Failure(new Error(
                        ErrorCatalog.ResourceNotFound,
                        ErrorCategory.NotFound,
                        $"Entity with ID {aggregate.Id} not found."));
                }

                await _concurrencyStrategy.ResolveConflictAsync<TId, TAggregate>(
                    currentEntity, aggregate, cancellationToken).ConfigureAwait(false);

                return Outcome<TAggregate>.Failure(new Error(
                    ErrorCatalog.PersistenceConcurrency,
                    ErrorCategory.Concurrency,
                    $"Concurrency conflict on {typeof(TAggregate).Name} ID {aggregate.Id}: conflict resolved without retrying. Reload and retry the operation."));
            }

            if (aggregate is IMongoEntity<TId> mongoEntity)
            {
                mongoEntity.Version++;
                mongoEntity.ModifiedAt = modifiedAt;
            }

            return Outcome<TAggregate>.Success(aggregate);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while updating the entity.");
            return Outcome<TAggregate>.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome> RemoveAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = BuildFilter(specification);
            await _resiliencePolicy.ExecuteAsync(async ct =>
            {
                if (Context.Session is not null && Context.Session.IsInTransaction)
                    await Collection.DeleteOneAsync(Context.Session, filter, options: null, ct).ConfigureAwait(false);
                else
                    await Collection.DeleteOneAsync(filter, cancellationToken: ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            return Outcome.Success();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while removing the entity by specification.");
            return Outcome.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome> RemoveByIdAsync(
        TId id,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = Builders<TAggregate>.Filter.Eq(e => e.Id, id);
            await _resiliencePolicy.ExecuteAsync(async ct =>
            {
                if (Context.Session is not null && Context.Session.IsInTransaction)
                    await Collection.DeleteOneAsync(Context.Session, filter, options: null, ct).ConfigureAwait(false);
                else
                    await Collection.DeleteOneAsync(filter, cancellationToken: ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            return Outcome.Success();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while removing the entity by ID.");
            return Outcome.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome> RemoveRangeAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = BuildFilter(specification);
            await _resiliencePolicy.ExecuteAsync(async ct =>
            {
                if (Context.Session is not null && Context.Session.IsInTransaction)
                    await Collection.DeleteManyAsync(Context.Session, filter, options: null, ct).ConfigureAwait(false);
                else
                    await Collection.DeleteManyAsync(filter, cancellationToken: ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            return Outcome.Success();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while removing multiple entities.");
            return Outcome.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    private static FilterDefinition<TAggregate> BuildOptimisticFilter(TAggregate aggregate)
    {
        var builder = Builders<TAggregate>.Filter;
        var filter = builder.Eq(e => e.Id, aggregate.Id);

        if (aggregate is IMongoEntity<TId> mongoEntity)
            filter &= builder.Eq(e => ((IMongoEntity<TId>)e).Version, mongoEntity.Version);

        return filter;
    }

    private static UpdateDefinition<TAggregate> BuildPartialUpdate(TAggregate aggregate, DateTime modifiedAt)
    {
        var doc = aggregate.ToBsonDocument();
        var builder = Builders<TAggregate>.Update;

        var updates = new List<UpdateDefinition<TAggregate>>
        {
            builder.Inc(e => ((IMongoEntity<TId>)e).Version, 1),
            builder.Set(e => ((IMongoEntity<TId>)e).ModifiedAt, modifiedAt)
        };

        var excluded = new HashSet<string>(StringComparer.Ordinal)
            { "_id", "version", "createdAt", "modifiedAt" };

        foreach (var element in doc.Elements)
        {
            if (!excluded.Contains(element.Name))
                updates.Add(builder.Set(element.Name, element.Value));
        }

        return builder.Combine(updates);
    }

    protected virtual FilterDefinition<TAggregate> BuildFilter(
        ISpecification<TId, TAggregate> specification)
    {
        if (specification.Criteria is null)
            return Builders<TAggregate>.Filter.Empty;

        return FilterTranslator.Translate(specification.Criteria);
    }
}
