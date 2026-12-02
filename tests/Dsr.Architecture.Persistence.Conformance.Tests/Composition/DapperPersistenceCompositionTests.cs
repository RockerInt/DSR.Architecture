using Dapper;
using Dsr.Architecture.Infrastructure.Persistence.Dapper;
using Dsr.Architecture.Infrastructure.Persistence.Dapper.Specifications;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;
using DapperUnitOfWork = Dsr.Architecture.Infrastructure.Persistence.Dapper.IUnitOfWork<Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure.HarnessSqlServerDapperContext>;
using FrameworkUnitOfWork = Dsr.Architecture.Persistence.Abstractions.IUnitOfWork;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Composition;

/// <summary>
/// FS-REL-02a: composition of <c>AddDapperPersistence</c> through the real Microsoft.Extensions.DependencyInjection container
/// (ValidateOnBuild + ValidateScopes) and a real IHost against the SQL Server Testcontainer (§R.5). Registration parity is
/// verified here, not repository behavior (REL-012/013/014 are verified by other specs). Baseline: <c>AddLogging()</c>.
/// </summary>
public sealed class DapperPersistenceCompositionTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    public static TheoryData<string> Modes => new() { "unified", "read", "write" };

    private static void Configure(DapperDbContextOptions options, string connectionString)
    {
        options.ConnectionString = connectionString;
        options.Provider = DatabaseProvider.SqlServer;
    }

    private static void AddByMode(DapperPersistenceBuilder<HarnessSqlServerDapperContext> builder, string mode)
    {
        switch (mode)
        {
            case "unified": builder.AddRepository<Guid, Order>(); break;
            case "read": builder.AddReadRepository<Guid, Order>(); break;
            case "write": builder.AddWriteRepository<Guid, Order>(); break;
            default: throw new ArgumentOutOfRangeException(nameof(mode), mode, "unknown mode");
        }
    }

    private static List<Type> RepositoryTypes(string mode) => mode switch
    {
        "unified" => [typeof(IRepository<Guid, Order>), typeof(IReadRepository<Guid, Order>), typeof(IWriteRepository<Guid, Order>)],
        "read" => [typeof(IReadRepository<Guid, Order>)],
        "write" => [typeof(IWriteRepository<Guid, Order>)],
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "unknown mode"),
    };

    private static List<Type> DocumentedSet(string mode)
    {
        var context = typeof(HarnessSqlServerDapperContext);
        var holder = CompositionAssertions.ClosedNonPublic(
            typeof(DapperPersistenceBuilder<>), "Dsr.Architecture.Infrastructure.Persistence.Dapper.DapperContextOptions`1", context);
        return
        [
            typeof(IConfigureOptions<>).MakeGenericType(holder),
            typeof(IValidateOptions<>).MakeGenericType(holder),
            typeof(IStartupValidator),
            CompositionAssertions.StartupValidatorConfigure,
            typeof(DapperDbContextOptions),
            context,
            typeof(IDapperSpecificationEvaluator),
            typeof(ISqlBuilder),
            typeof(ISqlStatementBuilder),
            typeof(DapperAnalyticsBuilder),
            typeof(DapperUnitOfWork),
            typeof(FrameworkUnitOfWork),
            .. RepositoryTypes(mode),
        ];
    }

    private static List<Type> ResolvableSet(string mode) =>
    [
        typeof(HarnessSqlServerDapperContext),
        typeof(DapperDbContextOptions),
        typeof(IDapperSpecificationEvaluator),
        typeof(ISqlBuilder),
        typeof(ISqlStatementBuilder),
        typeof(DapperAnalyticsBuilder),
        typeof(DapperUnitOfWork),
        typeof(FrameworkUnitOfWork),
        .. RepositoryTypes(mode),
    ];

    [Theory, MemberData(nameof(Modes))]
    public void Dapper_AddDapperPersistence_PerMode_AddsDocumentedSetAndExactlyOneIndex(string mode)
    {
        var services = new ServiceCollection().AddLogging();
        var baseline = CompositionAssertions.Snapshot(services);

        AddByMode(services.AddDapperPersistence<HarnessSqlServerDapperContext>(o => Configure(o, sql.ServerConnectionString)), mode);

        CompositionAssertions.AssertDocumentedSetPlusOneIndex(CompositionAssertions.Added(services, baseline), DocumentedSet(mode));
    }

    [Theory, MemberData(nameof(Modes))]
    public void Dapper_AddDapperPersistence_PerMode_BuildsValidatedAndResolvesEveryDocumentedService(string mode)
    {
        var services = new ServiceCollection().AddLogging();
        AddByMode(services.AddDapperPersistence<HarnessSqlServerDapperContext>(o => Configure(o, sql.ServerConnectionString)), mode);

        using var provider = CompositionAssertions.BuildAndResolveAll(services, ResolvableSet(mode));

        provider.Should().NotBeNull();
    }

    [Fact]
    public void Dapper_AddRepository_Unified_ResolvesTheSameInstanceForAllThreeServicesInAScope()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddDapperPersistence<HarnessSqlServerDapperContext>(o => Configure(o, sql.ServerConnectionString)).AddRepository<Guid, Order>();

        using var provider = services.BuildServiceProvider(CompositionAssertions.Strict);
        using var scope = provider.CreateScope();
        var unified = scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>();

        scope.ServiceProvider.GetRequiredService<IReadRepository<Guid, Order>>().Should().BeSameAs(unified);
        scope.ServiceProvider.GetRequiredService<IWriteRepository<Guid, Order>>().Should().BeSameAs(unified);
        unified.Should().BeOfType<DapperRepository<HarnessSqlServerDapperContext, Guid, Order>>();
    }

    [Fact]
    public void Dapper_ResolvingAnUnregisteredRepository_ThrowsTheStandardContainerError()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddDapperPersistence<HarnessSqlServerDapperContext>(o => Configure(o, sql.ServerConnectionString)).AddRepository<Guid, Order>();

        using var provider = services.BuildServiceProvider(CompositionAssertions.Strict);
        using var scope = provider.CreateScope();
        var act = () => scope.ServiceProvider.GetRequiredService<IRepository<int, Counter>>();

        act.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("No service for type");
    }

    [Fact]
    public void Dapper_OneOwnerRule_SameBuilderOtherMode_Throws()
    {
        var services = new ServiceCollection().AddLogging();
        var builder = services.AddDapperPersistence<HarnessSqlServerDapperContext>(o => Configure(o, sql.ServerConnectionString));
        builder.AddReadRepository<Guid, Order>();

        var act = () => builder.AddWriteRepository<Guid, Order>();

        act.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(nameof(HarnessSqlServerDapperContext));
    }

    [Fact]
    public void Dapper_OneOwnerRule_OtherDapperContext_ThrowsNamingBothContexts()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddDapperPersistence<HarnessSqlServerDapperContext>(o => Configure(o, sql.ServerConnectionString)).AddRepository<Guid, Order>();
        var other = services.AddDapperPersistence<HarnessPostgresDapperContext>(o => { o.ConnectionString = "Host=127.0.0.1"; o.Provider = DatabaseProvider.PostgreSql; });

        var act = () => other.AddRepository<Guid, Order>();

        act.Should().Throw<InvalidOperationException>().Which.Message
            .Should().Contain(nameof(HarnessSqlServerDapperContext)).And.Contain(nameof(HarnessPostgresDapperContext));
    }

    [Fact]
    public void Dapper_OneOwnerRule_EfThenDapper_ThrowsNamingBothContexts()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(sql.ServerConnectionString)).AddRepository<Guid, Order>();
        var dapper = services.AddDapperPersistence<HarnessSqlServerDapperContext>(o => Configure(o, sql.ServerConnectionString));

        var act = () => dapper.AddRepository<Guid, Order>();

        act.Should().Throw<InvalidOperationException>().Which.Message
            .Should().Contain(nameof(HarnessEfContext)).And.Contain(nameof(HarnessSqlServerDapperContext));
    }

    [Fact]
    public void Dapper_OneOwnerRule_DapperThenEf_ThrowsNamingBothContexts()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddDapperPersistence<HarnessSqlServerDapperContext>(o => Configure(o, sql.ServerConnectionString)).AddRepository<Guid, Order>();
        var ef = services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(sql.ServerConnectionString));

        var act = () => ef.AddRepository<Guid, Order>();

        act.Should().Throw<InvalidOperationException>().Which.Message
            .Should().Contain(nameof(HarnessEfContext)).And.Contain(nameof(HarnessSqlServerDapperContext));
    }

    [Fact]
    public void Dapper_Builder_DoesNotRegisterThePersistenceAbstractionsTransactionalUnitOfWork()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddDapperPersistence<HarnessSqlServerDapperContext>(o => Configure(o, sql.ServerConnectionString)).AddRepository<Guid, Order>();

        // FS-REL-02c owns forwarding ITransactionalUnitOfWork; REL-037 stays honest until then.
        services.Any(d => d.ServiceType == typeof(ITransactionalUnitOfWork)).Should().BeFalse();
    }

    [Fact]
    public async Task Dapper_MissingConnectionString_FailsAtHostStartNamingTheOption()
    {
        var act = () => CompositionAssertions.RunHostAsync(services =>
            services.AddDapperPersistence<HarnessSqlServerDapperContext>(_ => { }).AddRepository<Guid, Order>());

        var failure = await act.Should().ThrowAsync<OptionsValidationException>();
        failure.Which.Message.Should().Contain("ConnectionString");
    }

    [Fact]
    public async Task Dapper_Host_StartsStopsAndDisposes_AgainstTheSqlServerContainer()
    {
        var cs = sql.ServerConnectionString;

        await CompositionAssertions.RunHostAsync(
            services => services.AddDapperPersistence<HarnessSqlServerDapperContext>(o => Configure(o, cs)).AddRepository<Guid, Order>(),
            provider =>
            {
                using var scope = provider.CreateScope();
                scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().Should().NotBeNull();
                var context = scope.ServiceProvider.GetRequiredService<HarnessSqlServerDapperContext>();
                context.Connection.ExecuteScalar<int>("SELECT 1").Should().Be(1);
                return Task.CompletedTask;
            });
    }

    private ServiceProvider BuildStrictProvider()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddDapperPersistence<HarnessSqlServerDapperContext>(o => Configure(o, sql.ServerConnectionString)).AddRepository<Guid, Order>();
        return services.BuildServiceProvider(CompositionAssertions.Strict);
    }

    private static string NewTransactionTable() => $"dbo.uow_tx_{Guid.NewGuid():N}";

    private async Task<int> CountRowsFromIndependentConnectionAsync(string table)
    {
        await using var independent = new SqlConnection(sql.ServerConnectionString);
        await independent.OpenAsync();
        return await independent.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM {table}");
    }

    private async Task ExecuteOnIndependentConnectionAsync(string statement)
    {
        await using var independent = new SqlConnection(sql.ServerConnectionString);
        await independent.OpenAsync();
        await independent.ExecuteAsync(statement);
    }

    [Fact]
    public void Dapper_UnitOfWork_ResolvesAsTransactionalDapperUnitOfWork()
    {
        using var provider = BuildStrictProvider();
        using var scope = provider.CreateScope();

        var uow = scope.ServiceProvider.GetRequiredService<DapperUnitOfWork>();

        uow.Should().BeAssignableTo<ITransactionalDapperUnitOfWork>();
    }

    [Fact]
    public async Task Dapper_ExecuteInTransactionAsync_ShouldPersistRow_WhenOperationCompletes()
    {
        var table = NewTransactionTable();
        await ExecuteOnIndependentConnectionAsync($"CREATE TABLE {table} (Id INT NOT NULL PRIMARY KEY)");
        try
        {
            using var provider = BuildStrictProvider();
            using var scope = provider.CreateScope();
            var uow = (ITransactionalDapperUnitOfWork)scope.ServiceProvider.GetRequiredService<DapperUnitOfWork>();
            var context = scope.ServiceProvider.GetRequiredService<HarnessSqlServerDapperContext>();

            await uow.ExecuteInTransactionAsync(_ =>
            {
                uow.CurrentTransaction.Should().NotBeNull();
                context.Connection.Execute($"INSERT INTO {table} (Id) VALUES (1)", transaction: uow.CurrentTransaction);
                return Task.CompletedTask;
            });

            uow.CurrentTransaction.Should().BeNull();
            (await CountRowsFromIndependentConnectionAsync(table)).Should().Be(1);
        }
        finally
        {
            await ExecuteOnIndependentConnectionAsync($"DROP TABLE IF EXISTS {table}");
        }
    }

    [Fact]
    public async Task Dapper_ExecuteInTransactionAsync_ShouldRollBackAndRethrow_WhenOperationThrows()
    {
        var table = NewTransactionTable();
        await ExecuteOnIndependentConnectionAsync($"CREATE TABLE {table} (Id INT NOT NULL PRIMARY KEY)");
        try
        {
            using var provider = BuildStrictProvider();
            using var scope = provider.CreateScope();
            var uow = (ITransactionalDapperUnitOfWork)scope.ServiceProvider.GetRequiredService<DapperUnitOfWork>();
            var context = scope.ServiceProvider.GetRequiredService<HarnessSqlServerDapperContext>();

            var act = () => uow.ExecuteInTransactionAsync(_ =>
            {
                context.Connection.Execute($"INSERT INTO {table} (Id) VALUES (1)", transaction: uow.CurrentTransaction);
                throw new InvalidOperationException("forced rollback");
            });

            await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("forced rollback");
            uow.CurrentTransaction.Should().BeNull();
            (await CountRowsFromIndependentConnectionAsync(table)).Should().Be(0);
        }
        finally
        {
            await ExecuteOnIndependentConnectionAsync($"DROP TABLE IF EXISTS {table}");
        }
    }
}
