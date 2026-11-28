using Dsr.Architecture.Result.Validation;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Shared test DbContext used by both specification evaluator unit tests (InMemory)
/// and repository integration tests (SQL Server via Testcontainers).
///
/// All test aggregates are registered here. OnModelCreating configures keys,
/// ignores domain internals, and adds SQL Server-specific annotations that
/// the InMemory provider safely ignores.
/// </summary>
public class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
{
    internal DbSet<TestAggregate> Aggregates => Set<TestAggregate>();
    internal DbSet<TestProduct> Products => Set<TestProduct>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Domain types that EF must not attempt to map
        modelBuilder.Ignore<ValidationCollector>();
        modelBuilder.Ignore<DomainError>();

        modelBuilder.Entity<TestAggregate>(b =>
        {
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.Name).HasMaxLength(200);
            b.Ignore(e => e.DomainEvents);
        });

        modelBuilder.Entity<TestProduct>(b =>
        {
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.Name).HasMaxLength(200);
            b.Property(e => e.Category).HasMaxLength(100);
            b.Property(e => e.Price).HasPrecision(18, 2);
            b.Property(e => e.Discount).HasPrecision(18, 2);
            b.Ignore(e => e.DomainEvents);
        });
    }
}
