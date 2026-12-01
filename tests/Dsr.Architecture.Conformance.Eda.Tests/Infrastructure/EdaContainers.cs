using Dapper;
using Testcontainers.MsSql;
using Testcontainers.Nats;
using Testcontainers.PostgreSql;
using Xunit;

namespace Dsr.Architecture.Conformance.Eda.Tests.Infrastructure;

public sealed class PostgresFixture : IAsyncLifetime
{
    public const string Image = "postgres:16.4-alpine";
    private readonly PostgreSqlContainer _c = new PostgreSqlBuilder().WithImage(Image).Build();
    public string NewDatabase() { var n = $"h_{Guid.NewGuid():N}"; using var conn = new Npgsql.NpgsqlConnection(_c.GetConnectionString()); conn.Execute($"CREATE DATABASE {n}"); return new Npgsql.NpgsqlConnectionStringBuilder(_c.GetConnectionString()) { Database = n }.ConnectionString; }
    public Task InitializeAsync() => _c.StartAsync();
    public Task DisposeAsync() => _c.DisposeAsync().AsTask();
}

public sealed class SqlServerFixture : IAsyncLifetime
{
    public const string Image = "mcr.microsoft.com/mssql/server:2022-CU14-ubuntu-22.04";
    private readonly MsSqlContainer _c = new MsSqlBuilder().WithImage(Image).Build();
    public string NewDatabase() => new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(_c.GetConnectionString()) { InitialCatalog = $"h_{Guid.NewGuid():N}", TrustServerCertificate = true }.ConnectionString;
    public Task InitializeAsync() => _c.StartAsync();
    public Task DisposeAsync() => _c.DisposeAsync().AsTask();
}

public sealed class NatsFixture : IAsyncLifetime
{
    public const string Image = "nats:2.10.22";
    private readonly NatsContainer _c = new NatsBuilder().WithImage(Image).WithCommand("-js").Build();
    public string Url => _c.GetConnectionString();
    public Task InitializeAsync() => _c.StartAsync();
    public Task DisposeAsync() => _c.DisposeAsync().AsTask();
}
