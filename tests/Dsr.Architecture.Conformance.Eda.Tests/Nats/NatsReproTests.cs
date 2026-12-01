using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Infrastructure.EDA.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Dispatch;
using Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Conformance.Eda.Tests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Conformance.Eda.Tests.Nats;

public sealed class NatsReproTests(NatsFixture nats, PostgresFixture pg, ITestOutputHelper output)
    : IClassFixture<NatsFixture>, IClassFixture<PostgresFixture>
{
    public static TheoryData<string> Modes => new() { "core", "jetstream" };

    // REL-031 (E7): the NATS host starts, connects, and delivers through the real host.
    [Theory, MemberData(nameof(Modes)), Trait("KnownDefect", "REL-031")]
    public async Task Nats_Host_Starts_And_Delivers(string mode)
    {
        var cs = pg.NewDatabase(); await EdaHarness.EnsureSchemaAsync(Db.PostgreSql, cs);
        var topic = $"h{Guid.NewGuid():N}";
        var b = Host.CreateApplicationBuilder();
        b.Logging.ClearProviders(); b.Logging.AddProvider(new XunitLoggerProvider(output));
        EdaHarness.UseDb(b.Services, Db.PostgreSql, cs);
        b.Services.AddSingleton<IEventContextAccessor, HarnessEventContextAccessor>(); // WORKAROUND REL-036 (removed by FS-REL-02-COMPOSITION)
        b.Services.AddEfOutboxStore<OutboxDb>();
        b.Services.AddEda("default", e =>
        {
            e.MapEvent<OrderPlaced>(m => m.WithTopic(topic));
            e.MapConsumer<OrderPlaced, RecordingConsumer>();
            e.ConfigureConsumerPipeline(o => o.UseInboxIdempotency = false);
            e.AddNats(n => { n.Options.Servers = nats.Url; if (mode == "jetstream") n.UseJetStream(); else n.UseCoreNats(); });
        });
        b.Services.Configure<OutboxDispatcherOptions>(o => o.PollInterval = TimeSpan.FromMilliseconds(200));
        Exception? startEx = null; IHost? host = null;
        try { host = b.Build(); await host.StartAsync(); }
        catch (Exception ex) { startEx = ex; output.WriteLine($"[observed] {mode} start threw {ex.GetType().Name}: {ex.Message}"); }
        if (startEx is null)
        {
            var ids = await EdaHarness.PublishViaBusAsync(host!.Services, 1);
            await EdaHarness.WaitAsync(() => Task.FromResult(Probe.For(topic).Contains(ids[0])), TimeSpan.FromSeconds(20), output, "NATS message handled");
            output.WriteLine($"[observed] {mode} handled={Probe.For(topic).Count}");
            try { await host.StopAsync(); } catch (Exception ex) { output.WriteLine($"[observed] stop threw {ex.GetType().Name}: {ex.Message}"); }
        }
        startEx.Should().BeNull("Contract: AddNats + host start succeeds and connects");
        Probe.For(topic).Should().NotBeEmpty("Contract: a published message is delivered");
    }
}
