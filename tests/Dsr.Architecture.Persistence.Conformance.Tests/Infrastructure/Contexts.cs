using Dsr.Architecture.Infrastructure.Persistence.Dapper.Providers;
using Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;
using Dsr.Architecture.Result.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;

internal sealed class HarnessEfContext(DbContextOptions<HarnessEfContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Ignore<ValidationCollector>();
        modelBuilder.Entity<Order>(b =>
        {
            b.ToTable("Orders");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.Discount).HasPrecision(18, 2);
            b.Ignore(e => e.DomainEvents);
        });
    }
}

internal sealed class HarnessSqlServerDapperContext(string connectionString) : SqlServerDapperDbContext(connectionString);

internal sealed class HarnessPostgresDapperContext(string connectionString) : PostgreSqlDapperDbContext(connectionString);

internal sealed class HarnessSqliteDapperContext(string cs) : SqliteDapperDbContext(cs);

internal sealed class HarnessMongoContext : MongoDbContext
{
    public HarnessMongoContext(IOptions<MongoDbContextOptions> options)
        : base(o =>
        {
            o.ConnectionString = options.Value.ConnectionString;
            o.Database = options.Value.Database;
        })
    {
    }
}
