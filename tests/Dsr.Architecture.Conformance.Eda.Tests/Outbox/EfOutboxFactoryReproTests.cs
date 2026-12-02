using Dapper;
using Dsr.Architecture.Conformance.Eda.Tests.Infrastructure;
using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox;
using Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Result.Validation;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Conformance.Eda.Tests.Outbox;

/// <summary>
/// REL-057 repro on PostgreSQL 16 (Testcontainers): with an <c>IDbContextFactory</c> registered by the framework's own
/// <c>AddValidationMode</c>, an aggregate write and an outbox enqueue in one unit of work must commit both rows. Imported
/// from the deep-review harness XCHK-A a11 (commit 8149ea4). Composed through the public registrations with
/// ValidateOnBuild and ValidateScopes.
/// </summary>
public sealed class EfOutboxFactoryReproTests(PostgresFixture pg, ITestOutputHelper output) : IClassFixture<PostgresFixture>
{
    private static readonly Guid ProductId = new("00000000-0000-0000-0000-0000000000b1");
    private static readonly Guid MessageId = new("00000000-0000-0000-0000-0000000000c1");
    private static readonly DateTime OccurredAtUtc = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private sealed class Product : AggregateRoot<Guid>
    {
        private Product() : base(Guid.Empty) { }
        public Product(Guid id, string name) : base(id) => Name = name;
        public string Name { get; private set; } = string.Empty;
    }

    private sealed class ProductsDb(DbContextOptions<ProductsDb> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Ignore<ValidationCollector>();
            modelBuilder.Entity<Product>(b =>
            {
                b.ToTable("Products");
                b.HasKey(e => e.Id);
                b.Property(e => e.Id).ValueGeneratedNever();
                b.Ignore(e => e.DomainEvents);
            });
            modelBuilder.ApplyEdaOutboxConfiguration();
        }
    }

    private static EventEnvelope Envelope() => new(new EnvelopeHeaders
    {
        MessageId = MessageId,
        MessageType = "urn:dsr:harness:product-created",
        SchemaVersion = 1,
        CorrelationId = MessageId,
        Topic = "products",
        ContentType = "application/json",
        OccurredAtUtc = OccurredAtUtc,
    }, "{}"u8.ToArray());

    // REL-057 (Expected: the unit of work saves the scoped context, so the aggregate and the outbox row both commit).
    [Fact, Trait("KnownDefect", "REL-057")]
    public async Task EfOutbox_WithDbContextFactoryRegistered_CommitsAggregateAndOutboxRow()
    {
        var cs = pg.NewDatabase();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FeatureFlags:Persistence:EnableValidationMode"] = "true",
        }).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddCompiledQueriesPersistence(configuration);
        services.AddEfPersistence<ProductsDb>(o => o.UseNpgsql(cs)).AddRepository<Guid, Product>();
        services.AddValidationMode<ProductsDb>(configuration);
        services.AddEfOutboxStore<ProductsDb>();
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        provider.GetService<IDbContextFactory<ProductsDb>>().Should().NotBeNull("AddValidationMode registers the factory that triggers the defect");

        using (var scope = provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ProductsDb>().Database.EnsureCreatedAsync();
            var added = await scope.ServiceProvider.GetRequiredService<IRepository<Guid, Product>>().AddAsync(new Product(ProductId, "p"));
            var enqueued = await scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync(Envelope());
            var saved = await scope.ServiceProvider.GetRequiredService<IUnitOfWork<ProductsDb>>().SaveChangesAsync();
            output.WriteLine($"[observed] AddAsync.IsSuccess={added.IsSuccess} Enqueue.IsSuccess={enqueued.IsSuccess} SaveChangesAsync returned {saved}");
            added.IsSuccess.Should().BeTrue();
            enqueued.IsSuccess.Should().BeTrue();
        }

        await using var connection = new NpgsqlConnection(cs);
        var productRows = await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM \"Products\"");
        var outboxRows = await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM eda_outbox");
        output.WriteLine($"[observed] productRows={productRows} outboxRows={outboxRows}");
        (productRows, outboxRows).Should().Be((1L, 1L), "Contract: the aggregate and the outbox row commit in the same unit of work");
    }
}
