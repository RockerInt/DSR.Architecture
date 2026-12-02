using Dsr.Architecture.Infrastructure.Caching;
using Dsr.Architecture.Infrastructure.Persistence.Dapper;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework;
using Dsr.Architecture.Infrastructure.Persistence.Mongo;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Composition;

/// <summary>
/// REL-038. Public registration extensions only: a provider's read-repository registration followed by
/// AddCachedReadRepository. The failure is at registration time, before any container is built. No infrastructure is contacted.
/// </summary>
// K.5.4 note: connection strings target the unreachable 127.0.0.1:1 and are never connected; no secrets.
public sealed class CachedRepositoryCompositionReproTests(ITestOutputHelper output)
{
    public static TheoryData<string> Providers => new() { "EF", "Mongo", "Dapper" };

    // Pins the pre-2.0 AddCachedReadRepository behavior over the FS-REL-02a builder registrations. The REL-038 registration failure
    // was a REL-001 symptom (the providers registered open generics, so no closed IReadRepository descriptor existed); the builders
    // add closed descriptors (Caching/DependencyInjection.cs:174 finds them). The contract change (a .WithCaching() chained on
    // RepositoryRegistration instead of the registration-order-dependent service-type descriptor search) is FS-REL-02b's, and
    // FS-REL-02b replaces this test when .WithCaching() replaces AddCachedReadRepository.
    [Theory, MemberData(nameof(Providers))]
    public void Caching_AddCachedReadRepository_OverBuilderRegistration_PinsPre20Behavior(string provider)
    {
        var services = new ServiceCollection().AddLogging();
        Exception? failure = null;
        try
        {
            switch (provider)
            {
                case "EF":
                    services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer("Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true"))
                        .AddReadRepository<Guid, Order>();
                    services.AddCachedReadRepository<Guid, Order>();
                    break;
                case "Mongo":
                    services.AddMongoPersistence<HarnessMongoContext>(o => { o.ConnectionString = "mongodb://127.0.0.1:1"; o.Database = "x"; })
                        .AddRepository<ObjectId, MongoOrder>();
                    services.AddCachedReadRepository<ObjectId, MongoOrder>();
                    break;
                default:
                    services.AddDapperPersistence<HarnessSqlServerDapperContext>(o =>
                    {
                        o.ConnectionString = "Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true";
                        o.Provider = DatabaseProvider.SqlServer;
                    }).AddRepository<Guid, Order>();
                    services.AddCachedReadRepository<Guid, Order>();
                    break;
            }
        }
        catch (Exception ex)
        {
            failure = ex;
            output.WriteLine($"[observed] {ex.GetType().FullName}: {ex.Message}");
        }

        failure.Should().BeNull("Contract: AddCachedReadRepository decorates the read repository registered by the {0} builder", provider);
    }

    // REL-038: still reproduces over AddMongoPersistenceWithOutbox (open generics on that path, REL-001) until FS-REL-02d.
    // With the order-dependence rationale in ADR-REL-013, this is FS-REL-02b's failing-first evidence.
    [Fact, Trait("KnownDefect", "REL-038")]
    public void Caching_AddCachedReadRepository_OverMongoOutboxRegistration_Registers()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddMongoPersistenceWithOutbox<HarnessMongoContext>(o => { o.ConnectionString = "mongodb://127.0.0.1:1"; o.Database = "x"; });

        Exception? failure = null;
        try { services.AddCachedReadRepository<Guid, Order>(); }
        catch (Exception ex)
        {
            failure = ex;
            output.WriteLine($"[observed] {ex.GetType().FullName}: {ex.Message}");
        }

        failure.Should().BeNull("Contract: AddCachedReadRepository decorates the read repository registered by the Mongo outbox registration");
    }
}
