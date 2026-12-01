using Dsr.Architecture.Infrastructure.Caching;
using Dsr.Architecture.Infrastructure.Persistence.Dapper;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework;
using Dsr.Architecture.Infrastructure.Persistence.Mongo;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Composition;

/// <summary>
/// REL-038 repro. Public registration extensions only: a provider's read-repository registration followed by
/// AddCachedReadRepository. The failure is at registration time, before any container is built, so REL-001
/// (open-generic arity, a build/resolve failure) is not involved. No infrastructure is contacted.
/// </summary>
// K.5.4 note: connection strings target the unreachable 127.0.0.1:1 and are never connected; no secrets.
public sealed class CachedRepositoryCompositionReproTests(ITestOutputHelper output)
{
    public static TheoryData<string> Providers => new() { "EF", "Mongo", "Dapper" };

    // REL-038: Caching/DependencyInjection.cs:174 looks for a closed IReadRepository descriptor; providers register open generics.
    [Theory, MemberData(nameof(Providers)), Trait("KnownDefect", "REL-038")]
    public void Caching_AddCachedReadRepository_OverProviderRegistration_Registers(string provider)
    {
        var services = new ServiceCollection().AddLogging();
        switch (provider)
        {
            case "EF":
                services.AddReadOnlyPersistence<HarnessEfContext>(o => o.UseSqlServer("Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true"));
                break;
            case "Mongo":
                services.AddUnifiedMongoPersistence<HarnessMongoContext>(o => { o.ConnectionString = "mongodb://127.0.0.1:1"; o.Database = "x"; });
                break;
            default:
                services.AddUnifiedDapperPersistence<HarnessSqlServerDapperContext>(o =>
                {
                    o.ConnectionString = "Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true";
                    o.Provider = DatabaseProvider.SqlServer;
                });
                break;
        }

        Exception? failure = null;
        try { services.AddCachedReadRepository<Guid, Order>(); }
        catch (Exception ex)
        {
            failure = ex;
            output.WriteLine($"[observed] {ex.GetType().FullName}: {ex.Message}");
        }

        failure.Should().BeNull("Contract: AddCachedReadRepository decorates the read repository registered by the {0} provider extension", provider);
    }
}
