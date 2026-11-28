using System.Data;
using Microsoft.Data.Sqlite;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper.Providers;

/// <summary>
/// SQLite specific implementation of DapperDbContext.
/// </summary>
public class SqliteDapperDbContext : DapperDbContext
{
    public SqliteDapperDbContext(string connectionString)
        : base(connectionString) { }

    protected override IDbConnection CreateConnection(string connectionString)
    {
        return new SqliteConnection(connectionString);
    }
}
