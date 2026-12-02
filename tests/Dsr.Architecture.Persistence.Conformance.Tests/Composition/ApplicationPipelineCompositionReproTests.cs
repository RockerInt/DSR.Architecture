using Dsr.Architecture.Application;
using Dsr.Architecture.Application.Behaviors;
using Dsr.Architecture.Persistence.Abstractions;
using Dsr.Architecture.Infrastructure.Persistence.Dapper;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework;
using Dsr.Architecture.Infrastructure.Persistence.Mongo;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Composition;

/// <summary>
/// REL-037 registration repro, descriptor level. Public registration extensions only (AddDsrApplication plus one provider
/// builder registration). The builders (FS-REL-02a) close the repository descriptors, so REL-001 no longer masks the container
/// level here (it still does on the Mongo outbox path); the repro stays descriptor level because the missing registration is
/// the defect: TransactionBehavior needs ITransactionalUnitOfWork, so the composed collection must contain a registration for it.
/// No builder forwards it before FS-REL-02c. Nothing is built or contacted.
/// </summary>
// K.5.4 note: connection strings target the unreachable 127.0.0.1:1 and are never connected; no secrets.
public sealed class ApplicationPipelineCompositionReproTests(ITestOutputHelper output)
{
    public static TheoryData<string> Providers => new() { "EF", "Mongo", "Dapper" };

    // REL-037: TransactionBehavior needs ITransactionalUnitOfWork, which no provider registers (TransactionBehavior.cs:20-24).
    [Theory, MemberData(nameof(Providers)), Trait("KnownDefect", "REL-037")]
    public void Application_AddDsrApplication_WithProvider_RegistersTransactionalUnitOfWork(string provider)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddDsrApplication(new ConfigurationBuilder().Build());
        switch (provider)
        {
            case "EF":
                services.AddEfPersistence<HarnessEfContext>(o => o.UseSqlServer("Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true"))
                    .AddRepository<Guid, Order>();
                break;
            case "Mongo":
                services.AddMongoPersistence<HarnessMongoContext>(o => { o.ConnectionString = "mongodb://127.0.0.1:1"; o.Database = "x"; })
                    .AddRepository<ObjectId, MongoOrder>();
                break;
            default:
                services.AddDapperPersistence<HarnessSqlServerDapperContext>(o =>
                {
                    o.ConnectionString = "Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true";
                    o.Provider = DatabaseProvider.SqlServer;
                }).AddRepository<Guid, Order>();
                break;
        }

        var registered = services.Any(d => d.ServiceType == typeof(ITransactionalUnitOfWork));
        output.WriteLine($"[observed] {provider}: ITransactionalUnitOfWork registered = {registered}; " +
                         $"TransactionBehavior registered = {services.Any(d => d.ImplementationType == typeof(TransactionBehavior<,>))}");

        registered.Should().BeTrue("Contract: the framework Application and {0} registrations compose the dependency TransactionBehavior requires", provider);
    }
}
