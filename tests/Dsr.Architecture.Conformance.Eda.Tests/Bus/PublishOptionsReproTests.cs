using Dsr.Architecture.Conformance.Eda.Tests.Infrastructure;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Configuration;
using Dsr.Architecture.Infrastructure.EDA.InMemory;
using Dsr.Architecture.Result;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;
using Xunit.Abstractions;

namespace Dsr.Architecture.Conformance.Eda.Tests.Bus;

/// <summary>
/// REL-072 repros over the public <c>AddEda</c> and <c>AddInMemoryEda</c> registrations (ValidateOnBuild and ValidateScopes
/// on) with a recording outbox. Time comes from a manual <see cref="TimeProvider"/> (K.5.2); nothing waits on the wall clock.
/// </summary>
public sealed class PublishOptionsReproTests(ITestOutputHelper output)
{
    private const string Topic = "rel072-pings";
    private static readonly DateTimeOffset Start = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan BoundedWait = TimeSpan.FromSeconds(30);

    // REL-072: PublishOptions.ScheduledAtUtc is documented as "UTC time at which the broker should release the message".
    // On main the bus enqueues the message for immediate dispatch and drops the schedule, so no header carries it.
    // The assertion accepts either correct outcome: a loud failure, or an envelope that conveys the schedule.
    [Fact, Trait("KnownDefect", "REL-072")]
    public async Task Publish_WithScheduledAtUtcOneHourAhead_DoesNotHandMessageToOutboxForImmediateDispatch()
    {
        var clock = new ManualTimeProvider(Start);
        var outbox = new RecordingOutbox();
        await using var sp = Build(clock, outbox, mapConsumer: false);
        var scheduled = clock.GetUtcNow().UtcDateTime.AddHours(1);

        Outcome result;
        using (var scope = sp.CreateScope())
        {
            var bus = scope.ServiceProvider.GetRequiredService<IEventBus>();
            result = await bus.PublishAsync(NewPing(1), new PublishOptions(ScheduledAtUtc: scheduled));
        }

        var captured = outbox.Captured;
        output.WriteLine($"[observed] PublishAsync(ScheduledAtUtc=+1h): success={result.IsSuccess}; envelopes handed to outbox={captured.Count}");
        foreach (var envelope in captured)
        {
            foreach (var p in envelope.Headers.GetType().GetProperties())
                output.WriteLine($"[observed]   header {p.Name} = {p.GetValue(envelope.Headers) ?? "null"}");
        }

        var conveysSchedule = captured.Any(e => e.Headers.GetType().GetProperties()
            .Any(p => p.GetValue(e.Headers) is DateTime d && d == scheduled));
        var acceptable = !result.IsSuccess || captured.Count == 0 || conveysSchedule;
        acceptable.Should().BeTrue(
            "Contract: a message scheduled one hour ahead is either rejected loudly or handed to the outbox carrying its release time, never enqueued for immediate dispatch with the schedule dropped");
    }

    // REL-072: TimeToLive is documented as "Discard the message if not delivered within this window". On main it only
    // becomes the ExpiresAtUtc header and nothing enforces it, so an expired message is still delivered to the consumer.
    // Ordering is deterministic: the expired envelope is written to the topic before a sentinel; one reader consumes in order,
    // so when the sentinel has been handled the expired envelope has already been decided.
    [Fact, Trait("KnownDefect", "REL-072")]
    public async Task Publish_WithExpiredTimeToLive_IsNotDeliveredToConsumer()
    {
        var clock = new ManualTimeProvider(Start);
        var outbox = new RecordingOutbox();
        var sink = new DeliverySink();
        await using var sp = Build(clock, outbox, mapConsumer: true, sink);
        var expired = NewPing(1);
        var sentinel = NewPing(2);

        using (var scope = sp.CreateScope())
        {
            var bus = scope.ServiceProvider.GetRequiredService<IEventBus>();
            (await bus.PublishAsync(expired, new PublishOptions(TimeToLive: TimeSpan.FromSeconds(30)))).IsSuccess.Should().BeTrue();
            (await bus.PublishAsync(sentinel)).IsSuccess.Should().BeTrue();
        }

        clock.Advance(TimeSpan.FromSeconds(31));
        var publisher = sp.GetRequiredService<IEventPublisher>();
        foreach (var envelope in outbox.Captured)
            (await publisher.PublishAsync(envelope)).IsSuccess.Should().BeTrue("the InMemory transport accepts the envelope");

        var host = sp.GetServices<IHostedService>().OfType<IConsumerHost>().Single();
        await ((IHostedService)host).StartAsync(CancellationToken.None);
        try
        {
            await sink.Sentinel.Task.WaitAsync(BoundedWait);
        }
        finally
        {
            await ((IHostedService)host).StopAsync(CancellationToken.None);
        }

        var delivered = sink.Delivered;
        output.WriteLine($"[observed] delivered ids={string.Join(",", delivered)}; expired={expired.MessageId}; sentinel={sentinel.MessageId}; clock-now={clock.GetUtcNow():O}");
        delivered.Should().Contain(sentinel.MessageId, "the unexpired sentinel is delivered, so the transport and consumer work");
        delivered.Should().NotContain(expired.MessageId,
            "Contract: a message whose TimeToLive elapsed before delivery is discarded, not delivered");
    }

    private static ServiceProvider Build(ManualTimeProvider clock, RecordingOutbox outbox, bool mapConsumer, DeliverySink? sink = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton(outbox);
        // WORKAROUND REL-036: the framework ships no IEventContextAccessor implementation; IEventBus requires one.
        services.AddSingleton<IEventContextAccessor, HarnessEventContextAccessor>();
        if (sink is not null) services.AddSingleton(sink);

        services.AddEda("default", e =>
        {
            e.MapEvent<PingEvent>(m => m.WithTopic(Topic));
            e.AddOutbox<ForwardingOutbox>();
            e.ConfigureConsumerPipeline(o => o.UseInboxIdempotency = false);
            if (mapConsumer)
            {
                // WORKAROUND REL-051: MapConsumer registers InboxIdempotencyMiddleware, which requires an IInboxStore even
                // when UseInboxIdempotency is false; the repro does not exercise the inbox.
                e.AddInbox<UnusedInbox>();
                e.MapConsumer<PingEvent, SinkConsumer>();
            }
        });
        services.AddInMemoryEda(o => o.BusName = "default");

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private static PingEvent NewPing(int n) =>
        new(new Guid(n, 0, 0, [0, 0, 0, 0, 0, 0, 0, 72]), Start.UtcDateTime);

    internal sealed record PingEvent(Guid MessageId, DateTime OccurredAtUtc) : IIntegrationEvent
    {
        public string MessageType => "urn:dsr:harness:rel072-ping";
        public int SchemaVersion => 1;
    }

    /// <summary>Scoped outbox registration that forwards to the per-test <see cref="RecordingOutbox"/> instance.</summary>
    internal sealed class ForwardingOutbox(RecordingOutbox inner) : Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox.IOutboxStore
    {
        public Task<Outcome> EnqueueAsync(EventEnvelope envelope, CancellationToken cancellationToken = default) => inner.EnqueueAsync(envelope, cancellationToken);
        public Task<Outcome<IReadOnlyList<Dsr.Architecture.Infrastructure.EDA.Abstractions.Outbox.OutboxRecord>>> LeasePendingAsync(int batchSize, TimeSpan leaseDuration, CancellationToken cancellationToken = default) => inner.LeasePendingAsync(batchSize, leaseDuration, cancellationToken);
        public Task<Outcome> MarkSentAsync(Guid messageId, CancellationToken cancellationToken = default) => inner.MarkSentAsync(messageId, cancellationToken);
        public Task<Outcome> MarkFailedAsync(Guid messageId, string errorMessage, DateTime nextAttemptAtUtc, CancellationToken cancellationToken = default) => inner.MarkFailedAsync(messageId, errorMessage, nextAttemptAtUtc, cancellationToken);
        public Task<Outcome> MoveToDeadLetterAsync(Guid messageId, string errorMessage, CancellationToken cancellationToken = default) => inner.MoveToDeadLetterAsync(messageId, errorMessage, cancellationToken);
        public Task<Outcome<int>> PurgeProcessedAsync(DateTime olderThanUtc, CancellationToken cancellationToken = default) => inner.PurgeProcessedAsync(olderThanUtc, cancellationToken);
    }

    /// <summary>WORKAROUND REL-051: satisfies the container only. The pipeline option disables it, so it is never called.</summary>
    internal sealed class UnusedInbox : Dsr.Architecture.Infrastructure.EDA.Abstractions.Inbox.IInboxStore
    {
        public Task<Outcome<bool>> TryRecordProcessedAsync(Guid messageId, string consumerName, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Outcome<int>> PurgeOlderThanAsync(DateTime olderThanUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    /// <summary>Per-test delivery record. The sentinel (MessageId 2) completes <see cref="Sentinel"/>.</summary>
    internal sealed class DeliverySink
    {
        private readonly List<Guid> _delivered = [];

        public TaskCompletionSource Sentinel { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<Guid> Delivered
        {
            get { lock (_delivered) return [.. _delivered]; }
        }

        public void Record(Guid id)
        {
            lock (_delivered) _delivered.Add(id);
            if (id == NewPing(2).MessageId) Sentinel.TrySetResult();
        }
    }

    internal sealed class SinkConsumer(DeliverySink sink) : IEventConsumer<PingEvent>
    {
        public Task<Outcome> HandleAsync(EventEnvelope<PingEvent> envelope, ConsumerContext context, CancellationToken cancellationToken)
        {
            sink.Record(envelope.Body.MessageId);
            return Task.FromResult(Outcome.Success());
        }
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private long _offsetTicks;

        public override DateTimeOffset GetUtcNow() => start.AddTicks(Interlocked.Read(ref _offsetTicks));

        public void Advance(TimeSpan by) => Interlocked.Add(ref _offsetTicks, by.Ticks);
    }
}
