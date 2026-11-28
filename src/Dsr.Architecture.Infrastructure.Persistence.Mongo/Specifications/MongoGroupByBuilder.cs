using MongoDB.Bson;
using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Specifications;

/// <summary>
/// Builds MongoDB $group stage keys from LINQ expressions.
/// </summary>
public static class MongoGroupByBuilder
{
    /// <summary>
    /// Builds a group key BsonValue from a lambda expression.
    /// </summary>
    /// <param name="expression">The grouping expression.</param>
    /// <returns>A BsonValue representing the group key.</returns>
    public static BsonValue BuildGroupKey(LambdaExpression expression)
    {
        if (expression.Body is MemberExpression memberExpr)
        {
            return memberExpr.Member.Name;
        }

        if (expression.Body is NewExpression newExpr)
        {
            // Handle composite keys (new { x.Prop1, x.Prop2 })
            var compositeKey = new BsonDocument();
            foreach (var arg in newExpr.Arguments)
            {
                if (arg is MemberExpression mem)
                {
                    compositeKey.Add(mem.Member.Name, mem.Member.Name);
                }
            }
            return compositeKey;
        }

        return BsonNull.Value;
    }

    /// <summary>
    /// Extracts the field name from a member expression.
    /// </summary>
    /// <param name="expression">The expression to extract from.</param>
    /// <returns>The field name or null if not extractable.</returns>
    public static string? ExtractFieldName(Expression? expression)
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
