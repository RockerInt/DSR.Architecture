using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Specifications.Enums;
using Dsr.Architecture.Domain.Specifications.Interfaces;
using MongoDB.Bson;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Query.Translators;

/// <summary>
/// Translates GroupBy expressions to MongoDB $group stages.
/// <para>
/// BUG-04 FIX: Group key field references now use camelCase (via ExpressionHelper.ToCamelCase)
/// so they match the BSON field names stored by CamelCaseElementNameConvention.
/// Previously PascalCase names were used, causing the group _id to resolve to null for every
/// document (MongoDB silently returns null for missing field paths), collapsing all records
/// into a single bucket.
/// </para>
/// <para>
/// Alias names (group output keys) remain PascalCase as defined in the specification — they
/// are user-facing labels, not document field references.
/// </para>
/// </summary>
public static class GroupByTranslator
{
    /// <summary>
    /// Builds the $group stage from an analytics specification.
    /// </summary>
    /// <typeparam name="TId">The ID type.</typeparam>
    /// <typeparam name="TAggregate">The aggregate type.</typeparam>
    /// <param name="specification">The analytics specification.</param>
    /// <returns>A BsonDocument representing the $group stage.</returns>
    public static BsonDocument BuildGroupStage<TId, TAggregate>(
        IAnalyticsSpecification<TId, TAggregate> specification)
        where TAggregate : IAggregateRoot<TId>
        where TId : IEquatable<TId>, IComparable<TId>
    {
        var groupId = BuildGroupKey(specification.GroupByExpression);
        var groupDoc = new BsonDocument("_id", groupId);

        foreach (var agg in specification.Aggregations)
        {
            // BUG-04 FIX: fieldName is the camelCase BSON field reference (source document).
            var fieldName = ExpressionHelper.GetFieldName(agg.Selector.Body);

            var accumulator = agg.Type switch
            {
                AggregationType.Sum   => new BsonDocument("$sum", "$" + fieldName),
                AggregationType.Count => new BsonDocument("$sum", 1),
                AggregationType.Avg   => new BsonDocument("$avg", "$" + fieldName),
                AggregationType.Max   => new BsonDocument("$max", "$" + fieldName),
                AggregationType.Min   => new BsonDocument("$min", "$" + fieldName),
                _ => throw new NotSupportedException(
                    $"Aggregation type '{agg.Type}' is not supported. " +
                    "Supported types: Sum, Count, Avg, Max, Min.")
            };

            // Alias is the OUTPUT field name in the grouped document.
            // It is a user-defined label and intentionally kept as-is (PascalCase).
            groupDoc.Add(agg.Alias, accumulator);
        }

        return new BsonDocument("$group", groupDoc);
    }

    /// <summary>
    /// Builds the $group _id key from a lambda expression.
    /// Supports single-property keys (x => x.OrderDate) and composite keys (x => new { x.A, x.B }).
    /// </summary>
    /// <param name="expression">The grouping expression.</param>
    /// <returns>A BsonValue representing the group key.</returns>
    private static BsonValue BuildGroupKey(System.Linq.Expressions.LambdaExpression? expression)
    {
        if (expression is null)
            return BsonNull.Value;

        var body = expression.Body;

        // Unwrap nullable conversions: (object)x.OrderDate → x.OrderDate
        if (body is System.Linq.Expressions.UnaryExpression unary)
            body = unary.Operand;

        // Single-property key: x => x.OrderDate
        if (body is System.Linq.Expressions.MemberExpression member)
        {
            // BUG-04 FIX: Convert to camelCase to match the BSON field name in MongoDB.
            return "$" + ExpressionHelper.ToCamelCase(member.Member.Name);
        }

        // Composite key: x => new { x.CustomerId, x.Region }
        if (body is System.Linq.Expressions.NewExpression newExpr)
        {
            var compositeKey = new BsonDocument();
            var members = ExpressionHelper.GetNewExpressionMembers(newExpr);
            foreach (var (name, _) in members)
            {
                // BUG-04 FIX: key label can stay as-is; the "$" reference must be camelCase.
                compositeKey.Add(name, "$" + ExpressionHelper.ToCamelCase(name));
            }
            return compositeKey;
        }

        throw new NotSupportedException(
            $"GroupBy expression body type '{body.GetType().Name}' is not supported. " +
            "Use a single property (x => x.Field) or an anonymous type (x => new {{ x.A, x.B }}).");
    }
}
