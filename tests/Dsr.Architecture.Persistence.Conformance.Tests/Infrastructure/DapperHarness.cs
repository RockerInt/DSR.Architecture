using Dapper;
using Dsr.Architecture.Infrastructure.Persistence.Dapper;
using Dsr.Architecture.Persistence.Abstractions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;

internal enum Dialect { SqlServer, PostgreSql }

/// <summary>
/// Uses the framework's AddUnifiedDapperPersistence for every registration, then replaces ONLY the
/// three open-generic repository descriptors (REL-001 arity defect) with closed registrations.
/// </summary>
internal static class DapperHarness
{
    public static ServiceProvider Build(Dialect dialect, string cs)
    {
        var services = new ServiceCollection().AddLogging();
        if (dialect == Dialect.SqlServer)
        {
            services.AddUnifiedDapperPersistence<HarnessSqlServerDapperContext>(o => { o.ConnectionString = cs; o.Provider = DatabaseProvider.SqlServer; });
            ReplaceOpenGenerics<HarnessSqlServerDapperContext>(services); // WORKAROUND REL-001
        }
        else
        {
            services.AddUnifiedDapperPersistence<HarnessPostgresDapperContext>(o => { o.ConnectionString = cs; o.Provider = DatabaseProvider.PostgreSql; });
            ReplaceOpenGenerics<HarnessPostgresDapperContext>(services); // WORKAROUND REL-001
        }
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    // WORKAROUND REL-001 (removed by FS-REL-02-COMPOSITION): the framework's open-generic repository
    // registrations cannot be resolved (arity defect), so they are replaced by closed registrations.
    // Used by (1) the quarantined Dapper repros and (2) the 9 REL-008/REL-015 Contract sibling cases in DapperReproTests
    // (maintainer-authorized a2 extension); never by a Control. Those siblings verify Dapper error/criteria translation only,
    // not composition. FS-REL-02-COMPOSITION removes the workaround and both uses.
    private static void ReplaceOpenGenerics<TCtx>(IServiceCollection s) where TCtx : DapperDbContext
    {
        s.RemoveAll(typeof(IRepository<,>)); s.RemoveAll(typeof(IReadRepository<,>)); s.RemoveAll(typeof(IWriteRepository<,>));
        s.AddScoped<IRepository<Guid, Order>, DapperRepository<TCtx, Guid, Order>>();
        s.AddScoped<IRepository<int, Counter>, DapperRepository<TCtx, int, Counter>>();
    }

    public static async Task<string> CreateDatabaseAsync(Dialect d, string serverCs)
    {
        var name = $"h_{Guid.NewGuid():N}";
        if (d == Dialect.SqlServer)
        {
            var b = new SqlConnectionStringBuilder(serverCs) { TrustServerCertificate = true };
            await using (var c = new SqlConnection(b.ConnectionString)) { await c.ExecuteAsync($"CREATE DATABASE [{name}]"); }
            b.InitialCatalog = name;
            await using var db = new SqlConnection(b.ConnectionString);
            await db.ExecuteAsync("""
                CREATE TABLE [Order] (Id uniqueidentifier NOT NULL PRIMARY KEY DEFAULT NEWID(), CustomerId nvarchar(50) NOT NULL, Qty int NOT NULL, Flag bit NOT NULL,
                  Discount decimal(18,2) NULL, Enable bit NOT NULL, CreateDate datetime2 NOT NULL, ModifyDate datetime2 NULL, Version int NOT NULL DEFAULT 0);
                CREATE TABLE [Counter] (Id int IDENTITY(1,1) PRIMARY KEY, Name nvarchar(50) NOT NULL UNIQUE, Enable bit NOT NULL, CreateDate datetime2 NOT NULL, ModifyDate datetime2 NULL, Version int NOT NULL DEFAULT 0);
                """);
            return b.ConnectionString;
        }
        else
        {
            await using (var c = new NpgsqlConnection(serverCs)) { await c.ExecuteAsync($"CREATE DATABASE {name}"); }
            var b = new NpgsqlConnectionStringBuilder(serverCs) { Database = name };
            await using var db = new NpgsqlConnection(b.ConnectionString);
            await db.ExecuteAsync("""
                CREATE TABLE "Order" ("Id" uuid PRIMARY KEY DEFAULT gen_random_uuid(), "CustomerId" text NOT NULL, "Qty" int NOT NULL, "Flag" boolean NOT NULL,
                  "Discount" numeric(18,2) NULL, "Enable" boolean NOT NULL, "CreateDate" timestamptz NOT NULL, "ModifyDate" timestamptz NULL, "Version" int NOT NULL DEFAULT 0);
                CREATE TABLE "Counter" ("Id" serial PRIMARY KEY, "Name" text NOT NULL UNIQUE, "Enable" boolean NOT NULL, "CreateDate" timestamptz NOT NULL, "ModifyDate" timestamptz NULL, "Version" int NOT NULL DEFAULT 0);
                """);
            return b.ConnectionString;
        }
    }

    public static System.Data.Common.DbConnection Open(Dialect d, string cs)
        => d == Dialect.SqlServer ? new SqlConnection(cs) : new NpgsqlConnection(cs);

    public static string Q(Dialect d, string ident) => d == Dialect.SqlServer ? $"[{ident}]" : $"\"{ident}\"";

    public static async Task SeedOrdersAsync(Dialect d, string cs)
    {
        await using var c = Open(d, cs);
        var sql = $"INSERT INTO {Q(d, "Order")} ({Q(d, "Id")},{Q(d, "CustomerId")},{Q(d, "Qty")},{Q(d, "Flag")},{Q(d, "Discount")},{Q(d, "Enable")},{Q(d, "CreateDate")}) VALUES (@Id,@CustomerId,@Qty,@Flag,@Discount,@Enable,@CreateDate)";
        foreach (var o in EfHarness.StandardSeed())
            await c.ExecuteAsync(sql, new { o.Id, o.CustomerId, o.Qty, o.Flag, o.Discount, Enable = true, CreateDate = TimeProvider.System.GetUtcNow().UtcDateTime });
    }

    public static async Task<int> CountAsync(Dialect d, string cs, string table)
    {
        await using var c = Open(d, cs);
        return await c.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM {Q(d, table)}");
    }
}
