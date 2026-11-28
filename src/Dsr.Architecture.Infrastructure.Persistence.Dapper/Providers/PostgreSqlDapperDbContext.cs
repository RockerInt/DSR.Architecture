using System.Data;
using Npgsql;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper.Providers;

/// <summary>
/// PostgreSQL specific implementation of DapperDbContext.
/// </summary>
public class PostgreSqlDapperDbContext : DapperDbContext
{
    public PostgreSqlDapperDbContext(string connectionString)
        : base(connectionString) { }

    protected override IDbConnection CreateConnection(string connectionString)
    {
        return new NpgsqlConnection(connectionString);
    }
}
