using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Errors;
using Dsr.Architecture.Result;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Dsr.Architecture.Conformance.Eda.Tests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Conformance.Eda.Tests.Persistence.EfPostgreSql;

/// <summary>Lives in Conformance.Eda.Tests only because this project carries Npgsql.EntityFrameworkCore.PostgreSQL (Npgsql 10); Persistence.Conformance.Tests stays on the Dapper provider's Npgsql 9.0.0.</summary>
public sealed class EfPostgresTranslationTests(PostgresFixture pg, ITestOutputHelper output) : IClassFixture<PostgresFixture>
{
    public sealed class Row { public int Id { get; set; } public string Name { get; set; } = ""; }
    public sealed class Ctx(DbContextOptions<Ctx> o) : DbContext(o)
    {
        public DbSet<Row> Rows => Set<Row>();
        protected override void OnModelCreating(ModelBuilder m) => m.Entity<Row>().HasIndex(r => r.Name).IsUnique();
    }

    [Fact, Trait("KnownDefect", "REL-008")]
    public async Task EF_PostgreSql_UniqueViolation_TranslatesToUniqueViolation()
    {
        var cs = pg.NewDatabase();
        await using var ctx = new Ctx(new DbContextOptionsBuilder<Ctx>().UseNpgsql(cs).Options);
        await ctx.Database.EnsureCreatedAsync();
        ctx.Rows.Add(new Row { Name = "x" }); await ctx.SaveChangesAsync();
        ctx.Rows.Add(new Row { Name = "x" });
        Exception? ex = null;
        try { await ctx.SaveChangesAsync(); } catch (Exception e) { ex = e; }
        var err = EfErrorTranslator.Translate(ex!);
        output.WriteLine($"[observed] {ex?.GetType().Name}({ex?.InnerException?.GetType().Name}) -> {err.Code}/{err.Category}");
        err.Code.Should().Be(ErrorCatalog.PersistenceUniqueViolation);
    }

    [Fact, Trait("KnownDefect", "REL-009")]
    public async Task EF_PostgreSql_ConnectionFailure_TranslatesToTransient()
    {
        await using var ctx = new Ctx(new DbContextOptionsBuilder<Ctx>().UseNpgsql("Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=2").Options);
        Exception? ex = null;
        try { await ctx.Rows.CountAsync(); } catch (Exception e) { ex = e; }
        var err = EfErrorTranslator.Translate(ex!);
        output.WriteLine($"[observed] {ex?.GetType().Name} -> {err.Code}/{err.Category}");
        err.Code.Should().Be(ErrorCatalog.PersistenceTransient);
    }
}
