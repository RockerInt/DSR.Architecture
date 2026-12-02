using Dsr.Architecture.Infrastructure.Persistence.EntityFramework;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;
using Xunit.Abstractions;
using EfUnitOfWork = Dsr.Architecture.Infrastructure.Persistence.EntityFramework.IUnitOfWork<Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure.HarnessEfContext>;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Composition;

/// <summary>
/// FS-REL-02a: composition of <c>AddEfPersistence</c> through the real Microsoft.Extensions.DependencyInjection container
/// (ValidateOnBuild + ValidateScopes) and a real IHost against the SQL Server Testcontainer (§R.5). The documented service sets
/// are hard-coded per mode; the baseline is <c>AddLogging()</c> plus <c>AddCompiledQueriesPersistence()</c>.
/// </summary>
public sealed class EfPersistenceCompositionTests(SqlServerFixture sql, ITestOutputHelper output) : IClassFixture<SqlServerFixture>
{
    private const string Contexts = "Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure";

    public static TheoryData<string, bool> ModesAndEnlistment
    {
        get
        {
            var data = new TheoryData<string, bool>();
            foreach (var mode in new[] { "unified", "read", "write" })
            {
                data.Add(mode, false);
                data.Add(mode, true);
            }

            return data;
        }
    }

    public static TheoryData<string> Modes => new() { "unified", "read", "write" };

    // Every auxiliary extension, registered before and after AddEfPersistence (call order must not matter).
    public static TheoryData<string, bool> Auxiliaries
    {
        get
        {
            var data = new TheoryData<string, bool>();
            foreach (var auxiliary in new[]
            {
                "compiled-queries", "validation-mode-on", "validation-mode-off", "query-resiliency", "persistence-verification", "compiled-query-warmup",
            })
            {
                data.Add(auxiliary, true);
                data.Add(auxiliary, false);
            }

            return data;
        }
    }

    private static IServiceCollection NewBaseline()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddCompiledQueriesPersistence();
        return services;
    }

    private static void AddByMode(EfPersistenceBuilder<HarnessEfContext> builder, string mode)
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

    // The documented set of AddEfPersistence (entry point infrastructure) plus the mode's repositories.
    private static List<Type> DocumentedSet(string mode, bool enlisted)
    {
        var context = typeof(HarnessEfContext);
        var startupCheck = CompositionAssertions.ClosedNonPublic(
            typeof(EfPersistenceBuilder<>), "Dsr.Architecture.Infrastructure.Persistence.EntityFramework.EfContextStartupCheck`1", context);
        List<Type> set =
        [
            typeof(ServiceProviderAccessor),
            typeof(IDbContextOptionsConfiguration<HarnessEfContext>),
            typeof(DbContextOptions<HarnessEfContext>),
            typeof(DbContextOptions),
            context,
            typeof(EfUnitOfWork),
            typeof(IStartupValidator),
            CompositionAssertions.StartupValidatorConfigure,
            typeof(IValidateOptions<>).MakeGenericType(startupCheck),
            .. RepositoryTypes(mode),
        ];
        if (enlisted)
        {
            set.Add(typeof(IDbContextAccessor));
            set.Add(typeof(ITransactionalEFUnitOfWork));
        }

        return set;
    }

    private static List<Type> ResolvableSet(string mode, bool enlisted)
    {
        List<Type> set = [typeof(HarnessEfContext), typeof(EfUnitOfWork), .. RepositoryTypes(mode)];
        if (enlisted)
        {
            set.Add(typeof(IDbContextAccessor));
            set.Add(typeof(ITransactionalEFUnitOfWork));
        }

        return set;
    }

    [Theory, MemberData(nameof(ModesAndEnlistment))]
    public void EF_AddEfPersistence_PerMode_AddsDocumentedSetAndExactlyOneIndex(string mode, bool enlisted)
    {
        var services = NewBaseline();
        var baseline = CompositionAssertions.Snapshot(services);

        var builder = services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(sql.ServerConnectionString));
        AddByMode(builder, mode);
        if (enlisted)
        {
            builder.EnlistInMultiContextUnitOfWork();
        }

        CompositionAssertions.AssertDocumentedSetPlusOneIndex(CompositionAssertions.Added(services, baseline), DocumentedSet(mode, enlisted));
    }

    [Theory, MemberData(nameof(ModesAndEnlistment))]
    public void EF_AddEfPersistence_PerMode_BuildsValidatedAndResolvesEveryDocumentedService(string mode, bool enlisted)
    {
        var services = NewBaseline();
        var builder = services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(sql.ServerConnectionString));
        AddByMode(builder, mode);
        if (enlisted)
        {
            builder.EnlistInMultiContextUnitOfWork();
        }

        using var provider = CompositionAssertions.BuildAndResolveAll(services, ResolvableSet(mode, enlisted));

        provider.Should().NotBeNull();
    }

    [Fact]
    public void EF_AddRepository_Unified_ResolvesTheSameInstanceForAllThreeServicesInAScope()
    {
        var services = NewBaseline();
        services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(sql.ServerConnectionString)).AddRepository<Guid, Order>();

        using var provider = services.BuildServiceProvider(CompositionAssertions.Strict);
        using var scope = provider.CreateScope();
        var unified = scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>();

        scope.ServiceProvider.GetRequiredService<IReadRepository<Guid, Order>>().Should().BeSameAs(unified);
        scope.ServiceProvider.GetRequiredService<IWriteRepository<Guid, Order>>().Should().BeSameAs(unified);
        unified.Should().BeOfType<EFRepository<HarnessEfContext, Guid, Order>>();
    }

    [Fact]
    public void EF_AddRepository_Unified_ResolvesDifferentInstancesInDifferentScopes()
    {
        var services = NewBaseline();
        services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(sql.ServerConnectionString)).AddRepository<Guid, Order>();

        using var provider = services.BuildServiceProvider(CompositionAssertions.Strict);
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        first.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>()
            .Should().NotBeSameAs(second.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>());
    }

    [Fact]
    public void EF_ResolvingAnUnregisteredRepository_ThrowsTheStandardContainerError()
    {
        var services = NewBaseline();
        services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(sql.ServerConnectionString)).AddRepository<Guid, Order>();

        using var provider = services.BuildServiceProvider(CompositionAssertions.Strict);
        using var scope = provider.CreateScope();
        var act = () => scope.ServiceProvider.GetRequiredService<IRepository<int, Counter>>();

        act.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("No service for type");
    }

    [Fact]
    public void EF_AddEfPersistence_WithoutAddCompiledQueriesPersistence_FailsNamingTheMissingExecutor()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(sql.ServerConnectionString)).AddReadRepository<Guid, Order>();

        Exception? failure = null;
        try
        {
            using var provider = services.BuildServiceProvider(CompositionAssertions.Strict);
            using var scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService<IReadRepository<Guid, Order>>();
        }
        catch (Exception ex)
        {
            failure = ex;
            output.WriteLine($"[observed] {ex.GetType().FullName}: {ex.Message}");
        }

        failure.Should().NotBeNull("Contract: read and unified repositories need AddCompiledQueriesPersistence()");
        Flatten(failure!).Should().Contain("ICompiledSpecificationExecutor");
    }

    private static string Flatten(Exception ex) =>
        ex is AggregateException aggregate
            ? string.Join(" | ", aggregate.InnerExceptions.Select(Flatten))
            : ex.Message + (ex.InnerException is null ? string.Empty : " | " + Flatten(ex.InnerException));

    // One owner per (TId, TAggregate): other mode, other context, same builder; messages name both contexts.
    [Fact]
    public void EF_OneOwnerRule_SameBuilderOtherMode_ThrowsNamingBothContexts()
    {
        var services = NewBaseline();
        var builder = services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(sql.ServerConnectionString));
        builder.AddReadRepository<Guid, Order>();

        var act = () => builder.AddWriteRepository<Guid, Order>();

        act.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(nameof(HarnessEfContext));
    }

    [Fact]
    public void EF_OneOwnerRule_OtherEfContext_ThrowsNamingBothContexts()
    {
        var services = NewBaseline();
        services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(sql.ServerConnectionString)).AddRepository<Guid, Order>();
        var other = services.AddEfPersistence<HarnessReportingEfContext>(o => o.UseSqlServer(sql.ServerConnectionString));

        var act = () => other.AddRepository<Guid, Order>();

        act.Should().Throw<InvalidOperationException>().Which.Message
            .Should().Contain(nameof(HarnessEfContext)).And.Contain(nameof(HarnessReportingEfContext));
    }

    // REL-052: options are singleton (so a flag-on AddValidationMode singleton factory composes in either order); the context stays scoped.
    [Fact]
    public void EF_AddEfPersistence_RegistersSingletonOptionsAndScopedContext()
    {
        var services = NewBaseline();
        services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(sql.ServerConnectionString)).AddRepository<Guid, Order>();

        services.Single(d => d.ServiceType == typeof(DbContextOptions<HarnessEfContext>)).Lifetime
            .Should().Be(ServiceLifetime.Singleton);
        services.Single(d => d.ServiceType == typeof(HarnessEfContext)).Lifetime
            .Should().Be(ServiceLifetime.Scoped);
    }

    [Fact]
    public void EF_TwoContexts_DistinctAggregates_Coexist()
    {
        var services = NewBaseline();
        services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(sql.ServerConnectionString)).AddRepository<Guid, Order>();
        services.AddEfPersistence<HarnessReportingEfContext>(o => o.UseSqlServer(sql.ServerConnectionString)).AddRepository<Guid, Report>();

        using var provider = services.BuildServiceProvider(CompositionAssertions.Strict);
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().Should().BeOfType<EFRepository<HarnessEfContext, Guid, Order>>();
        scope.ServiceProvider.GetRequiredService<IRepository<Guid, Report>>().Should().BeOfType<EFRepository<HarnessReportingEfContext, Guid, Report>>();
    }

    // REL-010 combinations: every auxiliary extension together with AddEfPersistence passes ValidateOnBuild + ValidateScopes
    // and a real host starts and stops.
    private void AddAuxiliary(IServiceCollection services, string auxiliary)
    {
        var flagsOn = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["FeatureFlags:Persistence:EnableValidationMode"] = "true" })
            .Build();
        switch (auxiliary)
        {
            case "compiled-queries": services.AddCompiledQueriesPersistence(); break;
            case "validation-mode-on":
                services.AddCompiledQueriesPersistence(flagsOn);
                services.AddValidationMode<HarnessEfContext>(flagsOn);
                break;
            case "validation-mode-off":
                services.AddCompiledQueriesPersistence();
                services.AddValidationMode<HarnessEfContext>();
                break;
            case "query-resiliency":
                services.AddCompiledQueriesPersistence();
                services.AddQueryResiliency();
                break;
            case "persistence-verification":
                services.AddCompiledQueriesPersistence();
                services.AddPersistenceVerification();
                break;
            case "compiled-query-warmup":
                services.AddCompiledQueriesPersistence();
                services.AddCompiledQueryWarmup();
                break;
            default: throw new ArgumentOutOfRangeException(nameof(auxiliary), auxiliary, "unknown auxiliary");
        }
    }

    private void Compose(IServiceCollection services, string auxiliary, bool auxiliaryFirst, string connectionString)
    {
        if (auxiliaryFirst)
        {
            AddAuxiliary(services, auxiliary);
        }

        services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(connectionString)).AddRepository<Guid, Order>();
        if (!auxiliaryFirst)
        {
            // Each auxiliary case registers AddCompiledQueriesPersistence itself, immediately before the auxiliary.
            AddAuxiliary(services, auxiliary);
        }
    }

    [Theory, MemberData(nameof(Auxiliaries))]
    public void EF_AuxiliaryExtension_WithAddEfPersistence_PassesValidateOnBuildAndValidateScopes(string auxiliary, bool auxiliaryFirst)
    {
        var services = new ServiceCollection().AddLogging();
        Compose(services, auxiliary, auxiliaryFirst, sql.ServerConnectionString);

        Exception? failure = null;
        try { using var provider = services.BuildServiceProvider(CompositionAssertions.Strict); }
        catch (Exception ex) { failure = ex; output.WriteLine($"[observed] {ex.GetType().Name}: {ex.Message}"); }

        failure.Should().BeNull("Contract: {0} composes with AddEfPersistence (auxiliary first: {1})", auxiliary, auxiliaryFirst);
    }

    [Theory, MemberData(nameof(Auxiliaries))]
    public async Task EF_AuxiliaryExtension_WithAddEfPersistence_HostStartsStopsAndDisposes(string auxiliary, bool auxiliaryFirst)
    {
        var cs = sql.ServerConnectionString;

        await CompositionAssertions.RunHostAsync(
            services => Compose(services, auxiliary, auxiliaryFirst, cs),
            async provider =>
            {
                await using var scope = provider.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<IRepository<Guid, Order>>().Should().NotBeNull();
                (await scope.ServiceProvider.GetRequiredService<HarnessEfContext>().Database.CanConnectAsync()).Should().BeTrue();
            });
    }

    // No BuildServiceProvider at registration time: a consumer descriptor that makes a provider build throw
    // (arity-mismatched open generic) must not break AddValidationMode.
    [Fact]
    public void EF_AddValidationMode_DoesNotBuildAServiceProviderAtRegistrationTime()
    {
        var flagsOn = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["FeatureFlags:Persistence:EnableValidationMode"] = "true" })
            .Build();
        var services = new ServiceCollection().AddLogging();
        services.AddCompiledQueriesPersistence(flagsOn);
        services.AddScoped(typeof(IReadRepository<,>), typeof(ReadEFRepository<,,>));

        var guard = () => services.BuildServiceProvider();
        guard.Should().Throw<ArgumentException>("the consumer descriptor must be unbuildable for this test to prove anything");

        var act = () => services.AddValidationMode<HarnessEfContext>(flagsOn);

        act.Should().NotThrow();
    }

    [Fact]
    public async Task EF_MissingConnectionString_FailsAtHostStartNamingTheOption()
    {
        var act = () => CompositionAssertions.RunHostAsync(services =>
        {
            services.AddCompiledQueriesPersistence();
            services.AddEfPersistence<HarnessEfContext>(_ => { }).AddRepository<Guid, Order>();
        });

        var failure = await act.Should().ThrowAsync<OptionsValidationException>();
        failure.Which.Message.Should().Contain("ConnectionString").And.Contain(nameof(HarnessEfContext));
    }

    [Fact]
    public async Task EF_EmptyConnectionString_FailsAtHostStartNamingTheOption()
    {
        var act = () => CompositionAssertions.RunHostAsync(services =>
        {
            services.AddCompiledQueriesPersistence();
            services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer(string.Empty)).AddRepository<Guid, Order>();
        });

        var failure = await act.Should().ThrowAsync<OptionsValidationException>();
        failure.Which.Message.Should().Contain("ConnectionString");
    }
}
