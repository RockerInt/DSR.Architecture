using System.Collections.Concurrent;
using Dapper;
using Dsr.Architecture.Domain.Events;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Bus;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Consumers;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Contracts;
using Dsr.Architecture.Infrastructure.EDA.Abstractions.Inbox;
using Dsr.Architecture.Infrastructure.EDA.Configuration;
using Dsr.Architecture.Infrastructure.EDA.Dispatch;
using Dsr.Architecture.Infrastructure.EDA.Outbox.EntityFramework;
using Dsr.Architecture.Result;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Dsr.Architecture.Conformance.Eda.Tests.Infrastructure;

internal sealed record OrderPlaced(Guid MessageId, DateTime OccurredAtUtc, int N) : IIntegrationEvent
{
    public string MessageType => "urn:dsr:harness:order-placed";
    public int SchemaVersion => 1;
}

internal sealed class OutboxDb(DbContextOptions<OutboxDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyEdaOutboxConfiguration();
}

/// <summary>
/// WORKAROUND REL-036 (removed by FS-REL-02-COMPOSITION): the framework ships no IEventContextAccessor
/// implementation (required by IEventBus). Harness-supplied; used only by the quarantined EDA repros (a2).
/// </summary>
internal sealed class HarnessEventContextAccessor : IEventContextAccessor
{
    public EventMetadata GetCurrent() => new(Guid.NewGuid(), null, "harness", "harness");
}

internal static class Probe
{
    public static readonly ConcurrentDictionary<string, ConcurrentBag<Guid>> Handled = new();
    public static readonly ConcurrentDictionary<string, int> FailFirst = new();
    public static ConcurrentBag<Guid> For(string run) => Handled.GetOrAdd(run, _ => []);
}

/// <summary>Records handled messages per run (Run = topic). Fails the first delivery of a message when FailFirst[run] is set.</summary>
internal sealed class RecordingConsumer : IEventConsumer<OrderPlaced>
{
    public Task<Outcome> HandleAsync(EventEnvelope<OrderPlaced> envelope, ConsumerContext context, CancellationToken cancellationToken)
    {
        var run = envelope.Headers.Topic;
        Probe.For(run).Add(envelope.Body.MessageId);
        if (Probe.FailFirst.TryGetValue(run, out var n) && n > 0 && Probe.FailFirst.TryUpdate(run, n - 1, n))
            return Task.FromResult(Outcome.Failure(new Error(ErrorCatalog.PersistenceTransient, ErrorCategory.Unavailable, "harness: first attempt fails")));
        return Task.FromResult(Outcome.Success());
    }
}

/// <summary>
/// WORKAROUND REL-029 (removed by the FeatureSpec fixing REL-029): consumer-supplied inbox store (the framework ships none
/// in this composition). Records what the middleware marks as processed. Used only by the quarantined inbox repro (a2).
/// </summary>
internal sealed class RecordingInboxStore : IInboxStore
{
    public static readonly ConcurrentDictionary<Guid, string> Processed = new();
    public Task<Outcome<bool>> TryRecordProcessedAsync(Guid messageId, string consumerName, CancellationToken cancellationToken = default)
        => Task.FromResult(Outcome<bool>.Success(Processed.TryAdd(messageId, consumerName)));
    public Task<Outcome<int>> PurgeOlderThanAsync(DateTime olderThanUtc, CancellationToken cancellationToken = default)
        => Task.FromResult(Outcome<int>.Success(0));
}

/// <summary>
/// WORKAROUND REL-027/REL-028 (removed by the FeatureSpec fixing REL-027/028): publisher stand-in for OUTBOX store
/// tests (the SUT is EfOutboxStore + OutboxDispatcher, not the broker). Used only by the quarantined outbox repros (a2).
/// </summary>
/// <summary>Per-test state of <see cref="RecordingPublisher"/> (instance-scoped, K.2.6). The test creates it and registers it as a singleton.</summary>
internal sealed class RecordingPublisherState
{
    public readonly ConcurrentDictionary<Guid, int> Published = new();
    public volatile bool AlwaysFail;
    public readonly ConcurrentQueue<DateTime> Attempts = new();
}

internal sealed class RecordingPublisher(RecordingPublisherState state) : IEventPublisher
{
    public Task<Outcome> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken = default)
    {
        state.Attempts.Enqueue(TimeProvider.System.GetUtcNow().UtcDateTime);
        if (state.AlwaysFail) return Task.FromResult(Outcome.Failure(new Error(ErrorCatalog.IntegrationUpstreamError, ErrorCategory.Unavailable, "harness: broker down")));
        state.Published.AddOrUpdate(envelope.Headers.MessageId, 1, (_, v) => v + 1);
        return Task.FromResult(Outcome.Success());
    }
    public async Task<Outcome> PublishBatchAsync(IReadOnlyCollection<EventEnvelope> envelopes, CancellationToken cancellationToken = default)
    {
        foreach (var e in envelopes) { var r = await PublishAsync(e, cancellationToken); if (!r.IsSuccess) return r; }
        return Outcome.Success();
    }
}

internal enum Db { PostgreSql, SqlServer }

internal static class EdaHarness
{
    public static void UseDb(IServiceCollection s, Db db, string cs)
    {
        if (db == Db.PostgreSql) s.AddDbContext<OutboxDb>(o => o.UseNpgsql(cs));
        else s.AddDbContext<OutboxDb>(o => o.UseSqlServer(cs));
    }

    public static async Task EnsureSchemaAsync(Db db, string cs)
    {
        var s = new ServiceCollection(); UseDb(s, db, cs);
        await using var sp = s.BuildServiceProvider();
        using var scope = sp.CreateScope();
        await scope.ServiceProvider.GetRequiredService<OutboxDb>().Database.EnsureCreatedAsync();
    }

    /// <summary>Publishes through the framework path: IEventBus (outbox-only) + DbContext.SaveChangesAsync.</summary>
    public static async Task<List<Guid>> PublishViaBusAsync(IServiceProvider sp, int count)
    {
        var ids = new List<Guid>();
        using var scope = sp.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<IEventBus>();
        for (var i = 0; i < count; i++)
        {
            var e = new OrderPlaced(Guid.NewGuid(), TimeProvider.System.GetUtcNow().UtcDateTime, i);
            var r = await bus.PublishAsync(e);
            if (!r.IsSuccess) throw new InvalidOperationException("IEventBus.PublishAsync failed: " + string.Join(";", r.Errors.Select(x => x.Message)));
            ids.Add(e.MessageId);
        }
        await scope.ServiceProvider.GetRequiredService<OutboxDb>().SaveChangesAsync();
        return ids;
    }

    public static async Task<List<(int Status, int Attempts)>> OutboxRowsAsync(Db db, string cs)
    {
        System.Data.Common.DbConnection c = db == Db.PostgreSql ? new Npgsql.NpgsqlConnection(cs) : new Microsoft.Data.SqlClient.SqlConnection(cs);
        await using var _ = c;
        var sql = db == Db.PostgreSql ? "SELECT \"Status\", \"DeliveryAttempt\" FROM eda_outbox" : "SELECT Status, DeliveryAttempt FROM eda_outbox";
        return (await c.QueryAsync<(int, int)>(sql)).ToList();
    }

    /// <summary>
    /// Bounded polling (K.2.15): checks the condition every <see cref="PollInterval"/> until it holds or the timeout elapses.
    /// A timeout is reported to the test output (diagnostic) and returned as false; the caller's assertion decides the verdict,
    /// exactly as in the imported harness.
    /// </summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);

    public static async Task<bool> WaitAsync(Func<Task<bool>> cond, TimeSpan timeout, ITestOutputHelper output, string description)
    {
        var started = TimeProvider.System.GetTimestamp();
        while (TimeProvider.System.GetElapsedTime(started) < timeout)
        {
            if (await cond()) return true;
            await Task.Delay(PollInterval);
        }
        output.WriteLine($"[wait timeout] '{description}' not satisfied within {timeout.TotalSeconds:F0}s (polled every {PollInterval.TotalMilliseconds:F0}ms)");
        return false;
    }
}

