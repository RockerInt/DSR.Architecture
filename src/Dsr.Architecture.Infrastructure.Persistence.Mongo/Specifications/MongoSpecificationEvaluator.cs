using System.Globalization;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Query.Translators;
using MongoDB.Bson;
using MongoDB.Driver;
using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Specifications;

/// <summary>
/// Implementation of IMongoSpecificationEvaluator that translates specifications into MongoDB queries.
/// <para>
/// BUG-18 FIX: <see cref="ExecuteAsync{TId,TAggregate}"/> now correctly enforces
/// <see cref="Domain.Specifications.Enums.SpecificationResultCardinality.Single"/> semantics by
/// throwing <see cref="InvalidOperationException"/> when more than one document matches, instead
/// of silently returning the first document.
/// </para>
/// </summary>
public class MongoSpecificationEvaluator : IMongoSpecificationEvaluator
{
    /// <summary>Builds a filter definition from specification criteria.</summary>
    public FilterDefinition<TAggregate> BuildFilter<TId, TAggregate>(
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (specification.Criteria is null)
            return Builders<TAggregate>.Filter.Empty;

        return FilterTranslator.Translate(specification.Criteria);
    }

    /// <summary>
    /// Applies sorting to an IQueryable based on specification ordering expressions.
    /// </summary>
    public IOrderedQueryable<TAggregate> ApplySorting<TId, TAggregate>(
        IQueryable<TAggregate> query,
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (specification.OrderByExpression is not null)
            return query.OrderBy(specification.OrderByExpression);

        if (specification.OrderByDescendingExpression is not null)
            return query.OrderByDescending(specification.OrderByDescendingExpression);

        return query.OrderBy(e => e.Id);
    }

    /// <summary>
    /// Applies Skip/Take to an IQueryable based on specification paging values.
    /// </summary>
    public IQueryable<TAggregate> ApplyPaging<TId, TAggregate>(
        IQueryable<TAggregate> query,
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (specification.Skip.HasValue)
            query = query.Skip(specification.Skip.Value);

        if (specification.Take.HasValue)
            query = query.Take(specification.Take.Value);

        return query;
    }

    /// <summary>
    /// Executes a specification against a MongoDB collection and returns matching entities.
    /// <para>
    /// BUG-18 FIX: <c>Single</c> cardinality now throws <see cref="InvalidOperationException"/>
    /// when more than one document matches, as mandated by the sequence semantics contract.
    /// Previously it silently returned the first element.
    /// </para>
    /// <para>
    /// ISSUE-C4 FIX: Added optional <paramref name="session"/> parameter.  When provided,
    /// all Find operations enlist in the active transaction to maintain snapshot isolation
    /// and prevent phantom reads.
    /// </para>
    /// </summary>
    public async Task<List<TAggregate>> ExecuteAsync<TId, TAggregate>(
        IMongoCollection<TAggregate> collection,
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken,
        IClientSessionHandle? session = null)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var filter = BuildFilter(specification);
        // ISSUE-C4 FIX: propagate session to Find so reads inside a transaction
        // participate in the transaction's snapshot.
        var query  = session is not null && session.IsInTransaction
            ? collection.Find(session, filter)
            : collection.Find(filter);

        if (specification.OrderByExpression is not null
            || specification.OrderByDescendingExpression is not null)
        {
            query = query.Sort(SortTranslator.BuildSort(specification));
        }

        if (specification.Skip.HasValue)
            query = query.Skip(specification.Skip.Value);

        if (specification.Take.HasValue)
            query = query.Limit(specification.Take.Value);

        var results = await query.ToListAsync(cancellationToken).ConfigureAwait(false);

        return specification.SpecCardinality switch
        {
            Domain.Specifications.Enums.SpecificationResultCardinality.List =>
                results,

            Domain.Specifications.Enums.SpecificationResultCardinality.First =>
                results.Take(1).ToList(),

            Domain.Specifications.Enums.SpecificationResultCardinality.FirstOrDefault =>
                results.Take(1).ToList(),

            // BUG-18 FIX: Single MUST throw when more than one document is returned.
            Domain.Specifications.Enums.SpecificationResultCardinality.Single =>
                results.Count > 1
                    ? throw new InvalidOperationException(
                        $"Sequence for {typeof(TAggregate).Name} contains more than one matching element.")
                    : results,

            Domain.Specifications.Enums.SpecificationResultCardinality.SingleOrDefault =>
                results.Count > 1
                    ? throw new InvalidOperationException(
                        $"Sequence for {typeof(TAggregate).Name} contains more than one matching element.")
                    : results,

            _ => results
        };
    }

    /// <summary>
    /// Executes a specification with projection against a MongoDB collection.
    /// </summary>
    public async Task<List<TProjected>> ExecuteAsync<TId, TAggregate, TProjected>(
        IMongoCollection<TAggregate> collection,
        ISpecification<TId, TAggregate> specification,
        System.Linq.Expressions.Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken cancellationToken)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var filter = BuildFilter(specification);
        var query  = collection.Find(filter).Project(projection);

        if (specification.OrderByExpression is not null
            || specification.OrderByDescendingExpression is not null)
        {
            query = query.Sort(SortTranslator.BuildSort(specification));
        }

        if (specification.Skip.HasValue)
            query = query.Skip(specification.Skip.Value);

        if (specification.Take.HasValue)
            query = query.Limit(specification.Take.Value);

        return await query.ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes an analytics specification using the MongoDB aggregation pipeline.
    /// </summary>
    public async Task<List<dynamic>> ExecuteAnalyticsAsync<TId, TAggregate>(
        IMongoCollection<TAggregate> collection,
        IAnalyticsSpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var filter   = BuildFilter(specification);
        var pipeline = PipelineBuilder.BuildAnalyticsPipeline(collection, specification, filter);

        var result = await collection
            .Aggregate<BsonDocument>(pipeline, cancellationToken: cancellationToken)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return result.Cast<dynamic>().ToList();
    }

    /// <summary>
    /// Executes a scalar aggregation against a MongoDB collection.
    /// </summary>
    public async Task<T> ExecuteScalarAsync<T, TId, TAggregate>(
        IMongoCollection<TAggregate> collection,
        IAnalyticsSpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken)
        where T : struct
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var filter   = BuildFilter(specification);
        var pipeline = PipelineBuilder.BuildScalarPipeline<T, TId, TAggregate>(specification, filter);

        var result = await collection
            .Aggregate<BsonDocument>(pipeline, cancellationToken: cancellationToken)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

        if (result is not null && result.Contains("Value"))
        {
            var value = result["Value"];
            // ISSUE-B4 FIX: preserve original CLR type before conversion.
            var mapped = MongoDB.Bson.BsonTypeMapper.MapToDotNetValue(value);
            return (T)Convert.ChangeType(mapped, typeof(T), CultureInfo.CurrentCulture);
        }

        return default;
    }
}
