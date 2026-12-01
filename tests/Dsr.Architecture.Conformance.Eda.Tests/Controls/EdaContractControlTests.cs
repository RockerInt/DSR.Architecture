using Dapper;
using Dsr.Architecture.Conformance.Eda.Tests.Infrastructure;
using Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Conformance.Eda.Tests.Controls;

/// <summary>
/// Passing control for the EDA conformance project (FS-REL-01a criterion b). It uses the same PostgreSQL and SQL Server
/// fixtures as the outbox repros and proves the environment (containers, drivers, EF outbox model) is healthy, so that
/// quarantined failures are evidence and not environment noise. It asserts only currently-correct behavior and uses no
/// harness workaround (no HarnessEventContextAccessor, no RecordingPublisher, no RecordingInboxStore).
/// </summary>
public sealed class EdaContractControlTests(PostgresFixture pg, SqlServerFixture sql, ITestOutputHelper output)
    : IClassFixture<PostgresFixture>, IClassFixture<SqlServerFixture>
{
    public static TheoryData<string> Dbs => new() { nameof(Db.PostgreSql), nameof(Db.SqlServer) };

    [Theory, MemberData(nameof(Dbs)), Trait("Control", "EDA-outbox-table"), Trait("Category", "Contract")]
    public async Task EfOutbox_ApplyEdaOutboxConfiguration_CreatesOutboxTable(string database)
    {
        var db = Enum.Parse<Db>(database);
        var cs = db == Db.PostgreSql ? pg.NewDatabase() : sql.NewDatabase();
        var services = new ServiceCollection();
        EdaHarness.UseDb(services, db, cs);
        services.AddEfOutboxStore<OutboxDb>();
        await using var sp = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        using (var scope = sp.CreateScope())
        {
            var created = await scope.ServiceProvider.GetRequiredService<OutboxDb>().Database.EnsureCreatedAsync();
            created.Should().BeTrue("a fresh unique database is created from the framework outbox model");
        }

        await using var conn = db == Db.PostgreSql
            ? (System.Data.Common.DbConnection)new Npgsql.NpgsqlConnection(cs)
            : new Microsoft.Data.SqlClient.SqlConnection(cs);
        var tableName = db == Db.PostgreSql
            ? await conn.ExecuteScalarAsync<string?>("SELECT to_regclass('eda_outbox')::text")
            : await conn.ExecuteScalarAsync<string?>("SELECT name FROM sys.tables WHERE name = 'eda_outbox'");
        output.WriteLine($"[observed] {db} eda_outbox catalog entry = {tableName ?? "<none>"}");
        tableName.Should().Be("eda_outbox", "ApplyEdaOutboxConfiguration maps the outbox entity to eda_outbox");

        var rows = await EdaHarness.OutboxRowsAsync(db, cs);
        rows.Should().BeEmpty("the Status and DeliveryAttempt columns exist and the table starts empty");
    }
}
