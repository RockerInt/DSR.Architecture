using System.Globalization;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Enums;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Abstractions;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Errors;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Query.Translators;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using IAsyncPolicy = Polly.IAsyncPolicy;
using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Repositories;

/// <summary>
/// Repository implementation for read operations using MongoDB.
/// </summary>
public class MongoReadRepository<TContext, TId, TAggregate> : IReadRepository<TId, TAggregate>
    where TContext : MongoDbContext
    where TId : IEquatable<TId>, IComparable<TId>
    where TAggregate : AggregateRoot<TId>, IAggregateRoot<TId>, IMongoEntity<TId>
{
    protected readonly TContext Context;
    protected readonly IMongoCollection<TAggregate> Collection;
    protected readonly ILogger<MongoReadRepository<TContext, TId, TAggregate>> Logger;
    private readonly IAsyncPolicy _resiliencePolicy;

    public MongoReadRepository(
        IUnitOfWork<TContext> unitOfWork,
        ILogger<MongoReadRepository<TContext, TId, TAggregate>> logger,
        IAsyncPolicy resiliencePolicy)
    {
        Context = unitOfWork.Context;
        Collection = Context.GetCollection<TAggregate>();
        Logger = logger;
        _resiliencePolicy = resiliencePolicy ?? throw new ArgumentNullException(nameof(resiliencePolicy));
    }

    public async Task<Outcome<IEnumerable<TAggregate>>> ListAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = BuildFilter(specification);
            var results = await _resiliencePolicy.ExecuteAsync(async ct =>
            {
                var query = FindWithSession(filter);

                if (specification.OrderByExpression is not null
                    || specification.OrderByDescendingExpression is not null)
                {
                    query = query.Sort(SortTranslator.BuildSort(specification));
                }

                if (specification.Skip.HasValue)
                    query = query.Skip(specification.Skip.Value);

                if (specification.Take.HasValue)
                    query = query.Limit(specification.Take.Value);

                return await query.ToListAsync(ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            return Outcome<IEnumerable<TAggregate>>.Success(results);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while retrieving entities by specification.");
            return Outcome<IEnumerable<TAggregate>>.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<IEnumerable<TProjected>>> ListAsync<TProjected>(
        ISpecification<TId, TAggregate> specification,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = BuildFilter(specification);
            var results = await _resiliencePolicy.ExecuteAsync(async ct =>
            {
                var query = FindWithSession(filter).Project(projection);

                if (specification.OrderByExpression is not null
                    || specification.OrderByDescendingExpression is not null)
                {
                    query = query.Sort(SortTranslator.BuildSort(specification));
                }

                if (specification.Skip.HasValue)
                    query = query.Skip(specification.Skip.Value);

                if (specification.Take.HasValue)
                    query = query.Limit(specification.Take.Value);

                return await query.ToListAsync(ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            return Outcome<IEnumerable<TProjected>>.Success(results);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while retrieving and projecting entities.");
            return Outcome<IEnumerable<TProjected>>.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<TAggregate>> GetAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = BuildFilter(specification);

            var serverLimit = specification.SpecCardinality switch
            {
                SpecificationResultCardinality.First => 1,
                SpecificationResultCardinality.FirstOrDefault => 1,
                SpecificationResultCardinality.Single => 2,
                SpecificationResultCardinality.SingleOrDefault => 2,
                _ => (int?)null
            };

            var results = await _resiliencePolicy.ExecuteAsync(async ct =>
            {
                var query = FindWithSession(filter);
                if (serverLimit.HasValue)
                    query = query.Limit(serverLimit.Value);
                return await query.ToListAsync(ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            if (specification.SpecCardinality is SpecificationResultCardinality.Single
                                              or SpecificationResultCardinality.SingleOrDefault
                && results.Count > 1)
            {
                throw new InvalidOperationException(
                    $"Sequence for {typeof(TAggregate).Name} contains more than one matching element.");
            }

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
            Logger.LogError(ex, "An error occurred while retrieving the entity by specification.");
            return Outcome<TAggregate>.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<TAggregate>> GetByIdAsync(
        TId id,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = Builders<TAggregate>.Filter.Eq(e => e.Id, id);
            var result = await _resiliencePolicy.ExecuteAsync(
                ct => FindWithSession(filter).SingleOrDefaultAsync(ct),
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
            Logger.LogError(ex, "An error occurred while retrieving the entity by ID.");
            return Outcome<TAggregate>.Failure(MongoErrorTranslator.Translate(ex));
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
                "Scalar operation requires an analytics specification."));
        }

        try
        {
            var filter = BuildFilter(specification);
            var pipeline = PipelineBuilder.BuildScalarPipeline<T, TId, TAggregate>(analyticsSpec, filter);

            var result = await _resiliencePolicy.ExecuteAsync(
                ct => AggregateFirstOrDefaultWithSessionAsync(pipeline, ct),
                cancellationToken).ConfigureAwait(false);

            if (result is not null && result.Contains("Value"))
            {
                var value = result["Value"];
                var mapped = BsonTypeMapper.MapToDotNetValue(value);
                return Outcome<T>.Success((T)Convert.ChangeType(mapped, typeof(T), CultureInfo.CurrentCulture));
            }

            return Outcome<T>.Success(default);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while retrieving the scalar value.");
            return Outcome<T>.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<bool>> AnyAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = BuildFilter(specification);
            var exists = await _resiliencePolicy.ExecuteAsync(
                ct => FindWithSession(filter).Limit(1).AnyAsync(ct),
                cancellationToken).ConfigureAwait(false);
            return Outcome<bool>.Success(exists);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while checking if any entity matches the specification.");
            return Outcome<bool>.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<int>> CountAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = BuildFilter(specification);
            var count = await _resiliencePolicy.ExecuteAsync(async ct =>
            {
                return Context.Session is not null && Context.Session.IsInTransaction
                    ? await Collection.CountDocumentsAsync(Context.Session, filter, cancellationToken: ct).ConfigureAwait(false)
                    : await Collection.CountDocumentsAsync(filter, cancellationToken: ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            return Outcome<int>.Success(checked((int)count));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while counting entities.");
            return Outcome<int>.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    public async Task<Outcome<IEnumerable<dynamic>>> ListDynamicAsync(
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (specification is IAnalyticsSpecification<TId, TAggregate> analyticsSpec)
            {
                var filter = BuildFilter(specification);
                var pipeline = PipelineBuilder.BuildAnalyticsPipeline(Collection, analyticsSpec, filter);

                var results = await _resiliencePolicy.ExecuteAsync(
                    ct => AggregateWithSessionAsync(pipeline, ct),
                    cancellationToken).ConfigureAwait(false);

                return Outcome<IEnumerable<dynamic>>.Success(results.Cast<dynamic>());
            }

            var fallbackFilter = BuildFilter(specification);
            var fallbackResults = await _resiliencePolicy.ExecuteAsync(
                ct => FindWithSession(fallbackFilter).ToListAsync(ct),
                cancellationToken).ConfigureAwait(false);

            return Outcome<IEnumerable<dynamic>>.Success(fallbackResults.Cast<dynamic>());
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while retrieving dynamic entities.");
            return Outcome<IEnumerable<dynamic>>.Failure(MongoErrorTranslator.Translate(ex));
        }
    }

    private IFindFluent<TAggregate, TAggregate> FindWithSession(FilterDefinition<TAggregate> filter)
    {
        return Context.Session is not null && Context.Session.IsInTransaction
            ? Collection.Find(Context.Session, filter)
            : Collection.Find(filter);
    }

    private async Task<List<BsonDocument>> AggregateWithSessionAsync(
        List<BsonDocument> pipeline,
        CancellationToken cancellationToken)
    {
        if (Context.Session is not null && Context.Session.IsInTransaction)
        {
            return await Collection
                .Aggregate<BsonDocument>(Context.Session, pipeline, cancellationToken: cancellationToken)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
        }

        return await Collection
            .Aggregate<BsonDocument>(pipeline, cancellationToken: cancellationToken)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<BsonDocument?> AggregateFirstOrDefaultWithSessionAsync(
        List<BsonDocument> pipeline,
        CancellationToken cancellationToken)
    {
        if (Context.Session is not null && Context.Session.IsInTransaction)
        {
            return await Collection
                .Aggregate<BsonDocument>(Context.Session, pipeline, cancellationToken: cancellationToken)
                .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }

        return await Collection
            .Aggregate<BsonDocument>(pipeline, cancellationToken: cancellationToken)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    protected virtual FilterDefinition<TAggregate> BuildFilter(ISpecification<TId, TAggregate> specification)
    {
        if (specification.Criteria is null)
            return Builders<TAggregate>.Filter.Empty;

        return FilterTranslator.Translate(specification.Criteria);
    }
}
