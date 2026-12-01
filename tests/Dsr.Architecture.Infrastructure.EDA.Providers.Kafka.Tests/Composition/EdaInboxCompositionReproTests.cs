using Dsr.Architecture.Infrastructure.EDA.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests.Composition;

/// <summary>
/// REL-051 repro. Public registration only, full validation (ValidateOnBuild and ValidateScopes), no harness workaround.
/// It asserts the correct behavior: a bus with a mapped consumer and UseInboxIdempotency=false builds.
/// </summary>
public sealed class EdaInboxCompositionReproTests(KafkaFixture kafka, PostgresFixture pg, ITestOutputHelper output)
    : IClassFixture<KafkaFixture>, IClassFixture<PostgresFixture>
{
    // REL-051: MapConsumer always registers InboxIdempotencyMiddleware (EdaBuilder.cs:139), which requires IInboxStore
    // even when UseInboxIdempotency=false; the framework ships no IInboxStore.
    [Fact, Trait("KnownDefect", "REL-051")]
    public void Eda_MapConsumer_WithInboxIdempotencyDisabled_BuildsUnderValidation()
    {
        var services = new ServiceCollection().AddLogging();
        KafkaHarness.UseDb(services, Db.PostgreSql, pg.NewDatabase());
        services.AddEfOutboxStore<OutboxDb>();
        services.AddEda("default", e =>
        {
            e.MapEvent<OrderPlaced>(m => m.WithTopic("rel051"));
            e.MapConsumer<OrderPlaced, RecordingConsumer>();
            e.ConfigureConsumerPipeline(o => o.UseInboxIdempotency = false);
            e.AddTransport<KafkaTransportBuilder>(k =>
            {
                k.Options.BootstrapServers = kafka.Bootstrap;
                k.Options.GroupIdPrefix = "rel051";
            });
        });

        Exception? failure = null;
        try { using var sp = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }); }
        catch (Exception ex) { failure = ex; output.WriteLine($"[observed] {ex.GetType().Name}: {ex.Message}"); }

        failure.Should().BeNull("Contract: UseInboxIdempotency=false means no inbox store is required to build the container");
    }
}
