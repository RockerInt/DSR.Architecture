using Dsr.Architecture.Infrastructure.Persistence.Dapper;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework;
using Dsr.Architecture.Infrastructure.Persistence.Mongo;
using Dsr.Architecture.Persistence.Abstractions;
using FluentAssertions;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Composition;

/// <summary>
/// REL-001: consumer-facing registration extensions must produce a container that builds and
/// resolves repositories. No infrastructure is contacted: the failure (if any) is in composition.
/// Each provider is tested with plain BuildServiceProvider() AND with ValidateOnBuild/ValidateScopes,
/// so the result is not an artifact of validation options.
/// </summary>
// K.5.4 note: the connection strings below target the unreachable 127.0.0.1:1 and are never connected;
// no secrets, composition only. No harness workaround is used in this file: these repros are the REL-001/REL-010
// evidence and must not be masked by closed-generic registrations or ValidateOnBuild=false.
public sealed class CompositionReproTests(ITestOutputHelper output)
{
    private static readonly ServiceProviderOptions Strict = new() { ValidateOnBuild = true, ValidateScopes = true };

    public static TheoryData<bool> Modes => new() { false, true };

    [Theory, MemberData(nameof(Modes)), Trait("KnownDefect", "REL-001")]
    public void EF_AddUnifiedPersistence_BuildsAndResolvesRepository(bool strict)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddCompiledQueriesPersistence();
        services.AddUnifiedPersistence<HarnessEfContext>(o => o.UseSqlServer("Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true"));

        AssertBuildsAndResolves(services, strict, typeof(IRepository<Guid, Order>));
    }

    [Theory, MemberData(nameof(Modes)), Trait("KnownDefect", "REL-001")]
    public void EF_AddReadOnlyPersistence_BuildsAndResolvesRepository(bool strict)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddCompiledQueriesPersistence();
        services.AddReadOnlyPersistence<HarnessEfContext>(o => o.UseSqlServer("Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true"));

        AssertBuildsAndResolves(services, strict, typeof(IReadRepository<Guid, Order>));
    }

    [Theory, MemberData(nameof(Modes)), Trait("KnownDefect", "REL-001")]
    public void Dapper_AddUnifiedDapperPersistence_BuildsAndResolvesRepository(bool strict)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddUnifiedDapperPersistence<HarnessSqlServerDapperContext>(o =>
        {
            o.ConnectionString = "Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true";
            o.Provider = DatabaseProvider.SqlServer;
        });

        AssertBuildsAndResolves(services, strict, typeof(IRepository<Guid, Order>));
    }

    [Theory, MemberData(nameof(Modes)), Trait("KnownDefect", "REL-001")]
    public void Mongo_AddUnifiedMongoPersistence_BuildsAndResolvesRepository(bool strict)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddUnifiedMongoPersistence<HarnessMongoContext>(o =>
        {
            o.ConnectionString = "mongodb://127.0.0.1:1";
            o.Database = "x";
        });

        AssertBuildsAndResolves(services, strict, typeof(IReadRepository<Guid, Order>));
    }

    /// <summary>REL-010: the EF query infrastructure extension alone must pass ValidateOnBuild.</summary>
    [Fact, Trait("KnownDefect", "REL-010")]
    public void EF_AddCompiledQueriesPersistence_DefaultFlags_PassesValidateOnBuild()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddCompiledQueriesPersistence();
        Exception? failure = null;
        try { using var _ = services.BuildServiceProvider(Strict); }
        catch (Exception ex) { failure = ex; output.WriteLine($"[observed] {ex.GetType().Name}: {ex.Message}"); }
        failure.Should().BeNull("Contract: default-flag registration is self-consistent");
    }

    private void AssertBuildsAndResolves(IServiceCollection services, bool strict, Type serviceType)
    {
        Exception? failure = null;
        try
        {
            using var provider = strict ? services.BuildServiceProvider(Strict) : services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService(serviceType).Should().NotBeNull();
        }
        catch (Exception ex)
        {
            failure = ex;
            output.WriteLine($"[observed] {ex.GetType().FullName}: {ex.Message}");
            if (ex.InnerException is not null)
                output.WriteLine($"[inner] {ex.InnerException.GetType().FullName}: {ex.InnerException.Message}");
        }

        failure.Should().BeNull("Contract: the consumer registration extension yields a container that builds and resolves {0}", serviceType.Name);
    }
}
