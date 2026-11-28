using System.Linq.Expressions;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Query.Translators;

/// <summary>
/// Helper class for extracting information from LINQ expressions.
/// Handles UnaryExpression, MemberExpression, and NewExpression types.
/// </summary>
public static class ExpressionHelper
{
    /// <summary>
    /// Unwraps UnaryExpression (nullable conversion) to get underlying MemberExpression.
    /// Throws NotSupportedException for unsupported expression types.
    /// </summary>
    /// <param name="expression">The expression to unwrap.</param>
    /// <returns>The unwrapped MemberExpression, or null if not resolvable.</returns>
    public static MemberExpression? UnwrapMemberExpression(Expression expression)
    {
        return expression switch
        {
            MemberExpression member => member,
            UnaryExpression unary => UnwrapMemberExpression(unary.Operand),
            LambdaExpression lambda => UnwrapMemberExpression(lambda.Body),
            _ => null
        };
    }

    /// <summary>
    /// Extracts camelCase field name from expression, handling UnaryExpression wrappers.
    /// Returns the BSON field name (camelCase) to match the CamelCaseElementNameConvention.
    /// </summary>
    /// <param name="expression">The expression to extract the field name from.</param>
    /// <returns>The camelCase field name as stored in MongoDB.</returns>
    /// <exception cref="NotSupportedException">Thrown when the expression type is not supported.</exception>
    public static string GetFieldName(Expression expression)
    {
        var member = UnwrapMemberExpression(expression);
        if (member is not null)
            return ToCamelCase(member.Member.Name);

        throw new NotSupportedException(
            $"Expression type '{expression.GetType().Name}' is not supported. " +
            $"Only MemberExpression and UnaryExpression are supported.");
    }

    /// <summary>
    /// Converts a PascalCase C# property name to camelCase for MongoDB field references.
    /// Required because MongoDbConfigurator registers CamelCaseElementNameConvention.
    /// </summary>
    public static string ToCamelCase(string name)
        => string.IsNullOrEmpty(name) ? name : char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>
    /// Handles NewExpression for anonymous type projections.
    /// Returns (fieldNames, expressions) pairs.
    /// </summary>
    /// <param name="newExpr">The NewExpression to process.</param>
    /// <returns>A list of (Name, Expression) tuples.</returns>
    public static IReadOnlyList<(string Name, Expression Expr)> GetNewExpressionMembers(NewExpression newExpr)
    {
        var result = new List<(string, Expression)>();
        for (int i = 0; i < newExpr.Arguments.Count; i++)
        {
            var arg = newExpr.Arguments[i];
            var name = newExpr.Members?[i].Name ?? GetFieldName(arg);
            result.Add((name, arg));
        }
        return result;
    }

    /// <summary>
    /// Extracts a constant value from an expression.
    /// Supports inline constants, Convert wrappers, and closure-captured variables
    /// (the most common real-world case: x => x.Name == localVariable).
    /// </summary>
    /// <param name="expression">The expression to extract the constant from.</param>
    /// <returns>The constant value.</returns>
    /// <exception cref="NotSupportedException">Thrown when the expression cannot be evaluated.</exception>
    public static object? ExtractConstantValue(Expression expression)
    {
        if (expression is ConstantExpression constant)
            return constant.Value;

        // Handle type conversions (e.g., nullable cast)
        if (expression is UnaryExpression unary && unary.NodeType == ExpressionType.Convert)
            return ExtractConstantValue(unary.Operand);

        // Handle closure-captured variables: x => x.Name == localVar
        // The compiler wraps captured variables as MemberExpression(ConstantExpression(closure))
        if (expression is MemberExpression)
        {
            try
            {
                return Expression.Lambda(expression).Compile().DynamicInvoke();
            }
            catch (Exception ex)
            {
                throw new NotSupportedException(
                    $"Cannot extract value from expression '{expression}'. " +
                    "Ensure the right-hand side is a constant or a captured variable.", ex);
            }
        }

        throw new NotSupportedException(
            $"Expression '{expression.GetType().Name}' cannot be used as a filter value. " +
            "Use a constant literal or a captured local variable.");
    }
}
