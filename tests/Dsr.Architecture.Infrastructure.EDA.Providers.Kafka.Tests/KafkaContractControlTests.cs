using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests.Infrastructure;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.Kafka.Tests;

/// <summary>
/// Passing control for the Kafka conformance project (FS-REL-01a criterion b). On the shared KafkaFixture it proves the broker is
/// reachable by creating a topic through the admin client and reading it back, so that quarantined failures are evidence and not
/// environment noise. It does not verify composition and uses no harness workaround. Producer-only AddEda was tried first and
/// cannot build: the Kafka transport always registers an IConsumerHost, and composition rule R2 then requires a mapped consumer,
/// whose pipeline requires IInboxStore (REL-051), so the control stays at broker level.
/// </summary>
public sealed class KafkaContractControlTests(KafkaFixture kafka, ITestOutputHelper output) : IClassFixture<KafkaFixture>
{
    [Fact, Trait("Control", "Kafka-broker-reachable"), Trait("Category", "Contract")]
    public async Task Kafka_Broker_IsReachable_ThroughAdminClient()
    {
        var topic = $"c{Guid.NewGuid():N}";
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = kafka.Bootstrap }).Build();
        await admin.CreateTopicsAsync([new TopicSpecification { Name = topic, NumPartitions = 1, ReplicationFactor = 1 }]);
        var metadata = admin.GetMetadata(topic, TimeSpan.FromSeconds(10));
        output.WriteLine($"[observed] broker={kafka.Bootstrap} topics=[{string.Join(",", metadata.Topics.Select(t => t.Topic))}]");
        metadata.Topics.Should().ContainSingle(t => t.Topic == topic && t.Error.Code == ErrorCode.NoError);
    }
}
