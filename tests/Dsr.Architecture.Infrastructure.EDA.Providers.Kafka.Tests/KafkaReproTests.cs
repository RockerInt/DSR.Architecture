using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Infrastructure.EDA.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Dispatch;
using Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Configuration;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests;

public sealed class KafkaReproTests(KafkaFixture kafka, PostgresFixture pg, ITestOutputHelper output)
    : IClassFixture<KafkaFixture>, IClassFixture<PostgresFixture>
{
    private async Task CreateTopicAsync(string topic, int partitions)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = kafka.Bootstrap }).Build();
        await admin.CreateTopicsAsync([new TopicSpecification { Name = topic, NumPartitions = partitions, ReplicationFactor = 1 }]);
    }

    private async Task<IHost> StartHostAsync(string topic, string cs)
    {
        var b = Host.CreateApplicationBuilder();
        b.Logging.ClearProviders();
        b.Logging.AddProvider(new XunitLoggerProvider(output));
        KafkaHarness.UseDb(b.Services, Db.PostgreSql, cs);
        b.Services.AddSingleton<IEventContextAccessor, HarnessEventContextAccessor>(); // WORKAROUND REL-036 (removed by FS-REL-02-COMPOSITION)
        b.Services.AddEfOutboxStore<OutboxDb>(); // must precede AddEda: the R1 validator runs inside AddEda
        b.Services.AddEda("default", e =>
        {
            e.MapEvent<OrderPlaced>(m => m.WithTopic(topic));
            e.MapConsumer<OrderPlaced, RecordingConsumer>();
            e.ConfigureConsumerPipeline(o => o.UseInboxIdempotency = false); // isolate transport behaviour
            e.AddTransport<KafkaTransportBuilder>(k => { k.Options.BootstrapServers = kafka.Bootstrap; k.Options.GroupIdPrefix = "h" + topic; });
        });
        b.Services.Configure<OutboxDispatcherOptions>(o => o.PollInterval = TimeSpan.FromMilliseconds(200));
        var host = b.Build();
        await host.StartAsync();
        return host;
    }

    // REL-025 (E1): framework-produced messages round-trip through the real host.
    [Fact, Trait("KnownDefect", "REL-025")]
    public async Task Kafka_FrameworkProducedMessage_IsConsumed_AndHostStopsCleanly()
    {
        var topic = $"h{Guid.NewGuid():N}";
        await CreateTopicAsync(topic, 1);
        var cs = pg.NewDatabase(); await KafkaHarness.EnsureSchemaAsync(Db.PostgreSql, cs);
        var host = await StartHostAsync(topic, cs);
        var ids = await KafkaHarness.PublishViaBusAsync(host.Services, 1);
        await KafkaHarness.WaitAsync(() => Task.FromResult(Probe.For(topic).Contains(ids[0])), TimeSpan.FromSeconds(30), output, "Kafka message handled");
        var rows = await KafkaHarness.OutboxRowsAsync(Db.PostgreSql, cs);
        output.WriteLine($"[observed] handled={Probe.For(topic).Count} outboxRows=[{string.Join(",", rows.Select(r => $"status{r.Status}/att{r.Attempts}"))}]");
        Exception? stopEx = null;
        try { await host.StopAsync(); } catch (Exception ex) { stopEx = ex; output.WriteLine($"[observed] StopAsync threw {ex.GetType().Name}: {ex.Message}"); }
        Probe.For(topic).Should().Contain(ids[0], "Contract: a framework-produced message is delivered to its consumer");
        stopEx.Should().BeNull("Contract: host shutdown does not surface a hidden consume-loop crash as a stop failure");
    }

    // REL-026 (E3): keyless events spread across partitions.
    [Fact, Trait("KnownDefect", "REL-026")]
    public async Task Kafka_KeylessEvents_SpreadAcrossPartitions()
    {
        var topic = $"h{Guid.NewGuid():N}";
        await CreateTopicAsync(topic, 6);
        var cs = pg.NewDatabase(); await KafkaHarness.EnsureSchemaAsync(Db.PostgreSql, cs);
        var host = await StartHostAsync(topic, cs);
        await KafkaHarness.PublishViaBusAsync(host.Services, 1000);
        await KafkaHarness.WaitAsync(async () => (await KafkaHarness.OutboxRowsAsync(Db.PostgreSql, cs)).All(r => r.Status == (int)OutboxMessageStatus.Completed), TimeSpan.FromSeconds(60), output, "all outbox rows completed");
        using var consumer = new ConsumerBuilder<Ignore, Ignore>(new ConsumerConfig { BootstrapServers = kafka.Bootstrap, GroupId = "probe" }).Build();
        var perPartition = Enumerable.Range(0, 6).Select(p => consumer.QueryWatermarkOffsets(new TopicPartition(topic, p), TimeSpan.FromSeconds(10)).High.Value).ToList();
        output.WriteLine($"[observed] messagesPerPartition=[{string.Join(",", perPartition)}] total={perPartition.Sum()}");
        try { await host.StopAsync(); } catch (Exception ex) { output.WriteLine($"[observed] StopAsync threw {ex.GetType().Name}: {ex.Message} (recorded by REL-025)"); }
        perPartition.Sum().Should().Be(1000);
        perPartition.Count(n => n > 0).Should().BeGreaterThan(1, "Contract: keyless messages are not pinned to a single partition");
    }
}
