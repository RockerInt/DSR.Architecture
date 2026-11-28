namespace Dsr.Architecture.Infrastructure.Persistence.Dapper;

/// <summary>
/// Configuration options for DapperDbContext.
/// </summary>
public class DapperDbContextOptions
{
    /// <summary>
    /// Gets or sets the connection string for the database.
    /// </summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the database provider type.
    /// </summary>
    public DatabaseProvider Provider { get; set; } = DatabaseProvider.SqlServer;

    /// <summary>
    /// Gets or sets the default command timeout in seconds.
    /// </summary>
    public int? CommandTimeout { get; set; }
}

/// <summary>
/// Enumeration of supported database providers.
/// </summary>
public enum DatabaseProvider
{
    SqlServer,
    Sqlite,
    PostgreSql,
    MySql,
    Oracle
}
