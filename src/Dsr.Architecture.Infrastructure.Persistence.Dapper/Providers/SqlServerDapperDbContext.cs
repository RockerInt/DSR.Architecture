using System.Data;
using Microsoft.Data.SqlClient;

namespace Dsr.Architecture.Infrastructure.Persistence.Dapper.Providers;

/// <summary>
/// SQL Server specific implementation of DapperDbContext.
/// </summary>
public class SqlServerDapperDbContext : DapperDbContext
{
    public SqlServerDapperDbContext(string connectionString)
        : base(connectionString) { }

    protected override IDbConnection CreateConnection(string connectionString)
    {
        return new SqlConnection(connectionString);
    }
}
