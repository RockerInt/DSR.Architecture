using Testcontainers.Kafka;
using Testcontainers.PostgreSql;
using Xunit;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests.Infrastructure;

public sealed class PostgresFixture : IAsyncLifetime
{
    public const string Image = "postgres:16.4-alpine";
    private readonly PostgreSqlContainer _c = new PostgreSqlBuilder().WithImage(Image).Build();
    public string NewDatabase() { var n = $"h_{Guid.NewGuid():N}"; using var conn = new Npgsql.NpgsqlConnection(_c.GetConnectionString()); conn.Open();
        // Plain ADO.NET instead of Dapper: this project does not reference Dapper (csproj is outside the tester scope).
        using var cmd = conn.CreateCommand(); cmd.CommandText = $"CREATE DATABASE {n}"; cmd.ExecuteNonQuery(); return new Npgsql.NpgsqlConnectionStringBuilder(_c.GetConnectionString()) { Database = n }.ConnectionString; }
    public Task InitializeAsync() => _c.StartAsync();
    public Task DisposeAsync() => _c.DisposeAsync().AsTask();
}

public sealed class KafkaFixture : IAsyncLifetime
{
    public const string Image = "confluentinc/cp-kafka:7.6.1";
    private readonly KafkaContainer _c = new KafkaBuilder().WithImage(Image).Build();
    public string Bootstrap => new Uri(_c.GetBootstrapAddress()).Authority; // strip "PLAINTEXT://" (validator requires host:port)
    public Task InitializeAsync() => _c.StartAsync();
    public Task DisposeAsync() => _c.DisposeAsync().AsTask();
}
