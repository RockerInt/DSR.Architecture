namespace Dsr.Architecture.Infrastructure.Persistence.Dapper;

/// <summary>
/// Attribute to specify the table name for an entity.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public class TableAttribute : Attribute
{
    /// <summary>
    /// Gets the name of the table.
    /// </summary>
    public string TableName { get; }

    /// <summary>
    /// Gets or sets the schema name (default: dbo for SQL Server).
    /// </summary>
    public string? Schema { get; set; }

    public TableAttribute(string tableName)
    {
        TableName = tableName;
    }
}
