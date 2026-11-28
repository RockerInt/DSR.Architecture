using Dapper;
using System.Reflection;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper.Specifications;

/// <summary>
/// Builds SQL statements for CRUD operations.
/// </summary>
public interface ISqlStatementBuilder
{
    /// <summary>
    /// Builds an INSERT statement for the specified entity type.
    /// </summary>
    string BuildInsertStatement<TAggregate>() where TAggregate : class;

    /// <summary>
    /// Builds an UPDATE statement for the specified entity type.
    /// </summary>
    string BuildUpdateStatement<TAggregate>() where TAggregate : class;

    /// <summary>
    /// Builds a DELETE statement for the specified entity type.
    /// </summary>
    string BuildDeleteStatement<TAggregate>() where TAggregate : class;

    /// <summary>
    /// Builds parameters for an INSERT operation.
    /// </summary>
    DynamicParameters BuildInsertParameters<TAggregate>(TAggregate entity) where TAggregate : class;

    /// <summary>
    /// Builds parameters for an UPDATE operation.
    /// </summary>
    DynamicParameters BuildUpdateParameters<TAggregate>(TAggregate entity) where TAggregate : class;
}

/// <summary>
/// Implementation of ISqlStatementBuilder that generates SQL statements based on entity properties.
/// </summary>
public class SqlStatementBuilder(DatabaseProvider provider) : ISqlStatementBuilder
{
    private readonly DatabaseProvider _provider = provider;

    public string BuildInsertStatement<TAggregate>() where TAggregate : class
    {
        var tableName = TableNameResolver.GetTableName<TAggregate>(_provider);
        var properties = GetInsertableProperties<TAggregate>();

        var columns = string.Join(", ", properties.Select(p => QuoteIdentifier(p.Name)));
        var parameters = string.Join(", ", properties.Select(p => $"@{p.Name}"));

        var sql = $"INSERT INTO {tableName} ({columns}) VALUES ({parameters})";

        // Add OUTPUT clause for SQL Server to return the inserted ID
        if (_provider == DatabaseProvider.SqlServer)
        {
            sql += "; SELECT SCOPE_IDENTITY();";
        }

        return sql;
    }

    public string BuildUpdateStatement<TAggregate>() where TAggregate : class
    {
        var tableName = TableNameResolver.GetTableName<TAggregate>(_provider);
        var properties = GetUpdatableProperties<TAggregate>();

        var setClause = string.Join(", ", properties.Select(p => $"{QuoteIdentifier(p.Name)} = @{p.Name}"));

        return $"UPDATE {tableName} SET {setClause} WHERE {QuoteIdentifier("Id")} = @Id";
    }

    public string BuildDeleteStatement<TAggregate>() where TAggregate : class
    {
        var tableName = TableNameResolver.GetTableName<TAggregate>(_provider);
        return $"DELETE FROM {tableName}";
    }

    public DynamicParameters BuildInsertParameters<TAggregate>(TAggregate entity) where TAggregate : class
    {
        var parameters = new DynamicParameters();
        var properties = GetInsertableProperties<TAggregate>();

        foreach (var property in properties)
        {
            var value = property.GetValue(entity);
            parameters.Add($"@{property.Name}", value);
        }

        return parameters;
    }

    public DynamicParameters BuildUpdateParameters<TAggregate>(TAggregate entity) where TAggregate : class
    {
        var parameters = new DynamicParameters();
        var properties = GetUpdatableProperties<TAggregate>();

        foreach (var property in properties)
        {
            var value = property.GetValue(entity);
            parameters.Add($"@{property.Name}", value);
        }

        // Add ID parameter for WHERE clause
        var idProperty = typeof(TAggregate).GetProperty("Id");
        if (idProperty != null)
        {
            parameters.Add("@Id", idProperty.GetValue(entity));
        }

        return parameters;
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

    private static List<PropertyInfo> GetInsertableProperties<TAggregate>() where TAggregate : class
    {
        return typeof(TAggregate)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite && p.CanRead)
            .Where(p => p.Name != "Version")
            .Where(p => p.Name != "DomainEvents")
            .Where(p => p.Name != "Id") // Assume auto-increment for simplicity
            .ToList();
    }

    private static List<PropertyInfo> GetUpdatableProperties<TAggregate>() where TAggregate : class
    {
        return typeof(TAggregate)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite && p.CanRead)
            .Where(p => p.Name != "Id")
            .Where(p => p.Name != "CreateDate")
            .Where(p => p.Name != "Version")
            .Where(p => p.Name != "DomainEvents")
            .ToList();
    }
}
