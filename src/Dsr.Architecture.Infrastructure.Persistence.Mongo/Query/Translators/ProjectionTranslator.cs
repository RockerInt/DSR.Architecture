using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using MongoDB.Driver;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Query.Translators;

/// <summary>
/// Translates projection expressions to MongoDB projection definitions.
/// Handles MemberExpression and NewExpression for anonymous types.
/// </summary>
public static class ProjectionTranslator
{
    /// <summary>
    /// Builds a projection definition from an analytics specification.
    /// </summary>
    /// <typeparam name="TId">The ID type.</typeparam>
    /// <typeparam name="TAggregate">The aggregate type.</typeparam>
    /// <param name="specification">The analytics specification.</param>
    /// <returns>A ProjectionDefinition for the aggregate type.</returns>
    public static ProjectionDefinition<TAggregate> BuildProjection<TId, TAggregate>(
        IAnalyticsSpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (specification.Projection is null)
            return Builders<TAggregate>.Projection.Include("_id");

        var projection = Builders<TAggregate>.Projection.Exclude("_id");

        // Handle simple member projection
        if (specification.Projection.Body is System.Linq.Expressions.MemberExpression memberExpr)
        {
            return Builders<TAggregate>.Projection
                .Exclude("_id")
                .Include(memberExpr.Member.Name);
        }

        // Handle anonymous type projections (new { x.Prop1, x.Prop2 })
        if (specification.Projection.Body is System.Linq.Expressions.NewExpression newExpr)
        {
            var members = ExpressionHelper.GetNewExpressionMembers(newExpr);
            var projectionBuilder = Builders<TAggregate>.Projection.Exclude("_id");

            foreach (var (name, _) in members)
            {
                projectionBuilder = projectionBuilder.Include(name);
            }

            return projectionBuilder;
        }

        return projection;
    }

    /// <summary>
    /// Builds a $project stage BsonDocument from an analytics specification.
    /// </summary>
    /// <typeparam name="TId">The ID type.</typeparam>
    /// <typeparam name="TAggregate">The aggregate type.</typeparam>
    /// <param name="specification">The analytics specification.</param>
    /// <returns>A BsonDocument representing the $project stage.</returns>
    public static MongoDB.Bson.BsonDocument BuildProjectStage<TId, TAggregate>(
        IAnalyticsSpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var projectionDoc = new MongoDB.Bson.BsonDocument("_id", 0);

        if (specification.Projection is null)
            return projectionDoc;

        // Handle simple member projection
        if (specification.Projection.Body is System.Linq.Expressions.MemberExpression memberExpr)
        {
            projectionDoc.Add(memberExpr.Member.Name, 1);
            return new MongoDB.Bson.BsonDocument("$project", projectionDoc);
        }

        // Handle anonymous type projections
        if (specification.Projection.Body is System.Linq.Expressions.NewExpression newExpr)
        {
            var members = ExpressionHelper.GetNewExpressionMembers(newExpr);
            foreach (var (name, _) in members)
            {
                projectionDoc.Add(name, 1);
            }
        }

        return new MongoDB.Bson.BsonDocument("$project", projectionDoc);
    }
}
