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
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Composition;

/// <summary>
/// REL-037 registration repro, descriptor level. Public registration extensions only (AddDsrApplication plus one provider
/// registration). A container-level repro is masked by REL-001: with ValidateOnBuild=true every provider registration fails the
/// build on open-generic arity before any pipeline behavior is resolved, and relaxing validation or adding closed-generic
/// registrations is forbidden here (a2). So the test inspects the registrations the public extensions produced: TransactionBehavior
/// needs ITransactionalUnitOfWork, so the composed collection must contain a registration for it. Nothing is built or contacted.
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
                services.AddUnifiedPersistence<HarnessEfContext>(o => o.UseSqlServer("Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true"));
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

        var registered = services.Any(d => d.ServiceType == typeof(ITransactionalUnitOfWork));
        output.WriteLine($"[observed] {provider}: ITransactionalUnitOfWork registered = {registered}; " +
                         $"TransactionBehavior registered = {services.Any(d => d.ImplementationType == typeof(TransactionBehavior<,>))}");

        registered.Should().BeTrue("Contract: the framework Application and {0} registrations compose the dependency TransactionBehavior requires", provider);
    }
}
