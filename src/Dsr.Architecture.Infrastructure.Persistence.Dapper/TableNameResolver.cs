using System.Reflection;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper;

/// <summary>
/// Resolves table names for entities.
/// </summary>
public static class TableNameResolver
{
    /// <summary>
    /// Gets the table name for the specified entity type.
    /// </summary>
    public static string GetTableName<TAggregate>(DatabaseProvider provider = DatabaseProvider.SqlServer) where TAggregate : class
    {
        var type = typeof(TAggregate);
        var tableAttribute = type.GetCustomAttribute<TableAttribute>();

        if (tableAttribute != null)
        {
            if (!string.IsNullOrEmpty(tableAttribute.Schema))
            {
                return QuoteIdentifier(tableAttribute.Schema, provider) + "." + QuoteIdentifier(tableAttribute.TableName, provider);
            }
            return QuoteIdentifier(tableAttribute.TableName, provider);
        }

        // Default: use type name
        return QuoteIdentifier(type.Name, provider);
    }

    private static string QuoteIdentifier(string identifier, DatabaseProvider provider)
    {
        return provider switch
        {
            DatabaseProvider.SqlServer => $"[{identifier}]",
            DatabaseProvider.PostgreSql or DatabaseProvider.Sqlite or DatabaseProvider.MySql => $"\"{identifier}\"",
            _ => $"[{identifier}]"
        };
    }
}
