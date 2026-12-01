using Dapper;
using Dsr.Architecture.Domain.Specifications;
using Dsr.Architecture.Infrastructure.Persistence.Dapper;
using Dsr.Architecture.Infrastructure.Persistence.Dapper.Providers;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Dapper;

/// <summary>SQLite is advertised in README.md:87,138 and Dapper/README.md:116 ("Fully supported").</summary>
public sealed class DapperSqliteTests(ITestOutputHelper output) : IAsyncLifetime
{
    // Temp-file cleanup (import adaptation, no assertion touched): each test instance owns one DB file.
    private string? _file;

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (_file is not null && File.Exists(_file)) File.Delete(_file);
        return Task.CompletedTask;
    }

    private async Task<(ServiceProvider, string)> ArrangeAsync()
    {
        var file = Path.Combine(Path.GetTempPath(), $"h_{Guid.NewGuid():N}.db");
        _file = file;
        var cs = $"Data Source={file}";
        await using (var c = new SqliteConnection(cs))
        {
            await c.ExecuteAsync("""
                CREATE TABLE "Order" ("Id" TEXT PRIMARY KEY, "CustomerId" TEXT NOT NULL, "Qty" INTEGER NOT NULL, "Flag" INTEGER NOT NULL, "Discount" REAL NULL, "Enable" INTEGER NOT NULL, "CreateDate" TEXT NOT NULL, "ModifyDate" TEXT NULL, "Version" INTEGER NOT NULL DEFAULT 0);
                INSERT INTO "Order" VALUES ('a','A',10,1,1.5,1,'2026-01-01',NULL,0),('b','A',20,0,NULL,1,'2026-01-01',NULL,0),('c','B',30,1,2.5,1,'2026-01-01',NULL,0),('d','B',5,0,NULL,1,'2026-01-01',NULL,0);
                """);
        }
        var s = new ServiceCollection().AddLogging();
        s.AddUnifiedDapperPersistence<HarnessSqliteDapperContext>(o => { o.ConnectionString = cs; o.Provider = DatabaseProvider.Sqlite; });
        // WORKAROUND REL-001 (removed by FS-REL-02-COMPOSITION): open-generic repository descriptors replaced by a closed registration.
        s.RemoveAll(typeof(IRepository<,>)); s.RemoveAll(typeof(IReadRepository<,>)); s.RemoveAll(typeof(IWriteRepository<,>));
        s.AddScoped<IRepository<string, SqliteOrder>, DapperRepository<HarnessSqliteDapperContext, string, SqliteOrder>>();
        return (s.BuildServiceProvider(), cs);
    }

    [Fact, Trait("KnownDefect", "REL-015")]
    public async Task Dapper_Sqlite_NotFlag_ReturnsFalseRows()
    {
        var (sp, _) = await ArrangeAsync();
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<string, SqliteOrder>>().ListAsync(new Specification<string, SqliteOrder>(x => !x.Flag));
        output.WriteLine($"[observed] {OutcomeText.Describe(r)} flags=[{(r.IsSuccess ? string.Join(",", r.Value!.Select(o => o.Flag)) : "")}]");
        r.IsSuccess.Should().BeTrue();
        r.Value!.Should().HaveCount(2).And.OnlyContain(o => !o.Flag);
    }

    [Fact, Trait("KnownDefect", "REL-012")]
    public async Task Dapper_Sqlite_AddAsync_PersistsAndSucceeds()
    {
        var (sp, cs) = await ArrangeAsync();
        using var scope = sp.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IRepository<string, SqliteOrder>>().AddAsync(new SqliteOrder("e") { CustomerId = "C", Qty = 1 });
        await using var c = new SqliteConnection(cs);
        var rows = await c.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM \"Order\"");
        output.WriteLine($"[observed] AddAsync={OutcomeText.Describe(r)} rows={rows}");
        r.IsSuccess.Should().BeTrue(); rows.Should().Be(5);
    }
}
