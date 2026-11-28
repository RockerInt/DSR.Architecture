using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using MongoDB.Bson;
using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Specifications;

/// <summary>
/// Builds MongoDB $project stage from projection expressions.
/// </summary>
public static class MongoProjectionBuilder
{
    /// <summary>
    /// Builds a $project stage BsonDocument from an analytics specification projection.
    /// </summary>
    /// <param name="specification">The analytics specification containing the projection.</param>
    /// <returns>A BsonDocument representing the $project stage.</returns>
    public static BsonDocument BuildProjectStage<TId, TAggregate>(IAnalyticsSpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var projectionDoc = new BsonDocument("_id", 0);

        if (specification.Projection is null)
        {
            return projectionDoc;
        }

        // Handle simple member projection
        if (specification.Projection.Body is MemberExpression memberExpr)
        {
            projectionDoc.Add(memberExpr.Member.Name, 1);
            return projectionDoc;
        }

        // Handle new expression (anonymous types)
        if (specification.Projection.Body is NewExpression newExpr)
        {
            foreach (var arg in newExpr.Arguments)
            {
                if (arg is MemberExpression mem)
                {
                    projectionDoc.Add(mem.Member.Name, 1);
                }
                else if (arg is LambdaExpression lambda)
                {
                    var fieldName = ExtractFieldName(lambda);
                    if (fieldName is not null)
                    {
                        projectionDoc.Add(fieldName, 1);
                    }
                }
            }

            // Also add member names from the new expression's members
            if (newExpr.Members is not null)
            {
                for (int i = 0; i < newExpr.Members.Count && i < newExpr.Arguments.Count; i++)
                {
                    var memberName = newExpr.Members[i].Name;
                    if (!projectionDoc.Contains(memberName))
                    {
                        projectionDoc.Add(memberName, 1);
                    }
                }
            }
        }

        return projectionDoc;
    }

    /// <summary>
    /// Builds a simple projection document from a list of field names.
    /// </summary>
    /// <param name="fieldNames">The field names to include in the projection.</param>
    /// <returns>A BsonDocument representing the projection.</returns>
    public static BsonDocument BuildSimpleProjection(IEnumerable<string> fieldNames)
    {
        var projectionDoc = new BsonDocument("_id", 0);
        foreach (var fieldName in fieldNames)
        {
            projectionDoc.Add(fieldName, 1);
        }
        return projectionDoc;
    }

    /// <summary>
    /// Extracts a field name from an expression.
    /// </summary>
    /// <param name="expression">The expression to extract from.</param>
    /// <returns>The field name or null if not extractable.</returns>
    private static string? ExtractFieldName(Expression expression)
    {
        if (expression is MemberExpression memberExpr)
        {
            return memberExpr.Member.Name;
        }

        if (expression is LambdaExpression lambda && lambda.Body is MemberExpression lambdaMember)
        {
            return lambdaMember.Member.Name;
        }

        return null;
    }
}
