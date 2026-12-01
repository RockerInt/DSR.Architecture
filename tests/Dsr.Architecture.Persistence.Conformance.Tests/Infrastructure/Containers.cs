using Testcontainers.MongoDb;
using Testcontainers.MsSql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;

public sealed class SqlServerFixture : IAsyncLifetime
{
    public const string Image = "mcr.microsoft.com/mssql/server:2022-CU14-ubuntu-22.04";
    private readonly MsSqlContainer _container = new MsSqlBuilder().WithImage(Image).Build();

    /// <summary>Connection string to a NEW, unique database on the shared server.</summary>
    public string NewDatabase()
        => new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(_container.GetConnectionString())
        { InitialCatalog = $"h_{Guid.NewGuid():N}", TrustServerCertificate = true }.ConnectionString;

    /// <summary>Server-level connection string (master).</summary>
    public string ServerConnectionString
        => new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(_container.GetConnectionString()) { TrustServerCertificate = true }.ConnectionString;

    public Task InitializeAsync() => _container.StartAsync();
    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

public sealed class PostgresFixture : IAsyncLifetime
{
    public const string Image = "postgres:16.4-alpine";
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder().WithImage(Image).Build();
    public string ConnectionString => _container.GetConnectionString();
    public Task InitializeAsync() => _container.StartAsync();
    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

public sealed class MongoFixture : IAsyncLifetime
{
    public const string Image = "mongo:7.0.14";
    private readonly MongoDbContainer _container = new MongoDbBuilder().WithImage(Image).WithReplicaSet().Build();
    public string ConnectionString => _container.GetConnectionString();
    public Task InitializeAsync() => _container.StartAsync();
    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}
