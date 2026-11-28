using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Domain.Specifications.Enums;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using MongoDB.Bson;
using MongoDB.Driver;
using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Specifications;

/// <summary>
/// Builds MongoDB aggregation pipeline stages from IAnalyticsSpecification.
/// </summary>
public static class MongoAggregationBuilder
{
    /// <summary>
    /// Builds the complete aggregation pipeline from an analytics specification.
    /// </summary>
    public static List<BsonDocument> BuildPipeline<TId, TAggregate>(
        IAnalyticsSpecification<TId, TAggregate> specification,
        FilterDefinition<TAggregate> filter)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var pipeline = new List<BsonDocument>();

        // $match stage from criteria
        if (filter is not null && filter != Builders<TAggregate>.Filter.Empty)
        {
            pipeline.Add(new BsonDocument("$match", filter.ToBsonDocument()));
        }

        // $group stage
        if (specification.GroupByExpression is not null || specification.Aggregations.Count > 0)
        {
            pipeline.Add(BuildGroupStage(specification));
        }

        // $match stage for Having (filter after group)
        if (specification.HavingExpression is not null)
        {
            pipeline.Add(BuildHavingStage(specification));
        }

        // $project stage
        if (specification.Projection is not null)
        {
            pipeline.Add(BuildProjectStage(specification));
        }

        // $sort stage
        if (specification.OrderByExpression is not null || specification.OrderByDescendingExpression is not null)
        {
            pipeline.Add(BuildSortStage(specification));
        }

        // $skip and $limit stages
        if (specification.Skip.HasValue)
        {
            pipeline.Add(new BsonDocument("$skip", specification.Skip.Value));
        }

        if (specification.Take.HasValue)
        {
            pipeline.Add(new BsonDocument("$limit", specification.Take.Value));
        }

        return pipeline;
    }

    /// <summary>
    /// Builds the $group stage from an analytics specification.
    /// </summary>
    public static BsonDocument BuildGroupStage<TId, TAggregate>(IAnalyticsSpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var groupId = specification.GroupByExpression is not null
            ? MongoGroupByBuilder.BuildGroupKey(specification.GroupByExpression)
            : BsonNull.Value;

        var groupDoc = new BsonDocument("_id", groupId);

        // Add aggregations
        foreach (var agg in specification.Aggregations)
        {
            var accumulator = BuildAccumulator(agg);
            groupDoc.Add(agg.Alias, accumulator);
        }

        return new BsonDocument("$group", groupDoc);
    }

    /// <summary>
    /// Builds the $match stage for having clause (post-group filtering).
    /// </summary>
    public static BsonDocument BuildHavingStage<TId, TAggregate>(IAnalyticsSpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        // Having expressions work on grouped results - simplified implementation
        return new BsonDocument("$match", new BsonDocument());
    }

    /// <summary>
    /// Builds the $project stage from a projection expression.
    /// </summary>
    public static BsonDocument BuildProjectStage<TId, TAggregate>(IAnalyticsSpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var projectionDoc = new BsonDocument("_id", 0);

        if (specification.Projection is not null)
        {
            // Extract field names from projection
            if (specification.Projection.Body is MemberExpression memberExpr)
            {
                projectionDoc.Add(memberExpr.Member.Name, 1);
            }
            else if (specification.Projection.Body is NewExpression newExpr)
            {
                // Handle anonymous type projections
                foreach (var arg in newExpr.Arguments)
                {
                    if (arg is MemberExpression mem)
                    {
                        projectionDoc.Add(mem.Member.Name, 1);
                    }
                }
            }
        }

        return new BsonDocument("$project", projectionDoc);
    }

    /// <summary>
    /// Builds the $sort stage from ordering expressions.
    /// </summary>
    public static BsonDocument BuildSortStage<TId, TAggregate>(ISpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var sortDoc = new BsonDocument();

        if (specification.OrderByExpression is not null &&
            specification.OrderByExpression.Body is MemberExpression orderByMember)
        {
            sortDoc.Add(orderByMember.Member.Name, 1);
        }

        if (specification.OrderByDescendingExpression is not null &&
            specification.OrderByDescendingExpression.Body is MemberExpression orderByDescMember)
        {
            sortDoc.Add(orderByDescMember.Member.Name, -1);
        }

        return new BsonDocument("$sort", sortDoc);
    }

    /// <summary>
    /// Builds a scalar aggregation pipeline (single value result).
    /// </summary>
    public static List<BsonDocument> BuildScalarPipeline<T, TId, TAggregate>(
        IAnalyticsSpecification<TId, TAggregate> specification,
        FilterDefinition<TAggregate> filter)
        where T : struct
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var pipeline = new List<BsonDocument>();

        // $match stage
        if (filter is not null && filter != Builders<TAggregate>.Filter.Empty)
        {
            pipeline.Add(new BsonDocument("$match", filter.ToBsonDocument()));
        }

        // Scalar aggregation
        if (specification.Aggregations.Count > 0)
        {
            var aggregation = specification.Aggregations.First();
            pipeline.Add(BuildScalarStage(aggregation));
        }

        return pipeline;
    }

    /// <summary>
    /// Builds a $group stage for scalar aggregation.
    /// </summary>
    public static BsonDocument BuildScalarStage(AggregationDefinition aggregation)
    {
        var accumulator = BuildAccumulator(aggregation);

        var groupDoc = new BsonDocument("_id", BsonNull.Value)
            .Add("Value", accumulator);

        return new BsonDocument("$group", groupDoc);
    }

    /// <summary>
    /// Builds the appropriate accumulator operator based on aggregation type.
    /// </summary>
    private static BsonDocument BuildAccumulator(AggregationDefinition aggregation)
    {
        return aggregation.Type switch
        {
            AggregationType.Sum => new BsonDocument("$sum", "$" + aggregation.Alias),
            AggregationType.Count => new BsonDocument("$sum", 1),
            AggregationType.Avg => new BsonDocument("$avg", "$" + aggregation.Alias),
            AggregationType.Max => new BsonDocument("$max", "$" + aggregation.Alias),
            AggregationType.Min => new BsonDocument("$min", "$" + aggregation.Alias),
            _ => new BsonDocument("$sum", "$" + aggregation.Alias)
        };
    }
}
