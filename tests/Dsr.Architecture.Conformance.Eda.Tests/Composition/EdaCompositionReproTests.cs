using Dsr.Architecture.Conformance.Eda.Tests.Infrastructure;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Conformance.Eda.Tests.Composition;

/// <summary>
/// REL-036 repro. Public registration extensions only, ValidateOnBuild and ValidateScopes on, no harness workaround
/// (no HarnessEventContextAccessor). No consumer is mapped, so rule R2 and REL-051 (MapConsumer requires IInboxStore)
/// are not involved. No database is contacted: the connection string targets the unreachable 127.0.0.1:1 and holds no secret.
/// </summary>
public sealed class EdaCompositionReproTests(ITestOutputHelper output)
{
    // REL-036: no IEventContextAccessor implementation ships; IEventBus requires it (EdaServiceCollectionExtensions.cs:106).
    [Fact, Trait("KnownDefect", "REL-036")]
    public void Eda_AddEda_WithoutConsumerContextAccessor_ResolvesEventBus()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddDbContext<OutboxDb>(o => o.UseNpgsql("Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x"));
        services.AddEfOutboxStore<OutboxDb>();
        services.AddEda("default", e => e.MapEvent<OrderPlaced>(m => m.WithTopic("rel036")));

        Exception? failure = null;
        try
        {
            using var sp = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
            using var scope = sp.CreateScope();
            scope.ServiceProvider.GetRequiredService<IEventBus>().Should().NotBeNull();
        }
        catch (Exception ex)
        {
            failure = ex;
            output.WriteLine($"[observed] {ex.GetType().FullName}: {ex.Message}");
            if (ex.InnerException is not null)
                output.WriteLine($"[inner] {ex.InnerException.GetType().FullName}: {ex.InnerException.Message}");
        }

        failure.Should().BeNull("Contract: a bus configured through the public AddEda and AddEfOutboxStore extensions resolves IEventBus without a consumer-supplied IEventContextAccessor");
    }
}
