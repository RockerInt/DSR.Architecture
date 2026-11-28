using System.Globalization;
using Dapper;
using System.Linq.Expressions;
using System.Text;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper.Specifications;

/// <summary>
/// Expression visitor that converts expression trees to SQL fragments.
/// </summary>
internal sealed class SqlExpressionVisitor : ExpressionVisitor
{
    private readonly StringBuilder _sql = new();
    private readonly DynamicParameters _parameters = new();
    private int _parameterIndex;
    private readonly string _parameterPrefix;
    private readonly DatabaseProvider _provider;

    public SqlExpressionVisitor(string parameterPrefix, DatabaseProvider provider = DatabaseProvider.SqlServer)
    {
        _parameterPrefix = parameterPrefix;
        _provider = provider;
    }

    public (string Sql, DynamicParameters Parameters) GetResult()
    {
        return (_sql.ToString(), _parameters);
    }

    protected override Expression VisitBinary(BinaryExpression node)
    {
        _sql.Append('(');
        Visit(node.Left);

        _sql.Append(node.NodeType switch
        {
            ExpressionType.AndAlso => " AND ",
            ExpressionType.OrElse => " OR ",
            ExpressionType.Equal => " = ",
            ExpressionType.NotEqual => " <> ",
            ExpressionType.LessThan => " < ",
            ExpressionType.LessThanOrEqual => " <= ",
            ExpressionType.GreaterThan => " > ",
            ExpressionType.GreaterThanOrEqual => " >= ",
            _ => throw new NotSupportedException($"Binary operator {node.NodeType} not supported")
        });

        Visit(node.Right);
        _sql.Append(')');

        return node;
    }

    protected override Expression VisitMember(MemberExpression node)
    {
        if (node.Expression?.NodeType == ExpressionType.Parameter)
        {
            _sql.Append(QuoteIdentifier(node.Member.Name));
            return node;
        }

        return base.VisitMember(node);
    }

    private string QuoteIdentifier(string identifier)
    {
        return _provider switch
        {
            DatabaseProvider.SqlServer => $"[{identifier}]",
            DatabaseProvider.PostgreSql or DatabaseProvider.Sqlite or DatabaseProvider.MySql => $"\"{identifier}\"",
            _ => $"[{identifier}]"
        };
    }

    protected override Expression VisitConstant(ConstantExpression node)
    {
        var paramName = $"@{_parameterPrefix}{_parameterIndex++}";
        _parameters.Add(paramName, node.Value);
        _sql.Append(paramName);

        return node;
    }

    protected override Expression VisitMethodCall(MethodCallExpression node)
    {
        if (node.Method.DeclaringType == typeof(string))
        {
            switch (node.Method.Name)
            {
                case "Contains":
                    Visit(node.Object);
                    _sql.Append(" LIKE ");
                    AddLikeParameter(node.Arguments[0], "%{0}%");
                    return node;
                case "StartsWith":
                    Visit(node.Object);
                    _sql.Append(" LIKE ");
                    AddLikeParameter(node.Arguments[0], "{0}%");
                    return node;
                case "EndsWith":
                    Visit(node.Object);
                    _sql.Append(" LIKE ");
                    AddLikeParameter(node.Arguments[0], "%{0}");
                    return node;
            }
        }

        return base.VisitMethodCall(node);
    }

    private void AddLikeParameter(Expression expression, string format)
    {
        if (expression is ConstantExpression constant)
        {
            var paramName = $"@{_parameterPrefix}{_parameterIndex++}";
            _parameters.Add(paramName, string.Format(CultureInfo.CurrentCulture, format, constant.Value));
            _sql.Append(paramName);
        }
        else
        {
            throw new NotSupportedException("Only constant expressions are supported in LIKE clauses.");
        }
    }
}
