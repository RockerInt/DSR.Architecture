using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using MongoDB.Bson;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Query.Translators;

/// <summary>
/// Translates Having expressions to MongoDB $match stages (post-group filtering).
/// CRITICAL FIX: Actually translates the Having expression instead of returning empty $match.
/// </summary>
public static class HavingTranslator
{
    /// <summary>
    /// Translates the Having expression to a post-group $match stage.
    /// Having works on aggregation output fields (aliases).
    /// <para>
    /// ISSUE-C2 FIX: Removed dead-code null guard that returned an empty $match stage.
    /// PipelineBuilder already guards <c>if (spec.HavingExpression is not null)</c> before
    /// calling this method.  Callers must ensure HavingExpression is non-null.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentNullException">Thrown when HavingExpression is null.</exception>
    public static BsonDocument BuildHavingStage<TId, TAggregate>(
        IAnalyticsSpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        if (specification.HavingExpression is null)
            throw new ArgumentNullException(
                nameof(specification),
                "BuildHavingStage requires a non-null HavingExpression. " +
                "Guard with 'if (specification.HavingExpression is not null)' before calling.");

        // Translate Having expression to filter on grouped output fields
        var filter = TranslateHavingFilter(specification.HavingExpression);
        return new BsonDocument("$match", filter);
    }

    /// <summary>
    /// Translates a Having lambda expression to a BsonDocument filter.
    /// Having expressions compare aggregation output fields to constants.
    /// Example: x => x.TotalSales > 1000 becomes { "TotalSales": { "$gt": 1000 } }
    /// </summary>
    /// <param name="having">The Having expression.</param>
    /// <returns>A BsonDocument filter.</returns>
    private static BsonDocument TranslateHavingFilter(System.Linq.Expressions.LambdaExpression having)
    {
        var body = having.Body;

        if (body is System.Linq.Expressions.BinaryExpression binary)
        {
            // ISSUE-B2 FIX: Use UnwrapMemberExpression to handle nullable member conversions.
            // `binary.Left as MemberExpression` returns null for nullable types because the
            // compiler wraps nullable access in a UnaryExpression (Convert node).
            var left = ExpressionHelper.UnwrapMemberExpression(binary.Left);
            var right = ExpressionHelper.ExtractConstantValue(binary.Right);

            if (left is null)
                throw new NotSupportedException(
                    $"Having expression left operand '{binary.Left}' must be a member access " +
                    "(e.g., x => x.TotalSales > 1000). Nullable and computed expressions are supported.");

            var fieldName = left.Member.Name;
            var op = binary.NodeType switch
            {
                System.Linq.Expressions.ExpressionType.GreaterThan => "$gt",
                System.Linq.Expressions.ExpressionType.GreaterThanOrEqual => "$gte",
                System.Linq.Expressions.ExpressionType.LessThan => "$lt",
                System.Linq.Expressions.ExpressionType.LessThanOrEqual => "$lte",
                System.Linq.Expressions.ExpressionType.Equal => "$eq",
                System.Linq.Expressions.ExpressionType.NotEqual => "$ne",
                _ => throw new NotSupportedException($"Operator {binary.NodeType} not supported in Having.")
            };

            return new BsonDocument(fieldName, new BsonDocument(op, BsonValue.Create(right)));
        }

        throw new NotSupportedException(
            $"Having expression '{body}' is not supported. " +
            "Use comparison expressions like x => x.Sum > 100.");
    }
}
