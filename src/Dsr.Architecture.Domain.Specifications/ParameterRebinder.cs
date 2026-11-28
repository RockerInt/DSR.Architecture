using System.Linq.Expressions;

namespace Dsr.Architecture.Domain.Specifications;

/// <summary>
/// Expression visitor that replaces one ParameterExpression with another in an expression tree.
/// Used to compose multiple lambda expressions without Expression.Invoke, which EF Core cannot translate.
/// </summary>
internal sealed class ParameterRebinder : ExpressionVisitor
{
    private readonly ParameterExpression _from;
    private readonly ParameterExpression _to;

    private ParameterRebinder(ParameterExpression from, ParameterExpression to)
    {
        _from = from;
        _to = to;
    }

    /// <summary>
    /// Replaces all occurrences of the source parameter with the target parameter in the given expression body.
    /// </summary>
    public static Expression Replace(Expression body, ParameterExpression from, ParameterExpression to)
        => new ParameterRebinder(from, to).Visit(body);

    protected override Expression VisitParameter(ParameterExpression node)
        => node == _from ? _to : node;
}
