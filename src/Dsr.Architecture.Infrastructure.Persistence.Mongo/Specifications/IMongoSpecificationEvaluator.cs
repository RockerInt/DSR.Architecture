using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using MongoDB.Driver;
using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Specifications;

/// <summary>
/// Defines an interface for evaluating specifications against MongoDB collections.
/// Translates ISpecification into MongoDB FilterDefinition and applies ordering, paging, etc.
/// </summary>
public interface IMongoSpecificationEvaluator
{
    /// <summary>
    /// Builds a filter definition from specification criteria.
    /// </summary>
    /// <typeparam name="TId">The type of the aggregate identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <param name="specification">The specification to build the filter from.</param>
    /// <returns>A FilterDefinition for the aggregate type.</returns>
    FilterDefinition<TAggregate> BuildFilter<TId, TAggregate>(ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Applies sorting to a MongoDB query based on specification ordering.
    /// </summary>
    /// <typeparam name="TId">The type of the aggregate identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <param name="query">The MongoDB queryable source.</param>
    /// <param name="specification">The specification containing ordering information.</param>
    /// <returns>An ordered queryable.</returns>
    IOrderedQueryable<TAggregate> ApplySorting<TId, TAggregate>(
        IQueryable<TAggregate> query,
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Applies paging (Skip/Take) to a MongoDB query based on specification.
    /// </summary>
    /// <typeparam name="TId">The type of the aggregate identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <param name="query">The MongoDB queryable source.</param>
    /// <param name="specification">The specification containing paging information.</param>
    /// <returns>The queryable with paging applied.</returns>
    IQueryable<TAggregate> ApplyPaging<TId, TAggregate>(
        IQueryable<TAggregate> query,
        ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Executes a specification against a MongoDB collection and returns matching entities.
    /// </summary>
    /// <typeparam name="TId">The type of the aggregate identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <param name="collection">The MongoDB collection to query.</param>
    /// <param name="specification">The specification to execute.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <param name="session">
    /// Optional active session. When provided, the Find operation enlists in the active
    /// transaction to maintain snapshot isolation (ISSUE-C4 FIX).
    /// </param>
    /// <returns>A list of matching aggregates.</returns>
    Task<List<TAggregate>> ExecuteAsync<TId, TAggregate>(
        IMongoCollection<TAggregate> collection,
        ISpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken,
        IClientSessionHandle? session = null)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Executes a specification with projection against a MongoDB collection.
    /// </summary>
    /// <typeparam name="TId">The type of the aggregate identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <typeparam name="TProjected">The type of the projected result.</typeparam>
    /// <param name="collection">The MongoDB collection to query.</param>
    /// <param name="specification">The specification to execute.</param>
    /// <param name="projection">The projection expression.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A list of projected results.</returns>
    Task<List<TProjected>> ExecuteAsync<TId, TAggregate, TProjected>(
        IMongoCollection<TAggregate> collection,
        ISpecification<TId, TAggregate> specification,
        Expression<Func<TAggregate, TProjected>> projection,
        CancellationToken cancellationToken)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Executes an analytics specification against a MongoDB collection using aggregation pipeline.
    /// </summary>
    /// <typeparam name="TId">The type of the aggregate identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <param name="collection">The MongoDB collection to query.</param>
    /// <param name="specification">The analytics specification to execute.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A list of dynamic results from the aggregation.</returns>
    Task<List<dynamic>> ExecuteAnalyticsAsync<TId, TAggregate>(
        IMongoCollection<TAggregate> collection,
        IAnalyticsSpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;

    /// <summary>
    /// Executes a scalar aggregation (Count, Sum, Avg, Max, Min) against a MongoDB collection.
    /// </summary>
    /// <typeparam name="T">The type of the scalar result.</typeparam>
    /// <typeparam name="TId">The type of the aggregate identifier.</typeparam>
    /// <typeparam name="TAggregate">The type of the aggregate.</typeparam>
    /// <param name="collection">The MongoDB collection to query.</param>
    /// <param name="specification">The analytics specification to execute.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The scalar aggregation result.</returns>
    Task<T> ExecuteScalarAsync<T, TId, TAggregate>(
        IMongoCollection<TAggregate> collection,
        IAnalyticsSpecification<TId, TAggregate> specification,
        CancellationToken cancellationToken)
        where T : struct
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>;
}
