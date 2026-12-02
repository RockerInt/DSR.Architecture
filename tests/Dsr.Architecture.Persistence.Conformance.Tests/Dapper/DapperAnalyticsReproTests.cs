using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Dsr.Architecture.Domain.Specifications.Aggregations;
using Dsr.Architecture.Infrastructure.Persistence.Dapper;
using Dsr.Architecture.Infrastructure.Persistence.Dapper.Providers;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Dapper;

/// <summary>
/// REL-071 (Dapper part) on SQLite in-memory: the typed aggregation specifications must work through the Dapper read
/// repository. Imported from the deep-review harness XCHK-B B11 (commit 8149ea4).
/// </summary>
public sealed class DapperAnalyticsReproTests(ITestOutputHelper output)
{
    private sealed class CountSqliteOrders : CountSpecification<string, SqliteOrder>;

    private sealed class SumSqliteOrderQty : SumSpecification<string, SqliteOrder, int>
    {
        protected override Expression<Func<SqliteOrder, int>> Selector => o => o.Qty;
    }

    // K.2.5 with K.2.1: a unique shared-cache in-memory database per test method, named deterministically from the test name.
    private static string ConnectionStringFor(string test) =>
        $"Data Source=h_{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(test)))[..24].ToLowerInvariant()};Mode=Memory;Cache=Shared";

    private static async Task<(ServiceProvider, SqliteConnection)> ArrangeAsync(string test)
    {
        var cs = ConnectionStringFor(test);
        // The keeper connection holds the shared in-memory database alive for the duration of the test.
        var keeper = new SqliteConnection(cs);
        await keeper.OpenAsync();
        await keeper.ExecuteAsync("""
            CREATE TABLE "Order" ("Id" TEXT PRIMARY KEY, "CustomerId" TEXT NOT NULL, "Qty" INTEGER NOT NULL, "Flag" INTEGER NOT NULL, "Discount" REAL NULL, "Enable" INTEGER NOT NULL, "CreateDate" TEXT NOT NULL, "ModifyDate" TEXT NULL, "Version" INTEGER NOT NULL DEFAULT 0);
            INSERT INTO "Order" VALUES ('a','A',10,1,1.5,1,'2026-01-01',NULL,0),('b','A',20,0,NULL,1,'2026-01-01',NULL,0),('c','B',30,1,2.5,1,'2026-01-01',NULL,0),('d','B',5,0,NULL,1,'2026-01-01',NULL,0);
            """);
        var services = new ServiceCollection().AddLogging();
        services.AddDapperPersistence<HarnessSqliteDapperContext>(o => { o.ConnectionString = cs; o.Provider = DatabaseProvider.Sqlite; })
            .AddRepository<string, SqliteOrder>();
        return (services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }), keeper);
    }

    // REL-071 (inverse of Observed: no Validation error asking for the obsolete interface; the correct aggregate comes back).
    [Fact, Trait("KnownDefect", "REL-071")]
    public async Task Dapper_CountSpecification_ReturnsCount()
    {
        var (provider, keeper) = await ArrangeAsync(nameof(Dapper_CountSpecification_ReturnsCount));
        await using var _ = keeper;
        using var __ = provider;
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IReadRepository<string, SqliteOrder>>().GetScalarAsync<int>(new CountSqliteOrders());

        output.WriteLine($"[observed] {OutcomeText.Describe(result)}");
        result.IsSuccess.Should().BeTrue("Contract: the typed Count specification works on every provider");
        result.Value.Should().Be(4);
    }

    [Fact, Trait("KnownDefect", "REL-071")]
    public async Task Dapper_SumSpecification_ReturnsSum()
    {
        var (provider, keeper) = await ArrangeAsync(nameof(Dapper_SumSpecification_ReturnsSum));
        await using var _ = keeper;
        using var __ = provider;
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IReadRepository<string, SqliteOrder>>().GetScalarAsync<int>(new SumSqliteOrderQty());

        output.WriteLine($"[observed] {OutcomeText.Describe(result)}");
        result.IsSuccess.Should().BeTrue("Contract: the typed Sum specification works on every provider");
        result.Value.Should().Be(65);
    }
}
