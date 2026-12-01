using System.Diagnostics;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Dispatch;
using Dsr.Architecture.Infrastructure.EDA.InMemory;
using Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Conformance.Eda.Tests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Conformance.Eda.Tests.Outbox;

public sealed class OutboxInboxReproTests(PostgresFixture pg, SqlServerFixture sql, ITestOutputHelper output)
    : IClassFixture<PostgresFixture>, IClassFixture<SqlServerFixture>
{
    private IHost BuildHost(Db db, string cs, string topic, RecordingPublisherState? publisher, bool inbox, Action<OutboxDispatcherOptions>? dispatcher = null)
    {
        var b = Host.CreateApplicationBuilder();
        b.Logging.ClearProviders();
        b.Logging.AddProvider(new XunitLoggerProvider(output));
        EdaHarness.UseDb(b.Services, db, cs);
        b.Services.AddSingleton<IEventContextAccessor, HarnessEventContextAccessor>(); // WORKAROUND REL-036 (removed by FS-REL-02-COMPOSITION)
        b.Services.AddEfOutboxStore<OutboxDb>();
        b.Services.AddInMemoryEda(o => o.BusName = "default");
        b.Services.AddEda("default", e =>
        {
            e.MapEvent<OrderPlaced>(m => m.WithTopic(topic));
            e.MapConsumer<OrderPlaced, RecordingConsumer>();
            // WORKAROUND REL-029: RecordingInboxStore stands in for a consumer-supplied inbox store.
            if (inbox) e.AddInbox<RecordingInboxStore>(); else e.ConfigureConsumerPipeline(o => o.UseInboxIdempotency = false);
        });
        // WORKAROUND REL-027/REL-028: RecordingPublisher replaces the broker publisher so the outbox store/dispatcher is the SUT.
        if (publisher is not null)
        {
            b.Services.AddSingleton(publisher);
            b.Services.Replace(ServiceDescriptor.Singleton<IEventPublisher, RecordingPublisher>());
        }
        b.Services.Configure<OutboxDispatcherOptions>(o => { o.PollInterval = TimeSpan.FromMilliseconds(100); dispatcher?.Invoke(o); });
        return b.Build();
    }

    private string NewDb(Db db) => db == Db.PostgreSql ? pg.NewDatabase() : sql.NewDatabase();

    // REL-027 (E5): two dispatchers started together never publish the same message twice. PostgreSQL only: the SQL Server case
    // did not reproduce under the tested load and is not asserted (maintainer decision; recorded in DefectRegister/ResidualRisks).
    [Theory, InlineData(nameof(Db.PostgreSql)), Trait("KnownDefect", "REL-027")]
    public async Task Outbox_TwoDispatchers_NoMessageOwnedByBoth(string database)
    {
        var db = Enum.Parse<Db>(database);
        var state = new RecordingPublisherState();
        var cs = NewDb(db); await EdaHarness.EnsureSchemaAsync(db, cs);
        var topic = $"h{Guid.NewGuid():N}";
        using var a = BuildHost(db, cs, topic, publisher: state, inbox: false);
        using var bHost = BuildHost(db, cs, topic, publisher: state, inbox: false);
        await EdaHarness.PublishViaBusAsync(a.Services, 1000);
        await Task.WhenAll(a.StartAsync(), bHost.StartAsync());
        await EdaHarness.WaitAsync(async () => (await EdaHarness.OutboxRowsAsync(db, cs)).All(r => r.Status is 2 or 4), TimeSpan.FromSeconds(90), output, "all outbox rows completed or dead-lettered");
        await Task.WhenAll(a.StopAsync(), bHost.StopAsync());
        var rows = await EdaHarness.OutboxRowsAsync(db, cs);
        var dup = state.Published.Count(kv => kv.Value > 1);
        output.WriteLine($"[observed] {db} distinctPublished={state.Published.Count} publishedMoreThanOnce={dup} totalPublishCalls={state.Published.Values.Sum()} rowsCompleted={rows.Count(r => r.Status == 2)}");
        state.Published.Count.Should().Be(1000);
        dup.Should().Be(0, "Contract (proposed ADR-REL outbox claiming): concurrent dispatchers never both own a message");
    }

    // REL-028 (E6): retry budget survives a realistic broker outage.
    [Fact, Trait("KnownDefect", "REL-028")]
    public async Task Outbox_BrokerOutage_DoesNotDeadLetterWithinSeconds()
    {
        var state = new RecordingPublisherState();
        state.AlwaysFail = true;
        var cs = NewDb(Db.PostgreSql); await EdaHarness.EnsureSchemaAsync(Db.PostgreSql, cs);
        using var host = BuildHost(Db.PostgreSql, cs, $"h{Guid.NewGuid():N}", publisher: state, inbox: false,
            o => o.PollInterval = TimeSpan.FromSeconds(2)); // framework default poll interval
        await EdaHarness.PublishViaBusAsync(host.Services, 1);
        var sw = Stopwatch.StartNew();
        await host.StartAsync();
        await EdaHarness.WaitAsync(async () => (await EdaHarness.OutboxRowsAsync(Db.PostgreSql, cs)).All(r => r.Status == 4), TimeSpan.FromSeconds(40), output, "outbox row dead-lettered");
        var elapsed = sw.Elapsed;
        await host.StopAsync();
        state.AlwaysFail = false;
        var rows = await EdaHarness.OutboxRowsAsync(Db.PostgreSql, cs);
        var attempts = state.Attempts.ToArray();
        output.WriteLine($"[observed] status={rows[0].Status} deliveryAttempt={rows[0].Attempts} publishAttempts={attempts.Length} firstToLast={(attempts.Length > 1 ? (attempts[^1] - attempts[0]).TotalSeconds : 0):F1}s elapsedUntilDeadLetterOrTimeout={elapsed.TotalSeconds:F1}s");
        rows[0].Status.Should().NotBe(4, "Contract (proposed ADR-REL outbox): a transient broker outage of < 40 s does not dead-letter messages");
    }

    // REL-029 (E4): a failed handler never results in "processed".
    [Fact, Trait("KnownDefect", "REL-029")]
    public async Task Inbox_FailedHandler_IsNotRecordedAsProcessed()
    {
        RecordingInboxStore.Processed.Clear();
        var cs = NewDb(Db.PostgreSql); await EdaHarness.EnsureSchemaAsync(Db.PostgreSql, cs);
        var topic = $"h{Guid.NewGuid():N}";
        Probe.FailFirst[topic] = 1;
        using var host = BuildHost(Db.PostgreSql, cs, topic, publisher: null, inbox: true);
        await host.StartAsync();
        var ids = await EdaHarness.PublishViaBusAsync(host.Services, 1);
        await EdaHarness.WaitAsync(() => Task.FromResult(Probe.For(topic).Count >= 1), TimeSpan.FromSeconds(20), output, "first handler invocation");
        // Observation window for any redelivery (K.2.15 bounded polling instead of a fixed delay): stops early as soon as the
        // defect state (message recorded as processed) is observed; otherwise the full window elapses before the assertion.
        await EdaHarness.WaitAsync(() => Task.FromResult(RecordingInboxStore.Processed.ContainsKey(ids[0])), TimeSpan.FromSeconds(3), output, "inbox records the failed message as processed");
        await host.StopAsync();
        output.WriteLine($"[observed] handlerInvocations={Probe.For(topic).Count} inboxRecordedProcessed={RecordingInboxStore.Processed.ContainsKey(ids[0])}");
        RecordingInboxStore.Processed.ContainsKey(ids[0]).Should().BeFalse("Contract: a failed handler never results in 'processed'");
    }

    // REL-030 (E8): InMemory transport honours the Retry disposition (redelivers).
    [Fact, Trait("KnownDefect", "REL-030")]
    public async Task InMemory_RetryDisposition_Redelivers()
    {
        var cs = NewDb(Db.PostgreSql); await EdaHarness.EnsureSchemaAsync(Db.PostgreSql, cs);
        var topic = $"h{Guid.NewGuid():N}";
        Probe.FailFirst[topic] = 1;
        using var host = BuildHost(Db.PostgreSql, cs, topic, publisher: null, inbox: false);
        await host.StartAsync();
        await EdaHarness.PublishViaBusAsync(host.Services, 1);
        await EdaHarness.WaitAsync(() => Task.FromResult(Probe.For(topic).Count >= 2), TimeSpan.FromSeconds(15), output, "redelivery (>= 2 handler invocations)");
        await host.StopAsync();
        output.WriteLine($"[observed] handlerInvocations={Probe.For(topic).Count}");
        Probe.For(topic).Count.Should().BeGreaterThanOrEqualTo(2, "Contract: a retryable failure (Unavailable) is redelivered");
    }
}
