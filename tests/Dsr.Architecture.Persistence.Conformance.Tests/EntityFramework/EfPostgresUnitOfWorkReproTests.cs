using System.Security.Cryptography;
using System.Text;
using Dapper;
using Dsr.Architecture.Application.UseCases;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Persistence.Conformance.Tests.Composition;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using Dsr.Architecture.Result;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.EntityFramework;

/// <summary>
/// REL-056 and REL-058 repros plus a Contract control, on PostgreSQL 16 (Testcontainers), through the public
/// <c>AddEfPersistence</c> and <c>AddDsrApplication</c> registrations and the real <c>TransactionBehavior</c>
/// (ValidateOnBuild and ValidateScopes on). Imported from the deep-review harness XCHK-A a10 (commit 8149ea4).
/// The handlers resolve their repositories from the scoped provider inside <c>HandleAsync</c>, which is the moment the use case dispatcher
/// resolves a constructor-injected repository (after the transaction opened); this keeps them from breaking the
/// container validation of the other pipeline tests, which scan this assembly.
/// </summary>
public sealed class EfPostgresUnitOfWorkReproTests(PostgresFixture postgres, ITestOutputHelper output) : IClassFixture<PostgresFixture>
{
    private static readonly Guid OrderId = new("00000000-0000-0000-0000-0000000000a1");

    // K.2.5 with K.2.1: a unique database per test method, named deterministically from the test name (no Guid.NewGuid).
    private string ConnectionStringFor(string test)
    {
        var name = "h_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(test)))[..24].ToLowerInvariant();
        return new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = name }.ConnectionString;
    }

    private static ServiceProvider Compose(string connectionString, bool twoContexts) =>
        ApplicationPipelineHarness.Build(withUnitOfWork: false, extra: services =>
        {
            services.AddCompiledQueriesPersistence();
            services.AddEfPersistence<HarnessEfContext>(o => o.UseNpgsql(connectionString))
                .EnlistInMultiContextUnitOfWork()
                .AddRepository<Guid, Order>();
            if (twoContexts)
            {
                services.AddEfPersistence<HarnessReportingEfContext>(o => o.UseNpgsql(connectionString))
                    .EnlistInMultiContextUnitOfWork()
                    .AddRepository<Guid, Report>();
            }

            // WORKAROUND REL-037: no builder forwards ITransactionalUnitOfWork; the consumer forwards it.
            services.AddScoped<ITransactionalUnitOfWork>(sp => sp.GetRequiredService<ITransactionalEFUnitOfWork>());
        });

    /// <summary>
    /// Composes the two-context container. A composition failure is an accepted outcome of REL-056 ("fail fast at composition"),
    /// but only when the same wiring with a single context still builds, so a harness error cannot pass as a fail-fast.
    /// </summary>
    private ServiceProvider? ComposeTwoContextsOrFailFast(string connectionString)
    {
        try
        {
            return Compose(connectionString, twoContexts: true);
        }
        catch (Exception e) when (e is InvalidOperationException or AggregateException or NotSupportedException)
        {
            output.WriteLine($"[observed] two-context composition rejected: {e.GetType().Name}: {e.Message}");
            using var single = Compose(connectionString, twoContexts: false);
            return null;
        }
    }

    private static async Task CreateSchemaAsync(ServiceProvider provider, bool twoContexts)
    {
        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<HarnessEfContext>().Database.EnsureCreatedAsync();
        if (!twoContexts)
            return;

        var reporting = scope.ServiceProvider.GetRequiredService<HarnessReportingEfContext>();
        await reporting.Database.ExecuteSqlRawAsync(reporting.Database.GenerateCreateScript());
    }

    private static string Causes(Outcome<Guid> result) =>
        string.Join(" | ", (result.Errors ?? []).Select(e => $"{e.Cause?.GetType().Name}: {e.Cause?.Message}"));

    private static async Task<long> CountAsync(string connectionString, string table)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        return await connection.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM \"{table}\"");
    }

    // Control: the single-context EF command with the repository resolved before Send commits (XCHK-A a10 control).
    [Fact, Trait("Category", "Contract")]
    public async Task EfPostgres_SingleContextCommand_RepositoryResolvedBeforeSend_Commits()
    {
        var cs = ConnectionStringFor(nameof(EfPostgres_SingleContextCommand_RepositoryResolvedBeforeSend_Commits));
        using var provider = Compose(cs, twoContexts: false);
        await CreateSchemaAsync(provider, twoContexts: false);

        Outcome<Guid> result;
        using (var scope = provider.CreateScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>();
            result = await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>().SendAsync(new EfCreateOrderCommand(OrderId));
        }

        var orders = await CountAsync(cs, "Orders");
        output.WriteLine($"[observed] {ApplicationPipelineHarness.Describe(result)} cause=[{Causes(result)}] orders={orders}");
        result.IsSuccess.Should().BeTrue();
        orders.Should().Be(1);
    }

    // REL-058 (Expected: commands commit).
    [Fact, Trait("KnownDefect", "REL-058")]
    public async Task EfPostgres_CommandWithoutPreResolvedRepository_Commits()
    {
        var cs = ConnectionStringFor(nameof(EfPostgres_CommandWithoutPreResolvedRepository_Commits));
        using var provider = Compose(cs, twoContexts: false);
        await CreateSchemaAsync(provider, twoContexts: false);

        var result = await ApplicationPipelineHarness.SendAsync(provider, new EfCreateOrderCommand(OrderId));

        var orders = await CountAsync(cs, "Orders");
        output.WriteLine($"[observed] {ApplicationPipelineHarness.Describe(result)} cause=[{Causes(result)}] orders={orders}");
        result.IsSuccess.Should().BeTrue("Contract: a command under TransactionBehavior commits without pre-resolving a repository");
        orders.Should().Be(1);
    }

    // REL-056 case b (Expected: all-or-nothing, or a fail-fast at composition).
    [Fact, Trait("KnownDefect", "REL-056")]
    public async Task EfPostgres_TwoContexts_OneResolvedBeforeSend_IsAllOrNothing()
    {
        var cs = ConnectionStringFor(nameof(EfPostgres_TwoContexts_OneResolvedBeforeSend_IsAllOrNothing));
        using var provider = ComposeTwoContextsOrFailFast(cs);
        if (provider is null)
            return;
        await CreateSchemaAsync(provider, twoContexts: true);

        Outcome<Guid> result;
        using (var scope = provider.CreateScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>();
            result = await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>().SendAsync(new EfCreateBothCommand(OrderId));
        }

        var orders = await CountAsync(cs, "Orders");
        var reports = await CountAsync(cs, "Reports");
        output.WriteLine($"[observed] {ApplicationPipelineHarness.Describe(result)} cause=[{Causes(result)}] orders={orders} reports={reports}");
        (orders, reports).Should().BeOneOf([(0L, 0L), (1L, 1L)], "Contract: the two enlisted contexts commit together or not at all");
        result.IsSuccess.Should().Be(orders == 1, "a reported success means both writes committed");
    }

    // REL-056 case c (Expected: all-or-nothing, or a fail-fast at composition; a composed path must work).
    [Fact, Trait("KnownDefect", "REL-056")]
    public async Task EfPostgres_TwoContexts_BothResolvedBeforeSend_Commits()
    {
        var cs = ConnectionStringFor(nameof(EfPostgres_TwoContexts_BothResolvedBeforeSend_Commits));
        using var provider = ComposeTwoContextsOrFailFast(cs);
        if (provider is null)
            return;
        await CreateSchemaAsync(provider, twoContexts: true);

        Outcome<Guid> result;
        using (var scope = provider.CreateScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>();
            _ = scope.ServiceProvider.GetRequiredService<IRepository<Guid, Report>>();
            result = await scope.ServiceProvider.GetRequiredService<IUseCaseDispatcher>().SendAsync(new EfCreateBothCommand(OrderId));
        }

        var orders = await CountAsync(cs, "Orders");
        var reports = await CountAsync(cs, "Reports");
        output.WriteLine($"[observed] {ApplicationPipelineHarness.Describe(result)} cause=[{Causes(result)}] orders={orders} reports={reports}");
        result.IsSuccess.Should().BeTrue("Contract: a composed two-context unit of work is not an always-failing path");
        (orders, reports).Should().Be((1L, 1L));
    }
}

// ---------- requests and handlers (scanned by AddDsrApplication) ----------

internal sealed record EfCreateOrderCommand(Guid Id) : Dsr.Architecture.Application.UseCases.ICommand<Outcome<Guid>>;

internal sealed class EfCreateOrderCommandHandler(IServiceProvider services) : IUseCaseHandler<EfCreateOrderCommand, Outcome<Guid>>
{
    public async Task<Outcome<Guid>> HandleAsync(EfCreateOrderCommand request, CancellationToken cancellationToken)
    {
        var orders = services.GetRequiredService<IRepository<Guid, Order>>();
        var added = await orders.AddAsync(new Order(request.Id, "A", 1, true), cancellationToken).ConfigureAwait(false);
        return added.IsSuccess ? Outcome<Guid>.Success(request.Id) : Outcome<Guid>.Failure(added.Errors);
    }
}

internal sealed record EfCreateBothCommand(Guid Id) : Dsr.Architecture.Application.UseCases.ICommand<Outcome<Guid>>;

internal sealed class EfCreateBothCommandHandler(IServiceProvider services) : IUseCaseHandler<EfCreateBothCommand, Outcome<Guid>>
{
    public async Task<Outcome<Guid>> HandleAsync(EfCreateBothCommand request, CancellationToken cancellationToken)
    {
        var orders = services.GetRequiredService<IRepository<Guid, Order>>();
        var reports = services.GetRequiredService<IRepository<Guid, Report>>();
        var order = await orders.AddAsync(new Order(request.Id, "A", 1, true), cancellationToken).ConfigureAwait(false);
        var report = await reports.AddAsync(new Report(request.Id, "r"), cancellationToken).ConfigureAwait(false);
        return order.IsSuccess && report.IsSuccess
            ? Outcome<Guid>.Success(request.Id)
            : Outcome<Guid>.Failure([.. order.Errors, .. report.Errors]);
    }
}
