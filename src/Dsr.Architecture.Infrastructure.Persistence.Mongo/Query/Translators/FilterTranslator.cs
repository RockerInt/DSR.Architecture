using MongoDB.Driver;
using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Query.Translators;

/// <summary>
/// Translates LINQ expressions to MongoDB filter definitions.
/// </summary>
public static class FilterTranslator
{
    /// <summary>
    /// Translates a predicate expression to a MongoDB filter definition.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <param name="predicate">The predicate expression.</param>
    /// <returns>A FilterDefinition for the entity type.</returns>
    public static FilterDefinition<T> Translate<T>(Expression<Func<T, bool>> predicate)
    {
        return Builders<T>.Filter.Where(predicate);
    }

    /// <summary>
    /// Translates a binary expression to a MongoDB filter definition.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <param name="binary">The binary expression.</param>
    /// <returns>A FilterDefinition for the entity type.</returns>
    public static FilterDefinition<T> TranslateBinary<T>(BinaryExpression binary)
    {
        var left = binary.Left;
        var right = binary.Right;

        // Handle simple comparisons like x => x.Property == value
        // ISSUE-B3 FIX: Use UnwrapMemberExpression to handle nullable member conversions.
        // `left as MemberExpression` returns null when the left operand is wrapped in a
        // UnaryExpression (Convert node) — the normal case for nullable properties.
        var memberExpr = ExpressionHelper.UnwrapMemberExpression(left);
        if (memberExpr is not null)
        {
            var fieldName = ExpressionHelper.GetFieldName(memberExpr);
            var value = ExpressionHelper.ExtractConstantValue(right);

            return binary.NodeType switch
            {
                ExpressionType.Equal => Builders<T>.Filter.Eq(fieldName, value),
                ExpressionType.NotEqual => Builders<T>.Filter.Ne(fieldName, value),
                ExpressionType.GreaterThan => Builders<T>.Filter.Gt(fieldName, value),
                ExpressionType.GreaterThanOrEqual => Builders<T>.Filter.Gte(fieldName, value),
                ExpressionType.LessThan => Builders<T>.Filter.Lt(fieldName, value),
                ExpressionType.LessThanOrEqual => Builders<T>.Filter.Lte(fieldName, value),
                _ => throw new NotSupportedException(
                    $"Binary operator '{binary.NodeType}' is not supported in filter expressions.")
            };
        }

        throw new NotSupportedException(
            $"Cannot translate binary expression with left operand '{left.GetType().Name}'. " +
            "Only MemberExpression (x => x.Property op value) is supported.");
    }
}
