using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Bus;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Connection;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Serialization;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Startup;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Subscriptions;
using Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.Infrastructure;
using Dsr.Architecture.Result;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;

namespace Dsr.Architecture.Infrastructure.EDA.Providers.NATS.Tests.EndToEnd;

/// <summary>
/// End-to-end integration tests against a Testcontainers-hosted NATS broker.
/// Scenario 1 (core publish/consume) and Scenario 3 (DLQ emission) live here;
/// Scenario 4 (JetStream settlement) and Scenario 5 (Assert-mode discovery)
/// are nested classes. Scenario 2 (retry classification) needs no broker and is
/// covered by the <c>Classify_*</c> unit tests in
/// <c>Bus/NatsCoreEventPublisherTests.cs</c>.
/// </summary>
/// <remarks>
/// Not covered here: the background consume loop of the subscription hosts
/// (see <c>UNIFICATION-003</c> in ARCHITECTURE_BACKLOG.md). Scenario 4 drives
/// real broker messages through <c>JetStreamSubscriptionHost.ProcessMessageAsync</c>.
/// </remarks>
public sealed class NatsProviderEndToEndTests : NatsBrokerTestBase
{
    // ── Scenario 1 — publish → consume flow (Core NATS) ─────────────────

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario1_Publish_To_Subject_Reaches_Subscriber()
    {
        SkipIfDockerUnavailable();

        await using var connection = new NatsConnection(BuildOpts());
        await connection.ConnectAsync();

        // Subscribe, then PING: the PONG proves the SUB is registered on the
        // broker before publishing (no timing assumption, K.2.2).
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var subscription = await connection.SubscribeCoreAsync<byte[]>(
            "e2e.scenario1", cancellationToken: cts.Token);
        await connection.PingAsync(cts.Token);

        await connection.PublishAsync("e2e.scenario1", new byte[] { 1, 2, 3 }, cancellationToken: cts.Token);

        var receive = subscription.Msgs.ReadAsync(cts.Token).AsTask();
        var message = (await receive.Awaiting(t => t).Should().CompleteWithinAsync(
            TimeSpan.FromSeconds(5), "a message published to e2e.scenario1 must reach the subscriber")).Which;
        message.Data.Should().Equal(new byte[] { 1, 2, 3 });
    }

    // ── Scenario 3 — DLQ emission ───────────────────────────────────────

    private static readonly Guid Scenario3MessageId = Guid.Parse("3a1c0d2e-0000-4000-8000-000000000003");
    private static readonly Guid Scenario3CorrelationId = Guid.Parse("3a1c0d2e-0000-4000-8000-0000000000c3");
    private static readonly DateTime Scenario3OccurredAtUtc = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task Scenario3_DLQ_Subject_Receives_Message_With_Augmentation_Headers()
    {
        SkipIfDockerUnavailable();

        await using var connection = new NatsConnection(BuildOpts());
        await connection.ConnectAsync();

        var ctx = new NatsConnectionContext();
        var descriptor = NatsE2eDescriptors.Build(BuildOptions());
        ctx.GetOrCreateManager(descriptor);

        // Open the manager's connection so the writer can publish.
        var manager = ctx.GetManagerOrNull();
        await manager!.ConnectAsync();

        var writer = new NatsDeadLetterWriter(ctx, NullLogger<NatsDeadLetterWriter>.Instance);

        // Subscribe to the DLQ subject, then PING: NATS processes a connection's
        // protocol messages in order, so the PONG proves the SUB is registered
        // on the broker before the writer publishes (no timing assumption, K.2.2).
        using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var dlqSubscription = await connection.SubscribeCoreAsync<byte[]>(
            "e2e.scenario3.dlq", cancellationToken: ct.Token);
        await connection.PingAsync(ct.Token);

        var registration = new Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration.ConsumerRegistration(
            ConsumerName: "e2e-consumer",
            Topic: "e2e.scenario3",
            MessageType: "TestEvent",
            EventType: typeof(object),
            ConsumerType: typeof(object),
            PipelineFactory: _ => (_, _, _) => Task.FromResult(Dsr.Architecture.Result.Outcome.Success()));

        // Fixed identity and timestamp: deterministic inputs (K.2.1).
        var envelope = new Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts.EventEnvelope(
            new Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts.EnvelopeHeaders
            {
                MessageId = Scenario3MessageId,
                MessageType = "TestEvent",
                SchemaVersion = 1,
                CorrelationId = Scenario3CorrelationId,
                Topic = "e2e.scenario3",
                ContentType = "application/json",
                OccurredAtUtc = Scenario3OccurredAtUtc,
                DeliveryAttempt = 1,
            },
            Body: new byte[] { 9, 9, 9 });

        var pipelineFailed = Dsr.Architecture.Result.Outcome.Failure(
            new Dsr.Architecture.Result.Error(
                Dsr.Architecture.Result.ErrorCatalog.BusinessRuleViolated,
                Dsr.Architecture.Result.ErrorCategory.BusinessRule,
                "validation failed"));

        var outcome = await writer.WriteAsync(
            originalSubject: "e2e.scenario3",
            originalHeaders: null,
            originalBody: new byte[] { 9, 9, 9 },
            envelope: envelope,
            registration: registration,
            pipelineOutcome: pipelineFailed,
            busName: "e2e",
            cancellationToken: ct.Token);

        outcome.Errors.Should().BeNullOrEmpty();

        // Bounded wait with a diagnostic message on timeout (K.2.15).
        var receive = dlqSubscription.Msgs.ReadAsync(ct.Token).AsTask();
        var dlqMsg = (await receive.Awaiting(t => t).Should().CompleteWithinAsync(
            TimeSpan.FromSeconds(5), "the DLQ writer must publish to e2e.scenario3.dlq")).Which;
        dlqMsg.Subject.Should().Be("e2e.scenario3.dlq");
        dlqMsg.Data.Should().Equal(new byte[] { 9, 9, 9 },
            "DLQ payload must be byte-for-byte preserved");
        dlqMsg.Headers.Should().NotBeNull();
        dlqMsg.Headers!.Should().ContainKey(NatsHeaderKeys.DeadLetterReason);
        dlqMsg.Headers.Should().ContainKey(NatsHeaderKeys.DeadLetterOriginalSubject);
        dlqMsg.Headers.Should().ContainKey(NatsHeaderKeys.DeadLetterTimestamp);
        dlqMsg.Headers.Should().ContainKey(NatsHeaderKeys.DeadLetterConsumer);
    }


    // ── Scenario 4 — JetStream ack/nak/term behavior ────────────────────

    /// <summary>
    /// Real broker messages are fetched from a durable consumer and driven
    /// through <c>JetStreamSubscriptionHost.ProcessMessageAsync</c>; the
    /// outcome is asserted on broker-side consumer state.
    /// </summary>
    public sealed class JetStreamSettlement : NatsBrokerTestBase
    {
        private static readonly TimeSpan AckWait = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);
        private const int PollAttempts = 100;

        [SkippableFact]
        [Trait("Category", "Integration")]
        public async Task Scenario4_Ack_Leaves_No_Pending_Message_On_Broker()
        {
            SkipIfDockerUnavailable();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await using var fixture = await CreateFixtureAsync("S4_ACK", ConsumerDisposition.Ack, cts.Token);

            var delivered = await fixture.FetchAsync(TimeSpan.FromSeconds(5), cts.Token);
            delivered.Should().ContainSingle("one message was published to the stream");
            await PollAsync(fixture, i => i.NumAckPending == 1, "message delivered and awaiting ack", cts.Token);

            await fixture.Host.ProcessMessageAsync(delivered[0], cts.Token);

            var info = await PollAsync(
                fixture, i => i.NumAckPending == 0 && i.AckFloor.StreamSeq == 1, "ack settles the message", cts.Token);
            info.NumRedelivered.Should().Be(0);
            (await fixture.FetchAsync(TimeSpan.FromSeconds(1), cts.Token))
                .Should().BeEmpty("an acked message must not be delivered again");
        }

        [SkippableFact]
        [Trait("Category", "Integration")]
        public async Task Scenario4_Nak_Causes_Broker_Redelivery()
        {
            SkipIfDockerUnavailable();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await using var fixture = await CreateFixtureAsync("S4_NAK", ConsumerDisposition.Retry, cts.Token);

            var first = await fixture.FetchAsync(TimeSpan.FromSeconds(5), cts.Token);
            first.Should().ContainSingle();
            first[0].Metadata!.Value.NumDelivered.Should().Be(1);

            await fixture.Host.ProcessMessageAsync(first[0], cts.Token);

            // AckWait is 30s, so a redelivery inside this bounded fetch can only come from the nak.
            var second = await fixture.FetchAsync(TimeSpan.FromSeconds(10), cts.Token);
            second.Should().ContainSingle("a nak must make the broker redeliver the message");
            second[0].Metadata!.Value.NumDelivered.Should().Be(2);
            second[0].Metadata!.Value.Sequence.Stream.Should().Be(first[0].Metadata!.Value.Sequence.Stream);
            await PollAsync(fixture, i => i.NumRedelivered >= 1, "broker records the redelivery", cts.Token);
        }

        [SkippableFact]
        [Trait("Category", "Integration")]
        public async Task Scenario4_Term_Stops_Redelivery_And_Raises_Termination_Advisory()
        {
            SkipIfDockerUnavailable();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await using var fixture = await CreateFixtureAsync("S4_TERM", ConsumerDisposition.DeadLetter, cts.Token);

            // The broker raises this advisory only for a terminated delivery. PING proves the SUB is registered.
            await using var advisory = await fixture.Connection.SubscribeCoreAsync<byte[]>(
                "$JS.EVENT.ADVISORY.CONSUMER.MSG_TERMINATED.S4_TERM.S4_TERM_C", cancellationToken: cts.Token);
            await fixture.Connection.PingAsync(cts.Token);

            var delivered = await fixture.FetchAsync(TimeSpan.FromSeconds(5), cts.Token);
            delivered.Should().ContainSingle();

            await fixture.Host.ProcessMessageAsync(delivered[0], cts.Token);

            var info = await PollAsync(
                fixture, i => i.NumAckPending == 0 && i.AckFloor.StreamSeq == 1, "term settles the message", cts.Token);
            info.NumRedelivered.Should().Be(0);
            var advisoryRead = advisory.Msgs.ReadAsync(cts.Token).AsTask();
            await advisoryRead.Awaiting(t => t).Should().CompleteWithinAsync(
                TimeSpan.FromSeconds(10), "the broker must publish a MSG_TERMINATED advisory");
            (await fixture.FetchAsync(TimeSpan.FromSeconds(1), cts.Token))
                .Should().BeEmpty("a terminated message must not be delivered again");
        }

        private async Task<SettlementFixture> CreateFixtureAsync(
            string streamName, ConsumerDisposition verdict, CancellationToken cancellationToken)
        {
            var consumerName = streamName + "_C";
            var subject = "e2e." + streamName.ToLowerInvariant();

            var manager = new NatsConnectionManager(NatsE2eDescriptors.Build(BuildOptions()));
            await manager.ConnectAsync(cancellationToken);
            var connection = manager.Connection!;
            var js = new NatsJSContext(connection);
            await AssertJetStreamEnabledAsync(js, cancellationToken);

            await js.CreateStreamAsync(new StreamConfig(streamName, new[] { subject }), cancellationToken);
            var consumer = await js.CreateOrUpdateConsumerAsync(streamName, new ConsumerConfig(consumerName)
            {
                AckPolicy = ConsumerConfigAckPolicy.Explicit,
                AckWait = AckWait,
                MaxDeliver = 5,
            }, cancellationToken);

            var (headers, body) = NatsMessageMapper.ToNatsMessage(BuildEnvelope(subject));
            var ack = await js.PublishAsync(subject, body, headers: headers, cancellationToken: cancellationToken);
            ack.EnsureSuccess();

            var host = new JetStreamSubscriptionHost(
                streamName, consumerName, "e2e-bus", manager,
                (_, _, _) => Task.FromResult(Outcome.Success()),
                new FixedDispositionResolver(verdict));
            return new SettlementFixture(manager, js, consumer, host, streamName, consumerName);
        }

        private static EventEnvelope BuildEnvelope(string subject) => new(
            new EnvelopeHeaders
            {
                MessageId = Guid.Parse("4a1c0d2e-0000-4000-8000-000000000004"),
                MessageType = "TestEvent",
                SchemaVersion = 1,
                CorrelationId = Guid.Parse("4a1c0d2e-0000-4000-8000-0000000000c4"),
                Topic = subject,
                ContentType = "application/json",
                OccurredAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                DeliveryAttempt = 1,
            },
            Body: new byte[] { 4, 4, 4 });

        private static async Task<ConsumerInfo> PollAsync(
            SettlementFixture fixture, Func<ConsumerInfo, bool> condition, string expectation, CancellationToken cancellationToken)
        {
            using var timer = new PeriodicTimer(PollInterval);
            var info = await fixture.ReadInfoAsync(cancellationToken);
            for (var attempt = 0; attempt < PollAttempts && !condition(info); attempt++)
            {
                await timer.WaitForNextTickAsync(cancellationToken);
                info = await fixture.ReadInfoAsync(cancellationToken);
            }

            condition(info).Should().BeTrue(
                "within {0} polls every {1} the broker must show: {2}; last state: ack_pending={3}, redelivered={4}, ack_floor_stream={5}",
                PollAttempts, PollInterval, expectation, info.NumAckPending, info.NumRedelivered, info.AckFloor.StreamSeq);
            return info;
        }

        private sealed class FixedDispositionResolver(ConsumerDisposition verdict) : IConsumerDispositionResolver
        {
            public ConsumerDisposition Resolve(EventEnvelope envelope, Outcome outcome) => verdict;
        }

        private sealed class SettlementFixture(
            NatsConnectionManager manager,
            NatsJSContext js,
            INatsJSConsumer consumer,
            JetStreamSubscriptionHost host,
            string streamName,
            string consumerName) : IAsyncDisposable
        {
            public JetStreamSubscriptionHost Host { get; } = host;
            public NatsConnection Connection => manager.Connection!;

            public async Task<IReadOnlyList<NatsJSMsg<byte[]>>> FetchAsync(
                TimeSpan expires, CancellationToken cancellationToken)
            {
                var messages = new List<NatsJSMsg<byte[]>>();
                var options = new NatsJSFetchOpts { MaxMsgs = 1, Expires = expires };
                await foreach (var message in consumer.FetchAsync<byte[]>(options, cancellationToken: cancellationToken))
                {
                    messages.Add(message);
                }

                return messages;
            }

            public async Task<ConsumerInfo> ReadInfoAsync(CancellationToken cancellationToken)
                => (await js.GetConsumerAsync(streamName, consumerName, cancellationToken)).Info;

            public ValueTask DisposeAsync() => manager.DisposeAsync();
        }
    }

    // ── Scenario 5 — startup failure on missing infrastructure (Assert mode)

    /// <summary>
    /// Assert-mode discovery against a live JetStream broker: missing stream,
    /// missing consumer, and a positive control with everything present.
    /// </summary>
    public sealed class AssertModeDiscovery : NatsBrokerTestBase
    {
        [SkippableFact]
        [Trait("Category", "Integration")]
        public async Task Scenario5_Assert_Mode_Fails_When_Expected_Stream_Is_Missing()
        {
            SkipIfDockerUnavailable();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var (manager, discoverer) = await ConnectAsync(cts.Token);
            await using var _ = manager;

            Func<Task> act = () => discoverer.DiscoverAsync(
                new[] { "S5_DOES_NOT_EXIST" }, Array.Empty<ExpectedConsumer>(), DiscoveryMode.Assert, cts.Token);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*S5_DOES_NOT_EXIST*",
                    "Assert mode must surface a missing stream as a startup failure");
        }

        [SkippableFact]
        [Trait("Category", "Integration")]
        public async Task Scenario5_Assert_Mode_Fails_When_Expected_Consumer_Is_Missing()
        {
            SkipIfDockerUnavailable();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var (manager, discoverer) = await ConnectAsync(cts.Token);
            await using var _ = manager;
            var js = new NatsJSContext(manager.Connection!);
            await js.CreateStreamAsync(new StreamConfig("S5_NO_CONSUMER", new[] { "e2e.s5.noconsumer" }), cts.Token);

            Func<Task> act = () => discoverer.DiscoverAsync(
                new[] { "S5_NO_CONSUMER" },
                new[] { new ExpectedConsumer("S5_NO_CONSUMER", "S5_MISSING_CONSUMER") },
                DiscoveryMode.Assert,
                cts.Token);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*S5_NO_CONSUMER/S5_MISSING_CONSUMER*",
                    "Assert mode must name the missing consumer; the stream exists so it must not be reported");
        }

        [SkippableFact]
        [Trait("Category", "Integration")]
        public async Task Scenario5_Assert_Mode_Passes_When_Stream_And_Consumer_Exist()
        {
            SkipIfDockerUnavailable();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var (manager, discoverer) = await ConnectAsync(cts.Token);
            await using var _ = manager;
            var js = new NatsJSContext(manager.Connection!);
            await js.CreateStreamAsync(new StreamConfig("S5_PRESENT", new[] { "e2e.s5.present" }), cts.Token);

            Func<Task> streamOnly = () => discoverer.DiscoverAsync(
                new[] { "S5_PRESENT" }, Array.Empty<ExpectedConsumer>(), DiscoveryMode.Assert, cts.Token);
            await streamOnly.Should().NotThrowAsync("an existing stream with no expected consumers is complete");

            await js.CreateOrUpdateConsumerAsync("S5_PRESENT", new ConsumerConfig("S5_PRESENT_C"), cts.Token);
            Func<Task> withConsumer = () => discoverer.DiscoverAsync(
                new[] { "S5_PRESENT" },
                new[] { new ExpectedConsumer("S5_PRESENT", "S5_PRESENT_C") },
                DiscoveryMode.Assert,
                cts.Token);
            await withConsumer.Should().NotThrowAsync("an existing stream and consumer are complete");
        }

        private async Task<(NatsConnectionManager Manager, NatsInfrastructureDiscoverer Discoverer)> ConnectAsync(
            CancellationToken cancellationToken)
        {
            var context = new NatsConnectionContext();
            var manager = context.GetOrCreateManager(NatsE2eDescriptors.Build(BuildOptions()));
            await manager.ConnectAsync(cancellationToken);
            await AssertJetStreamEnabledAsync(new NatsJSContext(manager.Connection!), cancellationToken);
            return (manager, new NatsInfrastructureDiscoverer(context));
        }
    }
}
