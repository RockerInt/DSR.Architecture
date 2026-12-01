using Dsr.Architecture.Infrastructure.Persistence.EntityFramework;
using Dsr.Architecture.Persistence.Conformance.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Persistence.Conformance.Tests.Composition;

/// <summary>
/// REL-041 registration repro (IDbContextAccessor part), descriptor level. A container-level repro is masked by REL-001:
/// AddMultiContextUnitOfWork registers EFRepository with an arity mismatch, so ValidateOnBuild=true fails on that before
/// IDbContextAccessor is checked, and relaxing validation is forbidden here (a2). The test inspects the registrations the public
/// extensions produced. The second REL-041 part (ambiguous repository constructors) cannot be isolated from REL-001 and is not asserted.
/// Nothing is built or contacted.
/// </summary>
// K.5.4 note: the connection string targets the unreachable 127.0.0.1:1 and is never connected; no secret.
public sealed class EfMultiContextCompositionReproTests(ITestOutputHelper output)
{
    // REL-041: IDbContextAccessor is never registered; AddTrackedDbContext and MultiContextUnitOfWork depend on it.
    [Fact, Trait("KnownDefect", "REL-041")]
    public void EF_AddTrackedDbContext_AddMultiContextUnitOfWork_RegistersDbContextAccessor()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddTrackedDbContext<HarnessEfContext>(o => o.UseSqlServer("Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true"));
        services.AddMultiContextUnitOfWork();

        var registered = services.Any(d => d.ServiceType == typeof(IDbContextAccessor));
        output.WriteLine($"[observed] IDbContextAccessor registered = {registered}; MultiContextUnitOfWork registered = {services.Any(d => d.ImplementationType == typeof(MultiContextUnitOfWork))}");

        registered.Should().BeTrue("Contract: the public multi-context registrations compose the IDbContextAccessor they depend on");
    }
}
