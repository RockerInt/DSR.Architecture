using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using Dsr.Architecture.Result.Validation;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Composition;

/// <summary>Second EF aggregate, owned by <see cref="HarnessReportingEfContext"/>.</summary>
internal sealed class Report : AggregateRoot<Guid>
{
    public Report() : base(Guid.Empty) { }
    public Report(Guid id, string title) : base(id) => Title = title;
    public string Title { get; set; } = string.Empty;
}

/// <summary>Second EF context for the multi-context composition tests.</summary>
internal sealed class HarnessReportingEfContext(DbContextOptions<HarnessReportingEfContext> options) : DbContext(options)
{
    public DbSet<Report> Reports => Set<Report>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Ignore<ValidationCollector>();
        modelBuilder.Entity<Report>(b =>
        {
            b.ToTable("Reports");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Ignore(e => e.DomainEvents);
        });
    }
}

/// <summary>
/// FS-REL-02a REL-041 composition tests. Replaces the descriptor-level repro of the missing IDbContextAccessor: the public
/// builder (EnlistInMultiContextUnitOfWork) now composes it, and the repository constructor is chosen by the registration
/// (a factory calls exactly one constructor), not by the container. Real container; the first test uses the SQL Server Testcontainer.
/// </summary>
// K.5.4 note: the determinism test uses the unreachable 127.0.0.1:1 and never connects; no secret.
public sealed class EfMultiContextCompositionReproTests(SqlServerFixture sql, ITestOutputHelper output) : IClassFixture<SqlServerFixture>
{
    private const string Unreachable = "Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true";

    public static TheoryData<string, bool> ModesAndOrders
    {
        get
        {
            var data = new TheoryData<string, bool>();
            foreach (var mode in new[] { "unified", "read", "write" })
            {
                data.Add(mode, true);
                data.Add(mode, false);
            }

            return data;
        }
    }

    [Fact]
    public async Task EF_EnlistInMultiContextUnitOfWork_TwoContexts_BuildsAndResolves()
    {
        var cs = sql.ServerConnectionString;
        var services = new ServiceCollection().AddLogging();
        services.AddCompiledQueriesPersistence();
        services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(cs)).EnlistInMultiContextUnitOfWork().AddRepository<Guid, Order>();
        services.AddEfPersistence<HarnessReportingEfContext>(o => o.UseSqlServer(cs)).EnlistInMultiContextUnitOfWork().AddRepository<Guid, Report>();

        await using var provider = services.BuildServiceProvider(CompositionAssertions.Strict);
        await using var scope = provider.CreateAsyncScope();
        var orders = scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>();
        var reports = scope.ServiceProvider.GetRequiredService<IRepository<Guid, Report>>();
        var accessor = scope.ServiceProvider.GetRequiredService<IDbContextAccessor>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<ITransactionalEFUnitOfWork>();

        orders.Should().NotBeNull();
        reports.Should().NotBeNull();
        unitOfWork.Should().BeOfType<MultiContextUnitOfWork>();
        output.WriteLine($"[observed] tracked contexts = [{string.Join(",", accessor.DbContexts.Select(c => c.GetType().Name))}]");
        accessor.DbContexts.Select(c => c.GetType()).Should().BeEquivalentTo([typeof(HarnessEfContext), typeof(HarnessReportingEfContext)]);
        (await scope.ServiceProvider.GetRequiredService<HarnessEfContext>().Database.CanConnectAsync()).Should().BeTrue();
        (await scope.ServiceProvider.GetRequiredService<HarnessReportingEfContext>().Database.CanConnectAsync()).Should().BeTrue();
    }

    [Theory, MemberData(nameof(ModesAndOrders))]
    public void EF_Repository_ConstructorSelection_IsDeterministic_PerMode(string mode, bool enlistBeforeRepository)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddCompiledQueriesPersistence();

        // AppDbContext equivalent: default (IUnitOfWork<TContext> constructor).
        AddByMode(services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(Unreachable)), mode, typeof(Order));

        // ReportingDbContext equivalent: enlisted (ITransactionalEFUnitOfWork constructor). Both Enlist call orders.
        var reporting = services.AddEfPersistence<HarnessReportingEfContext>(o => o.UseSqlServer(Unreachable));
        if (enlistBeforeRepository)
        {
            reporting.EnlistInMultiContextUnitOfWork();
        }

        AddByMode(reporting, mode, typeof(Report));
        if (!enlistBeforeRepository)
        {
            reporting.EnlistInMultiContextUnitOfWork();
        }

        // Both unit-of-work kinds are registered, so the container could pick either constructor if left to choose.
        services.Any(d => d.ServiceType == typeof(IUnitOfWork<HarnessEfContext>)).Should().BeTrue();
        services.Any(d => d.ServiceType == typeof(ITransactionalEFUnitOfWork)).Should().BeTrue();

        using var provider = services.BuildServiceProvider(CompositionAssertions.Strict);
        using var scope = provider.CreateScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IDbContextAccessor>();

        Resolve<Order>(scope.ServiceProvider, mode).Should().NotBeNull();
        accessor.DbContexts.Should().BeEmpty("the default repository uses the IUnitOfWork<TContext> constructor and does not track its context");

        Resolve<Report>(scope.ServiceProvider, mode).Should().NotBeNull();
        accessor.DbContexts.Should().ContainSingle()
            .Which.Should().BeSameAs(scope.ServiceProvider.GetRequiredService<HarnessReportingEfContext>(),
                "the enlisted repository uses the ITransactionalEFUnitOfWork constructor and tracks its context");
    }

    private static void AddByMode<TContext>(EfPersistenceBuilder<TContext> builder, string mode, Type aggregate)
        where TContext : DbContext
    {
        switch (mode, aggregate)
        {
            case ("unified", var t) when t == typeof(Order): builder.AddRepository<Guid, Order>(); break;
            case ("read", var t) when t == typeof(Order): builder.AddReadRepository<Guid, Order>(); break;
            case ("write", var t) when t == typeof(Order): builder.AddWriteRepository<Guid, Order>(); break;
            case ("unified", _): builder.AddRepository<Guid, Report>(); break;
            case ("read", _): builder.AddReadRepository<Guid, Report>(); break;
            case ("write", _): builder.AddWriteRepository<Guid, Report>(); break;
            default: throw new ArgumentOutOfRangeException(nameof(mode), mode, "unknown mode");
        }
    }

    private static object Resolve<TAggregate>(IServiceProvider provider, string mode)
        where TAggregate : AggregateRoot<Guid> => mode switch
    {
        "unified" => provider.GetRequiredService<IRepository<Guid, TAggregate>>(),
        "read" => provider.GetRequiredService<IReadRepository<Guid, TAggregate>>(),
        "write" => provider.GetRequiredService<IWriteRepository<Guid, TAggregate>>(),
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "unknown mode"),
    };
}
